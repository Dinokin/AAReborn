using Godot;
using AAReborn.Settings;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class CharacterShadows : Node
{
    internal static readonly StringName SharedShadowCameraGroup = "shared_character_shadow_camera";
    private const string ShadowMapName = "ContactShadowMap";
    private const string TorsoSourceMaterial = "character_torso_shadow_source";
    private static readonly Vector3 LightDirection = new(0, 0.34202006f, 0.93969256f);
    private const uint CasterLayer = 1u << 19;
    private const float ProjectionWidth = 40;
    private const float LightDistance = 30;
    private const float LightPitchDegrees = -20;
    private const float MaximumShadowDistance = 100;
    private const float ShadowDepthBias = 0.03f;
    private const float ShadowNormalDepthBias = 0.08f;
    private const int InactiveShadowMapSize = 2;
    private const float ShadowNearPlane = 0.1f;
    private const float MinimumDirectionSquared = 0.5f;
    private const float ShadowTargetHeight = 15;
    private const int JitterSize = 32;
    private const int JitterChannels = 4;
    private const int JitterAnglesPerSlice = 2;
    private const int JitterStrata = 8;
    private const float JitterCellCenter = 0.5f;
    private const uint RandomMultiplier = 214013u;
    private const uint RandomIncrement = 2531011u;
    private const int RandomShift = 16;
    private const uint RandomMask = 0x7fff;
    private const float RandomMaximum = 32767f;
    private const float SignedChannelScale = 127.5f;
    private enum CasterRegion
    {
        Other = 0, Torso = 1, Head
= 2
    }
    [ThreadStatic]
    private static ImageTexture3D? _jitter;
    private readonly Dictionary<MeshInstance3D, MeshInstance3D> _casters = [];
    private readonly Dictionary<(ShaderMaterial Material, CasterRegion Region), ShaderMaterial> _depthMaterials = [];
    private Camera3D? _lightCamera;
    private Vector3 _shadowDirection = LightDirection;
    private readonly List<ShaderMaterial> _receivers = [];
    private readonly List<(ShaderMaterial SourceMaterial, ShaderMaterial Receiver)> _appearanceCopies = [];

    internal void RefreshSettings()
    {
        int shadowMapPixels = GameSettings.EnabledShadowMapSize;
        bool enabled = shadowMapPixels > 0;
        if (enabled && _lightCamera is null)
            Initialize();

        if (_lightCamera is null)
            return;

        if (enabled)
            SynchronizeCasters(GetParent<Node3D>());

        ConfigureShadowMap(_lightCamera.GetParent<SubViewport>(), shadowMapPixels);
        SetProcess(enabled && _casters.Count > 0);

        foreach (var material in _receivers)
        {
            material.SetShaderParameter("use_character_contact_shadow", enabled);
            CharacterLighting.RefreshToonLighting(material);
        }
    }

    internal void RefreshAppearance()
    {
        // Torso receivers need per-mesh shadow uniforms, but their palette still
        // belongs to the source material updated by the creator/wardrobe.
        foreach (var (sourceMaterial, receiver) in _appearanceCopies)
        {
            foreach (string parameter in new[]
            {
                "toon_ramp",
                "base_color",
                "sharp_decal",
                "decal",
                "use_sharp_decal",
                "alpha_cutoff"
            })
            {
                StringName appearanceUniformName = parameter;
                Variant appearanceUniformValue = sourceMaterial.GetShaderParameter(parameter);
                receiver.SetShaderParameter(appearanceUniformName, appearanceUniformValue);
            }
        }
    }

    internal static void ReleaseThumbnailResources()
    {
        _jitter?.Dispose();
        _jitter = null;
    }

    internal static DirectionalLight3D CreateLight()
    {
        return new()
        {
            Name = "CharacterKeyLight",
            ShadowEnabled = GameSettings.ShadowsEnabled,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
            DirectionalShadowMaxDistance = MaximumShadowDistance,
            ShadowBias = ShadowDepthBias,
            ShadowNormalBias = ShadowNormalDepthBias,
            Position = LightDirection * LightDistance,
            RotationDegrees = new(LightPitchDegrees, 0, 0),
        };
    }

    internal static Transform3D DefaultDirectionalTransform()
    {
        var pitch = new Basis(Vector3.Right, Mathf.DegToRad(LightPitchDegrees));

        return new(pitch, LightDirection * LightDistance);
    }

    internal static Transform3D? DirectionalTransform(Vector3 direction)
    {
        if (direction.LengthSquared() > MinimumDirectionSquared)
            return new(Basis.LookingAt(-direction, Vector3.Up), direction * LightDistance);

        return null;
    }

    public override void _Ready()
    {
        SetProcess(false);
        // Views may add their camera after the model. Initialize once the view has finished assembling.
        Callable.From(
            Initialize).CallDeferred();
    }

    private void Initialize()
    {
        if (_lightCamera is not null || !IsInstanceValid(this) || !IsInsideTree() ||
            GetParent() is not Node3D model || GetViewport().GetCamera3D() is not { } camera)
        {
            return;
        }

        var direction = CharacterLighting.ForModel(model)?.ShadowDirection ?? LightDirection;
        int shadowMapPixels = GameSettings.EnabledShadowMapSize;
        Attach(
            model,
            camera,
            direction,
            shadowMapPixels);
        SetProcess(shadowMapPixels > 0 && _casters.Count > 0);
    }

    internal void RefreshClothing()
    {
        if (!IsInsideTree() || GetParent() is not Node3D model || GetViewport().GetCamera3D() is not { } camera)
            return;

        _receivers.Clear();
        _appearanceCopies.Clear();
        var direction = CharacterLighting.ForModel(model)?.ShadowDirection ?? LightDirection;
        int shadowMapPixels = GameSettings.EnabledShadowMapSize;
        Attach(model, camera, direction, shadowMapPixels);
        SetProcess(shadowMapPixels > 0 && _casters.Count > 0);
    }

    public override void _Process(double delta)
    {
        if (GetParent() is Node3D model && model.IsVisibleInTree())
            SynchronizeCasters(model);
    }

    private void SynchronizeCasters(Node3D model)
    {
        var direction = CharacterLighting.ForModel(model)?.ShadowDirection ?? LightDirection;
        if (!direction.IsEqualApprox(_shadowDirection))
        {
            UpdateProjection(direction);
        }

        foreach (var (sourceMesh, caster) in _casters)
        {
            if (caster.Mesh != sourceMesh.Mesh)
            {
                caster.Mesh = sourceMesh.Mesh;
            }

            for (int shape = 0, blendShapeCount = sourceMesh.GetBlendShapeCount(); shape < blendShapeCount; shape++)
            {
                float blendShapeWeight = sourceMesh.GetBlendShapeValue(shape);
                caster.SetBlendShapeValue(shape, blendShapeWeight);
            }
        }
    }

    internal void Attach(
        Node3D model,
        Camera3D viewCamera,
        Vector3 lightDirection,
        int shadowMapPixels)
    {
        bool shadowsEnabled = shadowMapPixels > 0;
        var meshes = CharacterModel.Meshes(model).ToArray();
        var receivers = new Dictionary<ShaderMaterial, Texture2D?>();
        var bindShadowMap = shadowsEnabled || _lightCamera is not null;
        foreach (var mesh in meshes)
        {
            var skin = mesh.Skin;
            var rig = skin is null ? null : mesh.GetNodeOrNull<Skeleton3D>(mesh.Skeleton);
            Texture2D? joints = null;
            for (int surface = 0, surfaceCount = mesh.Mesh.GetSurfaceCount(); surface < surfaceCount; surface++)
            {
                if (ToonMaterial(mesh, surface) is not { } sourceMaterial)
                    continue;

                bool filteredReceiver = sourceMaterial.GetShaderParameter("receive_filtered_shadow").AsBool();
                bool torso = rig is not null && IsTorsoSkin(sourceMaterial);
                if (!torso)
                {
                    if (bindShadowMap && filteredReceiver)
                    {
                        // Keep the shadow binding when a conversation swaps the face mesh to an expression variant.
                        EncounterSimpleBody.SetOrdinaryMaterial(mesh, surface, sourceMaterial);
                        receivers.TryAdd(sourceMaterial, null);
                    }

                    continue;
                }
                var outline = OrderedCharacterMesh.Outline(sourceMaterial);
                if (!bindShadowMap && outline is null)
                {
                    continue;
                }

                var material = sourceMaterial;
                if (material.HasMeta(TorsoSourceMaterial))
                {
                    sourceMaterial = material.GetMeta(TorsoSourceMaterial).As<ShaderMaterial>();
                }
                else
                {
                    material = (ShaderMaterial)sourceMaterial.Duplicate();
                    material.SetMeta(TorsoSourceMaterial, sourceMaterial);
                    if (outline is not null)
                    {
                        var depthOutline = (ShaderMaterial)outline.Duplicate();
                        depthOutline.Shader = GD.Load<Shader>("res://game/shaders/character_torso_outline.gdshader");
                        if (mesh is OrderedCharacterMesh { DrawPass: not CharacterDrawPass.Early } ordered)
                        {
                            CharacterStencil.ApplyCharacterPass(depthOutline, ordered.Stencil, ordered.DrawPass, outline: true);
                            OrderedCharacterMesh.SetOutline(material, depthOutline);
                        }
                        else
                        {
                            material.NextPass = depthOutline;
                        }
                    }
                    EncounterSimpleBody.SetOrdinaryMaterial(mesh, surface, material);
                }
                var appearanceCopy = (sourceMaterial, material);
                _appearanceCopies.Add(appearanceCopy);
                if (bindShadowMap)
                {
                    if (!filteredReceiver)
                        joints ??= CreateNeckJoints(skin!, rig!);

                    receivers.TryAdd(material, filteredReceiver ? null : joints);
                }
            }
        }
        if (receivers.Count == 0)
        {
            RefreshMeshes();
            return;
        }

        _jitter ??= CreateJitter();
        if (_jitter is null)
        {
            return;
        }

        Node mapOwner = viewCamera.IsInGroup(SharedShadowCameraGroup) ? viewCamera : model;
        var shadowMapViewport = mapOwner.GetNodeOrNull<SubViewport>(ShadowMapName) ?? CreateShadowMap(mapOwner);
        ConfigureShadowMap(shadowMapViewport, shadowMapPixels);
        var lightCamera = shadowMapViewport.GetChild<Camera3D>(0);
        _lightCamera = lightCamera;
        UpdateProjection(lightDirection);
        viewCamera.CullMask &= ~CasterLayer;

        RefreshMeshes();

        var shadowMapTexture = shadowMapViewport.GetTexture();
        var lightBasis = lightCamera.IsInsideTree() ? lightCamera.GlobalBasis : lightCamera.Basis;
        foreach (var (material, joints) in receivers)
        {
            _receivers.Add(material);
            material.SetShaderParameter("use_character_contact_shadow", shadowsEnabled);
            material.SetShaderParameter("character_shadow_map", shadowMapTexture);
            material.SetShaderParameter("character_shadow_jitter", _jitter);
            if (joints is not null)
                material.SetShaderParameter("character_shadow_joints", joints);
            material.SetShaderParameter("character_shadow_direction", lightDirection);
            material.SetShaderParameter("character_shadow_up", lightBasis.Y);
            material.SetShaderParameter("character_shadow_right", lightBasis.X);
            CharacterLighting.RefreshToonLighting(material);
        }
    }

    private static void ConfigureShadowMap(SubViewport viewport, int shadowMapPixels)
    {
        viewport.RenderTargetUpdateMode = shadowMapPixels > 0 ? SubViewport.UpdateMode.WhenParentVisible : SubViewport.UpdateMode.Disabled;
        int pixels = Math.Max(shadowMapPixels, InactiveShadowMapSize);
        var size = new Vector2I(pixels, pixels);
        if (viewport.Size != size)
            viewport.Size = size;
    }

    private static SubViewport CreateShadowMap(Node owner)
    {
        var viewport = new SubViewport
        {
            Name = ShadowMapName,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        };
        viewport.AddChild(new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = ProjectionWidth,
            Near = ShadowNearPlane,
            Far = ProjectionWidth + ShadowNearPlane,
            Current = true,
            CullMask = CasterLayer,
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(1, 0, 0),
            },
        });
        owner.AddChild(viewport);

        return viewport;
    }

    internal static void AttachAccessoryCasters(Node3D visual, Camera3D viewCamera)
    {
        Shader? depthShader = null;
        viewCamera.CullMask &= ~CasterLayer;
        AddCasters(visual);

        void AddCasters(Node node)
        {
            for (int child = 0, count = node.GetChildCount(); child < count; child++)
                AddCasters(node.GetChild(child));

            if (node is not MeshInstance3D source || source.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off)
                return;

            depthShader ??= GD.Load<Shader>("res://game/shaders/character_shadow_depth.gdshader");
            var caster = new MeshInstance3D { Mesh = source.Mesh, Layers = CasterLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            for (int surface = 0, count = source.Mesh.GetSurfaceCount(); surface < count; surface++)
            {
                var material = (StandardMaterial3D)source.Mesh.SurfaceGetMaterial(surface);
                var depth = new ShaderMaterial { Shader = depthShader };
                depth.SetShaderParameter("discard_front_faces", false);
                depth.SetShaderParameter("two_sided", material.CullMode == BaseMaterial3D.CullModeEnum.Disabled);
                if (material.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor)
                {
                    depth.SetShaderParameter("alpha_cutoff", material.AlphaScissorThreshold);
                    depth.SetShaderParameter("decal", material.AlbedoTexture);
                }
                caster.SetSurfaceOverrideMaterial(surface, depth);
            }
            source.AddChild(caster);
        }
    }

    internal void RefreshMeshes()
    {
        if (_lightCamera is null || GetParent() is not Node3D model)
        {
            return;
        }
        foreach (var sourceMesh in _casters.Keys.ToArray())
        {
            if (!IsInstanceValid(sourceMesh))
            {
                _casters.Remove(sourceMesh);
            }
            else if (!model.IsAncestorOf(sourceMesh))
            {
                _casters[sourceMesh].Free();
                _casters.Remove(sourceMesh);
            }
        }
        var meshes = CharacterModel.Meshes(model).ToArray();
        var activeMaterials = new HashSet<Material>();
        foreach (var mesh in meshes)
        {
            for (int surface = 0, surfaceCount = mesh.Mesh.GetSurfaceCount(); surface < surfaceCount; surface++)
            {
                if (EncounterSimpleBody.OrdinaryMaterial(mesh, surface) is { } material)
                    activeMaterials.Add(material);
            }
        }
        foreach (var depthMaterialKey in _depthMaterials.Keys.ToArray())
        {
            if (!activeMaterials.Contains(depthMaterialKey.Material))
            {
                _depthMaterials.Remove(depthMaterialKey);
            }
        }
        var depthShader = GD.Load<Shader>("res://game/shaders/character_shadow_depth.gdshader");
        var skipSurface = new ShaderMaterial
        {
            Shader = depthShader
        };
        skipSurface.SetShaderParameter("skip_surface", true);
        foreach (var sourceMesh in meshes)
        {
            if (sourceMesh is OrderedCharacterMesh { CastsNativeShadow: false })
                continue;

            if (!_casters.TryGetValue(sourceMesh, out var caster))
            {
                caster = new MeshInstance3D
                {
                    Mesh = sourceMesh.Mesh,
                    Skin = sourceMesh.Skin,
                    Layers = CasterLayer,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                sourceMesh.AddChild(caster);
                if (sourceMesh.Skin is not null && sourceMesh.GetNodeOrNull<Skeleton3D>(sourceMesh.Skeleton) is { } rig)
                {
                    caster.Skeleton = caster.GetPathTo(rig);
                }
                _casters.Add(sourceMesh, caster);
            }
            else
            {
                caster.Mesh = sourceMesh.Mesh;
            }

            bool isHead = sourceMesh.Name.ToString().EndsWith("_O_kao", StringComparison.Ordinal);

            for (int surface = 0, surfaceCount = sourceMesh.Mesh.GetSurfaceCount(); surface < surfaceCount; surface++)
            {
                var material = ToonMaterial(sourceMesh, surface);
                if (material is null)
                {
                    caster.SetSurfaceOverrideMaterial(surface, skipSurface);
                    continue;
                }
                var region = IsTorsoSkin(material) ? CasterRegion.Torso : isHead ? CasterRegion.Head : CasterRegion.Other;
                var depthMaterialKey = (material, region);
                if (!_depthMaterials.TryGetValue(depthMaterialKey, out var depth))
                {
                    depth = new ShaderMaterial
                    {
                        Shader = depthShader
                    };
                    ShaderMaterial twoSidedDepthMaterial = depth;
                    StringName twoSidedUniformName = "two_sided";
                    Variant twoSidedUniformValue = material.GetShaderParameter("two_sided");
                    twoSidedDepthMaterial.SetShaderParameter(twoSidedUniformName, twoSidedUniformValue);
                    ShaderMaterial regionDepthMaterial = depth;
                    StringName casterRegionUniformName = "caster_region";
                    Variant casterRegionUniformValue = (int)region;
                    regionDepthMaterial.SetShaderParameter(casterRegionUniformName, casterRegionUniformValue);
                    var cutoff = material.GetShaderParameter("alpha_cutoff").AsSingle();
                    depth.SetShaderParameter("alpha_cutoff", cutoff);
                    if (cutoff > 0)
                    {
                        string decal = material.GetShaderParameter("use_sharp_decal").AsBool() ? "sharp_decal" : "decal";
                        StringName sharpDecalUniformName = "use_sharp_decal";
                        Variant useSharpDecal = decal == "sharp_decal";
                        depth.SetShaderParameter(sharpDecalUniformName, useSharpDecal);
                        StringName decalTextureUniformName = decal;
                        Variant decalTextureUniformValue = material.GetShaderParameter(decal);
                        depth.SetShaderParameter(decalTextureUniformName, decalTextureUniformValue);
                    }
                    _depthMaterials.Add(depthMaterialKey, depth);
                }
                caster.SetSurfaceOverrideMaterial(surface, depth);
            }
        }

    }

    private void UpdateProjection(Vector3 direction)
    {
        _shadowDirection = direction;
        if (_lightCamera is null || direction.LengthSquared() < MinimumDirectionSquared)
        {
            return;
        }

        var projectionTarget = new Vector3(0, ShadowTargetHeight, 0);
        Camera3D shadowProjectionCamera = _lightCamera;
        Vector3 shadowCameraPosition = projectionTarget + direction * (ProjectionWidth / 2 + _lightCamera.Near);
        if (_lightCamera.IsInsideTree())
        {
            shadowProjectionCamera.LookAtFromPosition(shadowCameraPosition, projectionTarget, Vector3.Up);
        }
        else
        {
            var transform = new Transform3D(Basis.Identity, shadowCameraPosition);
            _lightCamera.Transform = transform.LookingAt(projectionTarget, Vector3.Up);
        }

        var lightBasis = _lightCamera.IsInsideTree() ? _lightCamera.GlobalBasis : _lightCamera.Basis;
        foreach (var material in _receivers)
        {
            material.SetShaderParameter("character_shadow_direction", direction);
            material.SetShaderParameter("character_shadow_up", lightBasis.Y);
            material.SetShaderParameter("character_shadow_right", lightBasis.X);
        }
    }

    private static ShaderMaterial? ToonMaterial(MeshInstance3D mesh, int surface)
    {
        return EncounterSimpleBody.OrdinaryMaterial(mesh, surface) is ShaderMaterial material &&
            CharacterLighting.IsToonShader(CharacterStencil.SourceShaderPath(material.Shader)) ? material : null;
    }

    private static bool IsTorsoSkin(ShaderMaterial material)
    {
        return material.ResourceName.EndsWith("_M_body_00", StringComparison.Ordinal);
    }

    private static Texture2D CreateNeckJoints(Skin skin, Skeleton3D rig)
    {
        int bindCount = skin.GetBindCount();
        using var regions = Image.CreateEmpty(
            bindCount,
            1,
            false,
            Image.Format.R8);
        for (int bind = 0; bind < bindCount; bind++)
        {
            int bone = skin.GetBindBone(bind);
            if (bone < 0 || bone >= rig.GetBoneCount())
            {
                continue;
            }

            if (rig.GetBoneName(bone).Contains("_J_Neck", StringComparison.Ordinal))
            {
                var marked = new Color(1, 0, 0);
                regions.SetPixel(bind, 0, marked);
            }
        }

        return ImageTexture.CreateFromImage(regions);
    }

    private static ImageTexture3D? CreateJitter()
    {
        var volume = new byte[JitterSize][];
        for (int z = 0; z < JitterSize; z++)
        {
            volume[z] = new byte[JitterSize * JitterSize * JitterChannels];
        }
        // Reproduce AA2's CRT random sequence and paired radial/angle strata with a fixed seed.
        uint crtRandomState = 1;
        for (int x = 0; x < JitterSize; x++)
        {
            for (int y = 0; y < JitterSize; y++)
            {
                float rotation = (NextRandomUnitValue() - 1) * Mathf.Tau;
                for (int z = 0; z < JitterSize; z++)
                {
                    int angle = z % JitterChannels * JitterAnglesPerSlice;
                    int radius = JitterStrata - 1 - z / JitterChannels;
                    var firstFilterSample = Sample(angle, radius, rotation);
                    int secondSampleAngleStratum = angle + 1;
                    var secondFilterSample = Sample(secondSampleAngleStratum, radius, rotation);
                    int texelByteOffset = (x + y * JitterSize) * JitterChannels;
                    // Preserve the channel order read from AA2's A8R8G8B8 texture.
                    volume[z][texelByteOffset] = Pack(secondFilterSample.X);
                    volume[z][texelByteOffset + 1] = Pack(firstFilterSample.Y);
                    volume[z][texelByteOffset + 2] = Pack(firstFilterSample.X);
                    volume[z][texelByteOffset + 3] = Pack(secondFilterSample.Y);
                }
            }
        }

        var images = new Godot.Collections.Array<Image>();
        foreach (var slice in volume)
        {
            Image jitterSliceImage = Image.CreateFromData(
                JitterSize,
                JitterSize,
                false,
                Image.Format.Rgba8,
                slice);
            images.Add(jitterSliceImage);
        }

        var jitterTexture = new ImageTexture3D();
        var error = jitterTexture.Create(
            Image.Format.Rgba8,
            JitterSize,
            JitterSize,
            JitterSize,
            false,
            images);
        foreach (var image in images)
        {
            image.Dispose();
        }

        if (error == Error.Ok)
        {
            return jitterTexture;
        }

        jitterTexture.Dispose();
        string textureCreationWarning = $"Could not create the character shadow filter ({error}).";
        GD.PushWarning(textureCreationWarning);

        return null;

        float NextRandomUnitValue()
        {
            crtRandomState = unchecked(crtRandomState * RandomMultiplier + RandomIncrement);

            return ((crtRandomState >> RandomShift) & RandomMask) / RandomMaximum;
        }

        Vector2 Sample(int angle, int radius, float rotation)
        {
            float phi = (angle + JitterAnglesPerSlice * NextRandomUnitValue() - JitterCellCenter) * Mathf.Tau / JitterStrata + rotation;
            float radialStratumCoordinate = (radius + JitterAnglesPerSlice * NextRandomUnitValue() - JitterCellCenter) / JitterStrata;
            float nonnegativeRadiusSquared = Mathf.Max(0, radialStratumCoordinate);
            float sampleRadius = Mathf.Sqrt(nonnegativeRadiusSquared);

            float x = Mathf.Cos(phi);
            float y = Mathf.Sin(phi);

            return sampleRadius * new Vector2(x, y);
        }

        static byte Pack(float signedSampleChannel)
        {
            float scaled = (signedSampleChannel + 1) * SignedChannelScale;
            int rounded = Mathf.RoundToInt(scaled);

            return (byte)Mathf.Clamp(rounded, 0, byte.MaxValue);
        }
    }
}
