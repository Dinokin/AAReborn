using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Physics;

internal partial class CharacterPhysics
{
    internal readonly record struct Pose(Vector3 Origin, Quaternion Rotation);

    internal record struct RigidBody(Pose Rest, Vector3 Size, float Radius, float Mass, float Friction, float Bounce, float Drag, float SpinDrag, Vector3 AngularFactor, Vector3 LinearFactor, BpsShape Shape, ushort Group, ushort Mask)
    {
        internal static RigidBody FromDefinition(BpsBody body) => new(default, body.Size, body.Radius, body.Mass, body.Friction, body.Restitution, body.LinearDamping, body.AngularDamping, body.AngularFactor, body.LinearFactor, body.Shape, body.Group, body.CollidesWith);
    }

    internal readonly record struct JointLink(int First, int Second, Transform3D Local, Basis Parent, int OverrideParent, Vector3 LinearLower, Vector3 AngularLower, Vector3 LinearUpper, Vector3 AngularUpper, Vector3 LinearStiffness, Vector3 AngularStiffness, Vector3 LinearDamping, Vector3 AngularDamping)
    {
        internal static JointLink Create(BpsJoint joint, int first, int second) => new(first, second, joint.Local, joint.ParentBasis.GetValueOrDefault(), joint.ParentBasis.HasValue ? 1 : 0, joint.LinearLower, joint.AngularLower, joint.LinearUpper, joint.AngularUpper, joint.LinearStiffness, joint.AngularStiffness, joint.LinearDamping, joint.AngularDamping);
    }
}