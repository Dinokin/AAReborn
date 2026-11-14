using Godot;

internal sealed partial class CharacterShadows : Node
{
    private static readonly Vector3 LightDirection = new(0, 0.34202006f, 0.93969256f);
    private const uint CasterLayer = 1u << 19;
    private const float ProjectionWidth = 40;
    private const string CharacterShader = "res://game/shaders/character_toon.gdshader";
    private enum CasterRegion
    {
        Other, Torso, Head
    }
    private static ImageTexture3D? _jitter;
    private readonly Dictionary<MeshInstance3D, MeshInstance3D> _casters = [];
    private Camera3D? _lightCamera;
    private Vector3 _shadowDirection = LightDirection;
    private readonly List<ShaderMaterial> _receivers = [];
    private readonly List<(ShaderMaterial Source, ShaderMaterial Receiver)> _appearanceCopies = [];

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
                receiver.SetShaderParameter(parameter, source.GetShaderParameter(parameter));
            }
        }
    }

    internal static DirectionalLight3D CreateLight()
    {
        return new()
        {
            Name = "CharacterKeyLight",
            ShadowEnabled = GameSettings.Instance?.GetValue("system", "show_shadows").AsBool() ?? true,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
            DirectionalShadowMaxDistance = 100,
            ShadowBias = 0.03f,
            ShadowNormalBias = 0.08f,
            Position = LightDirection * 30,
            RotationDegrees = new(-20, 0, 0),
        };
    }

    public override void _Ready()
    {
        SetProcess(false);
        // Views may add their camera after the model. Initialize once the view has finished assembling.
        Callable.From(Initialize).CallDeferred();
    }

    private void Initialize()
    {
        if (!GodotObject.IsInstanceValid(this) || !IsInsideTree() ||
            GetParent() is not Node3D model || GetViewport().GetCamera3D() is not { } camera)
        {
            return;
        }

        var direction = CharacterLighting.ForModel(model)?.ShadowDirection ?? LightDirection;
        Attach(
            model,
            camera,
            direction,
            GameSettings.Instance?.GetValue("system", "show_shadows").AsBool() ?? true);
        SetProcess(_casters.Count > 0);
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
                caster.SetBlendShapeValue(shape, source.GetBlendShapeValue(shape));
            }
        }
    }

    private void Attach(
        Node3D model,
        Camera3D viewCamera,
        Vector3 lightDirection,
        bool shadowsEnabled)
    {
        var meshes = model.GetChildren()
            .OfType<MeshInstance3D>()
            .ToArray();
        var receivers = new List<(ShaderMaterial Material, Texture2D Joints)>();
        foreach (var mesh in meshes)
        {
            if (mesh.Skin is not { } skin || mesh.GetNodeOrNull<Skeleton3D>(mesh.Skeleton) is not { } rig)
            {
                continue;
            }

            Texture2D? joints = null;
            for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
            {
                if (ToonMaterial(mesh, surface) is not { } source || !IsTorsoSkin(source))
                {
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
                _appearanceCopies.Add((source, material));
                if (shadowsEnabled)
                {
                    joints ??= CreateNeckJoints(skin, rig);
                    receivers.Add((material, joints));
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
            Size = new Vector2I(2048, 2048),
            UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenParentVisible,
        };
        model.AddChild(map);
        var lightCamera = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = ProjectionWidth,
            Near = 0.1f,
            Far = ProjectionWidth + 0.1f,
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

        var depthShader = GD.Load<Shader>("res://game/shaders/character_shadow_depth.gdshader");
        var skipSurface = new ShaderMaterial
        {
            Shader = depthShader
        };
        skipSurface.SetShaderParameter("skip_surface", true);
        var depthMaterials = new Dictionary<(ShaderMaterial Material, CasterRegion Region), ShaderMaterial>();
        foreach (var source in meshes)
        {
            var caster = new MeshInstance3D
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
                if (!depthMaterials.TryGetValue(key, out var depth))
                {
                    depth = new ShaderMaterial
                    {
                        Shader = depthShader
                    };
                    depth.SetShaderParameter("two_sided", material.GetShaderParameter("two_sided"));
                    depth.SetShaderParameter("caster_region", (int)region);
                    var cutoff = material.GetShaderParameter("alpha_cutoff").AsSingle();
                    depth.SetShaderParameter("alpha_cutoff", cutoff);
                    if (cutoff > 0)
                    {
                        string decal = material.GetShaderParameter("use_sharp_decal").AsBool() ? "sharp_decal" : "decal";
                        depth.SetShaderParameter("use_sharp_decal", decal == "sharp_decal");
                        depth.SetShaderParameter(decal, material.GetShaderParameter(decal));
                    }
                    depthMaterials.Add(key, depth);
                }
                caster.SetSurfaceOverrideMaterial(surface, depth);
            }
            _casters.Add(source, caster);
        }

        foreach (var (material, joints) in receivers)
        {
            _receivers.Add(material);
            material.SetShaderParameter("use_character_contact_shadow", true);
            material.SetShaderParameter("character_shadow_map", map.GetTexture());
            material.SetShaderParameter("character_shadow_jitter", _jitter);
            material.SetShaderParameter("character_shadow_joints", joints);
            material.SetShaderParameter("character_shadow_direction", lightDirection);
            material.SetShaderParameter("character_shadow_up", lightCamera.GlobalBasis.Y);
            material.SetShaderParameter("character_shadow_right", lightCamera.GlobalBasis.X);
        }
    }

    private void UpdateProjection(Vector3 direction)
    {
        _shadowDirection = direction;
        if (_lightCamera is null || direction.LengthSquared() < 0.5f)
        {
            return;
        }

        var target = new Vector3(0, 15, 0);
        _lightCamera.LookAtFromPosition(target + direction * (ProjectionWidth / 2 + _lightCamera.Near), target, Vector3.Up);
        foreach (var material in _receivers)
        {
            material.SetShaderParameter("character_shadow_direction", direction);
            material.SetShaderParameter("character_shadow_up", _lightCamera.GlobalBasis.Y);
            material.SetShaderParameter("character_shadow_right", _lightCamera.GlobalBasis.X);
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
        using var regions = Image.CreateEmpty(
            skin.GetBindCount(),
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
                regions.SetPixel(bind, 0, new Color(1, 0, 0));
            }
        }

        return ImageTexture.CreateFromImage(regions);
    }

    private static ImageTexture3D? CreateJitter()
    {
        const int size = 32;
        var volume = new byte[size][];
        for (int z = 0; z < size; z++)
        {
            volume[z] = new byte[size * size * 4];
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
                    int angle = z % 4 * 2;
                    int radius = 7 - z / 4;
                    var first = Sample(angle, radius, rotation);
                    var second = Sample(angle + 1, radius, rotation);
                    int offset = (x + y * size) * 4;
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
            images.Add(Image.CreateFromData(
                size,
                size,
                false,
                Image.Format.Rgba8,
                slice));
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
        GD.PushWarning($"Could not create the character shadow filter ({error}).");

        return null;

        float Next()
        {
            state = unchecked(state * 214013u + 2531011u);

            return ((state >> 16) & 0x7fff) / 32767f;
        }

        Vector2 Sample(int angle, int radius, float rotation)
        {
            float phi = (angle + 2 * Next() - 0.5f) * Mathf.Tau / 8 + rotation;
            float r = Mathf.Sqrt(Mathf.Max(0, (radius + 2 * Next() - 0.5f) / 8));

            return r * new Vector2(Mathf.Cos(phi), Mathf.Sin(phi));
        }

        static byte Pack(float value)
        {
            return (byte)Mathf.Clamp(Mathf.RoundToInt((value + 1) * 127.5f), 0, 255);
        }
    }
}
