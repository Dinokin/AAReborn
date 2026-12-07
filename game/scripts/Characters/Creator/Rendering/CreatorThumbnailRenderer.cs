using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Textures;
using AAReborn.Settings;

namespace AAReborn.Characters.Creator.Rendering;

internal sealed class CreatorThumbnailRenderer : IDisposable
{
    private const int NeutralHairPartCount = 4;
    private const int MinimumThumbnailDimension = 1;
    private const float ThumbnailFrameScale = 0.6f;
    private const float SingleEyeFrameScale = 0.78f;
    private const float FaceFrameScale = 0.51f;
    private const float LipFrameScale = 0.44f;
    private readonly Rid _scenario = RenderingServer.ScenarioCreate();
    private readonly Rid _viewport = RenderingServer.ViewportCreate();
    private readonly Dictionary<(Skeleton3D Rig, Skin Skin), Rid> _skeletons = [];
    private readonly Dictionary<(Skeleton3D Rig, Skin Skin), Rid> _baseSkeletons = [];
    private readonly List<Rid> _shadowViewports = [];
    private readonly Action _waitForFrame;
    private sealed record PreviewBase(CharacterModel.CatalogModel Catalog, string Field, int Gender, int FaceSlot, HashSet<Node> Permanent, CreatorAssetDependency[] Dependencies);
    private PreviewBase? _base;
    private Dictionary<int, OriginalWardrobeCatalog.Style>? _styles;
    private int _styleGender;
    private CreatorAssetDependency[] _styleDependencies = [];

    internal CreatorThumbnailRenderer(RenderingServer.ViewportMsaa msaa, Action waitForFrame)
    {
        _waitForFrame = waitForFrame;
        RenderingServer.ViewportSetTransparentBackground(_viewport, true);
        RenderingServer.ViewportSetMsaa3D(_viewport, msaa);
        RenderingServer.ViewportSetScenario(_viewport, _scenario);
        RenderingServer.ViewportSetUpdateMode(_viewport, RenderingServer.ViewportUpdateMode.Disabled);
        RenderingServer.ViewportSetActive(_viewport, true);
    }

