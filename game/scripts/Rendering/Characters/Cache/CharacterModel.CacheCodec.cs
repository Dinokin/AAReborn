using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const int MaximumCachedDepth = 256;
    private const int MaximumCachedParts = 65536;
    private const int MaximumCachedArrayBytes = 128 * 1024 * 1024;
    private const int TriangleIndexCount = 3;

    internal static void WriteCachedModel(BinaryWriter writer, XxModel model)
    {
        writer.Write(model.Name);
        writer.Write(model.IsReplacement);
        writer.Write(model.SupportsObjectOverrides);
        writer.Write(model.Materials.Length);

        foreach (XxMaterial material in model.Materials)
        {
            writer.Write(material.Name);
            WriteCachedStruct(writer, material.Color);
            writer.Write(material.Texture);
            WriteCachedStruct(writer, material.Ambient);
            WriteCachedStruct(writer, material.Emissive);
            WriteCachedStruct(writer, material.Specular);
            writer.Write(material.Power);
            writer.Write(material.Gloss is not null);

            if (material.Gloss is not null)
                writer.Write(material.Gloss);

            writer.Write(material.SecondaryLayer is not null);

            if (material.SecondaryLayer is { } layer)
            {
                writer.Write(layer.Name);
                writer.Write((byte)layer.Blend);
                writer.Write((byte)layer.Coordinates);
            }

            writer.Write(material.ToonRamp is not null);

            if (material.ToonRamp is not null)
                writer.Write(material.ToonRamp);
        }

        writer.Write(model.Textures.Count);

        foreach ((string name, byte[] image) in model.Textures)
        {
            writer.Write(name);
            writer.Write(image.Length);
            WriteCacheImage(writer, image);
        }

        WriteCachedFrame(writer, model.Root);
    }

    internal static XxModel ReadCachedModel(BinaryReader reader)
    {
        string name = reader.ReadString();
        bool replacement = reader.ReadBoolean();
        bool supportsOverrides = reader.ReadBoolean();
        int materialCount = ReadPartCount(reader);
        XxMaterial[] materials = materialCount == 0 ? [] : new XxMaterial[materialCount];

        for (var index = 0; index < materials.Length; index++)
        {
            materials[index] = new XxMaterial(reader.ReadString(), ReadCachedStruct<Color>(reader), reader.ReadString(), ReadCachedStruct<Color>(reader), ReadCachedStruct<Color>(reader), ReadCachedStruct<Color>(reader), reader.ReadSingle(), reader.ReadBoolean() ? reader.ReadString() : null)
            {
                SecondaryLayer = reader.ReadBoolean() ? new XxTextureLayer(reader.ReadString(), (XxTextureBlend)reader.ReadByte(), (XxTextureCoordinates)reader.ReadByte()) : null,
                ToonRamp = reader.ReadBoolean() ? reader.ReadString() : null
            };
        }

        int textureCount = ReadPartCount(reader);
        var textures = new Dictionary<string, byte[]>(textureCount, StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < textureCount; index++)
            textures.Add(reader.ReadString(), ReadCachedArray<byte>(reader));

        return new XxModel(ReadCachedFrame(reader, 0, materialCount), materials, textures)
        {
            Name = name,
            IsReplacement = replacement,
            SupportsObjectOverrides = supportsOverrides
        };
    }

    internal static void WriteCachedFace(BinaryWriter writer, PreparedFace face)
    {
        WriteCachedFrame(writer, face.Root);
        writer.Write(face.Pose.Pose.Count);

        foreach ((string name, Transform3D transform) in face.Pose.Pose)
        {
            writer.Write(name);
            WriteCachedStruct(writer, transform);
        }

        writer.Write(face.Pose.Blink.Count);

        foreach ((string name, XxVertex[] blink) in face.Pose.Blink)
        {
            writer.Write(name);
            WriteCachedArray(writer, blink);
        }

        writer.Write(face.Pose.ClosedBrow.HasValue);

        if (face.Pose.ClosedBrow is { } brow)
            WriteCachedStruct(writer, brow);

        writer.Write(face.Expression is not null);

        if (face.Expression is not null)
            WriteCachedArray(writer, face.Expression);
    }

    internal static PreparedFace ReadCachedFace(BinaryReader reader)
    {
        XxFrame root = ReadCachedFrame(reader, 0, MaximumCachedParts);
        int poseCount = ReadPartCount(reader);
        var pose = new Dictionary<string, Transform3D>(poseCount, StringComparer.Ordinal);

        for (var index = 0; index < poseCount; index++)
            pose.Add(reader.ReadString(), ReadCachedStruct<Transform3D>(reader));

        int blinkCount = ReadPartCount(reader);
        var blink = new Dictionary<string, XxVertex[]>(blinkCount, StringComparer.Ordinal);

        for (var index = 0; index < blinkCount; index++)
            blink.Add(reader.ReadString(), ReadCachedArray<XxVertex>(reader));

        Transform3D? brow = reader.ReadBoolean() ? ReadCachedStruct<Transform3D>(reader) : null;
        byte[]? expression = reader.ReadBoolean() ? ReadCachedArray<byte>(reader) : null;
        CharacterFaceAnimation.Motion? motion = CharacterAppearanceMotion.ReadFaceMotion(expression);

        var restored = new CharacterAppearanceMotion.FacePose(pose, blink, brow)
        {
            Motion = motion
        };

        return new PreparedFace(root, restored, expression, motion);
    }

    private static void WriteCachedFrame(BinaryWriter writer, XxFrame frame)
    {
        writer.Write(frame.Name);
        WriteCachedStruct(writer, frame.Transform);
        writer.Write(frame.IsObjectReplacement);
        writer.Write(frame.Hidden);
        writer.Write(frame.Toon);
        writer.Write(frame.ShadowReceiver);
        writer.Write(frame.CastsShadow);
        writer.Write(frame.AauTransformParent);
        writer.Write(frame.SortedDraw.HasValue);

        if (frame.SortedDraw is { } draw)
        {
            writer.Write(draw.Priority);
            WriteCachedStruct(writer, draw.BoundsMin);
            WriteCachedStruct(writer, draw.BoundsMax);
            writer.Write(draw.DisableDepthTest);
        }

        writer.Write(frame.Surfaces.Length);

        foreach (XxSurface surface in frame.Surfaces)
            WriteCachedSurface(writer, surface);

        writer.Write(frame.Bones.Length);

        foreach (XxBone bone in frame.Bones)
        {
            writer.Write(bone.Name);
            WriteCachedStruct(writer, bone.Bind);
            writer.Write(bone.VertexBoneIndex);
        }

        var slider = AauSliderTransform.ForFrame(frame);
        writer.Write(slider is not null);

        if (slider is not null)
            WriteCachedSlider(writer, slider);

        Dictionary<string, AauSliderTransform>? bindings = AauSliderTransform.ForBones(frame.Bones);
        writer.Write(bindings?.Count ?? 0);

        if (bindings is not null)
            foreach ((string name, AauSliderTransform binding) in bindings)
            {
                writer.Write(name);
                WriteCachedSlider(writer, binding);
            }

        writer.Write(frame.Children.Length);

        foreach (XxFrame child in frame.Children)
            WriteCachedFrame(writer, child);
    }

    private static XxFrame ReadCachedFrame(BinaryReader reader, int depth, int materialCount)
    {
        if (depth > MaximumCachedDepth)
            throw new InvalidDataException("Character cache hierarchy exceeds the depth limit.");

        string name = reader.ReadString();
        Transform3D transform = ReadCachedStruct<Transform3D>(reader);
        bool replacement = reader.ReadBoolean();
        bool hidden = reader.ReadBoolean();
        bool toon = reader.ReadBoolean();
        bool shadowReceiver = reader.ReadBoolean();
        bool castsShadow = reader.ReadBoolean();
        bool transformParent = reader.ReadBoolean();
        XxSortedDraw? sorted = reader.ReadBoolean() ? new XxSortedDraw(reader.ReadByte(), ReadCachedStruct<Vector3>(reader), ReadCachedStruct<Vector3>(reader), reader.ReadBoolean()) : null;
        int surfaceCount = ReadPartCount(reader);
        XxSurface[] surfaces = surfaceCount == 0 ? [] : new XxSurface[surfaceCount];

        for (var index = 0; index < surfaces.Length; index++)
            surfaces[index] = ReadCachedSurface(reader, materialCount);

        int boneCount = ReadPartCount(reader);
        XxBone[] bones = boneCount == 0 ? [] : new XxBone[boneCount];

        for (var index = 0; index < bones.Length; index++)
        {
            bones[index] = new XxBone(reader.ReadString(), ReadCachedStruct<Transform3D>(reader))
            {
                VertexBoneIndex = reader.ReadInt32()
            };
        }

        AauSliderTransform? slider = reader.ReadBoolean() ? ReadCachedSlider(reader) : null;
        int bindingCount = ReadPartCount(reader);

        if (bindingCount != 0)
        {
            if (boneCount == 0)
                throw new InvalidDataException("Character cache refers to missing slider bones.");

            var bindings = new Dictionary<string, AauSliderTransform>(bindingCount, StringComparer.Ordinal);

            for (var index = 0; index < bindingCount; index++)
                bindings.Add(reader.ReadString(), ReadCachedSlider(reader));

            AauSliderTransform.BindBones(bones, bindings);
        }

        int childCount = ReadPartCount(reader);
        XxFrame[] children = childCount == 0 ? [] : new XxFrame[childCount];

        for (var index = 0; index < children.Length; index++)
            children[index] = ReadCachedFrame(reader, depth + 1, materialCount);

        var frame = new XxFrame(name, transform, surfaces, bones, children)
        {
            IsObjectReplacement = replacement,
            Hidden = hidden,
            Toon = toon,
            ShadowReceiver = shadowReceiver,
            CastsShadow = castsShadow,
            AauTransformParent = transformParent,
            SortedDraw = sorted
        };

        if (slider is not null)
            AauSliderTransform.BindFrame(frame, slider);

        return frame;
    }

    private static void WriteCachedSlider(BinaryWriter writer, AauSliderTransform slider)
    {
        WriteCachedStruct(writer, slider.Transform);
        writer.Write(slider.IncludesWildcard);
    }

    private static AauSliderTransform ReadCachedSlider(BinaryReader reader) => new(ReadCachedStruct<Transform3D>(reader))
    {
        IncludesWildcard = reader.ReadBoolean()
    };

    private static void WriteCachedSurface(BinaryWriter writer, XxSurface surface)
    {
        writer.Write(surface.MaterialIndex);
        WriteCachedArray(writer, surface.Indices);
        WriteCachedArray(writer, surface.Vertices);
        writer.Write(surface.Flags);
        writer.Write(surface.DrawPriority);
        writer.Write(surface.Stencil.Flags);
        writer.Write(surface.TwoSided);
        writer.Write(surface.MorphNormals);
        writer.Write(surface.AlphaCutoff);
        writer.Write(surface.Outline.HasValue);

        if (surface.Outline is { } outline)
            WriteCachedStruct(writer, outline);

        writer.Write(surface.Gloss);
        writer.Write(surface.SphericalGloss.HasValue);

        if (surface.SphericalGloss is { } gloss)
        {
            writer.Write(gloss.ReferenceFrame);
            WriteCachedStruct(writer, gloss.LocalOffset);
            writer.Write(gloss.DotLimit);
        }

        writer.Write(surface.ShadowReceiver);
        WriteCachedStruct(writer, surface.ShadowColor);
        writer.Write(surface.ShadowFacing);
        writer.Write(surface.ShadowBlur);
        writer.Write(surface.HasShadowOverride);
    }

    private static XxSurface ReadCachedSurface(BinaryReader reader, int materialCount)
    {
        int material = reader.ReadInt32();

        if (material < -1 || material >= materialCount)
            throw new InvalidDataException("Invalid cached character material.");

        int[] indices = ReadCachedArray<int>(reader);
        XxVertex[] vertices = ReadCachedArray<XxVertex>(reader);

        if (indices.Length % TriangleIndexCount != 0 || (indices.Length != 0 && (vertices.Length == 0 || indices.AsSpan().ContainsAnyExceptInRange(0, vertices.Length - 1))))
            throw new InvalidDataException("Invalid cached character triangles.");

        return new XxSurface(material, indices, vertices, reader.ReadByte())
        {
            DrawPriority = reader.ReadByte(),
            Stencil = new XxMeshStencil(reader.ReadByte()),
            TwoSided = reader.ReadBoolean(),
            MorphNormals = reader.ReadBoolean(),
            AlphaCutoff = reader.ReadByte(),
            Outline = reader.ReadBoolean() ? ReadCachedStruct<XxOutline>(reader) : null,
            Gloss = reader.ReadBoolean(),
            SphericalGloss = reader.ReadBoolean() ? new XxHairGloss(reader.ReadString(), ReadCachedStruct<Vector3>(reader), reader.ReadSingle()) : null,
            ShadowReceiver = reader.ReadBoolean(),
            ShadowColor = ReadCachedStruct<Color>(reader),
            ShadowFacing = reader.ReadSingle(),
            ShadowBlur = reader.ReadSingle(),
            HasShadowOverride = reader.ReadBoolean()
        };
    }

    internal static void WriteCachedSurfaces(BinaryWriter writer, in SurfaceArrays surfaces)
    {
        WriteCachedArray(writer, surfaces.Positions);
        writer.Write(MemoryMarshal.AsBytes(surfaces.Normals.AsSpan()));
        writer.Write(MemoryMarshal.AsBytes(surfaces.Uvs.AsSpan()));
        writer.Write(surfaces.SkinIndices.Length != 0);

        if (surfaces.SkinIndices.Length != 0)
        {
            writer.Write(MemoryMarshal.AsBytes(surfaces.SkinIndices.AsSpan()));
            writer.Write(MemoryMarshal.AsBytes(surfaces.SkinWeights.AsSpan()));
        }

        writer.Write(surfaces.ClosedPositions.Length != 0);

        if (surfaces.ClosedPositions.Length != 0)
        {
            writer.Write(MemoryMarshal.AsBytes(surfaces.ClosedPositions.AsSpan()));
            writer.Write(MemoryMarshal.AsBytes(surfaces.ClosedNormals.AsSpan()));
        }
    }

    internal static SurfaceArrays ReadCachedSurfaces(BinaryReader reader)
    {
        Vector3[] positions = ReadCachedArray<Vector3>(reader);
        int count = positions.Length;
        Vector3[] normals = ReadCachedArray<Vector3>(reader, count);
        Vector2[] uvs = ReadCachedArray<Vector2>(reader, count);
        int influences = reader.ReadBoolean() ? count * MaximumBoneInfluences : 0;
        int[] indices = ReadCachedArray<int>(reader, influences);
        float[] weights = ReadCachedArray<float>(reader, influences);
        int blinkCount = reader.ReadBoolean() ? count : 0;

        return new SurfaceArrays(positions, normals, uvs, indices, weights, ReadCachedArray<Vector3>(reader, blinkCount), ReadCachedArray<Vector3>(reader, blinkCount));
    }

    internal static void WriteCachedPhysics(BinaryWriter writer, BpsModel? physics)
    {
        writer.Write(physics is not null);

        if (physics is null)
            return;

        writer.Write(physics.Bodies.Length);

        foreach (BpsBody body in physics.Bodies)
        {
            writer.Write(body.Name);
            writer.Write((int)body.Shape);
            WriteCachedStruct(writer, body.Local);
            WriteCachedStruct(writer, body.Size);
            writer.Write(body.Radius);
            writer.Write(body.Mass);
            writer.Write(body.LinearDamping);
            writer.Write(body.AngularDamping);
            writer.Write(body.Friction);
            writer.Write(body.Restitution);
            writer.Write(body.Gravity);
            writer.Write(body.Group);
            writer.Write(body.CollidesWith);
            writer.Write(body.Writeback);
            writer.Write(body.CopyTranslation);
            writer.Write(body.ScaleShape);
            writer.Write(body.LocalGravity);
            writer.Write((byte)body.MotionState);
            WriteCachedStruct(writer, body.RevisionLower);
            WriteCachedStruct(writer, body.RevisionUpper);
            WriteCachedStruct(writer, body.PositionLower);
            WriteCachedStruct(writer, body.PositionUpper);
            WriteCachedStruct(writer, body.AngularFactor);
            WriteCachedStruct(writer, body.LinearFactor);
        }

        writer.Write(physics.Joints.Length);

        foreach (BpsJoint joint in physics.Joints)
        {
            writer.Write(joint.Type);
            writer.Write(joint.BodyAIndex);
            writer.Write(joint.BodyBIndex);
            WriteCachedStruct(writer, joint.Local);
            WriteCachedStruct(writer, joint.LinearLower);
            WriteCachedStruct(writer, joint.LinearUpper);
            WriteCachedStruct(writer, joint.AngularLower);
            WriteCachedStruct(writer, joint.AngularUpper);
            WriteCachedStruct(writer, joint.LinearDamping);
            WriteCachedStruct(writer, joint.AngularDamping);
            WriteCachedStruct(writer, joint.LinearStiffness);
            WriteCachedStruct(writer, joint.AngularStiffness);
            writer.Write(joint.ParentBasis.HasValue);

            if (joint.ParentBasis is { } basis)
                WriteCachedStruct(writer, basis);
        }
    }

    internal static BpsModel? ReadCachedPhysics(BinaryReader reader)
    {
        if (!reader.ReadBoolean())
            return null;

        var bodies = new BpsBody[ReadPartCount(reader)];

        for (var index = 0; index < bodies.Length; index++)
        {
            bodies[index] = new BpsBody(reader.ReadString(), (BpsShape)reader.ReadInt32(), ReadCachedStruct<Transform3D>(reader), ReadCachedStruct<Vector3>(reader), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadBoolean())
            {
                CopyTranslation = reader.ReadBoolean(),
                ScaleShape = reader.ReadBoolean(),
                LocalGravity = reader.ReadBoolean(),
                MotionState = (BpsMotionState)reader.ReadByte(),
                RevisionLower = ReadCachedStruct<Vector3>(reader),
                RevisionUpper = ReadCachedStruct<Vector3>(reader),
                PositionLower = ReadCachedStruct<Vector3>(reader),
                PositionUpper = ReadCachedStruct<Vector3>(reader),
                AngularFactor = ReadCachedStruct<Vector3>(reader),
                LinearFactor = ReadCachedStruct<Vector3>(reader)
            };
        }

        var joints = new BpsJoint[ReadPartCount(reader)];

        for (var index = 0; index < joints.Length; index++)
        {
            int type = reader.ReadInt32();
            int first = reader.ReadInt32();
            int second = reader.ReadInt32();

            if ((uint)first >= bodies.Length || (uint)second >= bodies.Length || first == second)
                throw new InvalidDataException("Invalid character cache joint endpoints.");

            joints[index] = new BpsJoint(type, first, second, ReadCachedStruct<Transform3D>(reader), ReadCachedStruct<Vector3>(reader), ReadCachedStruct<Vector3>(reader), ReadCachedStruct<Vector3>(reader), ReadCachedStruct<Vector3>(reader), ReadCachedStruct<Vector3>(reader), ReadCachedStruct<Vector3>(reader), ReadCachedStruct<Vector3>(reader), ReadCachedStruct<Vector3>(reader))
            {
                ParentBasis = reader.ReadBoolean() ? ReadCachedStruct<Basis>(reader) : null
            };
        }

        return new BpsModel(bodies, joints);
    }

    private static int ReadPartCount(BinaryReader reader)
    {
        int count = reader.ReadInt32();

        if ((uint)count > MaximumCachedParts)
            throw new InvalidDataException("Invalid character cache part count.");

        return count;
    }

    private static void WriteCachedStruct<T>(BinaryWriter writer, in T element) where T : unmanaged
    {
        writer.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in element)));
    }

    private static T ReadCachedStruct<T>(BinaryReader reader) where T : unmanaged
    {
        T element = default;
        reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(new Span<T>(ref element)));

        return element;
    }

    private static void WriteCachedArray<T>(BinaryWriter writer, T[] elements) where T : unmanaged
    {
        writer.Write(elements.Length);
        writer.Write(MemoryMarshal.AsBytes(elements.AsSpan()));
    }

    private static T[] ReadCachedArray<T>(BinaryReader reader) where T : unmanaged => ReadCachedArray<T>(reader, reader.ReadInt32());

    private static T[] ReadCachedArray<T>(BinaryReader reader, int count) where T : unmanaged
    {
        if ((uint)count > MaximumCachedArrayBytes / Unsafe.SizeOf<T>())
            throw new InvalidDataException("Invalid character cache array length.");

        if (count == 0)
            return [];

        T[] elements = GC.AllocateUninitializedArray<T>(count);
        reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(elements.AsSpan()));

        return elements;
    }
}