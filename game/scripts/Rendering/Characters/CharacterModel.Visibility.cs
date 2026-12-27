using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Settings;
using Godot;
using OrderedCharacterMesh = AAReborn.Rendering.Characters.Shared.Materials.OrderedCharacterMesh;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const int FramePartNameOffset = 6;
    private const int LastMaleStockOutfit = 3;
    private const int LastFemaleStockOutfit = 7;
    private const int NakedFemaleOutfitSlot = 5;
    private const int NakedMaleOutfitSlot = 3;
    private const string StockFemaleMosaicFrame = "A00_O_Smoza00";
    private const string WornCondomFrame = "S00_O_gomu00";
    private const string StrapOnFrame = "A00_O_dan00";
    private const string EncounterAccessoryVisibleMetadata = "encounter_accessory_visible";
    private static readonly string[] SkirtBranchNames = ["A00_null_Lo", "A00_null_So", "A00_null_Su_n"];

    private static Func<string, bool> ModelVisibility(XxModel source, Func<string, bool> stock, Func<string, bool>? replacement = null)
    {
        Dictionary<string, bool>? authored = null;

        foreach (XxFrame frame in Frames(source.Root))
        {
            if ((source.IsReplacement || frame.IsObjectReplacement) && frame.Surfaces.Length != 0)
                (authored ??= new Dictionary<string, bool>(StringComparer.Ordinal)).TryAdd(frame.Name, !frame.Hidden);
        }

        if (authored is null)
            return stock;

        return name => authored.TryGetValue(name, out bool visible) ? visible && (replacement?.Invoke(name) ?? true) : stock(name);
    }

    private static bool ClothingFrame(string name, string prefix, bool male, int slot, int bodyVariant, bool encounter)
    {
        if (encounter && male && name == WornCondomFrame)
            return true;

        if (slot <= (male ? LastMaleStockOutfit : LastFemaleStockOutfit))
            return bodyVariant == 1 ? BodyFrame(name, prefix, male, slot) || (encounter && male && name is "S00_O_dan0" or "S00_O_dan1" or "S00_O_dan00" or "S00_O_dan01") : EncounterBodyFrame(name, prefix, male, slot, bodyVariant);

        // The optional accessory is present even in dressed banks and is not part of the outfit.
        if (name == prefix + "_O_dan00")
            return false;

        // Custom banks author their own body/detail coverage. Native 60CA00
        // draws their visible surfaces without the stock-bank name whitelist.
        // The table-driven accessory and inactive effect rules still apply.
        return true;
    }

    internal static void SetEncounterAccessoryVisible(Node3D model, bool male, bool enabled)
    {
        string frame = male ? WornCondomFrame : StrapOnFrame;
        bool show = GameSettings.Instance?.GetValue("system", "show_body_detail").AsBool() ?? true;

        foreach (Node child in model.GetChildren())
        {
            if (child is OrderedCharacterMesh mesh && mesh.SourceFrame == frame)
            {
                mesh.SetMeta(EncounterAccessoryVisibleMetadata, enabled);
                mesh.Visible = GenitalAccessoryVisible(mesh, show);
            }
        }
    }

    internal static bool GenitalAccessoryVisible(MeshInstance3D mesh, bool show) => mesh.GetMeta(EncounterAccessoryVisibleMetadata, true).AsBool() && show;

    private static bool BodyFrame(string name, string prefix, bool male, int slot)
    {
        switch (slot)
        {
            case 0 when male:
                return name is "S00_O_body00" or "S00_O_huku00" or "S00_O_huku01" or "S00_O_huku01U" or "S00_O_zubon00" or "A00_O_button00";
            case 0:
                return name is "A00_O_body00" or "A00_O_sailor00" or "A00_O_sailor00U" or "A00_O_eri00" or "A00_O_eri00U" or "A00_O_ribon00" or "A00_O_pantu00";
            case 3 when !male:
                return name is "A00_O_bura00" or "A00_O_suit00" or "A00_O_suit00U" or "A00_O_button00" or "A00_O_pantu00" or "A00_O_KP00";
            case 4 when !male:
                return name is "A00_O_body00" or "A00_O_blazer00" or "A00_O_blazer01" or "A00_O_shirt00" or "A00_O_eri00" or "A00_O_eri00U" or "A00_O_button00" or "A00_O_ribon00" or "A00_O_pantu00";
            case 6 when !male:
                return name is "A00_O_bura00" or "A00_O_pantu00";
            case 7 when !male:
                return name is "A00_O_body00" or "A00_O_vest00" or "A00_O_vest00U" or "A00_O_button00" or "A00_O_necktie00" or "A00_O_pantu00" or "A00_O_pantu00U";
            default:
                return GeneralBodyFrame(name, prefix, male, slot);
        }
    }

    private static bool GeneralBodyFrame(string name, string prefix, bool male, int slot)
    {
        string framePrefix = prefix + "_O_";

        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
            return false;

        ReadOnlySpan<char> part = name.AsSpan(6);

        if (slot == (male ? 3 : 5) && IsNudeDetailFrame(part, male))
            return true;

        return part.StartsWith("body", StringComparison.Ordinal) || part.StartsWith("huku", StringComparison.Ordinal) || part.StartsWith("zubon", StringComparison.Ordinal) || part.StartsWith("pantu", StringComparison.Ordinal) || part.StartsWith("sailor", StringComparison.Ordinal) || part.StartsWith("eri", StringComparison.Ordinal) || part.StartsWith("ribon", StringComparison.Ordinal) || part.StartsWith("kanagu", StringComparison.Ordinal);
    }

    private static bool EncounterBodyFrame(string name, string prefix, bool male, int slot, int bodyVariant)
    {
        string framePrefix = prefix + "_O_";

        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
            return false;

        ReadOnlySpan<char> part = name.AsSpan(6);

        if (bodyVariant == 0)
        {
            int nudeOutfitSlot = male ? 3 : 5;

            return BodyFrame(name, prefix, male, nudeOutfitSlot);
        }

        return BodyFrame(name, prefix, male, slot) ||
            IsNudeDetailFrame(part, male) ||
            part is "bura00" or "bura00U" or "pantu00U" or "KP00" ||
            part.StartsWith("body", StringComparison.Ordinal) ||
            part.StartsWith("vest", StringComparison.Ordinal) ||
            part.StartsWith("blazer", StringComparison.Ordinal) ||
            part.StartsWith("shirt", StringComparison.Ordinal) ||
            part.StartsWith("necktie", StringComparison.Ordinal) ||
            part.StartsWith("suit", StringComparison.Ordinal) ||
            part.StartsWith("mizugi", StringComparison.Ordinal);
    }

    private static bool IsNudeDetailFrame(ReadOnlySpan<char> part, bool male) => part is "tikubi00" or "Kmoza00" or "Kmoza01" || (male ? part is "dan0" or "dan1" or "dan00" or "dan01" : part is "Smoza00" or "Smoza01");

    private static bool HasStockFemaleMosaic(XxModel model)
    {
        if (model.IsReplacement || Frames(model.Root).FirstOrDefault(static frame => frame.Name == StockFemaleMosaicFrame) is not { IsObjectReplacement: false } mosaic)
            return false;

        return mosaic.Surfaces.Any(IsStockMosaicSurface);

        bool IsStockMosaicSurface(XxSurface surface) => !surface.Disabled && surface.MaterialIndex >= 0 && IsStockFemaleMosaicMaterial(model.Materials[surface.MaterialIndex]);
    }

    private static bool IsStockFemaleMosaicMaterial(XxMaterial material) => material.Name == "A00_M_Smoza_00" && material.Texture.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase);

    private static SkirtFrames GetSkirtFrames(XxFrame root)
    {
        Dictionary<string, XxFrame> frames = FirstFramesByName(root);
        var branches = new HashSet<string>[SkirtBranchNames.Length];
        var controlled = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < SkirtBranchNames.Length; index++)
        {
            var branchFrames = new HashSet<string>(StringComparer.Ordinal);
            branches[index] = branchFrames;

            if (!frames.TryGetValue(SkirtBranchNames[index], out XxFrame? branch))
                continue;

            foreach (XxFrame frame in Frames(branch))
            {
                branchFrames.Add(frame.Name);
                controlled.Add(frame.Name);
            }
        }

        // 0x541780 switches the three length branches. Other skirt meshes keep their authored visibility.
        var shared = new HashSet<string>(StringComparer.Ordinal);

        foreach (XxFrame frame in frames.Values)
        {
            if (frame.Surfaces.Length != 0 && !frame.Hidden && !controlled.Contains(frame.Name))
                shared.Add(frame.Name);
        }

        return new SkirtFrames(branches, controlled, shared);
    }

    private static bool FaceFrame(string name, string prefix, Appearance appearance)
    {
        string framePrefix = prefix + "_O_";

        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
            return false;

        string part = name[6..];

        return part is "kao" or "kutinaka" or "ha" or "sirome" or "mayu" or "mayuline" or "mimi" or "mimiL" or "mimiR" || appearance.FaceLayers.Contains(part) || (part == "kutibil" && (appearance.Lipstick || appearance.KeepLip));
    }

    private static bool CreatorFaceLayer(string name, string prefix)
    {
        string framePrefix = prefix + "_O_";

        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
            return false;

        ReadOnlySpan<char> part = name.AsSpan(FramePartNameOffset);

        return part is "hokuroLU" or "hokuroRU" or "hokuroLS" or "hokuroRS" || NumberedFaceLayer(part) is not null;
    }

    internal static FaceLayerSlot? NumberedFaceLayer(ReadOnlySpan<char> part)
    {
        if (part.StartsWith("matugeU") && part.EndsWith("t"))
            part = part[..^1];

        int digits = part.Length;

        while (digits > 0 && char.IsAsciiDigit(part[digits - 1]))
            digits--;

        if (!byte.TryParse(part[digits..], out byte id))
            return null;

        return part[..digits] switch
        {
            "meL" or "meR" or "mehiL" or "mehiR" or "merefL" or "merefR" => new FaceLayerSlot("irisShape", id),
            "mabuta" => new FaceLayerSlot("eyelid", id),
            "matugeU" => new FaceLayerSlot("upperLash", id),
            "matugeS" => new FaceLayerSlot("lowerLash", id),
            _ => null
        };
    }

    private readonly record struct SkirtFrames(HashSet<string>[] ByLength, HashSet<string> LengthControlled, HashSet<string> Shared)
    {
        internal bool VisibleAtLength(string name, HashSet<string> selected) => selected.Contains(name) || Shared.Contains(name);
    }

    internal readonly record struct FaceLayerSlot(string Field, byte Id);
}