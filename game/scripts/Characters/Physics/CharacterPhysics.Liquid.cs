using Godot;

internal partial class CharacterPhysics
{
    internal sealed record LiquidBody(string Bone, RigidBody3D Node);

    internal LiquidBody[] LiquidBodies()
    {
        return _bodies.Select(
            body => new LiquidBody(body.Definition.Name, body.RigidBody)).ToArray();
    }

    internal string BoneForBody(RigidBody3D rigidBody)
    {
        return _bodies.First(
            body => body.RigidBody == rigidBody).Definition.Name;
    }
}
