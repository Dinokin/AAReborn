using Godot;

internal partial class CharacterPhysics
{
    internal sealed record LiquidBody(string Bone, RigidBody3D Node);

    internal LiquidBody[] LiquidBodies()
    {
        return _bodies.Select(
            body => new LiquidBody(body.Data.Name, body.Node)).ToArray();
    }

    internal string BoneForBody(RigidBody3D node)
    {
        return _bodies.First(
            body => body.Node == node).Data.Name;
    }
}
