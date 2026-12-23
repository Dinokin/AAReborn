using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Characters.Rendering.LowDetail;

internal static unsafe class NativeCampusDetail
{
    internal static int Bind(CharacterSkeleton body, CharacterSkeleton original, CampusAnimationBank bank, float height)
    {
        Source* sources = stackalloc Source[CampusAnimationBank.SourceCount];

        for (var i = 0; i < bank.Source.Length; i++)
        {
            ref readonly CampusAnimationBank.SourceJoint joint = ref bank.Source[i];
            sources[i] = new Source(original.FindBone(joint.Name), joint.Bind);
        }

        int* bones = stackalloc int[bank.Names.Length];

        for (var i = 0; i < bank.Names.Length; i++)
            bones[i] = body.FindBone(bank.Names[i]);

        int leftKnee = body.FindBone("a01_J_LegL_01");
        int rightKnee = body.FindBone("a01_J_LegR_01");

        Span<Contact> contacts = stackalloc Contact[]
        {
            new(body.FindBone("a01_J_UplegL_010"), leftKnee), new(leftKnee, body.FindBone("a01_J_FootL_01")), new(body.FindBone("a01_J_UplegR_010"), rightKnee), new(rightKnee, body.FindBone("a01_J_FootR_01"))
        };

        int bound;

        fixed (CampusAnimationBank.TargetJoint* targets = bank.Target)
        {
            fixed (Contact* legs = contacts)
            {
                var binding = new Binding((nint)sources, (nint)targets, (nint)bones, (nint)legs, bank.HipOffset, bank.Size, height);
                var request = new CharacterSkeleton.Request(body.Handle, CharacterSkeleton.Command.BindCampusDetail, bank.Names.Length, (long)original.Handle, (nint)(&binding));
                bound = (int)NativeAnimation.Joint(request);

                if (bound < 0)
                    throw new InvalidDataException("Missing campus animation joints.");
            }
        }

        foreach (ref readonly Contact leg in contacts)
        {
            var mount = new CharacterMount
            {
                BoneName = body.GetBoneName(leg.Joint),
                SimulationOnly = true
            };

            var contact = new CollisionShape3D
            {
                Position = leg.Position,
                Quaternion = leg.Rotation,
                Shape = new CapsuleShape3D
                {
                    Height = leg.Height,
                    Radius = leg.Radius
                }
            };

            contact.AddToGroup(JoltGarment.CollisionGroup);
            mount.AddChild(contact);
            body.AddChild(mount);
        }

        return bound;
    }

    internal static Frame Prepare(CharacterSkeleton body, in CampusMotion.FrameRequest original, in Playback input) => new()
    {
        Rig = body.Handle,
        Clock = original.Clock,
        Clips = original.Clips,
        Current = Describe(input.Current),
        Incoming = Describe(input.Incoming),
        Delta = input.Delta,
        Closed = input.Closed ? 1 : 0
    };

    internal static void Submit(Span<Frame> frames)
    {
        fixed (Frame* start = frames)
        {
            if (NativeAnimation.Joint(new CharacterSkeleton.Request(0, CharacterSkeleton.Command.CampusDetailBatch, frames.Length, 0, (nint)start)) < 0)
                throw new InvalidOperationException("Invalid detailed campus motion binding.");
        }
    }

    private static Clip Describe(CampusAnimationBank.Clip? clip)
    {
        if (clip is null)
            return default;

        fixed (byte* samples = clip.Payload)
        {
            return new Clip((nint)samples, clip.Frames, clip.Count, clip.Moving, clip.Turning);
        }
    }

    internal readonly record struct Playback(CampusAnimationBank.Clip? Current, CampusAnimationBank.Clip? Incoming, double Delta, bool Closed);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Source(int Index, Quaternion Bind);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Binding(nint Sources, nint Targets, nint Bones, nint Contacts, Vector3 HipOffset, float Size, float Height);

    [StructLayout(LayoutKind.Sequential)]
    private struct Contact(int joint, int tip)
    {
        internal int Joint = joint;
        internal int Tip = tip;
        internal Vector3 Position;
        internal Quaternion Rotation;
        internal float Height, Radius;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Clip(nint Bytes, int Frames, int Count, int Moving, int Turning);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Frame
    {
        internal ulong Rig;
        internal nint Clock, Clips;
        internal Clip Current, Incoming;
        internal double Delta;
        internal int Closed;
        internal float Openness;
        internal int Reset;
    }
}