using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.AI;
using Godot;
using static AAReborn.Characters.Rendering.Shared.CharacterPhysics;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class JoltHair
{
    private const int SupportedJointType = 0;
    private readonly List<WindBody> _windBodies = [];

    private static bool HasLimits(BpsBody definition)
    {
        for (var axis = 0; axis < 3; axis++)
        {
            if (definition.RevisionLower[axis] <= definition.RevisionUpper[axis] || (definition.CopyTranslation && definition.PositionLower[axis] <= definition.PositionUpper[axis]))
                return true;
        }

        return false;
    }

    private static int FindBone(CharacterSkeleton rig, BpsModel model, int index)
    {
        BpsBody definition = model.Bodies[index];
        int bone = rig.FindBone(definition.Name);

        if (bone >= 0 || definition.Mass > 0)
            return bone;

        // Some modded attachments rename the parent without updating its BPS anchor.
        foreach (BpsJoint joint in model.Joints)
        {
            if (joint.Type != SupportedJointType || joint.BodyAIndex != index)
                continue;

            int child = rig.FindBone(model.Bodies[joint.BodyBIndex].Name);

            if (child < 0)
                continue;

            int parent = rig.GetBoneParent(child);

            if (parent < 0 || (bone >= 0 && bone != parent))
                return -1;

            bone = parent;
        }

        return bone;
    }

    internal unsafe void ApplyWind(Vector3 direction, float strength)
    {
        if (_dirty || _enabled != true || _windBodies.Count == 0)
            return;

        Span<WindBody> impulses = CollectionsMarshal.AsSpan(_windBodies);

        foreach (ref WindBody target in impulses)
        {
            var weights = new Vector3(CampusRandom.DrawUnit(), CampusRandom.DrawUnit(), CampusRandom.DrawUnit());
            float magnitude = CampusRandom.DrawUnit() * strength;
            target.Impulse = (direction * weights).Normalized() * magnitude * target.LinearFactor;
        }

        fixed (WindBody* targets = impulses)
        {
            var input = new WindInput((nint)targets, impulses.Length);
            Runtime!.Bind(NativeCharacter.Part.Hair, body.Handle, (int)Operation.Wind, ref input);
        }
    }

    private unsafe void Bind()
    {
        _windBodies.Clear();
        var bodyCount = 0;
        var jointCount = 0;
        var largestPart = 0;

        foreach (HairLockModifier part in _parts)
        {
            bodyCount += part.Physics.Bodies.Length;
            jointCount += part.Physics.Joints.Length;
            largestPart = Math.Max(largestPart, part.Physics.Bodies.Length);
        }

        int capacity = bodyCount + (Colliders?.Bodies.Length ?? 0);
        var bodies = new List<LiquidBody>(capacity);
        var bones = new List<BoneBinding>(capacity);
        var links = new List<Link>(jointCount);
        const int stackBodyLimit = 128;
        Span<int> indices = largestPart <= stackBodyLimit ? stackalloc int[largestPart] : new int[largestPart];
        Span<Transform3D> anchors = largestPart <= stackBodyLimit ? stackalloc Transform3D[largestPart] : new Transform3D[largestPart];
        Transform3D neck = body.GetBoneGlobalRest(body.FindBone("a01_J_Neck_03"));
        ushort groups = 0;
        ushort masks = 0;

        foreach (HairLockModifier part in _parts)
        {
            BpsModel model = part.Physics;
            CharacterSkeleton rig = part.Rig;
            part.Version = rig.GetVersion();

            for (var index = 0; index < model.Bodies.Length; index++)
            {
                BpsBody definition = model.Bodies[index];
                int bone = FindBone(rig, model, index);

                if (bone < 0 || !SupportedShape(definition.Shape))
                {
                    indices[index] = -1;

                    continue;
                }

                indices[index] = bodies.Count;

                // AA2 binds joints before head and length adjustments, but scales collision shapes after fitting.
                anchors[index] = RigidTransform(neck * part.Reference[bone], definition.Local);
                var spec = LiquidBody.Create(definition, rig.GetBoneGlobalRest(bone));
                Motion motion = definition.Name == "A00_J_kamiBtop" && spec.Mass == 0 ? Motion.BackAnchor : Motion.None;

                if (spec.Mass > 0)
                {
                    if (definition.Writeback)
                        motion |= Motion.Write;

                    if (definition.CopyTranslation)
                        motion |= Motion.Translate;

                    if (definition.LocalGravity)
                        motion |= Motion.LocalGravity;

                    if (definition.Revision && HasLimits(definition))
                        motion |= Motion.Revise;

                    _windBodies.Add(new WindBody(bodies.Count, spec.LinearFactor, default));
                    groups |= spec.Group;
                    masks |= spec.Mask;
                }

                bodies.Add(spec);
                bones.Add(new BoneBinding(rig.Handle, bone, motion, definition.Local, definition.Gravity, definition.RevisionLower, definition.RevisionUpper, definition.PositionLower, definition.PositionUpper));
            }

            foreach (BpsJoint joint in model.Joints)
            {
                if (joint.Type != SupportedJointType)
                    continue;

                int first = indices[joint.BodyAIndex];
                int second = indices[joint.BodyBIndex];

                if (first < 0 || second < 0)
                    continue;

                Link link = Link.Create(joint, anchors[joint.BodyAIndex].Inverse() * anchors[joint.BodyBIndex], first, second);

                // AA2Edit 0x64fa70 extracts the opposite signed angles from the relative joint basis.
                links.Add(link with { AngularLower = -joint.AngularUpper, AngularUpper = -joint.AngularLower });
            }
        }

        if (_windBodies.Count == 0)
            return;

        if (Colliders is not null)
            foreach (BpsBody definition in Colliders.Bodies)
            {
                if ((definition.Group & masks) == 0 || (definition.CollidesWith & groups) == 0)
                    continue;

                int bone = body.FindBone(definition.Name);

                if (bone < 0 || !SupportedShape(definition.Shape))
                    continue;

                bodies.Add(LiquidBody.Create(definition, body.GetBoneGlobalRest(bone)) with { Mass = 0 });
                Motion collider = definition.Name == "a01_J_Kosi_010" && definition.Shape == BpsShape.Capsule ? Motion.Hip : Motion.None;
                bones.Add(new BoneBinding(body.Handle, bone, collider, definition.Local, 0, default, default, default, default));
            }

        fixed (LiquidBody* shapes = CollectionsMarshal.AsSpan(bodies))
        {
            fixed (BoneBinding* bindings = CollectionsMarshal.AsSpan(bones))
            {
                fixed (Link* joints = CollectionsMarshal.AsSpan(links))
                {
                    var input = new Chains((nint)shapes, (nint)bindings, (nint)joints, bodies.Count, links.Count);
                    Runtime!.Bind(NativeCharacter.Part.Hair, body.Handle, (int)Operation.Chains, ref input);
                }
            }
        }
    }

    private static bool SupportedShape(BpsShape shape)
    {
        return shape switch
        {
            BpsShape.Sphere or BpsShape.Capsule or BpsShape.Box => true,
            _ => false
        };
    }

    [Flags]
    private enum Motion
    {
        None = 0,
        Write = 1,
        Translate = 2,
        LocalGravity = 4,
        Revise = 8,
        BackAnchor = 16,
        Hip = 32
    }

    private readonly record struct BoneBinding(ulong Rig, int Bone, Motion Motion, Transform3D Local, float Gravity, Vector3 AngleMin, Vector3 AngleMax, Vector3 PositionMin, Vector3 PositionMax);
    private readonly record struct Chains(nint Bodies, nint Bones, nint Links, int BodyCount, int LinkCount);

    private readonly record struct WindInput(nint Impulses, int Count);
    private record struct WindBody(int Index, Vector3 LinearFactor, Vector3 Impulse);

    private enum Operation
    {
        Chains = 2,
        Wind = 3
    }
}