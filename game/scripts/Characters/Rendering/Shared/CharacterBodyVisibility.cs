using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal static class CharacterBodyVisibility
{
    private enum PreviewFrameRow
    {
        Accessory = 2,
        FemaleOverlay = 4,
        BodyEffects = 10
    }

    private const string OverlayMaterialRow = "2";
    private const int OverlayMaterialCount = 2;
    private const int FemaleOverlayCount = 5;
    private const int BodyEffectCount = 6;
    private const int BloodOverlayColumn = 4;
    private const string BloodOverlayMetadata = "native_blood_overlay";

    internal static HashSet<string> BloodFrames(XxFrame root)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (Assets.Instance.ReadMember("jg2e00_00_00", "jg2p_00_01_00_00.lst") is not { } frameTableBytes)
        {
            return names;
        }

        foreach (string line in Encoding.ASCII.GetString(frameTableBytes).Split('\n'))
        {
            var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (columns.Length <= BloodOverlayColumn || !int.TryParse(columns[0], out int frameRowId) || frameRowId != (int)PreviewFrameRow.FemaleOverlay)
            {
                continue;
            }

            string name = columns[BloodOverlayColumn];
            if (CharacterModel.Frames(root).FirstOrDefault(
                frame => frame.Name == name) is { } branch)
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

    internal static HashSet<string> TransparentPreviewMaterials(bool male)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (male)
        {
            return names;
        }
        // 50EFD0 binds row2 to materialcache5/6; 511B70 calls516110(0),
        // setting both overlay material alphas to zero in an ordinary preview.
        if (Assets.Instance.ReadMember("jg2e00_00_00", "jg2p_00_01_00_01.lst") is { } materialTableBytes)
        {
            foreach (string line in Encoding.ASCII.GetString(materialTableBytes).Split('\n'))
            {
                var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (columns.Length > OverlayMaterialCount && columns[0] == OverlayMaterialRow)
                {
                    foreach (string name in columns.Skip(1).Take(OverlayMaterialCount))
                    {
                        names.Add(name);
                    }
                }
            }
        }

        return names;
    }

    internal static HashSet<string> HiddenPreviewFrames(XxFrame root, bool male, bool hideAccessory = true, HashSet<string>? accessoryFrames = null)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        string table = male ? "jg2p_00_00_00_00.lst" : "jg2p_00_01_00_00.lst";
        if (Assets.Instance.ReadMember("jg2e00_00_00", table) is not { } frameTableBytes)
        {
            return hidden;
        }
        // Native initialization 509670 calls 50D2F0(1) for the accessory subtree
        // and 50D450(0) for the six body effect layers. 609C10 propagates hiding.
        foreach (string line in Encoding.ASCII.GetString(frameTableBytes).Split('\n'))
        {
            var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (columns.Length < 2 || !int.TryParse(columns[0], out int frameRowId))
            {
                continue;
            }

            // Female body initialization 511B70 disables cached frames12..16:
            // row4's overlay roots. Their uninitialized placeholder textures
            // otherwise cover skin with opaque patches in custom body banks.
            switch ((PreviewFrameRow)frameRowId)
            {
                case PreviewFrameRow.Accessory:
                    if (hideAccessory)
                    {
                        Hide(columns[1], accessoryFrames);
                    }
                    break;
                case PreviewFrameRow.FemaleOverlay:
                    if (!male)
                    {
                        HideColumns(columns, FemaleOverlayCount);
                    }
                    break;
                case PreviewFrameRow.BodyEffects:
                    HideColumns(columns, BodyEffectCount);
                    break;
                default:
                    continue;
            }
        }

        return hidden;

        void HideColumns(string[] columns, int frameNameCount)
        {
            foreach (string name in columns.Skip(1).Take(frameNameCount))
            {
                Hide(name);
            }
        }

        void Hide(string name, HashSet<string>? branchNames = null)
        {
            if (CharacterModel.Frames(root).FirstOrDefault(
                candidateFrame => candidateFrame.Name == name) is { } frame)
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
