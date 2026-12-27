using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using static AAReborn.Rendering.Characters.Shared.Physics.CharacterPhysics;

namespace AAReborn.Rendering.Characters.Shared.Physics;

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

    private static void ResolveBones(CharacterSkeleton rig, BpsModel model, Span<int> bones)
    {
        const int conflictingParent = -2;
        var inferParents = false;

        for (var index = 0; index < model.Bodies.Length; index++)
        {
            BpsBody body = model.Bodies[index];
            bones[index] = rig.FindBone(body.Name);
            inferParents |= bones[index] < 0 && body.Mass <= 0;
        }

        if (!inferParents)
            return;

        // Some modded attachments rename the parent without updating its BPS anchor.
        int[]? parents = null;
        const int stackAnchorLimit = 128;
        int count = model.Bodies.Length;
        Span<int> inferred = count <= stackAnchorLimit ? stackalloc int[count] : new int[count];
        inferred.Fill(-1);

        foreach (BpsJoint joint in model.Joints)
        {
            int index = joint.BodyAIndex;

            if (joint.Type != SupportedJointType || bones[index] >= 0 || model.Bodies[index].Mass > 0 || inferred[index] == conflictingParent)
                continue;

            int child = bones[joint.BodyBIndex];

            if (child < 0)
                continue;

            if (parents is null)
            {
                parents = new int[rig.GetBoneCount()];
                rig.ReadParentIndices(parents);
            }

            int parent = parents[child];
            inferred[index] = parent < 0 || (inferred[index] >= 0 && inferred[index] != parent) ? conflictingParent : parent;
        }

        for (var index = 0; index < count; index++)
        {
            if (inferred[index] >= 0)
                bones[index] = inferred[index];
        }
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
        var bodies = new RigidBody[capacity];
        var bones = new BoneBinding[capacity];
        var links = new JointLink[jointCount];
        var boundBodies = 0;
        var boundLinks = 0;
        const int stackBodyLimit = 128;
        Span<int> indices = largestPart <= stackBodyLimit ? stackalloc int[largestPart] : new int[largestPart];
        Span<Transform3D> anchors = bodyCount <= stackBodyLimit ? stackalloc Transform3D[bodyCount] : new Transform3D[bodyCount];
        _hairGroups = 0;
        _hairMasks = 0;

        foreach (HairLockModifier part in _parts)
        {
            BpsModel model = part.Physics;
            CharacterSkeleton rig = part.Rig;
            part.Version = rig.GetVersion();
            ResolveBones(rig, model, indices);

            for (var index = 0; index < model.Bodies.Length; index++)
            {
                BpsBody definition = model.Bodies[index];
                int bone = indices[index];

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
                    _hairGroups |= definition.Group;
                    _hairMasks |= definition.CollidesWith;
                }
                else if (definition.Name == "A00_J_kamiBtop")
                {
                    motion |= Motion.BackAnchor;
                }

                bodies[boundBodies] = RigidBody.FromDefinition(definition);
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
                links[boundLinks++] = JointLink.Create(joint, first, second) with
                {
                    AngularLower = -joint.AngularUpper,
                    AngularUpper = -joint.AngularLower
                };
            }
        }

        if (liveSliders)
        {
            _fitChanged = false;
            int boneCount = body.GetBoneCount();

            if (_fitBones.Length < boneCount)
                _fitBones = new byte[boneCount];
            else
                Array.Clear(_fitBones);
        }

        if (!hasDynamicHair)
            return;

        int hairCount = boundBodies;

        if (Colliders is not null)
            foreach (BpsBody definition in Colliders.Bodies)
            {
                if (!UsesCollider(definition))
                    continue;

                int bone = body.FindBone(definition.Name);

                if (bone < 0)
                    continue;

                Motion collider = ShapeFlags(definition);

                if (definition.Name == "a01_J_Kosi_010" && definition.Shape == BpsShape.Capsule)
                    collider |= Motion.Hip;

                bodies[boundBodies] = RigidBody.FromDefinition(definition);
                bones[boundBodies++] = new BoneBinding(body.Handle, bone, collider, definition.Local, 0, default, default, default, default);
            }

        fixed (RigidBody* shapes = bodies)
        {
            fixed (BoneBinding* bindings = bones)
            {
                fixed (JointLink* joints = links)
                {
                    fixed (Transform3D* references = anchors)
                    {
                        fixed (byte* fitBones = _fitBones)
                        {
                            var input = new Chains((nint)shapes, (nint)bindings, (nint)joints, (nint)references, boundBodies, boundLinks, hairCount, body.FindBone("a01_J_Neck_03"), (nint)fitBones, _fitBones.Length);
                            Runtime!.Bind(NativeCharacter.Part.Hair, body.Handle, (int)Operation.Chains, ref input);
                        }
                    }
                }
            }
        }
    }

    private bool UsesCollider(BpsBody collider) => (collider.Group & _hairMasks) != 0 && (collider.CollidesWith & _hairGroups) != 0 && SupportedShape(collider.Shape);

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
    private readonly record struct Chains(nint Bodies, nint Bones, nint Links, nint Anchors, int BodyCount, int LinkCount, int HairCount, int Neck, nint FitBones, int FitCapacity);

    private enum Operation
    {
        Chains = 2
    }
}