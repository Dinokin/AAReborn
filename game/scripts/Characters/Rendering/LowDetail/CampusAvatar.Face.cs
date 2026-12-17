using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.LowDetail;

internal enum CampusEyeExpression
{
    Neutral = 0,
    Closed = 1
}

public partial class CampusAvatar
{
    private const int FirstFaceKey = 0;
    private const int FaceKeysPerExpression = 10;
    private readonly List<EyeMeshes> _eyeMeshes = [];
    private CampusEyeExpression _eyeExpression;

    internal void SetEyeExpression(CampusEyeExpression expression)
    {
        if (_eyeExpression == expression)
            return;

        _eyeExpression = expression;

        foreach (EyeMeshes eye in _eyeMeshes)
            eye.Instance.Mesh = expression == CampusEyeExpression.Closed ? eye.Closed : eye.Neutral;
    }

    private static Dictionary<string, FaceShapes> ReadFaceShapes(HeadPart face, byte[]? animation)
    {
        var shapes = new Dictionary<string, FaceShapes>(StringComparer.Ordinal);

        if (animation is null)
            return shapes;

        using BinaryReader? reader = XaAppearance.Open(animation);

        if (reader is null)
            return shapes;

        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);

        foreach (XxFrame frame in CharacterModel.Frames(face.Frame))
            frames.TryAdd(frame.Name, frame);

        foreach (XaAppearance.MorphTrack track in XaAppearance.ReadMorphTracks(reader))
        {
            var mode = (CharacterMorphMode)track.Mode;

            if (mode is not (CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes or CharacterMorphMode.Brows) || !frames.TryGetValue(track.Mesh, out XxFrame? frame))
                continue;

            FaceShapes? prior = shapes.GetValueOrDefault(track.Mesh);
            XxFrame neutral = ApplyFaceKey(reader, prior?.Neutral ?? frame, track, FirstFaceKey);
            int closedKey = mode == CharacterMorphMode.Brows ? FirstFaceKey : FaceKeysPerExpression;
            // The low activity selectors switch eyes independently. Brows retain their base expression.
            XxFrame closed = closedKey == FirstFaceKey && (prior is null || ReferenceEquals(prior.Neutral, prior.Closed)) ? neutral : ApplyFaceKey(reader, prior?.Closed ?? frame, track, closedKey);
            shapes[track.Mesh] = new FaceShapes(neutral, closed);
        }

        return shapes;
    }

    private static XxFrame ApplyFaceKey(BinaryReader reader, XxFrame frame, XaAppearance.MorphTrack track, int keyIndex)
    {
        if (!track.Sets.TryGetValue(track.IndexSetName, out XaAppearance.MorphIndices indices) || indices.Surface >= frame.Surfaces.Length || !track.References.TryGetValue(keyIndex, out string? keyName) || !track.Keys.TryGetValue(keyName, out XaAppearance.MorphKey key))
            return frame;

        var surfaces = (XxSurface[])frame.Surfaces.Clone();
        XxSurface surface = surfaces[indices.Surface];
        var vertices = (XxVertex[])surface.Vertices.Clone();

        for (var mapping = 0; mapping < indices.Mesh.Length; mapping++)
        {
            int vertex = indices.Mesh[mapping];
            int morph = indices.Morph[mapping];

            if (vertex >= vertices.Length || morph >= key.VertexCount)
                continue;

            vertices[vertex] = vertices[vertex] with { Position = XaAppearance.ReadMorphVector(reader, key, morph, false), Normal = surface.MorphNormals ? XaAppearance.ReadMorphVector(reader, key, morph, true) : vertices[vertex].Normal };
        }

        surfaces[indices.Surface] = surface with { Vertices = vertices };

        return frame with { Surfaces = surfaces };
    }

    private MeshInstance3D BuildFaceMesh(Prepared prepared, XxFrame frame)
    {
        if (!prepared.FaceMorphs.TryGetValue(frame.Name, out FaceShapes? shapes))
            return Mesh(prepared.Face.Model, frame, prepared.Palette);

        MeshInstance3D node = Mesh(prepared.Face.Model, shapes.Neutral, prepared.Palette);

        if (!ReferenceEquals(shapes.Neutral, shapes.Closed))
        {
            ArrayMesh closed = BuildStaticMesh(prepared.Face.Model, shapes.Closed, prepared.Palette);
            _eyeMeshes.Add(new EyeMeshes(node, node.Mesh, closed));

            if (_eyeExpression == CampusEyeExpression.Closed)
                node.Mesh = closed;
        }

        return node;
    }

    internal sealed record FaceShapes(XxFrame Neutral, XxFrame Closed);

    private sealed record EyeMeshes(MeshInstance3D Instance, Mesh Neutral, Mesh Closed);
}