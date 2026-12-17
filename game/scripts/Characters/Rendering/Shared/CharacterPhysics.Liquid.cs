using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterPhysics
{
    private const ushort LiquidProjectileGroup = 1 << 14;
    private readonly Dictionary<RigidBody3D, string> _liquidAttachmentBones = [];
    private readonly HashSet<CharacterPhysics> _liquidSources = [];

    private BpsModel? _bodyCollisionAsset;

    internal void AddBodyCarrier(CharacterRig rig, BpsModel? bodyCollisionAsset, bool ignoresLiquidProjectiles)
    {
        _bodyCollisionAsset = ignoresLiquidProjectiles ? WithoutLiquidProjectiles(bodyCollisionAsset) : bodyCollisionAsset;
        AddCarrier(rig, _bodyCollisionAsset);
    }

    internal void AddAccessoryCarrier(CharacterRig rig, BpsModel? model, bool ignoresLiquidProjectiles, bool isSkirt = false)
    {
        AddCarrier(rig, ignoresLiquidProjectiles ? WithoutLiquidProjectiles(model) : model, isSkirt);
    }

    internal void ReplaceEncounterSkirt(CharacterRig rig, BpsModel? skirt)
    {
        _carriers.RemoveAll(static carrier => carrier.IsSkirt);

        if (skirt is not null)
            _carriers.Insert(_bodyCollisionAsset is null ? 0 : 1, new Carrier(rig, WithoutLiquidProjectiles(skirt)!, true));
    }

    private static BpsModel? WithoutLiquidProjectiles(BpsModel? model)
    {
        if (model is null)
            return null;

        return model with { Bodies = Array.ConvertAll(model.Bodies, ExcludeLiquidGroup) };
    }

    private static BpsBody ExcludeLiquidGroup(BpsBody body)
    {
        if ((body.CollidesWith & LiquidProjectileGroup) == 0)
            return body;

        return body with { CollidesWith = (ushort)(body.CollidesWith & ~LiquidProjectileGroup) };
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