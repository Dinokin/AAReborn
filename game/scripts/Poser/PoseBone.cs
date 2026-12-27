using AAReborn.Characters.Appearance;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;

namespace AAReborn.Poser;

internal enum PoseTool
{
    Move = ModelRuleTool.Move,
    Rotate = ModelRuleTool.Rotate,
    Scale = ModelRuleTool.Scale,
    Ik
}

[Flags]
internal enum PoseParts
{
    None = 0,
    Torso = 1,
    LeftArm = 1 << 1,
    RightArm = 1 << 2,
    LeftHand = 1 << 3,
    RightHand = 1 << 4,
    LeftLeg = 1 << 5,
    RightLeg = 1 << 6,
    Breasts = 1 << 7,
    Skirt = 1 << 8,
    Tail = 1 << 9,
    Wings = 1 << 10,
    Other = 1 << 11,
    Custom = 1 << 12,
    World = 1 << 13,
    Face = 1 << 14,
    BasePose = 1 << 15,
    Frame = 1 << 16,
    All = (1 << 17) - 1
}

internal readonly record struct PoseBone(string Id, string Label, PoseParts Parts)
{
    internal static PoseBone[] Index(CharacterSkeleton rig)
    {
        var bones = new PoseBone[rig.GetBoneCount()];

        for (var i = 0; i < bones.Length; i++)
            bones[i] = Describe(rig.GetBoneName(i));

        return bones;
    }

    internal static PoseBone Describe(string id)
    {
        string? label = ModelFrameNames.FindLabel(id);

        if (label is null)
        {
            // AA2U's newer framelist labels SLL as Right and SLR as Left.
            const string prefix = "a01_J_";

            if (id.StartsWith(prefix, StringComparison.Ordinal))
            {
                ReadOnlySpan<char> suffix = id.AsSpan(prefix.Length);

                if (suffix is ['S', 'L', 'L' or 'R', '_', '0', >= '0' and <= '6'])
                    label = $"{(suffix[2] == 'L' ? "Right" : "Left")} Sleeve {suffix[^1]}";
                else if (suffix.Length >= 7 && suffix.StartsWith("SK_") && suffix is [.., '_', '0', '5' or '6'] && suffix[3..^3] is "F" or "FR" or "FL" or "SR" or "SL" or "U" or "UR" or "UL")
                    label = suffix.ToString();
            }

            if (label is null)
                return new PoseBone(id, id, PoseParts.Custom);
        }

        if (id == "a01_N_Zentai_010")
            return new PoseBone(id, label, PoseParts.World);

        if (id[0] != 'a')
            return new PoseBone(id, label, PoseParts.Face);

        if (id.StartsWith("a_J_dan", StringComparison.Ordinal))
            return new PoseBone(id, label, PoseParts.Torso | PoseParts.Other);

        if (!id.StartsWith("a01_J_", StringComparison.Ordinal))
            return new PoseBone(id, label, PoseParts.Torso);

        ReadOnlySpan<char> name = id.AsSpan(6);
        int separator = name.IndexOf('_');
        ReadOnlySpan<char> part = separator < 0 ? name : name[..separator];
        bool left = part[^1] == 'L';
        PoseParts arm = left ? PoseParts.LeftArm : PoseParts.RightArm;
        PoseParts hand = left ? PoseParts.LeftHand : PoseParts.RightHand;
        ReadOnlySpan<char> group = part[^1] is 'L' or 'R' ? part[..^1] : part;

        PoseParts category = group switch
        {
            "Arm" or "Kata" or "Ude" or "Hiji" or "Tekubi" => arm,
            "Hand" => name[separator..].StartsWith("_01") ? arm | hand : hand,
            "Hito" or "Naka" or "Kusuri" or "Ko" or "Oya" => hand,
            "Upleg" or "UplegDD" or "Leg" or "Hiza" or "Foot" or "Toes" or "BigToe" or "Toe2" or "Toe3" or "Toe4" or "Toe5" => left ? PoseParts.LeftLeg : PoseParts.RightLeg,
            "Mune" or "Chiku" => PoseParts.Breasts,
            "SK" => PoseParts.Skirt,
            "SL" => PoseParts.Other,
            "Niku" => name.EndsWith("_01") ? PoseParts.Other : PoseParts.Torso | PoseParts.Other,
            _ when part.StartsWith("Wing") => PoseParts.Wings,
            _ when part.StartsWith("tail") => PoseParts.Tail,
            _ => PoseParts.Torso
        };

        return new PoseBone(id, label, category);
    }
}