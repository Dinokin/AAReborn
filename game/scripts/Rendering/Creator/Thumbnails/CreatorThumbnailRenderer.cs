using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Content.Original;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Characters;
using AAReborn.Settings;
using Godot;
using CharacterDrawOrder = AAReborn.Rendering.Characters.Shared.Materials.CharacterDrawOrder;
using CharacterLighting = AAReborn.Rendering.Characters.Shared.Materials.CharacterLighting;
using CharacterShadows = AAReborn.Rendering.Characters.Shared.Materials.CharacterShadows;

namespace AAReborn.Rendering.Creator.Thumbnails;

internal sealed class CreatorThumbnailRenderer : IDisposable
{
    private const int NeutralHairPartCount = 4;
    private const float ThumbnailFrameScale = 0.6f;
    private const float SingleEyeFrameScale = 0.78f;
    private const float FaceFrameScale = 0.51f;
    private const float LipFrameScale = 0.44f;
    private readonly Dictionary<(CharacterSkeleton Rig, Skin Skin), Rid> _baseSkeletons = [];
    private readonly CharacterDrawOrder.DrawQueue _drawQueue = new();
    private readonly Rid _scenario = RenderingServer.ScenarioCreate();
    private readonly List<Rid> _shadowViewports = [];
    private readonly Dictionary<(CharacterSkeleton Rig, Skin Skin), Rid> _skeletons = [];
    private readonly Rid _viewport = RenderingServer.ViewportCreate();
    private readonly Action _waitForFrame;
    private PreviewBase? _base;
    private CharacterLightingBinding? _lighting;
    private int _styleGender;
    private Dictionary<int, OriginalWardrobeCatalog.Style>? _styles;

    internal CreatorThumbnailRenderer(RenderingServer.ViewportMsaa msaa, Action waitForFrame)
    {
        _waitForFrame = waitForFrame;
        RenderingServer.ViewportSetTransparentBackground(_viewport, true);
        RenderingServer.ViewportSetMsaa3D(_viewport, msaa);
        RenderingServer.ViewportSetScenario(_viewport, _scenario);
        RenderingServer.ViewportSetUpdateMode(_viewport, RenderingServer.ViewportUpdateMode.Disabled);
        RenderingServer.ViewportSetActive(_viewport, true);
    }

    public void Dispose()
    {
        _base?.Catalog.Model.Free();
        ReleaseSkeletons(_baseSkeletons);
        RenderingServer.FreeRid(_viewport);
        RenderingServer.FreeRid(_scenario);
        CharacterShadows.ReleaseThumbnailResources();
    }