    internal Image Render(CreatorThumbnailRequest request, Assets.CreatorDependencyCapture capture)
    {
        var document = Neutral(request, capture);
        if (request.EmbeddedTexture is { } embedded)
            document.EmbeddedAssets = [embedded];

        var member = document.ToMember();
        var lighting = CharacterLightingState.Load(0);
        var binding = new CharacterLightingBinding(lighting, lighting);
        var kind = request.RenderKind;
        var preview = CatalogModel(request, member, binding, capture);
        var model = preview.Catalog.Model;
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
            var shadows = model.GetNodeOrNull<CharacterShadows>("CharacterShadows");
            var direction = lighting.ShadowDirection;
            shadows?.Attach(
                model,
                camera,
                direction,
                shadowMapPixels);

            RenderingServer.ViewportSetSize(_viewport, request.RenderSize.X, request.RenderSize.Y);
            AttachCamera(_viewport, camera);
            CharacterDrawOrder.PrepareThumbnail(model, camera);
            foreach (var child in model.GetChildren())
                AttachModel(child, model.Transform, preview.Permanent.Contains(child));
            light = CharacterShadows.CreateLight();
            var shadowTransform = CharacterShadows.DirectionalTransform(direction);
            light.ShadowEnabled = shadowMapPixels > 0 && shadowTransform is not null;
            if (shadowTransform is { } transform)
                light.Transform = transform;

            var lightInstance = light.GetInstance();
            RenderingServer.InstanceSetScenario(lightInstance, _scenario);
            RenderingServer.InstanceSetTransform(lightInstance, light.Transform);
            RenderingServer.InstanceSetVisible(lightInstance, true);
            foreach (var shadowViewport in _shadowViewports)
                RenderingServer.ViewportSetUpdateMode(shadowViewport, RenderingServer.ViewportUpdateMode.Once);

            RenderingServer.ViewportSetUpdateMode(_viewport, RenderingServer.ViewportUpdateMode.Once);
            // A frame already in flight may finish before it draws this viewport.
            do
                _waitForFrame();
            while (RenderingServer.ViewportGetUpdateMode(_viewport) == RenderingServer.ViewportUpdateMode.Once);

            var texture = RenderingServer.ViewportGetTexture(_viewport);

            return RenderingServer.Texture2DGet(texture);
        }
        finally
        {
            RenderingServer.ViewportSetUpdateMode(_viewport, RenderingServer.ViewportUpdateMode.Disabled);
            foreach (var shadowViewport in _shadowViewports)
                RenderingServer.ViewportSetActive(shadowViewport, false);
            _shadowViewports.Clear();
            for (int index = model.GetChildCount() - 1; index >= 0; index--)
            {
                var child = model.GetChild(index);
                if (child is not SubViewport && !preview.Permanent.Contains(child))
                    child.Free();
            }
            camera?.Free();
            light?.Free();
            ReleaseSkeletons(_skeletons);
        }
    }

    private PreviewBase CatalogModel(CreatorThumbnailRequest request, RosterMember member, CharacterLightingBinding lighting, Assets.CreatorDependencyCapture capture)
    {
        string field = CreatorCatalog.HairPart(request.CatalogField).HasValue ? "hair" : CreatorCatalog.ThumbnailField(request.CatalogField);
        bool layeredPreset = field == "outfit" && member.Appearance?.OutfitsFor(WardrobeSlot.Uniform) is { Length: > 0 };
        int face = field == "face" ? request.ChoiceId : request.FaceSlot;
        if (!layeredPreset && _base is { } cached && cached.Field == field && cached.Gender == request.Gender && cached.FaceSlot == face)
        {
            capture.Include(cached.Dependencies);
            CharacterLighting.ForModel(cached.Catalog.Model)!.Configure(lighting);

            return cached;
        }

        _base?.Catalog.Model.Free();
        _base = null;
        ReleaseSkeletons(_baseSkeletons);
        using var reads = Assets.Instance.CaptureCreatorDependencies();
        CharacterModel.CatalogModel catalog;
        if (request.RenderKind == CatalogThumbnailKind.Outfit)
        {
            var mode = layeredPreset ? CharacterModel.WardrobePreviewMode.KeepEditPose : CharacterModel.WardrobePreviewMode.Catalog;
            var mannequin = CharacterModel.Build(member, (int)WardrobeSlot.Uniform, false, mode, null, lighting: lighting);
            catalog = new(mannequin.Model, mannequin.DressCatalogModel);
        }
        else
        {
            catalog = CharacterModel.BuildCatalogHead(member, lighting, field);
        }
        _base = new(catalog, field, request.Gender, face, catalog.Model.GetChildren().ToHashSet(), reads.Dependencies);
        capture.Include(_base.Dependencies);

        return _base;
    }

    internal readonly record struct CatalogCameraFrame(Vector3 Focus, float Distance);

    private static Camera3D CreateCatalogCamera(Node3D model, CatalogThumbnailKind kind)
    {
        var framing = CatalogFraming(model, kind)!.Value;
        var basis = kind == CatalogThumbnailKind.BackHair ? new Basis(Vector3.Up, Mathf.Pi) : Basis.Identity;
        var position = framing.Focus + basis.Z * framing.Distance;

        return new Camera3D
        {
            Fov = Mathf.RadToDeg(CharacterPreview.NativeVerticalFovRadians),
            Near = CharacterPreview.CameraNearPlane,
            Far = CharacterPreview.CameraFarPlane,
            Environment = CharacterDrawOrder.CreateDisplayEnvironment(),
            Transform = new Transform3D(basis, position)
        };
    }

    internal static CatalogCameraFrame? CatalogFraming(Node3D model, CatalogThumbnailKind kind)
    {
        if (kind == CatalogThumbnailKind.Outfit)
        {
            var creatorFocus = new Vector3(0, CharacterPreview.CreatorFocusHeight, 0);

            return new CatalogCameraFrame(creatorFocus, CharacterPreview.CreatorCameraDistance);
        }
        var meshes = model.GetChildren().OfType<MeshInstance3D>().ToArray();
        if (meshes.Length == 0)
        {
            return null;
        }

        bool hasDetail = false;
        if (kind is not (CatalogThumbnailKind.Face or CatalogThumbnailKind.General))
        {
            var details = meshes.Where(DetailMesh).ToArray();
            if (details.Length > 0)
            {
                meshes = details;
                hasDetail = true;
            }

            bool DetailMesh(MeshInstance3D mesh)
            {
                string name = mesh.Name.ToString();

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
        var bounds = meshes[0].GetAabb();
        foreach (var mesh in meshes.Skip(1))
        {
            var meshBounds = mesh.GetAabb();
            bounds = bounds.Merge(meshBounds);
        }

        var focus = bounds.GetCenter();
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

    private CreatorDocument Neutral(CreatorThumbnailRequest request, Assets.CreatorDependencyCapture capture)
    {
        string catalogField = CreatorCatalog.ThumbnailField(request.CatalogField);
        var document = CreatorDocument.New(request.Gender);
        document.Set("face", (uint)request.FaceSlot);
        if (catalogField == "lipColor")
            document.Set("lipOpacity", 100);
        for (int part = 0; part < NeutralHairPartCount; part++)
        {
            document.Set($"hair{part}", 0);
        }

        document.Set("hairColor", 0xff685449);
        document.Set("eyebrowColor", 0xff685449);
        if (catalogField == "outfit")
        {
            if (_styles is null || _styleGender != document.Gender)
            {
                using var reads = Assets.Instance.CaptureCreatorDependencies();
                _styles = OriginalWardrobeCatalog.Styles(document.Gender, Assets.Instance.ReadMember, Assets.Instance.MemberPacks).ToDictionary(static style => style.Id);
                _styleGender = document.Gender;
                _styleDependencies = reads.Dependencies;
            }
            capture.Include(_styleDependencies);
            var style = _styles[request.ChoiceId];
            var outfit = document.Wardrobe[(int)WardrobeSlot.Uniform].SelectStyle(style);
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

    internal static Image ReadSwatch(CreatorThumbnailRequest request)
    {
        if (request.TanMasks is { } masks)
        {
            Image? fallback = null;
            try
            {
                foreach (var mask in masks)
                {
                    byte[]? component = mask.Embedded?.Bytes ?? Assets.Instance.ReadDataFile(mask.Path);
                    if (component is null)
                        continue;

                    using var source = CharacterTextureFormat.DecodeImage(mask.Path, component, normalizeDds: true);
                    if (source is null)
                        continue;

                    var swatch = FitSwatch(source, request.RenderSize);
                    if (TintTanMask(swatch, source.GetSize()))
                        return swatch;

                    if (fallback is null)
                        fallback = swatch;
                    else
                        swatch.Dispose();
                }
                if (fallback is not null)
                {
                    var swatch = fallback;
                    fallback = null;
                    return swatch;
                }
            }
            finally
            {
                fallback?.Dispose();
            }
            throw new InvalidDataException($"Could not read tan masks from {request.FileName}.");
        }

        if (CreatorCatalog.IsPattern(request.CatalogField))
        {
            var pattern = Assets.Instance.ReadClothingPattern(request.PatternSlot, request.ChoiceId, request.CatalogField == "skirtPattern");
            using var patternImage = pattern is null ? null : CharacterTextureFormat.DecodeImage(pattern);
            if (patternImage is null)
                throw new InvalidDataException($"Could not read {request.CatalogField} pattern {request.ChoiceId}.");

            return FitSwatch(patternImage, request.RenderSize);
        }

        string name = request.FileName ?? throw new InvalidDataException($"Missing {request.CatalogField} texture name.");
        byte[]? bytes = request.CatalogField switch
        {
            CreatorCatalog.SkinDecalField => request.EmbeddedTexture?.Bytes ?? SkinDecalCatalog.Read(name, null),
            CreatorCatalog.HairHighlightField => request.EmbeddedTexture?.Bytes ?? Assets.Instance.ReadDataFile(CardModelOverrides.HairHighlightDirectory + "/" + name),
            "tanType" => Assets.Instance.ReadGlobalTexture(name) ?? Assets.Instance.ReadMember(CreatorCatalog.BodyTextureArchive, name),
            "nippleType" or "nippleColor" or "pubicShape" or "mosaic" => Assets.Instance.ReadPackedMember(CreatorCatalog.BodyTextureArchive, name),
            _ => throw new ArgumentOutOfRangeException(nameof(request))
        };
        using var texture = bytes is null ? null : CharacterTextureFormat.DecodeImage(name, bytes, normalizeDds: true);
        if (texture is null)
            throw new InvalidDataException($"Could not read {request.CatalogField} texture {name}.");

        if (request.CatalogField is "nippleType" or "nippleColor" or "pubicShape")
        {
            var visible = texture.GetUsedRect();
            if (visible.HasArea() && visible.Size != texture.GetSize())
            {
                using var cropped = texture.GetRegion(visible);
                return FitSwatch(cropped, request.RenderSize);
            }
        }
        var image = FitSwatch(texture, request.RenderSize);
        if (request.CatalogField == "tanType")
            TintTanMask(image, texture.GetSize());

        return image;
    }

    private static bool TintTanMask(Image image, Vector2I maskSize)
    {
        // The game uses only the red channel to blend between skin and tan.
        var skin = new Color("efd3bc");
        var tan = CharacterModel.ReadAppearanceColor(CardModelOverrides.DefaultTanColor);
        var pixels = image.GetData();
        int minimum = byte.MaxValue;
        int maximum = 0;
        var origin = (image.GetSize() - maskSize) / 2;
        int stride = image.GetWidth() * 4;
        for (int y = 0; y < maskSize.Y; y++)
        {
            int start = (origin.Y + y) * stride + origin.X * 4;
            int end = start + maskSize.X * 4;
            for (int offset = start; offset < end; offset += 4)
            {
                int mask = pixels[offset];
                minimum = Math.Min(minimum, mask);
                maximum = Math.Max(maximum, mask);
                Color color = skin.Lerp(tan, mask / (float)byte.MaxValue);
                pixels[offset] = (byte)color.R8;
                pixels[offset + 1] = (byte)color.G8;
                pixels[offset + 2] = (byte)color.B8;
                pixels[offset + 3] = byte.MaxValue;
            }
        }
        image.SetData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8, pixels);

        return maximum > minimum;
    }

    private static Image FitSwatch(Image source, Vector2I thumbnailSize)
    {
        source.ClearMipmaps();
        source.Convert(Image.Format.Rgba8);
        float widthScale = (float)thumbnailSize.X / source.GetWidth();
        float heightScale = (float)thumbnailSize.Y / source.GetHeight();
        float scale = Mathf.Min(widthScale, heightScale);
        int scaledWidth = Mathf.RoundToInt(source.GetWidth() * scale);
        int scaledHeight = Mathf.RoundToInt(source.GetHeight() * scale);
        int width = Mathf.Max(MinimumThumbnailDimension, scaledWidth);
        int height = Mathf.Max(MinimumThumbnailDimension, scaledHeight);
        source.Resize(width, height, Image.Interpolation.Lanczos);
        var image = Image.CreateEmpty(
            thumbnailSize.X,
            thumbnailSize.Y,
            false,
            Image.Format.Rgba8);
        image.Fill(Colors.Transparent);
        var scaledSize = new Vector2I(width, height);
        var sourceRect = new Rect2I(Vector2I.Zero, scaledSize);
        var destination = (thumbnailSize - scaledSize) / 2;
        image.BlitRect(source, sourceRect, destination);

        return image;
    }

    private static void AttachCamera(Rid viewport, Camera3D camera)
    {
        var cameraRid = camera.GetCameraRid();
        switch (camera.Projection)
        {
            case Camera3D.ProjectionType.Perspective:
                RenderingServer.CameraSetPerspective(
                    cameraRid,
                    camera.Fov,
                    camera.Near,
                    camera.Far);
                break;
            case Camera3D.ProjectionType.Orthogonal:
                RenderingServer.CameraSetOrthogonal(
                    cameraRid,
                    camera.Size,
                    camera.Near,
                    camera.Far);
                break;
            case Camera3D.ProjectionType.Frustum:
                throw new InvalidOperationException("Catalog thumbnails do not use frustum cameras.");
            default:
                throw new InvalidOperationException("Unknown catalog camera projection.");
        }

        RenderingServer.CameraSetTransform(cameraRid, camera.Transform);
        RenderingServer.CameraSetCullMask(cameraRid, camera.CullMask);
        if (camera.Environment is { } environment)
        {
            RenderingServer.CameraSetEnvironment(cameraRid, environment.GetRid());
        }

        RenderingServer.ViewportAttachCamera(viewport, cameraRid);
    }

    private void AttachModel(Node node, Transform3D parentTransform, bool permanent)
    {
        if (node is SubViewport shadowViewport)
        {
            var viewportRid = shadowViewport.GetViewportRid();
            var camera = shadowViewport.GetChildren().OfType<Camera3D>().Single();
            RenderingServer.ViewportSetScenario(viewportRid, _scenario);
            RenderingServer.ViewportSetParentViewport(viewportRid, _viewport);
            AttachCamera(viewportRid, camera);
            RenderingServer.ViewportSetActive(viewportRid, true);
            _shadowViewports.Add(viewportRid);

            return;
        }

        var transform = parentTransform;
        if (node is Node3D spatial)
        {
            if (!spatial.Visible)
            {
                return;
            }

            transform *= spatial.Transform;
        }

        if (node is MeshInstance3D mesh)
        {
            var instance = mesh.GetInstance();
            RenderingServer.InstanceSetScenario(instance, _scenario);
            RenderingServer.InstanceSetTransform(instance, transform);
            RenderingServer.InstanceSetVisible(instance, true);
            AttachSkeleton(mesh, instance, permanent ? _baseSkeletons : _skeletons);
        }

        foreach (var child in node.GetChildren())
        {
            AttachModel(child, transform, permanent);
        }
    }

    private static void AttachSkeleton(MeshInstance3D mesh, Rid instance, Dictionary<(Skeleton3D Rig, Skin Skin), Rid> bindings)
    {
        if (mesh.Skin is not { } skin || mesh.GetNodeOrNull<Skeleton3D>(mesh.Skeleton) is not { } rig)
        {
            return;
        }

        if (!bindings.TryGetValue((rig, skin), out var skeleton))
        {
            skeleton = RenderingServer.SkeletonCreate();
            bindings.Add((rig, skin), skeleton);
            int count = skin.GetBindCount();
            RenderingServer.SkeletonAllocateData(skeleton, count);
            for (int bind = 0; bind < count; bind++)
            {
                int bone = skin.GetBindBone(bind);
                var pose = rig.GetBoneGlobalPose(bone) * skin.GetBindPose(bind);
                RenderingServer.SkeletonBoneSetTransform(skeleton, bind, pose);
            }
        }

        RenderingServer.InstanceAttachSkeleton(instance, skeleton);
    }

    private static void ReleaseSkeletons(Dictionary<(Skeleton3D Rig, Skin Skin), Rid> bindings)
    {
        foreach (var skeleton in bindings.Values)
            RenderingServer.FreeRid(skeleton);

        bindings.Clear();
    }

    public void Dispose()
    {
        _base?.Catalog.Model.Free();
        ReleaseSkeletons(_baseSkeletons);
        RenderingServer.FreeRid(_viewport);
        RenderingServer.FreeRid(_scenario);
        CharacterShadows.ReleaseThumbnailResources();
    }
}
