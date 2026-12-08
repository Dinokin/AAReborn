using AAReborn.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserSurfaceVisual : MeshInstance3D
{
    internal const uint SurfaceLayer = 1u << 18;
    private const float SurfaceBias = .012f;
    private static readonly PlaneMesh Patch = new() { Size = new(2, 2) };
    private static readonly StringName PhaseUniform = "ripple_phase";
    private readonly ShaderMaterial _material = new();
    private PoserSurfaceSettings _settings = null!;
    private double _phase;
    private byte[] _deposit = [];
    private ImageTexture? _depositTexture;
    private SubViewport? _reflection;
    private Camera3D? _mirror;
    private Rid _reflectionParent;
    internal float Phase => (float)_phase;
    internal static bool SupportsSceneReflection { get; } = RenderingServer.GetCurrentRenderingMethod() is "forward_plus" or "mobile";

    internal void Apply(PoserSurfaceSettings settings)
    {
        if (_settings is null)
        {
            Mesh = Patch;
            MaterialOverride = _material;
            _material.Shader = GD.Load<Shader>("res://game/shaders/poser_surface.gdshader");
            CastShadow = ShadowCastingSetting.Off;
            Layers = SurfaceLayer;
            Position = new(0, SurfaceBias, 0);
        }
        if (_settings is null || settings.Phase != _settings.Phase || settings.Frozen)
            _phase = settings.Phase;
        if (_settings is null || _settings.Kind != settings.Kind)
        {
            _deposit = settings.Deposit.AsSpan().ContainsAnyExcept((byte)0) ? (byte[])settings.Deposit.Clone() : [];
            if (_deposit.Length != 0)
                UploadDeposit();
            _material.SetShaderParameter("has_deposit", _deposit.Length != 0);
        }
        _settings = settings;
        _material.SetShaderParameter("kind", (int)settings.Kind);
        _material.SetShaderParameter("tint", settings.Tint);
        _material.SetShaderParameter("coverage", settings.Coverage);
        _material.SetShaderParameter("reflection_strength", settings.Reflection);
        _material.SetShaderParameter("ripple_strength", settings.RippleStrength);
        _material.SetShaderParameter("ripple_scale", settings.RippleScale);
        _material.SetShaderParameter(PhaseUniform, Phase);
        if ((!settings.IsWater || settings.Reflection == 0) && _reflection is not null)
        {
            _material.SetShaderParameter("use_scene", false);
            _material.SetShaderParameter("reflected_scene", default);
            RemoveChild(_reflection);
            _reflection.QueueFree();
            _reflection = null;
            _mirror = null;
            _reflectionParent = default;
        }
        SetProcess(Animating);
    }

    private bool Animating => _settings.IsWater && !_settings.Frozen && _settings.RippleStrength > 0 && _settings.RippleSpeed > 0;

    public override void _Ready()
    {
        SetProcess(Animating);
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree())
            return;
        _phase += delta * _settings.RippleSpeed;
        _material.SetShaderParameter(PhaseUniform, Phase);
    }

    internal PoserSurfaceSettings Snapshot()
    {
        return _settings with { Phase = Phase, Deposit = (byte[])_deposit.Clone() };
    }

    internal bool Accumulate(Transform3D emitterInverse, float spread, float height, int amount)
    {
        var local = emitterInverse * GlobalTransform;
        const float cell = 2f / PoserSurfaceSettings.MapSize;
        var start = local * new Vector3(-1 + cell / 2, 0, -1 + cell / 2);
        var column = local.Basis.X * cell;
        var row = local.Basis.Z * cell;
        bool changed = false;
        for (int y = 0; y < PoserSurfaceSettings.MapSize; y++)
        {
            var point = start + row * y;
            for (int x = 0; x < PoserSurfaceSettings.MapSize; x++, point += column)
            {
                if (Mathf.Abs(point.X) > spread || Mathf.Abs(point.Z) > spread || point.Y > height + SurfaceBias)
                    continue;
                if (_deposit.Length == 0)
                    _deposit = new byte[PoserSurfaceSettings.MapBytes];
                int index = y * PoserSurfaceSettings.MapSize + x;
                if (_deposit[index] == byte.MaxValue)
                    continue;
                _deposit[index] = (byte)Math.Min(byte.MaxValue, _deposit[index] + amount);
                changed = true;
            }
        }
        if (changed)
        {
            UploadDeposit();
            _material.SetShaderParameter("has_deposit", true);
        }

        return changed;
    }

    private void UploadDeposit()
    {
        using var image = Image.CreateFromData(PoserSurfaceSettings.MapSize, PoserSurfaceSettings.MapSize, false, Image.Format.R8, _deposit);
        if (_depositTexture is null)
        {
            _depositTexture = ImageTexture.CreateFromImage(image);
            _material.SetShaderParameter("deposited", _depositTexture);
        }
        else
        {
            _depositTexture.Update(image);
        }
    }

    internal void PrepareReflection(Camera3D eye, uint sceneLayers, ReadOnlySpan<Plane> frustum)
    {
        if (!_settings.IsWater || _settings.Reflection == 0 || (_settings.Coverage == 0 && _deposit.Length == 0) || !SupportsSceneReflection || !IsVisibleInTree())
            return;
        var plane = GlobalTransform;
        foreach (var side in frustum)
            if (side.DistanceTo(plane.Origin) > Mathf.Abs(side.Normal.Dot(plane.Basis.X)) + Mathf.Abs(side.Normal.Dot(plane.Basis.Z)))
                return;
        var right = plane.Basis.X.Normalized();
        var normal = plane.Basis.Z.Cross(right).Normalized();
        float signedDistance = normal.Dot(eye.GlobalPosition - plane.Origin);
        if (signedDistance < 0)
            normal = -normal;
        float distance = Mathf.Abs(signedDistance);
        if (distance <= .005f)
        {
            _material.SetShaderParameter("use_scene", false);
            return;
        }
        var up = normal.Cross(-right);
        var mirrorEye = eye.GlobalPosition - normal * (distance * 2);
        float shear = right.Dot(plane.Basis.Z);
        float halfWidth = (plane.Basis.X.Length() + Mathf.Abs(shear)) * 1.05f;
        float halfHeight = Mathf.Abs(up.Dot(plane.Basis.Z)) * 1.05f;
        float aspect = halfWidth / halfHeight;
        int longEdge = (int)_settings.ReflectionResolution;
        var size = aspect > 1 ? new Vector2I(longEdge, Math.Clamp(Mathf.RoundToInt(longEdge / aspect), 2, longEdge)) :
            new Vector2I(Math.Clamp(Mathf.RoundToInt(longEdge * aspect), 2, longEdge), longEdge);
        float textureAspect = size.Aspect();
        halfHeight = Mathf.Max(halfHeight, halfWidth / textureAspect);
        halfWidth = halfHeight * textureAspect;
        if (_reflection is null)
        {
            _reflection = new SubViewport { World3D = GetWorld3D(), Disable3D = false, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled, UseHdr2D = true };
            AddChild(_reflection);
            _mirror = new Camera3D { Current = true, CullMask = sceneLayers & ~SurfaceLayer };
            _reflection.AddChild(_mirror);
            _material.SetShaderParameter("reflected_scene", _reflection.GetTexture());
        }
        _reflection.Size = size;
        var parentViewport = eye.GetViewport().GetViewportRid();
        if (parentViewport != _reflectionParent)
        {
            RenderingServer.ViewportSetParentViewport(_reflection.GetViewportRid(), parentViewport);
            _reflectionParent = parentViewport;
        }
        _mirror!.Transform = new(new Basis(right, up, -normal), mirrorEye);
        _mirror.ForceUpdateTransform();
        // The patch is the near plane of an off-axis frustum. Geometry under the water cannot occlude the reflection.
        var toCenter = plane.Origin - mirrorEye;
        _mirror.SetFrustum(2 * halfHeight, new(right.Dot(toCenter), up.Dot(toCenter)), distance, distance + eye.Far);
        _material.SetShaderParameter("mirror_axes", new Vector3(plane.Basis.X.Length() / halfWidth, shear / halfWidth, plane.Basis.Z.Dot(up) / halfHeight));
        _material.SetShaderParameter("use_scene", true);
        _reflection.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }
}
