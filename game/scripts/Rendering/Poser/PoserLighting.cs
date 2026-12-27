using System.Runtime.InteropServices;
using AAReborn.Poser;
using AAReborn.Settings;
using Godot;
using Array = Godot.Collections.Array;
using Environment = Godot.Environment;

namespace AAReborn.Rendering.Poser;

internal static class PoserLighting
{
    internal const float DefaultAmbientEnergy = 0.8f;
    private const float InverseSquareFalloff = 2f;

    private const float GuideLength = 2.5f;
    private const int GuideSides = 4;
    private const int GuideSegments = 32;
    private const int ArrowVertices = (1 + GuideSides) * 2;
    private const int ConeVertices = (GuideSegments + GuideSides) * 2;
    private static readonly StringName PoserAmbientLight = "poser_ambient_light";

    internal static DirectionalLight3D CreateDirectionalLight() =>
        // Keep the first cascades on the cast and set even in shots with a distant background.
        new()
        {
            DirectionalShadowMaxDistance = PoserItem.CameraFarDistance,
            DirectionalShadowSplit1 = 48f / PoserItem.CameraFarDistance,
            DirectionalShadowSplit2 = 256f / PoserItem.CameraFarDistance,
            DirectionalShadowSplit3 = 1_500f / PoserItem.CameraFarDistance,
            DirectionalShadowBlendSplits = true,
            DirectionalShadowFadeStart = 0.98f
        };

    internal static Node3D LightVisual(PoserItem item)
    {
        Node3D visual = item.LightKind switch
        {
            PoserLightKind.Directional => CreateDirectionalLight(),
            PoserLightKind.Point => new OmniLight3D
            {
                OmniAttenuation = InverseSquareFalloff
            },
            PoserLightKind.Spot => new SpotLight3D
            {
                SpotAngle = item.Fov / 2
            },
            PoserLightKind.Environment => new Node3D(),
            _ => throw new InvalidDataException("Unknown light type.")
        };

        if (visual is Light3D light)
            ApplyLight(light, item);

        var marker = new MeshInstance3D
        {
            Mesh = item.LightKind is PoserLightKind.Directional or PoserLightKind.Spot
                ? BeamGuide(item.LightKind, item.Fov)
                : new SphereMesh
                {
                    Radius = 0.28f,
                    Height = 0.56f
                },
            Layers = PoserCamera.EditorLayer,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = Colors.LightYellow
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };

        visual.AddChild(marker);

        return visual;
    }

    private static ArrayMesh BeamGuide(PoserLightKind kind, float fov)
    {
        bool spot = kind == PoserLightKind.Spot;
        var vertices = new Vector3[ArrowVertices + (spot ? ConeVertices : 0)];
        Vector3 tip = Vector3.Forward * GuideLength;
        vertices[1] = tip;

        for (var side = 0; side < GuideSides; side++)
        {
            var radial = new Vector3(Mathf.Cos(side * Mathf.Pi / 2), Mathf.Sin(side * Mathf.Pi / 2), 0);
            vertices[2 + side * 2] = tip;
            vertices[3 + side * 2] = tip * 0.74f + radial * 0.27f;
        }

        var mesh = new ArrayMesh();

        if (spot)
        {
            FillCone(vertices.AsSpan(ArrowVertices), fov);
            // Region uploads leave the original bounds unchanged. Include all cone angles.
            mesh.CustomAabb = new Aabb(new Vector3(-GuideLength, -GuideLength, -GuideLength), new Vector3(2 * GuideLength, 2 * GuideLength, GuideLength));
        }

        using var arrays = new Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays, flags: spot ? Mesh.ArrayFormat.FlagUseDynamicUpdate : 0);

        return mesh;
    }

    private static void FillCone(Span<Vector3> vertices, float fov)
    {
        float angle = Mathf.DegToRad(fov / 2);
        Vector3 center = Vector3.Forward * GuideLength * Mathf.Cos(angle);
        float radius = GuideLength * Mathf.Sin(angle);
        Vector3 previous = center + Vector3.Right * radius;
        var vertex = 0;

        for (var index = 1; index <= GuideSegments; index++)
        {
            float phase = Mathf.Tau * index / GuideSegments;
            Vector3 point = center + radius * new Vector3(Mathf.Cos(phase), Mathf.Sin(phase), 0);
            vertices[vertex++] = previous;
            vertices[vertex++] = point;

            if (index % (GuideSegments / GuideSides) == 0)
            {
                vertices[vertex++] = Vector3.Zero;
                vertices[vertex++] = point;
            }

            previous = point;
        }
    }

    internal static void ApplyCone(SpotLight3D spot, float fov)
    {
        spot.SpotAngle = fov / 2;

        Span<Vector3> vertices = stackalloc Vector3[ConeVertices];
        FillCone(vertices, fov);
        var mesh = (ArrayMesh)spot.GetChild<MeshInstance3D>(0).Mesh;
        mesh.SurfaceUpdateVertexRegion(0, ArrowVertices * 3 * sizeof(float), MemoryMarshal.AsBytes(vertices));
    }

    internal static void ApplyLight(Light3D light, PoserItem item, PoserItem? previous = null)
    {
        if (previous?.CastShadows != item.CastShadows)
            light.ShadowEnabled = item.CastShadows && GameSettings.ShadowsEnabled;

        if (previous?.LightColor != item.LightColor)
            light.LightColor = item.LightColor;

        if (previous?.Intensity != item.Intensity)
        {
            if (previous?.Intensity < 0 != item.Intensity < 0)
                light.LightNegative = item.Intensity < 0;

            light.LightEnergy = Mathf.Abs(item.Intensity);
        }

        if (previous?.LightRange == item.LightRange)
            return;

        if (light is SpotLight3D spot)
            spot.SpotRange = item.LightRange;
        else if (light is OmniLight3D point)
            point.OmniRange = item.LightRange;
    }

    internal static void ApplyAmbient<T>(Dictionary<Guid, T> items, Environment environment) where T : PoserInstance
    {
        double red = 0, green = 0, blue = 0;
        var authored = false;

        foreach (T entry in items.Values)
        {
            PoserItem settings = entry.Item;

            if (settings.Kind != PoserItemKind.Light || settings.LightKind != PoserLightKind.Environment)
                continue;

            authored = true;

            if (!entry.Pivot.IsVisibleInTree())
                continue;

            Color color = settings.LightColor.SrgbToLinear();
            red += (double)color.R * settings.Intensity;
            green += (double)color.G * settings.Intensity;
            blue += (double)color.B * settings.Intensity;
        }

        double energy = Math.Max(0, Math.Max(red, Math.Max(green, blue)));
        Color tint = energy > 0 ? new Color((float)(Math.Max(red, 0) / energy), (float)(Math.Max(green, 0) / energy), (float)(Math.Max(blue, 0) / energy)) : Colors.White;
        environment.AmbientLightColor = tint.LinearToSrgb();
        environment.AmbientLightEnergy = authored ? (float)Math.Min(energy, float.MaxValue) : DefaultAmbientEnergy;
        Vector3 characterAmbient = authored ? new Vector3(tint.R, tint.G, tint.B) * (float)Math.Min(energy / DefaultAmbientEnergy, float.MaxValue) : Vector3.One;
        RenderingServer.GlobalShaderParameterSet(PoserAmbientLight, characterAmbient);
    }
}