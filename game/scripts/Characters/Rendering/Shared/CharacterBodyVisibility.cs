using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal static class CharacterBodyVisibility
{
    private const string BloodOverlayMetadata = "native_blood_overlay";

    internal static Dictionary<string, XxFrame> FirstFramesByName(XxFrame root)
    {
        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);

        foreach (XxFrame frame in CharacterModel.Frames(root))
            frames.TryAdd(frame.Name, frame);

        return frames;
    }

    internal static HashSet<string> BloodFrames(XxFrame root)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, XxFrame> frames = FirstFramesByName(root);

        foreach (string name in OriginalBodyVisibility.BloodFrames())
        {
            if (frames.TryGetValue(name, out XxFrame? branch))
                foreach (XxFrame frame in CharacterModel.Frames(branch))
                    names.Add(frame.Name);
        }

        return names;
    }

    internal static void InitializeBlood(IEnumerable<MeshInstance3D> meshes)
    {
        foreach (MeshInstance3D mesh in meshes)
        {
            mesh.SetMeta(BloodOverlayMetadata, true);
            mesh.Hide();
        }
    }

    internal static void SetBloodVisible(Node3D model, bool visible)
    {
        foreach (MeshInstance3D mesh in model.GetChildren().OfType<MeshInstance3D>())
        {
            if (mesh.GetMeta(BloodOverlayMetadata, false).AsBool())
                mesh.Visible = visible;
        }
    }


    internal static HashSet<string> HiddenPreviewFrames(XxFrame root, IEnumerable<OriginalBodyVisibility.Branch> branches, HashSet<string>? accessoryFrames)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, XxFrame> frames = FirstFramesByName(root);

        foreach (OriginalBodyVisibility.Branch branch in branches)
            Hide(branch.Name, branch.Accessory ? accessoryFrames : null);

        return hidden;

        void Hide(string name, HashSet<string>? branchNames)
        {
            if (frames.TryGetValue(name, out XxFrame? frame))
                foreach (XxFrame descendantFrame in CharacterModel.Frames(frame))
                {
                    hidden.Add(descendantFrame.Name);
                    branchNames?.Add(descendantFrame.Name);
                }
        }
    }
}