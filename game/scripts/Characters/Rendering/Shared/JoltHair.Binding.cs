using AAReborn.Formats.Original.Models;
using Godot;
using static AAReborn.Characters.Rendering.Shared.CharacterPhysics;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class JoltHair
{
    private const int SupportedJointType = 0;

    internal bool AcceptsWind => !_dirty && _enabled == true;

    private static bool HasLimits(BpsBody definition)
    {
        for (var axis = 0; axis < 3; axis++)
        {
            if (definition.RevisionLower[axis] <= definition.RevisionUpper[axis] || (definition.CopyTranslation && definition.PositionLower[axis] <= definition.PositionUpper[axis]))
                return true;
        }

        return false;
    }

    private static int FindBone(CharacterSkeleton rig, BpsModel model, int index, ref int[]? parents)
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

            if (parents is null)
            {
                parents = new int[rig.GetBoneCount()];
                rig.ReadParentIndices(parents);
            }

            int parent = parents[child];

            if (parent < 0 || (bone >= 0 && bone != parent))
                return -1;

            bone = parent;
        }

        return bone;
    }

    private unsafe void Bind()
    {
        var hasDynamicHair = false;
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
        var bodies = new LiquidBody[capacity];
        var bones = new BoneBinding[capacity];
        var links = new Link[jointCount];
        var boundBodies = 0;
        var boundLinks = 0;
        const int stackBodyLimit = 128;
        Span<int> indices = largestPart <= stackBodyLimit ? stackalloc int[largestPart] : new int[largestPart];
        Span<Transform3D> anchors = bodyCount <= stackBodyLimit ? stackalloc Transform3D[bodyCount] : new Transform3D[bodyCount];
        ushort groups = 0;
        ushort masks = 0;

        foreach (HairLockModifier part in _parts)
        {
            BpsModel model = part.Physics;
            CharacterSkeleton rig = part.Rig;
            part.Version = rig.GetVersion();
            int[]? parents = null;

            for (var index = 0; index < model.Bodies.Length; index++)
            {
                BpsBody definition = model.Bodies[index];
                int bone = FindBone(rig, model, index, ref parents);

                if (bone < 0 || !SupportedShape(definition.Shape))
                {
                    indices[index] = -1;

                    continue;
                }

                indices[index] = boundBodies;
                anchors[boundBodies] = part.Reference[bone];
                Motion motion = ShapeFlags(definition);

                if (definition.Mass > 0 && definition.MotionState != BpsMotionState.Kinematic)
                {
                    if (definition.Writeback)
                        motion |= Motion.Write;

                    if (definition.CopyTranslation)
                        motion |= Motion.Translate;

                    if (definition.LocalGravity)
                        motion |= Motion.LocalGravity;

                    if (definition.Revision && HasLimits(definition))
                        motion |= Motion.Revise;

                    hasDynamicHair = true;
                    groups |= definition.Group;
                    masks |= definition.CollidesWith;
                }
                else if (definition.Name == "A00_J_kamiBtop")
                {
                    motion |= Motion.BackAnchor;
                }

                bodies[boundBodies] = LiquidBody.FromDefinition(definition);
                bones[boundBodies++] = new BoneBinding(rig.Handle, bone, motion, definition.Local, definition.Gravity, definition.RevisionLower, definition.RevisionUpper, definition.PositionLower, definition.PositionUpper);
            }

            foreach (BpsJoint joint in model.Joints)
            {
                if (joint.Type != SupportedJointType)
                    continue;

                int first = indices[joint.BodyAIndex];
                int second = indices[joint.BodyBIndex];

                if (first < 0 || second < 0)
                    continue;

                // AA2Edit 0x64fa70 extracts the opposite signed angles from the relative joint basis.
                links[boundLinks++] = Link.Create(joint, first, second) with
                {
                    AngularLower = -joint.AngularUpper,
                    AngularUpper = -joint.AngularLower
                };
            }
        }

        if (!hasDynamicHair)
            return;

        int hairCount = boundBodies;

        if (Colliders is not null)
            foreach (BpsBody definition in Colliders.Bodies)
            {
                if ((definition.Group & masks) == 0 || (definition.CollidesWith & groups) == 0)
                    continue;

                int bone = body.FindBone(definition.Name);

                if (bone < 0 || !SupportedShape(definition.Shape))
                    continue;

                Motion collider = ShapeFlags(definition);

                if (definition.Name == "a01_J_Kosi_010" && definition.Shape == BpsShape.Capsule)
                    collider |= Motion.Hip;

                bodies[boundBodies] = LiquidBody.FromDefinition(definition);
                bones[boundBodies++] = new BoneBinding(body.Handle, bone, collider, definition.Local, 0, default, default, default, default);
            }

        fixed (LiquidBody* shapes = bodies)
        {
            fixed (BoneBinding* bindings = bones)
            {
                fixed (Link* joints = links)
                {
                    fixed (Transform3D* references = anchors)
                    {
                        var input = new Chains((nint)shapes, (nint)bindings, (nint)joints, (nint)references, boundBodies, boundLinks, hairCount, body.FindBone("a01_J_Neck_03"));
                        Runtime!.Bind(NativeCharacter.Part.Hair, body.Handle, (int)Operation.Chains, ref input);
                    }
                }
            }
        }
    }

    private static Motion ShapeFlags(BpsBody definition)
    {
        Motion flags = definition.ScaleShape ? Motion.ScaleShape : Motion.None;

        if (definition.MotionState == BpsMotionState.Kinematic)
            flags |= Motion.Kinematic;

        return flags;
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
        Hip = 32,
        ScaleShape = 128,
        Kinematic = 256
    }

    private readonly record struct BoneBinding(ulong Rig, int Bone, Motion Motion, Transform3D Local, float Gravity, Vector3 AngleMin, Vector3 AngleMax, Vector3 PositionMin, Vector3 PositionMax);
    private readonly record struct Chains(nint Bodies, nint Bones, nint Links, nint Anchors, int BodyCount, int LinkCount, int HairCount, int Neck);

    private enum Operation
    {
        Chains = 2
    }
}