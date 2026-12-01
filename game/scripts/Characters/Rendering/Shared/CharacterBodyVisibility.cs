using AAReborn.Content.Original;
using Godot;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal static class CharacterBodyVisibility
{
    private const string BloodOverlayMetadata = "native_blood_overlay";

    internal static Dictionary<string, XxFrame> FirstFramesByName(XxFrame root)
    {
        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        foreach (var frame in CharacterModel.Frames(root))
            frames.TryAdd(frame.Name, frame);

        return frames;
    }

    internal static HashSet<string> BloodFrames(XxFrame root)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var frames = FirstFramesByName(root);
        foreach (string name in OriginalBodyVisibility.BloodFrames())
        {
            if (frames.TryGetValue(name, out var branch))
            {
                foreach (var frame in CharacterModel.Frames(branch))
                {
                    names.Add(frame.Name);
                }
            }
        }

        return names;
    }

    internal static void InitializeBlood(IEnumerable<MeshInstance3D> meshes)
    {
        foreach (var mesh in meshes)
        {
            mesh.SetMeta(BloodOverlayMetadata, true);
            mesh.Hide();
        }
    }

    internal static void SetBloodVisible(Node3D model, bool visible)
    {
        foreach (var mesh in model.GetChildren().OfType<MeshInstance3D>())
        {
            if (mesh.GetMeta(BloodOverlayMetadata, false).AsBool())
            {
                mesh.Visible = visible;
            }
        }
    }


    internal static HashSet<string> HiddenPreviewFrames(XxFrame root, IEnumerable<OriginalBodyVisibility.Branch> branches, HashSet<string>? accessoryFrames)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var frames = FirstFramesByName(root);
        foreach (var branch in branches)
            Hide(branch.Name, branch.Accessory ? accessoryFrames : null);

        return hidden;

        void Hide(string name, HashSet<string>? branchNames)
        {
            if (frames.TryGetValue(name, out var frame))
            {
                foreach (var descendantFrame in CharacterModel.Frames(frame))
                {
                    hidden.Add(descendantFrame.Name);
                    branchNames?.Add(descendantFrame.Name);
                }
            }
        }
    }
}
