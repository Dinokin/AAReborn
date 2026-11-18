using Godot;

internal sealed partial class CharacterShadows : Node
{
    private static readonly Vector3 LightDirection = new(0, 0.34202006f, 0.93969256f);
    private const uint CasterLayer = 1u << 19;
    private const float ProjectionWidth = 40;
    private const float LightDistance = 30;
    private const float LightPitchDegrees = -20;
    private const float MaximumShadowDistance = 100;
    private const float ShadowDepthBias = 0.03f;
    private const float ShadowNormalDepthBias = 0.08f;
    private const int ShadowMapSize = 2048;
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
    private const string CharacterShader = "res://game/shaders/character_toon.gdshader";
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
    private readonly List<(ShaderMaterial Source, ShaderMaterial Receiver)> _appearanceCopies = [];

    internal void RefreshSettings()
    {
        bool enabled = GameSettings.Instance.GetValue("system", "show_shadows").AsBool();
        if (enabled && _lightCamera is null)
        {
            Initialize();
        }

        foreach (var material in _receivers)
        {
            material.SetShaderParameter("use_character_contact_shadow", enabled);
        }
    }

    internal void RefreshAppearance()
    {
        // Torso receivers need per-mesh shadow uniforms, but their palette still
        // belongs to the source material updated by the creator/wardrobe.
        foreach (var (source, receiver) in _appearanceCopies)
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
                global::Godot.ShaderMaterial receiverReceiver = receiver;
                global::Godot.StringName computedParam = parameter;
                global::Godot.Variant computedValue = source.GetShaderParameter(parameter);
                receiverReceiver.SetShaderParameter(computedParam, computedValue);
            }
        }
    }

    internal void PrepareThumbnail(
        Node3D model,
        Camera3D camera,
        Vector3 direction,
        bool shadowsEnabled)
    {
        Attach(
            model,
            camera,
            direction,
            shadowsEnabled);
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
            ShadowEnabled = GameSettings.Instance?.GetValue("system", "show_shadows").AsBool() ?? true,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
            DirectionalShadowMaxDistance = MaximumShadowDistance,
            ShadowBias = ShadowDepthBias,
            ShadowNormalBias = ShadowNormalDepthBias,
            Position = LightDirection * LightDistance,
            RotationDegrees = new(LightPitchDegrees, 0, 0),
        };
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
        if (_lightCamera is not null || !GodotObject.IsInstanceValid(this) || !IsInsideTree() ||
            GetParent() is not Node3D model || GetViewport().GetCamera3D() is not { } camera)
        {
            return;
        }

        var direction = CharacterLighting.ForModel(model)?.ShadowDirection ?? LightDirection;
        global::Godot.Node3D computedModel = model;
        global::Godot.Camera3D computedViewCamera = camera;
        global::Godot.Vector3 computedLightDirection = direction;
        bool computedShadowsEnabled = GameSettings.Instance?.GetValue("system", "show_shadows").AsBool() ?? true;
        Attach(
            computedModel,
            computedViewCamera,
            computedLightDirection,
            computedShadowsEnabled);
        bool computedEnable = _casters.Count > 0;
        SetProcess(computedEnable);
    }

    public override void _Process(double delta)
    {
        if (GetParent() is not Node3D { } model || !model.IsVisibleInTree())
        {
            return;
        }

        var direction = CharacterLighting.ForModel(model)?.ShadowDirection ?? LightDirection;
        if (!direction.IsEqualApprox(_shadowDirection))
        {
            UpdateProjection(direction);
        }

        foreach (var (source, caster) in _casters)
        {
            if (caster.Mesh != source.Mesh)
            {
                caster.Mesh = source.Mesh;
            }

            for (int shape = 0; shape < source.GetBlendShapeCount(); shape++)
            {
                global::Godot.MeshInstance3D receiverCaster = caster;
                int computedBlendShapeIdx = shape;
                float computedValue2 = source.GetBlendShapeValue(shape);
                receiverCaster.SetBlendShapeValue(computedBlendShapeIdx, computedValue2);
            }
        }
    }

    private void Attach(
        Node3D model,
        Camera3D viewCamera,
        Vector3 lightDirection,
        bool shadowsEnabled)
    {
        var meshes = CharacterModel.Meshes(model).ToArray();
        var receivers = new Dictionary<ShaderMaterial, Texture2D?>();
        foreach (var mesh in meshes)
        {
            var skin = mesh.Skin;
            var rig = skin is null ? null : mesh.GetNodeOrNull<Skeleton3D>(mesh.Skeleton);
            Texture2D? joints = null;
            for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
            {
                if (ToonMaterial(mesh, surface) is not { } source)
                    continue;

                bool cardReceiver = source.GetShaderParameter("receive_card_shadow").AsBool();
                bool torso = rig is not null && IsTorsoSkin(source);
                if (!torso)
                {
                    if (shadowsEnabled && cardReceiver)
                        receivers.TryAdd(source, null);

                    continue;
                }
                var outline = source.NextPass as ShaderMaterial;
                if (!shadowsEnabled && outline is null)
                {
                    continue;
                }

                var material = (ShaderMaterial)source.Duplicate();
                if (outline is not null)
                {
                    var depthOutline = (ShaderMaterial)outline.Duplicate();
                    depthOutline.Shader = GD.Load<Shader>("res://game/shaders/character_torso_outline.gdshader");
                    material.NextPass = depthOutline;
                }
                mesh.SetSurfaceOverrideMaterial(surface, material);
                var appearanceCopy = (source, material);
                _appearanceCopies.Add(appearanceCopy);
                if (shadowsEnabled)
                {
                    if (!cardReceiver)
                        joints ??= CreateNeckJoints(skin!, rig!);

                    receivers.Add(material, cardReceiver ? null : joints);
                }
            }
        }
        if (receivers.Count == 0)
        {
            return;
        }

        _jitter ??= CreateJitter();
        if (_jitter is null)
        {
            return;
        }

        var map = new SubViewport
        {
            Name = "ContactShadowMap",
            Size = new Vector2I(ShadowMapSize, ShadowMapSize),
            UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenParentVisible,
        };
        model.AddChild(map);
        var lightCamera = new Camera3D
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
        };
        map.AddChild(lightCamera);
        _lightCamera = lightCamera;
        UpdateProjection(lightDirection);
        viewCamera.CullMask &= ~CasterLayer;

        RefreshMeshes();

        foreach (var (material, joints) in receivers)
        {
            _receivers.Add(material);
            material.SetShaderParameter("use_character_contact_shadow", true);
            global::Godot.ShaderMaterial receiverMaterial = material;
            global::Godot.StringName computedParam6 = "character_shadow_map";
            global::Godot.Variant computedCharacterShadowMap = map.GetTexture();
            receiverMaterial.SetShaderParameter(computedParam6, computedCharacterShadowMap);
            material.SetShaderParameter("character_shadow_jitter", _jitter);
            if (joints is not null)
                material.SetShaderParameter("character_shadow_joints", joints);
            material.SetShaderParameter("character_shadow_direction", lightDirection);
            var lightBasis = lightCamera.IsInsideTree() ? lightCamera.GlobalBasis : lightCamera.Basis;
            material.SetShaderParameter("character_shadow_up", lightBasis.Y);
            material.SetShaderParameter("character_shadow_right", lightBasis.X);
        }
    }

    internal void RefreshMeshes()
    {
        if (_lightCamera is null || GetParent() is not Node3D model)
        {
            return;
        }
        foreach (var source in _casters.Keys.ToArray())
        {
            if (!GodotObject.IsInstanceValid(source))
            {
                _casters.Remove(source);
            }
        }
        var meshes = CharacterModel.Meshes(model).ToArray();
        var activeMaterials = new HashSet<Material>();
        foreach (var mesh in meshes)
        {
            for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
            {
                activeMaterials.Add(mesh.GetActiveMaterial(surface));
            }
        }
        foreach (var key in _depthMaterials.Keys.ToArray())
        {
            if (!activeMaterials.Contains(key.Material))
            {
                _depthMaterials.Remove(key);
            }
        }
        var depthShader = GD.Load<Shader>("res://game/shaders/character_shadow_depth.gdshader");
        var skipSurface = new ShaderMaterial
        {
            Shader = depthShader
        };
        skipSurface.SetShaderParameter("skip_surface", true);
        foreach (var source in meshes)
        {
            if (!_casters.TryGetValue(source, out var caster))
            {
                caster = new MeshInstance3D
                {
                    Mesh = source.Mesh,
                    Skin = source.Skin,
                    Layers = CasterLayer,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                source.AddChild(caster);
                if (source.Skin is not null && source.GetNodeOrNull<Skeleton3D>(source.Skeleton) is { } rig)
                {
                    caster.Skeleton = caster.GetPathTo(rig);
                }
                _casters.Add(source, caster);
            }
            else
            {
                caster.Mesh = source.Mesh;
            }

            bool isHead = source.Name.ToString().EndsWith("_O_kao", StringComparison.Ordinal);

            for (int surface = 0; surface < source.Mesh.GetSurfaceCount(); surface++)
            {
                var material = ToonMaterial(source, surface);
                if (material is null)
                {
                    caster.SetSurfaceOverrideMaterial(surface, skipSurface);
                    continue;
                }
                var region = IsTorsoSkin(material) ? CasterRegion.Torso : isHead ? CasterRegion.Head : CasterRegion.Other;
                var key = (material, region);
                if (!_depthMaterials.TryGetValue(key, out var depth))
                {
                    depth = new ShaderMaterial
                    {
                        Shader = depthShader
                    };
                    global::Godot.ShaderMaterial receiverDepth = depth;
                    global::Godot.StringName computedParam2 = "two_sided";
                    global::Godot.Variant computedTwoSided = material.GetShaderParameter("two_sided");
                    receiverDepth.SetShaderParameter(computedParam2, computedTwoSided);
                    global::Godot.ShaderMaterial receiverDepth2 = depth;
                    global::Godot.StringName computedParam3 = "caster_region";
                    global::Godot.Variant computedCasterRegion = (int)region;
                    receiverDepth2.SetShaderParameter(computedParam3, computedCasterRegion);
                    var cutoff = material.GetShaderParameter("alpha_cutoff").AsSingle();
                    depth.SetShaderParameter("alpha_cutoff", cutoff);
                    if (cutoff > 0)
                    {
                        string decal = material.GetShaderParameter("use_sharp_decal").AsBool() ? "sharp_decal" : "decal";
                        global::Godot.ShaderMaterial receiverDepth3 = depth;
                        global::Godot.StringName computedParam4 = "use_sharp_decal";
                        global::Godot.Variant computedUseSharpDecal = decal == "sharp_decal";
                        receiverDepth3.SetShaderParameter(computedParam4, computedUseSharpDecal);
                        global::Godot.ShaderMaterial receiverDepth4 = depth;
                        global::Godot.StringName computedParam5 = decal;
                        global::Godot.Variant computedValue3 = material.GetShaderParameter(decal);
                        receiverDepth4.SetShaderParameter(computedParam5, computedValue3);
                    }
                    _depthMaterials.Add(key, depth);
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

        var target = new Vector3(0, ShadowTargetHeight, 0);
        global::Godot.Camera3D receiverLightCamera = _lightCamera;
        global::Godot.Vector3 computedPosition = target + direction * (ProjectionWidth / 2 + _lightCamera.Near);
        if (_lightCamera.IsInsideTree())
        {
            receiverLightCamera.LookAtFromPosition(computedPosition, target, Vector3.Up);
        }
        else
        {
            var transform = new Transform3D(Basis.Identity, computedPosition);
            _lightCamera.Transform = transform.LookingAt(target, Vector3.Up);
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
        return mesh.GetActiveMaterial(surface) is ShaderMaterial material &&
        material.Shader.ResourcePath == CharacterShader ? material : null;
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
        for (int bind = 0; bind < skin.GetBindCount(); bind++)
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
        const int size = JitterSize;
        var volume = new byte[size][];
        for (int z = 0; z < size; z++)
        {
            volume[z] = new byte[size * size * JitterChannels];
        }
        // Reproduce AA2's CRT random sequence and paired radial/angle strata with a fixed seed.
        uint state = 1;
        for (int x = 0; x < size; x++)
        {
            for (int y = 0; y < size; y++)
            {
                float rotation = (Next() - 1) * Mathf.Tau;
                for (int z = 0; z < size; z++)
                {
                    int angle = z % JitterChannels * JitterAnglesPerSlice;
                    int radius = JitterStrata - 1 - z / JitterChannels;
                    var first = Sample(angle, radius, rotation);
                    int computedAngle = angle + 1;
                    var second = Sample(computedAngle, radius, rotation);
                    int offset = (x + y * size) * JitterChannels;
                    // Preserve the channel order read from AA2's A8R8G8B8 texture.
                    volume[z][offset] = Pack(second.X);
                    volume[z][offset + 1] = Pack(first.Y);
                    volume[z][offset + 2] = Pack(first.X);
                    volume[z][offset + 3] = Pack(second.Y);
                }
            }
        }

        var images = new Godot.Collections.Array<Image>();
        foreach (var slice in volume)
        {
            global::Godot.Collections.Array<global::Godot.Image> receiverImages = images;
            global::Godot.Image computedItem = Image.CreateFromData(
                size,
                size,
                false,
                Image.Format.Rgba8,
                slice);
            receiverImages.Add(computedItem);
        }

        var result = new ImageTexture3D();
        var error = result.Create(
            Image.Format.Rgba8,
            size,
            size,
            size,
            false,
            images);
        foreach (var image in images)
        {
            image.Dispose();
        }

        if (error == Error.Ok)
        {
            return result;
        }

        result.Dispose();
        string computedMessage = $"Could not create the character shadow filter ({error}).";
        GD.PushWarning(computedMessage);

        return null;

        float Next()
        {
            state = unchecked(state * RandomMultiplier + RandomIncrement);

            return ((state >> RandomShift) & RandomMask) / RandomMaximum;
        }

        Vector2 Sample(int angle, int radius, float rotation)
        {
            float phi = (angle + JitterAnglesPerSlice * Next() - JitterCellCenter) * Mathf.Tau / JitterStrata + rotation;
            float computedB3 = (radius + JitterAnglesPerSlice * Next() - JitterCellCenter) / JitterStrata;
            float computedS = Mathf.Max(0, computedB3);
            float r = Mathf.Sqrt(computedS);

            float x = Mathf.Cos(phi);
            float y = Mathf.Sin(phi);

            return r * new Vector2(x, y);
        }

        static byte Pack(float value)
        {
            float scaled = (value + 1) * SignedChannelScale;
            int rounded = Mathf.RoundToInt(scaled);

            return (byte)Mathf.Clamp(rounded, 0, byte.MaxValue);
        }
    }
}
