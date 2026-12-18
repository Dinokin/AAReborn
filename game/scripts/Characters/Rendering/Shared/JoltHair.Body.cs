using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class JoltHair
{
    private ContactBones CollectContacts(List<Source> sources)
    {
        CharacterSkeleton? face = body.GetParent().GetNodeOrNull<CharacterSkeleton>("FaceRig");

        foreach (Node child in body.GetParent().FindChildren("*", "MeshInstance3D", true, false))
        {
            if (child is not MeshInstance3D { Skin: { } skin, Mesh: ArrayMesh mesh } node || node.GetParent() is MeshInstance3D || !node.IsVisibleInTree())
                continue;

            CharacterSkeleton? skeleton = node.GetNodeOrNull<CharacterSkeleton>(node.Skeleton);

            if (skeleton == null || (skeleton != body && skeleton != face))
                continue;

            sources.Add(new Source { Rig = skeleton.Handle, Mesh = mesh.GetInstanceId(), Skin = skin.GetInstanceId(), Node = node.GetInstanceId(), Role = skeleton == body ? Role.Body : Role.Face });
        }

        return new ContactBones(body.FindBone("a01_J_Neck_03"), body.FindBone("a01_J_Spin_020"), body.FindBone("a01_J_Neck_01"), body.FindBone("a01_J_ArmL_01"), body.FindBone("a01_J_ArmR_01"), body.FindBone("a01_J_UdeL_01"), body.FindBone("a01_J_UdeR_01"));
    }

    private readonly record struct ContactBones(int Neck, int Spine, int Collar, int Left, int Right, int LeftElbow, int RightElbow);
}