    internal Image Render(CreatorThumbnailRequest request)
    {
        CreatorDocument document = Neutral(request);

        if (request.EmbeddedTexture is { } embedded)
            document.EmbeddedAssets = [embedded];

        RosterMember member = document.ToMember();

        if (_lighting is null)
        {
            var state = CharacterLightingState.Load(0);
            _lighting = new CharacterLightingBinding(state, state);
        }

        CharacterLightingBinding binding = _lighting;
        CatalogThumbnailKind kind = request.RenderKind;
        PreviewBase preview = CatalogModel(request, member, binding);
        Node3D model = preview.Catalog.Model;
        Camera3D? camera = null;
        DirectionalLight3D? light = null;

        try
        {
            if (CreatorCatalog.HairPart(request.CatalogField) is { } hairPart)
                CharacterModel.AddCatalogHair(model, member, hairPart);
            else
                preview.Catalog.Select?.Invoke(member);

            CharacterLighting.ForModel(model)?.Refresh();
            camera = CreateCatalogCamera(model, kind);
            int shadowMapPixels = GameSettings.EnabledShadowMapSize;
            CharacterShadows? shadows = model.GetNodeOrNull<CharacterShadows>("CharacterShadows");
            Vector3 direction = binding.ShadowSource.ShadowDirection;
            shadows?.Attach(model, camera, direction, shadowMapPixels);

            RenderingServer.ViewportSetSize(_viewport, request.RenderSize.X, request.RenderSize.Y);
            AttachCamera(_viewport, camera);
            CharacterDrawOrder.PrepareThumbnail(model, camera, _drawQueue);

            Transform3D modelTransform = model.Transform;

            foreach (Node child in model.GetChildren())
                AttachModel(child, modelTransform, preview.Permanent.Contains(child));

            light = CharacterShadows.CreateLight();
            Transform3D? shadowTransform = CharacterShadows.DirectionalTransform(direction);
            light.ShadowEnabled = shadowMapPixels > 0 && shadowTransform is not null;

            if (shadowTransform is { } transform)
                light.Transform = transform;

            AttachInstance(light.GetInstance(), light.Transform);

            foreach (Rid shadowViewport in _shadowViewports)
                RenderingServer.ViewportSetUpdateMode(shadowViewport, RenderingServer.ViewportUpdateMode.Once);

            RenderingServer.ViewportSetUpdateMode(_viewport, RenderingServer.ViewportUpdateMode.Once);

            // A frame already in flight may finish before it draws this viewport.
            do
                _waitForFrame();
            while (RenderingServer.ViewportGetUpdateMode(_viewport) == RenderingServer.ViewportUpdateMode.Once);

            Rid texture = RenderingServer.ViewportGetTexture(_viewport);

            return RenderingServer.Texture2DGet(texture);
        }
        finally
        {
            RenderingServer.ViewportSetUpdateMode(_viewport, RenderingServer.ViewportUpdateMode.Disabled);

            foreach (Rid shadowViewport in _shadowViewports)
                RenderingServer.ViewportSetActive(shadowViewport, false);

            _shadowViewports.Clear();

            for (int index = model.GetChildCount() - 1; index >= 0; index--)
            {
                Node child = model.GetChild(index);

                if (child is not SubViewport && !preview.Permanent.Contains(child))
                    child.Free();
            }

            camera?.Free();
            light?.Free();
            ReleaseSkeletons(_skeletons);
        }
    }

    private PreviewBase CatalogModel(CreatorThumbnailRequest request, RosterMember member, CharacterLightingBinding lighting)
    {
        string field = CreatorCatalog.HairPart(request.CatalogField).HasValue ? "hair" : CreatorThumbnailRequest.ThumbnailField(request.CatalogField);
        int face = field == "face" ? request.ChoiceId : request.FaceSlot;

        if (_base is { } cached && cached.Field == field && cached.Gender == request.Gender && cached.FaceSlot == face)
        {
            CharacterLighting.ForModel(cached.Catalog.Model)!.Configure(lighting);

            return cached;
        }

        _base?.Catalog.Model.Free();
        _base = null;
        ReleaseSkeletons(_baseSkeletons);
        CharacterModel.CatalogModel catalog;

        if (request.RenderKind == CatalogThumbnailKind.Outfit)
        {
            CharacterModel.BuildResult mannequin = CharacterModel.Build(member, (int)WardrobeSlot.Uniform, false, CharacterModel.WardrobePreviewMode.Catalog, null, lighting: lighting);
            catalog = new CharacterModel.CatalogModel(mannequin.Model, mannequin.DressCatalogModel);
        }
        else
        {
            catalog = CharacterModel.BuildCatalogHead(member, lighting, field);
        }

        _base = new PreviewBase(catalog, field, request.Gender, face, catalog.Model.GetChildren().ToHashSet());

        return _base;
    }

    private static Camera3D CreateCatalogCamera(Node3D model, CatalogThumbnailKind kind)
    {
        CatalogCameraFrame framing = CatalogFraming(model, kind)!.Value;
        Basis basis = kind == CatalogThumbnailKind.BackHair ? new Basis(Vector3.Up, Mathf.Pi) : Basis.Identity;
        Vector3 position = framing.Focus + basis.Z * framing.Distance;

        return new Camera3D
        {
            Fov = Mathf.RadToDeg(CharacterPreview.NativeVerticalFovRadians),
            Near = CharacterPreview.CameraNearPlane,
            Far = CharacterPreview.CameraFarPlane,
            Environment = CharacterDisplayEnvironment.Create(),
            Transform = new Transform3D(basis, position)
        };
    }

