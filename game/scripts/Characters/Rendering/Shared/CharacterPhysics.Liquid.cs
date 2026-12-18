using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterPhysics
{
    private const ushort LiquidProjectileGroup = 1 << 14;
    private readonly Dictionary<RigidBody3D, string> _liquidAttachmentBones = [];
    private readonly HashSet<CharacterPhysics> _liquidSources = [];

    private BpsModel? _bodyCollisionAsset;

    internal void AddBodyCarrier(CharacterRig rig, BpsModel? bodyCollisionAsset)
    {
        _bodyCollisionAsset = bodyCollisionAsset;
        AddCarrier(rig, bodyCollisionAsset);
    }

    internal void RegisterLiquidSource(CharacterPhysics source)
    {
        _liquidSources.Add(source);
        SetLiquidContactExceptions(source, true);
    }

    internal void UnregisterLiquidSource(CharacterPhysics source)
    {
        _liquidSources.Remove(source);
        SetLiquidContactExceptions(source, false);
    }

    private void SetLiquidContactExceptions(CharacterPhysics source, bool ignore, int firstBody = 0)
    {
        for (int index = firstBody; index < _bodies.Count; index++)
        {
            Body body = _bodies[index];

            // The character collider owns the exception so a pose rebuild discards old exceptions.
            foreach (Body projectile in source._bodies)
            {
                if (!HasOneWayCollision(body.Definition, projectile.Definition))
                    continue;

                if (ignore)
                    body.RigidBody.AddCollisionExceptionWith(projectile.RigidBody);
                else
                    body.RigidBody.RemoveCollisionExceptionWith(projectile.RigidBody);
            }
        }
    }

    internal LiquidBody[] LiquidBodies()
    {
        return _bodies.Select(body => new LiquidBody(body.Definition.Name, body.RigidBody)).ToArray();
    }

    internal string? LiquidAttachmentBone(RigidBody3D rigidBody) => _liquidAttachmentBones.GetValueOrDefault(rigidBody);

    internal sealed record LiquidBody(string Bone, RigidBody3D Node);
}