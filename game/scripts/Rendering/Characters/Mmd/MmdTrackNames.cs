using System.Text;

namespace AAReborn.Rendering.Characters.Mmd;

internal static class MmdTrackNames
{
    internal static string Normalize(string name)
    {
        for (var index = 0; index < name.Length; index++)
        {
            if (WidthVariant(name[index]))
                return NormalizeWidth(name, index);
        }

        return name;
    }

    internal static bool IsKnownBody(string name)
    {
        string normalized = Normalize(name);

        if (normalized.Length == 0)
            return false;

        if (EnglishBone(normalized) is not null)
            return true;

        if (normalized is not [.., '_', 'L' or 'R'])
            return normalized is "master" or "center" or "groove" or "waist" or "lower body" or "upper body" or "upper body2" or "upper body3" or "neck" or "head";

        return normalized[..^2] switch
        {
            "shoulder" or "shoulderP" or "shoulderC" or "arm" or "arm twist" or "arm twist1" or "arm twist2" or "arm twist3" or "elbow" or "wrist" => true,
            "wrist twist" or "wrist twist1" or "wrist twist2" or "wrist twist3" or "leg" or "leg D" or "knee" or "knee D" or "ankle" or "ankle D" => true,
            "waist cancel" or "leg IK parent" or "leg IK" or "toe IK" or "toe EX" or "toe" or "elbow_IK" => true,
            "thumb0" or "thumb1" or "thumb2" or "fore1" or "fore2" or "fore3" or "middle1" or "middle2" or "middle3" or "ring1" or "ring2" or "ring3" or "little1" or "little2" or "little3" => true,
            _ => false
        };
    }

    internal static bool IsKnownIk(string name)
    {
        string normalized = Normalize(name);

        return normalized switch
        {
            ['左' or '右', ..] => normalized[1..] is "足IK" or "つま先IK",
            [.., '_', 'L' or 'R'] => normalized[..^2] is "leg IK" or "toe IK" or "elbow_IK",
            _ => false
        };
    }

    private static bool WidthVariant(char character) => character is >= '０' and <= '９' or >= 'Ａ' and <= 'Ｚ' or >= 'ａ' and <= 'ｚ' or >= 'ｦ' and <= 'ﾟ';

    private static string NormalizeWidth(string name, int start)
    {
        StringBuilder normalized = new StringBuilder(name.Length).Append(name.AsSpan(0, start));
        int index = start;

        while (index < name.Length)
        {
            if (!WidthVariant(name[index]))
            {
                normalized.Append(name[index++]);

                continue;
            }

            int end = index + 1;

            while (end < name.Length && WidthVariant(name[end]))
                end++;

            normalized.Append(name[index..end].Normalize(NormalizationForm.FormKC));
            index = end;
        }

        return normalized.ToString().Normalize(NormalizationForm.FormC);
    }

    internal static string? EnglishBone(string canonical)
    {
        string? exact = canonical switch
        {
            "全ての親" => "master",
            "センター" => "center",
            "グルーブ" => "groove",
            "腰" => "waist",
            "下半身" => "lower body",
            "上半身" => "upper body",
            "上半身2" => "upper body2",
            "上半身3" => "upper body3",
            "首" => "neck",
            "頭" => "head",
            "両目" => "eyes",
            "あご" => "jaw",
            "舌" => "tongue",
            "腰キャンセル左" => "waist cancel_L",
            "腰キャンセル右" => "waist cancel_R",
            _ => null
        };

        if (exact is not null || canonical[0] is not ('左' or '右'))
            return exact;

        string joint = canonical[1..];

        string? translated = joint switch
        {
            "目" => "eye",
            "肩P" => "shoulderP",
            "肩" => "shoulder",
            "肩C" => "shoulderC",
            "腕" => "arm",
            "腕捩" or "腕捻" => "arm twist",
            "腕捩1" => "arm twist1",
            "腕捩2" => "arm twist2",
            "腕捩3" => "arm twist3",
            "ひじ" or "肘" => "elbow",
            "手捩" or "手捻" => "wrist twist",
            "手捩1" => "wrist twist1",
            "手捩2" => "wrist twist2",
            "手捩3" => "wrist twist3",
            "手首" => "wrist",
            "足" => "leg",
            "足D" => "leg D",
            "ひざ" or "膝" => "knee",
            "ひざD" or "膝D" => "knee D",
            "足首" => "ankle",
            "足首D" => "ankle D",
            "足IK親" => "leg IK parent",
            "足IK" => "leg IK",
            "つま先IK" => "toe IK",
            "つま先" => "toe",
            "足先EX" => "toe EX",
            _ => EnglishFinger(joint)
        };

        return translated is null ? null : translated + (canonical[0] == '左' ? "_L" : "_R");
    }

    private static string? EnglishFinger(string name)
    {
        if (name is not [.., >= '0' and <= '3'])
            return null;

        string? finger = name[..^1] switch
        {
            "親指" => "thumb",
            "人指" => "fore",
            "中指" => "middle",
            "薬指" => "ring",
            "小指" => "little",
            _ => null
        };

        return finger is null ? null : finger + name[^1];
    }
}