    private static CatalogCameraFrame? CatalogFraming(Node3D model, CatalogThumbnailKind kind)
    {
        if (kind == CatalogThumbnailKind.Outfit)
        {
            var creatorFocus = new Vector3(0, CharacterPreview.CreatorFocusHeight, 0);

            return new CatalogCameraFrame(creatorFocus, CharacterPreview.CreatorCameraDistance);
        }

        MeshInstance3D[] meshes = model.GetChildren().OfType<MeshInstance3D>().ToArray();

        if (meshes.Length == 0)
            return null;

        var hasDetail = false;

        if (kind is not (CatalogThumbnailKind.Face or CatalogThumbnailKind.General))
        {
            MeshInstance3D[] details = meshes.Where(DetailMesh).ToArray();

            if (details.Length > 0)
            {
                meshes = details;
                hasDetail = true;
            }

            bool DetailMesh(MeshInstance3D mesh)
            {
                var name = mesh.Name.ToString();

                return kind switch
                {
                    CatalogThumbnailKind.FrontHair or CatalogThumbnailKind.SideHair or CatalogThumbnailKind.BackHair or CatalogThumbnailKind.ExtraHair => name.StartsWith("A00_O_kami", StringComparison.Ordinal),
                    CatalogThumbnailKind.Eye => name.Contains("_O_meL", StringComparison.Ordinal),
                    CatalogThumbnailKind.Eyebrow => name.Contains("_mayu", StringComparison.Ordinal),
                    CatalogThumbnailKind.Lips => name.Contains("_kutibil", StringComparison.Ordinal),
                    CatalogThumbnailKind.Glasses => name.StartsWith("AS00_O_", StringComparison.Ordinal) || name.Contains("megane", StringComparison.OrdinalIgnoreCase),
                    _ => throw new ArgumentOutOfRangeException(nameof(kind))
                };
            }
        }

        Aabb bounds = meshes[0].GetAabb();

        foreach (MeshInstance3D mesh in meshes.Skip(1))
        {
            Aabb meshBounds = mesh.GetAabb();
            bounds = bounds.Merge(meshBounds);
        }

        Vector3 focus = bounds.GetCenter();
        float width = bounds.Size.X;

        if (hasDetail && kind == CatalogThumbnailKind.Eyebrow)
        {
            // The brow mesh spans both sides of the face.
            width *= 0.5f;
            focus.X += width * 0.5f;
        }

        float frameScale = kind switch
        {
            CatalogThumbnailKind.Face => FaceFrameScale,
            CatalogThumbnailKind.Eye when hasDetail => SingleEyeFrameScale,
            CatalogThumbnailKind.Lips when hasDetail => LipFrameScale,
            _ => ThumbnailFrameScale
        };

        float distance = Mathf.Max(width, bounds.Size.Y) * frameScale / Mathf.Tan(CharacterPreview.NativeVerticalFovRadians * 0.5f) + bounds.Size.Z * 0.5f;

        return new CatalogCameraFrame(focus, distance);
    }

