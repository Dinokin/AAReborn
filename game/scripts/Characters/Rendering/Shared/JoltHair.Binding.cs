using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class JoltHair
{
    internal static bool LayoutValid => Unsafe.SizeOf<Attachment>() == 16 && Unsafe.SizeOf<Source>() == 48 && Unsafe.SizeOf<Input>() == 112 && Marshal.OffsetOf<Source>(nameof(Source.Used)) == 44 && Marshal.OffsetOf<Input>(nameof(Input.World)) == 24 && Marshal.OffsetOf<Input>(nameof(Input.Bones)) == 84;

    private unsafe void Bind()
    {
        var sources = new List<Source>();
        ContactBones bones = CollectContacts(sources);
        var attachments = new Attachment[_parts.Count];
        var count = 0;

        for (var i = 0; i < _parts.Count; i++)
        {
            HairLockModifier part = _parts[i];
            int first = sources.Count;

            foreach (MeshInstance3D node in part.Sources)
            {
                if (!node.IsVisibleInTree() || node.Skin is not { } skin || node.Mesh is not ArrayMesh mesh)
                    continue;

                sources.Add(new Source { Rig = part.Rig.Handle, Mesh = mesh.GetInstanceId(), Skin = skin.GetInstanceId(), Node = node.GetInstanceId(), Role = node.Name.ToString().Contains("kami", StringComparison.OrdinalIgnoreCase) ? Role.RigidCandidate : Role.Rigged });
            }

            part.Version = part.Rig.GetVersion();
            int joints = part.Rig.GetBoneCount();
            attachments[i] = new Attachment(part.Rig.Handle, joints, sources.Count - first);
            count += joints;
        }

        var movable = new byte[count];
        var offset = 0;

        for (var i = 0; i < _parts.Count; i++)
        {
            CharacterSkeleton rig = _parts[i].Rig;

            for (var bone = 1; bone < attachments[i].Bones; bone++)
            {
                string name = rig.GetBoneName(bone);

                if (name.Contains("_J_", StringComparison.Ordinal) && !name.EndsWith("top", StringComparison.OrdinalIgnoreCase))
                    movable[offset + bone] = 1;
            }

            offset += attachments[i].Bones;
        }

        Span<Source> geometry = CollectionsMarshal.AsSpan(sources);
        var input = new Input { World = body.GlobalTransform, PartCount = attachments.Length, SourceCount = geometry.Length, BoneCount = count, Bones = bones };

        fixed (Attachment* parts = attachments)
        {
            fixed (Source* meshes = geometry)
            {
                fixed (byte* joints = movable)
                {
                    input.Parts = (nint)parts;
                    input.Sources = (nint)meshes;
                    input.Movable = (nint)joints;
                    Runtime!.Bind(NativeCharacter.Part.Hair, body.Handle, (int)Operation.Fit, ref input);
                }
            }
        }

        foreach (ref Source source in geometry)
        {
            if (source.Used != 0)
                Replace(ref source);
        }

        if (_replacements.Count == 0)
            return;

        fixed (Source* meshes = geometry)
        {
            var destinations = new Input { Sources = (nint)meshes, SourceCount = geometry.Length };
            Runtime.Bind(NativeCharacter.Part.Hair, body.Handle, (int)Operation.Destinations, ref destinations);
        }
    }

    private enum Operation
    {
        Fit = 0,
        Destinations = 1
    }

    private enum Role
    {
        Body = 0,
        Face = 1,
        Rigged = 2,
        RigidCandidate = 3
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Attachment(ulong Rig, int Bones, int Sources);

    [StructLayout(LayoutKind.Sequential)]
    private record struct Source
    {
        internal ulong Rig;
        internal ulong Mesh;
        internal ulong Skin;
        internal ulong Node;
        internal ulong Destination;
        internal Role Role;
        internal int Used;
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct Input
    {
        internal nint Parts;
        internal nint Sources;
        internal nint Movable;
        internal Transform3D World;
        internal int PartCount;
        internal int SourceCount;
        internal int BoneCount;
        internal ContactBones Bones;
    }
}