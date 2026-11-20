using Godot;

internal sealed class CreatorThumbnailRenderer : IDisposable
{
    private const int RenderFrames = 2;
    private const float MinimumShadowDirectionSquared = 0.5f;
    private const float ShadowLightDistance = 30;
    private readonly Rid _scenario = RenderingServer.ScenarioCreate();
    private readonly Rid _viewport = RenderingServer.ViewportCreate();
    private readonly List<Rid> _skeletons = [];
    private readonly List<Rid> _shadowViewports = [];
    private readonly Action _waitForFrame;

    internal CreatorThumbnailRenderer(RenderingServer.ViewportMsaa msaa, Action waitForFrame)
    {
        _waitForFrame = waitForFrame;
        RenderingServer.ViewportSetTransparentBackground(_viewport, true);
        RenderingServer.ViewportSetMsaa3D(_viewport, msaa);
        RenderingServer.ViewportSetScenario(_viewport, _scenario);
        RenderingServer.ViewportSetUpdateMode(_viewport, RenderingServer.ViewportUpdateMode.Disabled);
        RenderingServer.ViewportSetActive(_viewport, true);
    }

    internal Image Render(CreatorThumbnailRequest request)
    {
        var document = CreatorThumbnailCache.Neutral(
            request.CatalogField,
            request.ChoiceId,
            request.Gender,
            request.UseCase,
            request.FileName);
        if (request.EmbeddedTexture is { } embedded)
            document.EmbeddedAssets = [embedded];

        var member = document.ToMember();
        var card = new CharacterCard(member, "", 0);
        var lighting = CharacterLightingState.Load(0);
        var binding = new CharacterLightingBinding(lighting, lighting);
        var model = CharacterModel.BuildThumbnail(card, request.RenderKind, binding);
        Camera3D? camera = null;
        DirectionalLight3D? light = null;
        try
        {
            CharacterLighting.ForModel(model)?.Refresh();
            camera = CharacterPreview.CreateCatalogCamera(model, request.RenderKind);
            bool shadowsEnabled = GameSettings.Instance?.GetValue("system", "show_shadows").AsBool() ?? true;
            var shadows = model.GetNodeOrNull<CharacterShadows>("CharacterShadows");
            var direction = lighting.ShadowDirection;
            shadows?.PrepareThumbnail(
                model,
                camera,
                direction,
                shadowsEnabled);

            RenderingServer.ViewportSetSize(_viewport, request.RenderSize.X, request.RenderSize.Y);
            AttachCamera(_viewport, camera);
            AttachModel(model, Transform3D.Identity);
            light = CharacterShadows.CreateLight();
            light.ShadowEnabled = shadowsEnabled && direction.LengthSquared() > MinimumShadowDirectionSquared;
            if (direction.LengthSquared() > MinimumShadowDirectionSquared)
            {
                var basis = Basis.LookingAt(-direction, Vector3.Up);
                var position = direction * ShadowLightDistance;
                light.Transform = new Transform3D(basis, position);
            }

            var lightInstance = light.GetInstance();
            RenderingServer.InstanceSetScenario(lightInstance, _scenario);
            RenderingServer.InstanceSetTransform(lightInstance, light.Transform);
            RenderingServer.InstanceSetVisible(lightInstance, true);
            for (int frame = 0; frame < RenderFrames; frame++)
            {
                foreach (var shadowViewport in _shadowViewports)
                {
                    RenderingServer.ViewportSetUpdateMode(shadowViewport, RenderingServer.ViewportUpdateMode.Once);
                }

                RenderingServer.ViewportSetUpdateMode(_viewport, RenderingServer.ViewportUpdateMode.Once);
                _waitForFrame();
            }

            var texture = RenderingServer.ViewportGetTexture(_viewport);

            return RenderingServer.Texture2DGet(texture);
        }
        finally
        {
            RenderingServer.ViewportSetUpdateMode(_viewport, RenderingServer.ViewportUpdateMode.Disabled);
            _shadowViewports.Clear();
            model.Free();
            camera?.Free();
            light?.Free();
            foreach (var skeleton in _skeletons)
            {
                RenderingServer.FreeRid(skeleton);
            }

            _skeletons.Clear();
        }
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

    private void AttachModel(Node node, Transform3D parentTransform)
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
            AttachSkeleton(mesh, instance);
        }

        foreach (var child in node.GetChildren())
        {
            AttachModel(child, transform);
        }
    }

    private void AttachSkeleton(MeshInstance3D mesh, Rid instance)
    {
        if (mesh.Skin is not { } skin || mesh.GetNodeOrNull<Skeleton3D>(mesh.Skeleton) is not { } rig)
        {
            return;
        }

        var skeleton = RenderingServer.SkeletonCreate();
        _skeletons.Add(skeleton);
        int count = skin.GetBindCount();
        RenderingServer.SkeletonAllocateData(skeleton, count);
        for (int bind = 0; bind < count; bind++)
        {
            int bone = skin.GetBindBone(bind);
            var pose = rig.GetBoneGlobalPose(bone) * skin.GetBindPose(bind);
            RenderingServer.SkeletonBoneSetTransform(skeleton, bind, pose);
        }

        RenderingServer.InstanceAttachSkeleton(instance, skeleton);
    }

    public void Dispose()
    {
        RenderingServer.FreeRid(_viewport);
        RenderingServer.FreeRid(_scenario);
        CharacterShadows.ReleaseThumbnailResources();
    }
}
