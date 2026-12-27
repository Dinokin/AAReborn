using AAReborn.Characters;
using AAReborn.Characters.Creator;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Settings;
using Godot;
using CharacterDrawOrder = AAReborn.Rendering.Characters.Shared.Materials.CharacterDrawOrder;
using CharacterLighting = AAReborn.Rendering.Characters.Shared.Materials.CharacterLighting;
using CharacterShadows = AAReborn.Rendering.Characters.Shared.Materials.CharacterShadows;

namespace AAReborn.Rendering.Creator.Thumbnails;

internal sealed partial class CreatorThumbnailRenderer : IDisposable
{
    private readonly Dictionary<(CharacterSkeleton Rig, Skin Skin), Rid> _baseSkeletons = [];
    private readonly CharacterDrawOrder.DrawQueue _drawQueue = new();
    private readonly Rid _scenario = RenderingServer.ScenarioCreate();
    private readonly List<Rid> _shadowViewports = [];
    private readonly Dictionary<(CharacterSkeleton Rig, Skin Skin), Rid> _skeletons = [];
    private readonly Rid _viewport = RenderingServer.ViewportCreate();
    private readonly Action _waitForFrame;
    private CharacterLightingBinding? _lighting;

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
        RosterMember member = CreatePreviewMember(request);

        if (_lighting is null)
        {
            var state = CharacterLightingState.Load(0);
            _lighting = new CharacterLightingBinding(state, state);
        }

        CharacterLightingBinding binding = _lighting;
        CatalogThumbnailKind kind = request.RenderKind;
        PreviewBase preview = CatalogModel(request, member, binding, kind);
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
            camera = CreatorThumbnailCamera.Create(model, kind);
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
}