    private CreatorDocument Neutral(CreatorThumbnailRequest request)
    {
        string catalogField = CreatorThumbnailRequest.ThumbnailField(request.CatalogField);
        var document = CreatorDocument.New(request.Gender);
        document.Set("face", (uint)request.FaceSlot);

        if (catalogField == "lipColor")
            document.Set("lipOpacity", 100);

        for (var part = 0; part < NeutralHairPartCount; part++)
            document.Set($"hair{part}", 0);

        document.Set("hairColor", 0xff685449);
        document.Set("eyebrowColor", 0xff685449);

        if (catalogField == "outfit")
        {
            if (_styles is null || _styleGender != document.Gender)
            {
                _styles = CreatorCatalog.OutfitStyles(document.Gender).ToDictionary(static style => style.Id);
                _styleGender = document.Gender;
            }

            OriginalWardrobeCatalog.Style style = _styles[request.ChoiceId];
            WardrobeOutfit outfit = document.Wardrobe[(int)WardrobeSlot.Uniform].SelectStyle(style);
            bool male = request.Gender == 0;

            if (OriginalWardrobeCatalog.DefaultPalette(male, request.ChoiceId, Assets.Instance.ReadOptionalMember, Assets.Instance.ReadRegisteredMember) is { } palette)
                outfit = outfit.ResetPalette(palette);

            document.Wardrobe[(int)WardrobeSlot.Uniform] = outfit;
        }
        else if (CreatorCatalog.EyeTextureKind(catalogField) is { } eyeKind)
        {
            if (request.FileName is null)
                document.Set(catalogField, (uint)request.ChoiceId);
            else
                document.SetEyeTextureFile(eyeKind, request.FileName);
        }
        else
        {
            document.Set(catalogField, (uint)request.ChoiceId);
        }

        return document;
    }

    private static void AttachCamera(Rid viewport, Camera3D camera)
    {
        Rid cameraRid = camera.GetCameraRid();

        RenderingServer.CameraSetTransform(cameraRid, camera.Transform);
        RenderingServer.ViewportAttachCamera(viewport, cameraRid);
    }

    private void AttachModel(Node node, Transform3D parentTransform, bool permanent)
    {
        if (node is SubViewport shadowViewport)
        {
            Rid viewportRid = shadowViewport.GetViewportRid();
            Camera3D camera = shadowViewport.GetChildren().OfType<Camera3D>().Single();
            RenderingServer.ViewportSetScenario(viewportRid, _scenario);
            RenderingServer.ViewportSetParentViewport(viewportRid, _viewport);
            AttachCamera(viewportRid, camera);
            RenderingServer.ViewportSetActive(viewportRid, true);
            _shadowViewports.Add(viewportRid);

            return;
        }

        Transform3D transform = parentTransform;

        if (node is Node3D spatial)
        {
            if (!spatial.Visible)
                return;

            transform *= spatial.Transform;
        }

        if (node is MeshInstance3D mesh)
        {
            Rid instance = mesh.GetInstance();
            Rid skeleton = ThumbnailSkeleton(mesh, permanent ? _baseSkeletons : _skeletons);
            AttachInstance(instance, transform);

            if (skeleton.IsValid)
                RenderingServer.InstanceAttachSkeleton(instance, skeleton);
        }

        foreach (Node child in node.GetChildren())
            AttachModel(child, transform, permanent);
    }

    private void AttachInstance(Rid instance, Transform3D transform)
    {
        RenderingServer.InstanceSetScenario(instance, _scenario);
        RenderingServer.InstanceSetTransform(instance, transform);
        RenderingServer.InstanceSetVisible(instance, true);
    }

    private static Rid ThumbnailSkeleton(MeshInstance3D mesh, Dictionary<(CharacterSkeleton Rig, Skin Skin), Rid> bindings)
    {
        if (mesh.Skin is not { } skin || mesh.GetNodeOrNull<CharacterSkeleton>(mesh.Skeleton) is not { } rig)
            return default;

        if (!bindings.TryGetValue((rig, skin), out Rid skeleton))
        {
            skeleton = RenderingServer.SkeletonCreate();
            bindings.Add((rig, skin), skeleton);
            rig.FillThumbnail(skeleton, skin);
        }

        return skeleton;
    }

    private static void ReleaseSkeletons(Dictionary<(CharacterSkeleton Rig, Skin Skin), Rid> bindings)
    {
        foreach (Rid skeleton in bindings.Values)
            RenderingServer.FreeRid(skeleton);

        bindings.Clear();
    }

    private sealed record PreviewBase(CharacterModel.CatalogModel Catalog, string Field, int Gender, int FaceSlot, HashSet<Node> Permanent);

    private readonly record struct CatalogCameraFrame(Vector3 Focus, float Distance);
}