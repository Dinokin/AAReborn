using Godot;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterPhysics
{
    private const ushort LiquidProjectileGroup = 1 << 14;

    internal sealed record LiquidBody(string Bone, RigidBody3D Node);

    private BpsModel? _bodyCollisionAsset;
    private readonly Dictionary<RigidBody3D, string> _liquidAttachmentBones = [];
    private readonly HashSet<CharacterPhysics> _liquidSources = [];

    internal void AddBodyCarrier(CharacterRig rig, BpsModel? bodyCollisionAsset, bool ignoresLiquidProjectiles)
    {
        _bodyCollisionAsset = ignoresLiquidProjectiles ? WithoutLiquidProjectiles(bodyCollisionAsset) : bodyCollisionAsset;
        AddCarrier(rig, _bodyCollisionAsset);
    }

    internal void AddAccessoryCarrier(CharacterRig rig, BpsModel? model, bool ignoresLiquidProjectiles, bool isSkirt = false)
    {
        AddCarrier(rig, ignoresLiquidProjectiles ? WithoutLiquidProjectiles(model) : model, isSkirt);
    }

    private static BpsModel? WithoutLiquidProjectiles(BpsModel? model)
    {
        if (model is null)
            return null;

        return model with
        {
            Bodies = Array.ConvertAll(model.Bodies, ExcludeLiquidGroup)
        };
    }

    private static BpsBody ExcludeLiquidGroup(BpsBody body)
    {
        if ((body.CollidesWith & LiquidProjectileGroup) == 0)
            return body;

        return body with
        {
            CollidesWith = (ushort)(body.CollidesWith & ~LiquidProjectileGroup)
        };
    }

    internal void RegisterLiquidSource(CharacterPhysics source)
    {
        _liquidSources.Add(source);
        SetLiquidContactExceptions(source, ignore: true);
    }

    internal void UnregisterLiquidSource(CharacterPhysics source)
    {
        _liquidSources.Remove(source);
        SetLiquidContactExceptions(source, ignore: false);
    }

    private void SetLiquidContactExceptions(CharacterPhysics source, bool ignore)
    {
        foreach (var body in _bodies)
        {
            // The character collider owns the exception so a pose rebuild discards old exceptions.
            foreach (var projectile in source._bodies)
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
        return _bodies.Select(
            body => new LiquidBody(body.Definition.Name, body.RigidBody)).ToArray();
    }

    internal string? LiquidAttachmentBone(RigidBody3D rigidBody)
    {
        return _liquidAttachmentBones.GetValueOrDefault(rigidBody);
    }
}
