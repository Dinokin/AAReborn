using static AAReborn.Characters.Appearance.AauModelGroup;
using AAReborn.Characters.Appearance;

namespace AAReborn.Ui.Creator;

internal sealed record AauSliderControl(string Label, float Minimum, float Maximum, AauSliderId[] Ids)
{
    internal float Neutral
    {
        get
        {
            return CardModelOverrides.SliderNeutral(Ids[0]);
        }
    }

    internal float ReadAmount(ReadOnlySpan<AauSliderValue> records)
    {
        float amount = Neutral;
        foreach (var id in Ids)
        {
            foreach (var record in records)
            {
                if (record.Id != id)
                    continue;
                if (float.IsFinite(record.Amount))
                    amount = record.Amount;

                break;
            }
        }

        return amount;
    }
}

internal static class CreatorAauSliders
{
    internal static readonly AauSliderControl[] Controls =
    [
        new("Body Size", -0.9f, 1.0f, [new(Skeleton, 55)]),
        new("Chest Size", -0.6f, 0.6f, [new(Body, 14), new(Skeleton, 42), new(Skeleton, 43), new(Skeleton, 44), new(Skirt, 1)]),
        new("Chest Width", -0.6f, 0.6f, [new(Body, 39), new(Skeleton, 68), new(Skeleton, 69), new(Skirt, 39)]),
        new("Chest Thickness", -0.6f, 0.6f, [new(Body, 40), new(Skeleton, 70), new(Skeleton, 71), new(Skeleton, 72), new(Skirt, 40)]),
        new("Chest Height", -1f, 1f, [new(Body, 20), new(Skirt, 6)]),
        new("Neck Thickness", -0.5f, 0.5f, [new(Body, 2), new(Body, 3), new(Skirt, 24), new(Skirt, 25)]),
        new("Neck Height", -1f, 1f, [new(Skeleton, 66), new(Skeleton, 67)]),
        new("Shoulders Width", -0.5f, 0.5f, [new(Skeleton, 36), new(Skeleton, 37)]),
        new("Shoulders Size", -0.5f, 0.5f, [new(Skeleton, 21), new(Skeleton, 22)]),
        new("Shoulders Height", -0.5f, 0.5f, [new(Skeleton, 23), new(Skeleton, 24)]),
        new("Arms Size", -0.4f, 0.3f, [new(Skeleton, 40), new(Skeleton, 41)]),
        new("Arms Distance", -0.4f, 0.3f, [new(Skeleton, 38), new(Skeleton, 39)]),
        new("Arms Thickness", -0.5f, 0.5f, [new(Body, 4), new(Body, 5), new(Body, 6), new(Body, 7), new(Body, 8), new(Body, 9), new(Body, 10), new(Body, 11), new(Body, 12), new(Body, 13), new(Skirt, 14), new(Skirt, 15), new(Skirt, 16), new(Skirt, 17), new(Skirt, 18), new(Skirt, 19), new(Skirt, 20), new(Skirt, 21), new(Skirt, 32), new(Skirt, 33)]),
        new("Upper Arm Thickness", -0.5f, 0.5f, [new(Body, 41), new(Body, 42), new(Body, 43), new(Body, 44), new(Body, 45), new(Body, 46), new(Skirt, 41), new(Skirt, 42), new(Skirt, 43), new(Skirt, 44), new(Skirt, 45), new(Skirt, 46)]),
        new("Under Arm Thickness", -0.5f, 0.5f, [new(Body, 47), new(Body, 48), new(Body, 49), new(Body, 50), new(Skirt, 47), new(Skirt, 48), new(Skirt, 49), new(Skirt, 50)]),
        new("Breasts Width", -1f, 1f, [new(Body, 30), new(Body, 31), new(Body, 32), new(Body, 33), new(Skirt, 28), new(Skirt, 29), new(Skirt, 30), new(Skirt, 31)]),
        new("Breasts Fullness", 0f, 1f, [new(Skeleton, 56), new(Skeleton, 57), new(Body, 34), new(Body, 35), new(Skirt, 34), new(Skirt, 35), new(Skirt, 36), new(Skirt, 37)]),
        new("Breasts Size", 0f, 2f, [new(Skeleton, 75), new(Skeleton, 76), new(Skeleton, 77), new(Skeleton, 78)]),
        new("Breasts Pushup", -1f, 1f, [new(Skeleton, 64), new(Skeleton, 65)]),
        new("Breasts Distance", -1f, 1f, [new(Skeleton, 81), new(Skeleton, 82)]),
        new("Breast Perkiness", -1f, 1f, [new(Skeleton, 79), new(Skeleton, 80)]),
        new("Nipple Size", -0.2f, 1f, [new(Body, 37), new(Body, 38), new(Skirt, 64), new(Skirt, 65)]),
        new("Waist Thickness", -1f, 1f, [new(Body, 26), new(Body, 27), new(Skirt, 12), new(Skirt, 13), new(Legs, 11), new(Legs, 12)]),
        new("Waist Height", -1f, 1f, [new(Body, 22), new(Skirt, 8), new(Legs, 13)]),
        new("Waist Position", -1f, 1f, [new(Body, 23), new(Skirt, 9), new(Legs, 14)]),
        new("Hip Size", -0.6f, 0.6f, [new(Body, 15), new(Skirt, 0), new(Legs, 10), new(Skeleton, 45), new(Skeleton, 46), new(Skeleton, 47)]),
        new("Hip Height", -1f, 1f, [new(Body, 21), new(Skirt, 7), new(Legs, 16)]),
        new("Hip Width", -0.5f, 0.5f, [new(Body, 0), new(Skirt, 26), new(Legs, 8)]),
        new("Hip Thickness", -0.5f, 0.5f, [new(Body, 1), new(Skirt, 27), new(Legs, 9)]),
        new("Hip Depth Correction", -0.5f, 0.5f, [new(Body, 36), new(Skirt, 38), new(Legs, 15)]),
        new("Butt Size", -0.5f, 1.0f, [new(Body, 51), new(Skirt, 51), new(Legs, 17), new(Skeleton, 73), new(Skeleton, 74)]),
        new("Ass Cheeks Width", -0.5f, 0.5f, [new(Skeleton, 9), new(Skeleton, 10)]),
        new("Ass Cheeks Thickness", -0.5f, 0.5f, [new(Skeleton, 11), new(Skeleton, 12)]),
        new("Legs Distance", -0.5f, 0.5f, [new(Skeleton, 48), new(Skeleton, 49), new(Skeleton, 50), new(Skeleton, 51), new(Skeleton, 52), new(Skeleton, 53)]),
        new("Leg Depth Correction", -0.5f, 0.5f, [new(Skeleton, 58), new(Skeleton, 59), new(Skeleton, 60), new(Skeleton, 61), new(Skeleton, 62), new(Skeleton, 63)]),
        new("Upper Thigh Size", -1.0f, 1.0f, [new(Body, 16), new(Body, 18), new(Legs, 2), new(Legs, 3), new(Skirt, 2), new(Skirt, 4)]),
        new("Upper Thigh Width", -1.0f, 1.0f, [new(Body, 52), new(Body, 53), new(Legs, 18), new(Legs, 19), new(Skirt, 52), new(Skirt, 53)]),
        new("Upper Thigh Thick", -1.0f, 1.0f, [new(Body, 54), new(Body, 55), new(Legs, 20), new(Legs, 21), new(Skirt, 54), new(Skirt, 55)]),
        new("Lower Thigh Size", -1.0f, 1.0f, [new(Body, 17), new(Body, 19), new(Legs, 0), new(Legs, 1), new(Skirt, 3), new(Skirt, 5)]),
        new("Lower Thigh Width", -1.0f, 1.0f, [new(Body, 56), new(Body, 57), new(Legs, 22), new(Legs, 23), new(Skirt, 56), new(Skirt, 57)]),
        new("Lower Thigh Thick", -1.0f, 1.0f, [new(Body, 58), new(Body, 59), new(Legs, 24), new(Legs, 25), new(Skirt, 58), new(Skirt, 59)]),
        new("Zetthigh Ryouiki", -3.0f, 3.0f, [new(Legs, 6), new(Legs, 7), new(Body, 24), new(Body, 25), new(Skirt, 10), new(Skirt, 11)]),
        new("Calves Size", -0.5f, 0.5f, [new(Legs, 4), new(Legs, 5), new(Skirt, 22), new(Skirt, 23), new(Body, 64), new(Body, 65)]),
        new("Calves Width", -0.5f, 0.5f, [new(Legs, 26), new(Legs, 27), new(Skirt, 60), new(Skirt, 61), new(Body, 60), new(Body, 61)]),
        new("Calves Thickness", -0.5f, 0.5f, [new(Legs, 28), new(Legs, 29), new(Skirt, 62), new(Skirt, 63), new(Body, 62), new(Body, 63)]),
        new("Head Size", 0f, 3f, [new(Skeleton, 54)]),
        new("Hair Size", -1f, 1f, [new(FrontHair, 0), new(FrontHair, 1), new(FrontHair, 6), new(SideHair, 0), new(SideHair, 1), new(BackHair, 0), new(BackHair, 1), new(BackHair, 2), new(ExtraHair, 0), new(ExtraHair, 1)]),
        new("Hair Width", -1f, 1f, [new(FrontHair, 4), new(FrontHair, 5), new(FrontHair, 8), new(SideHair, 4), new(SideHair, 5), new(BackHair, 6), new(BackHair, 7), new(BackHair, 8), new(ExtraHair, 4), new(ExtraHair, 5)]),
        new("Hair Height", -2f, 2f, [new(FrontHair, 2), new(FrontHair, 3), new(FrontHair, 7), new(SideHair, 2), new(SideHair, 3), new(BackHair, 3), new(BackHair, 4), new(BackHair, 5), new(ExtraHair, 2), new(ExtraHair, 3)]),
        new("Eyebrow Height", -0.1f, 0.1f, [new(Face, 3), new(Face, 4)]),
        new("Eyebrow Depth", -0.1f, 0.1f, [new(Face, 62), new(Face, 63)]),
        new("Eyebrow Rotation", -1.0f, 1.0f, [new(Face, 64), new(Face, 65)]),
        new("Eyebrow Spacing", -0.1f, 0.2f, [new(Face, 76), new(Face, 77)]),
        new("Eye Depth", -0.1f, 0.1f, [new(Face, 5)]),
        new("Iris Horizontal", -0.1f, 0.1f, [new(Face, 67), new(Face, 68), new(Face, 69), new(Face, 70)]),
        new("Iris Depth", -0.05f, 0.05f, [new(Face, 71), new(Face, 72), new(Face, 73), new(Face, 74)]),
        new("Ear Height", -0.5f, 0.5f, [new(Face, 1), new(Face, 60)]),
        new("Ear (Split) Spacing", -0.1f, 0.1f, [new(Face, 15), new(Face, 16), new(Face, 56), new(Face, 57)]),
        new("Ear (Split) Depth", -0.1f, 0.1f, [new(Face, 17), new(Face, 18), new(Face, 58), new(Face, 59)]),
        new("Ear (Split) Scale X", -0.3f, 0.3f, [new(Face, 6), new(Face, 7), new(Face, 50), new(Face, 51)]),
        new("Ear (Split) Scale Y", -0.3f, 0.3f, [new(Face, 8), new(Face, 9), new(Face, 52), new(Face, 53)]),
        new("Ear (Split) Scale Z", -0.3f, 0.3f, [new(Face, 13), new(Face, 14), new(Face, 54), new(Face, 55)]),
        new("Mouth Width", -0.9f, 0.5f, [new(Face, 0)]),
        new("Mouth Height", -0.05f, 0.05f, [new(Face, 2)]),
        new("Glasses vertical", -1.0f, 1.0f, [new(Face, 10)]),
        new("Glasses horizontal", -1.0f, 1.0f, [new(Face, 11)]),
        new("Glasses rotation", -1.0f, 1.0f, [new(Face, 12)]),
        new("Ball Size", 0.5f, 1.5f, [new(Skeleton, 29)]),
        new("Strapon/Dick Length", -0.5f, 0.5f, [new(Skeleton, 30), new(Skeleton, 31)]),
        new("Strapon/Dick Girth", 0.5f, 1.5f, [new(Skeleton, 32), new(Skeleton, 33)]),
        new("Glans Size", 0.5f, 1.5f, [new(Skeleton, 34), new(Skeleton, 35)]),
        new("Face Width", -0.1f, 0.1f, [new(Face, 75)]),
        new("Nose Tilt", -0.05f, 0.05f, [new(Face, 19)]),
        new("Nose Width", -0.2f, 0.2f, [new(Face, 20)]),
        new("Nose Height", -0.05f, 0.05f, [new(Face, 21)]),
        new("Nose Length", -0.05f, 0.05f, [new(Face, 22)]),
        new("Nose Bridge Height", -0.05f, 0.05f, [new(Face, 61)]),
        new("Nose Bridge Depth", -0.05f, 0.05f, [new(Face, 23)]),
        new("Chin Height", -0.20f, 0.05f, [new(Face, 24)]),
        new("Chin Depth", -0.1f, 0.1f, [new(Face, 25)]),
        new("Chin Width", -1f, 0f, [new(Face, 49)]),
        new("Jaw Width", -0.1f, 0.1f, [new(Face, 26)]),
        new("Jaw Shape 1", -0.05f, 0.3f, [new(Face, 27)]),
        new("Jaw Shape 2", -0.1f, 0f, [new(Face, 28)]),
        new("Cheek Height", -0.1f, 0.1f, [new(Face, 29)]),
        new("Cheek Depth", -0.1f, 0.1f, [new(Face, 30)]),
        new("Cheek Width", -0.1f, 0.1f, [new(Face, 31)]),
        new("Face Bottom Position?", -0.3f, 0f, [new(Face, 32)]),
        new("Teeth Clipping", -0.05f, 0.05f, [new(Face, 66)]),
        new("Upper Shark Teeth", -0.03f, 0.03f, [new(Face, 33), new(Face, 34)]),
        new("Lower Shark Teeth", -0.03f, 0.03f, [new(Face, 35), new(Face, 36)]),
        new("Upper Left Incisor", -0.05f, 0.05f, [new(Face, 37)]),
        new("Upper Right Incisor", -0.05f, 0.05f, [new(Face, 38)]),
        new("Lower Left Incisor", -0.05f, 0.05f, [new(Face, 39)]),
        new("Lower Right Incisor", -0.05f, 0.05f, [new(Face, 40)]),
        new("Upper Left Canine", -0.05f, 0.05f, [new(Face, 41)]),
        new("Upper Right Canine", -0.05f, 0.05f, [new(Face, 42)]),
        new("Lower Left Canine", -0.05f, 0.05f, [new(Face, 43)]),
        new("Lower Right Canine", -0.05f, 0.05f, [new(Face, 44)]),
        new("*Body Thickness", -0.9f, 1.0f, [new(Skeleton, 2)]),
        new("*Total Body Height", -0.9f, 1.0f, [new(Skeleton, 0)]),
        new("*Total Body Width", -0.9f, 1.0f, [new(Skeleton, 1)]),
        new("*Bottom Width", 0.5f, 1.5f, [new(Skeleton, 7)]),
        new("*Bottom Thickness", 0.5f, 1.5f, [new(Skeleton, 8)]),
        new("*Thighs Width", -0.5f, 0.5f, [new(Skeleton, 19), new(Skeleton, 20)]),
        new("*Hand Length", -0.4f, 0.2f, [new(Skeleton, 5), new(Skeleton, 6), new(Skeleton, 13), new(Skeleton, 14)]),
        new("*Foot Length", -0.15f, 0.2f, [new(Skeleton, 15), new(Skeleton, 16)]),
        new("*Foot Width", -0.2f, 0.2f, [new(Skeleton, 17), new(Skeleton, 18)]),
    ];
}
