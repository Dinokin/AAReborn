using AAReborn.Characters.Appearance;
using static AAReborn.Characters.Appearance.AauModelGroup;

namespace AAReborn.Ui.Creator;

internal sealed record AauSliderControl(string Label, float Minimum, float Maximum, AauSliderId[] Ids)
{
    internal float Neutral => CardModelOverrides.SliderNeutral(Ids[0]);

    internal float ReadAmount(ReadOnlySpan<AauSliderValue> records)
    {
        float amount = Neutral;

        foreach (AauSliderId id in Ids)
        {
            foreach (AauSliderValue record in records)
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
        new("Body Size", -0.9f, 1.0f, [new AauSliderId(Skeleton, 55)]),
        new("Chest Size", -0.6f, 0.6f, [new AauSliderId(Body, 14), new AauSliderId(Skeleton, 42), new AauSliderId(Skeleton, 43), new AauSliderId(Skeleton, 44), new AauSliderId(Skirt, 1)]),
        new("Chest Width", -0.6f, 0.6f, [new AauSliderId(Body, 39), new AauSliderId(Skeleton, 68), new AauSliderId(Skeleton, 69), new AauSliderId(Skirt, 39)]),
        new("Chest Thickness", -0.6f, 0.6f, [new AauSliderId(Body, 40), new AauSliderId(Skeleton, 70), new AauSliderId(Skeleton, 71), new AauSliderId(Skeleton, 72), new AauSliderId(Skirt, 40)]),
        new("Chest Height", -1f, 1f, [new AauSliderId(Body, 20), new AauSliderId(Skirt, 6)]),
        new("Neck Thickness", -0.5f, 0.5f, [new AauSliderId(Body, 2), new AauSliderId(Body, 3), new AauSliderId(Skirt, 24), new AauSliderId(Skirt, 25)]),
        new("Neck Height", -1f, 1f, [new AauSliderId(Skeleton, 66), new AauSliderId(Skeleton, 67)]),
        new("Shoulders Width", -0.5f, 0.5f, [new AauSliderId(Skeleton, 36), new AauSliderId(Skeleton, 37)]),
        new("Shoulders Size", -0.5f, 0.5f, [new AauSliderId(Skeleton, 21), new AauSliderId(Skeleton, 22)]),
        new("Shoulders Height", -0.5f, 0.5f, [new AauSliderId(Skeleton, 23), new AauSliderId(Skeleton, 24)]),
        new("Arms Size", -0.4f, 0.3f, [new AauSliderId(Skeleton, 40), new AauSliderId(Skeleton, 41)]),
        new("Arms Distance", -0.4f, 0.3f, [new AauSliderId(Skeleton, 38), new AauSliderId(Skeleton, 39)]),
        new("Arms Thickness", -0.5f, 0.5f,
        [
            new AauSliderId(Body, 4),
            new AauSliderId(Body, 5),
            new AauSliderId(Body, 6),
            new AauSliderId(Body, 7),
            new AauSliderId(Body, 8),
            new AauSliderId(Body, 9),
            new AauSliderId(Body, 10),
            new AauSliderId(Body, 11),
            new AauSliderId(Body, 12),
            new AauSliderId(Body, 13),
            new AauSliderId(Skirt, 14),
            new AauSliderId(Skirt, 15),
            new AauSliderId(Skirt, 16),
            new AauSliderId(Skirt, 17),
            new AauSliderId(Skirt, 18),
            new AauSliderId(Skirt, 19),
            new AauSliderId(Skirt, 20),
            new AauSliderId(Skirt, 21),
            new AauSliderId(Skirt, 32),
            new AauSliderId(Skirt, 33)
        ]),
        new("Upper Arm Thickness", -0.5f, 0.5f, [new AauSliderId(Body, 41), new AauSliderId(Body, 42), new AauSliderId(Body, 43), new AauSliderId(Body, 44), new AauSliderId(Body, 45), new AauSliderId(Body, 46), new AauSliderId(Skirt, 41), new AauSliderId(Skirt, 42), new AauSliderId(Skirt, 43), new AauSliderId(Skirt, 44), new AauSliderId(Skirt, 45), new AauSliderId(Skirt, 46)]),
        new("Under Arm Thickness", -0.5f, 0.5f, [new AauSliderId(Body, 47), new AauSliderId(Body, 48), new AauSliderId(Body, 49), new AauSliderId(Body, 50), new AauSliderId(Skirt, 47), new AauSliderId(Skirt, 48), new AauSliderId(Skirt, 49), new AauSliderId(Skirt, 50)]),
        new("Breasts Width", -1f, 1f, [new AauSliderId(Body, 30), new AauSliderId(Body, 31), new AauSliderId(Body, 32), new AauSliderId(Body, 33), new AauSliderId(Skirt, 28), new AauSliderId(Skirt, 29), new AauSliderId(Skirt, 30), new AauSliderId(Skirt, 31)]),
        new("Breasts Fullness", 0f, 1f, [new AauSliderId(Skeleton, 56), new AauSliderId(Skeleton, 57), new AauSliderId(Body, 34), new AauSliderId(Body, 35), new AauSliderId(Skirt, 34), new AauSliderId(Skirt, 35), new AauSliderId(Skirt, 36), new AauSliderId(Skirt, 37)]),
        new("Breasts Size", 0f, 2f, [new AauSliderId(Skeleton, 75), new AauSliderId(Skeleton, 76), new AauSliderId(Skeleton, 77), new AauSliderId(Skeleton, 78)]),
        new("Breasts Pushup", -1f, 1f, [new AauSliderId(Skeleton, 64), new AauSliderId(Skeleton, 65)]),
        new("Breasts Distance", -1f, 1f, [new AauSliderId(Skeleton, 81), new AauSliderId(Skeleton, 82)]),
        new("Breast Perkiness", -1f, 1f, [new AauSliderId(Skeleton, 79), new AauSliderId(Skeleton, 80)]),
        new("Nipple Size", -0.2f, 1f, [new AauSliderId(Body, 37), new AauSliderId(Body, 38), new AauSliderId(Skirt, 64), new AauSliderId(Skirt, 65)]),
        new("Waist Thickness", -1f, 1f, [new AauSliderId(Body, 26), new AauSliderId(Body, 27), new AauSliderId(Skirt, 12), new AauSliderId(Skirt, 13), new AauSliderId(Legs, 11), new AauSliderId(Legs, 12)]),
        new("Waist Height", -1f, 1f, [new AauSliderId(Body, 22), new AauSliderId(Skirt, 8), new AauSliderId(Legs, 13)]),
        new("Waist Position", -1f, 1f, [new AauSliderId(Body, 23), new AauSliderId(Skirt, 9), new AauSliderId(Legs, 14)]),
        new("Hip Size", -0.6f, 0.6f, [new AauSliderId(Body, 15), new AauSliderId(Skirt, 0), new AauSliderId(Legs, 10), new AauSliderId(Skeleton, 45), new AauSliderId(Skeleton, 46), new AauSliderId(Skeleton, 47)]),
        new("Hip Height", -1f, 1f, [new AauSliderId(Body, 21), new AauSliderId(Skirt, 7), new AauSliderId(Legs, 16)]),
        new("Hip Width", -0.5f, 0.5f, [new AauSliderId(Body, 0), new AauSliderId(Skirt, 26), new AauSliderId(Legs, 8)]),
        new("Hip Thickness", -0.5f, 0.5f, [new AauSliderId(Body, 1), new AauSliderId(Skirt, 27), new AauSliderId(Legs, 9)]),
        new("Hip Depth Correction", -0.5f, 0.5f, [new AauSliderId(Body, 36), new AauSliderId(Skirt, 38), new AauSliderId(Legs, 15)]),
        new("Butt Size", -0.5f, 1.0f, [new AauSliderId(Body, 51), new AauSliderId(Skirt, 51), new AauSliderId(Legs, 17), new AauSliderId(Skeleton, 73), new AauSliderId(Skeleton, 74)]),
        new("Ass Cheeks Width", -0.5f, 0.5f, [new AauSliderId(Skeleton, 9), new AauSliderId(Skeleton, 10)]),
        new("Ass Cheeks Thickness", -0.5f, 0.5f, [new AauSliderId(Skeleton, 11), new AauSliderId(Skeleton, 12)]),
        new("Legs Distance", -0.5f, 0.5f, [new AauSliderId(Skeleton, 48), new AauSliderId(Skeleton, 49), new AauSliderId(Skeleton, 50), new AauSliderId(Skeleton, 51), new AauSliderId(Skeleton, 52), new AauSliderId(Skeleton, 53)]),
        new("Leg Depth Correction", -0.5f, 0.5f, [new AauSliderId(Skeleton, 58), new AauSliderId(Skeleton, 59), new AauSliderId(Skeleton, 60), new AauSliderId(Skeleton, 61), new AauSliderId(Skeleton, 62), new AauSliderId(Skeleton, 63)]),
        new("Upper Thigh Size", -1.0f, 1.0f, [new AauSliderId(Body, 16), new AauSliderId(Body, 18), new AauSliderId(Legs, 2), new AauSliderId(Legs, 3), new AauSliderId(Skirt, 2), new AauSliderId(Skirt, 4)]),
        new("Upper Thigh Width", -1.0f, 1.0f, [new AauSliderId(Body, 52), new AauSliderId(Body, 53), new AauSliderId(Legs, 18), new AauSliderId(Legs, 19), new AauSliderId(Skirt, 52), new AauSliderId(Skirt, 53)]),
        new("Upper Thigh Thick", -1.0f, 1.0f, [new AauSliderId(Body, 54), new AauSliderId(Body, 55), new AauSliderId(Legs, 20), new AauSliderId(Legs, 21), new AauSliderId(Skirt, 54), new AauSliderId(Skirt, 55)]),
        new("Lower Thigh Size", -1.0f, 1.0f, [new AauSliderId(Body, 17), new AauSliderId(Body, 19), new AauSliderId(Legs, 0), new AauSliderId(Legs, 1), new AauSliderId(Skirt, 3), new AauSliderId(Skirt, 5)]),
        new("Lower Thigh Width", -1.0f, 1.0f, [new AauSliderId(Body, 56), new AauSliderId(Body, 57), new AauSliderId(Legs, 22), new AauSliderId(Legs, 23), new AauSliderId(Skirt, 56), new AauSliderId(Skirt, 57)]),
        new("Lower Thigh Thick", -1.0f, 1.0f, [new AauSliderId(Body, 58), new AauSliderId(Body, 59), new AauSliderId(Legs, 24), new AauSliderId(Legs, 25), new AauSliderId(Skirt, 58), new AauSliderId(Skirt, 59)]),
        new("Zetthigh Ryouiki", -3.0f, 3.0f, [new AauSliderId(Legs, 6), new AauSliderId(Legs, 7), new AauSliderId(Body, 24), new AauSliderId(Body, 25), new AauSliderId(Skirt, 10), new AauSliderId(Skirt, 11)]),
        new("Calves Size", -0.5f, 0.5f, [new AauSliderId(Legs, 4), new AauSliderId(Legs, 5), new AauSliderId(Skirt, 22), new AauSliderId(Skirt, 23), new AauSliderId(Body, 64), new AauSliderId(Body, 65)]),
        new("Calves Width", -0.5f, 0.5f, [new AauSliderId(Legs, 26), new AauSliderId(Legs, 27), new AauSliderId(Skirt, 60), new AauSliderId(Skirt, 61), new AauSliderId(Body, 60), new AauSliderId(Body, 61)]),
        new("Calves Thickness", -0.5f, 0.5f, [new AauSliderId(Legs, 28), new AauSliderId(Legs, 29), new AauSliderId(Skirt, 62), new AauSliderId(Skirt, 63), new AauSliderId(Body, 62), new AauSliderId(Body, 63)]),
        new("Head Size", 0f, 3f, [new AauSliderId(Skeleton, 54)]),
        new("Hair Size", -1f, 1f, [new AauSliderId(FrontHair, 0), new AauSliderId(FrontHair, 1), new AauSliderId(FrontHair, 6), new AauSliderId(SideHair, 0), new AauSliderId(SideHair, 1), new AauSliderId(BackHair, 0), new AauSliderId(BackHair, 1), new AauSliderId(BackHair, 2), new AauSliderId(ExtraHair, 0), new AauSliderId(ExtraHair, 1)]),
        new("Hair Width", -1f, 1f, [new AauSliderId(FrontHair, 4), new AauSliderId(FrontHair, 5), new AauSliderId(FrontHair, 8), new AauSliderId(SideHair, 4), new AauSliderId(SideHair, 5), new AauSliderId(BackHair, 6), new AauSliderId(BackHair, 7), new AauSliderId(BackHair, 8), new AauSliderId(ExtraHair, 4), new AauSliderId(ExtraHair, 5)]),
        new("Hair Height", -2f, 2f, [new AauSliderId(FrontHair, 2), new AauSliderId(FrontHair, 3), new AauSliderId(FrontHair, 7), new AauSliderId(SideHair, 2), new AauSliderId(SideHair, 3), new AauSliderId(BackHair, 3), new AauSliderId(BackHair, 4), new AauSliderId(BackHair, 5), new AauSliderId(ExtraHair, 2), new AauSliderId(ExtraHair, 3)]),
        new("Eyebrow Height", -0.1f, 0.1f, [new AauSliderId(Face, 3), new AauSliderId(Face, 4)]),
        new("Eyebrow Depth", -0.1f, 0.1f, [new AauSliderId(Face, 62), new AauSliderId(Face, 63)]),
        new("Eyebrow Rotation", -1.0f, 1.0f, [new AauSliderId(Face, 64), new AauSliderId(Face, 65)]),
        new("Eyebrow Spacing", -0.1f, 0.2f, [new AauSliderId(Face, 76), new AauSliderId(Face, 77)]),
        new("Eye Depth", -0.1f, 0.1f, [new AauSliderId(Face, 5)]),
        new("Iris Horizontal", -0.1f, 0.1f, [new AauSliderId(Face, 67), new AauSliderId(Face, 68), new AauSliderId(Face, 69), new AauSliderId(Face, 70)]),
        new("Iris Depth", -0.05f, 0.05f, [new AauSliderId(Face, 71), new AauSliderId(Face, 72), new AauSliderId(Face, 73), new AauSliderId(Face, 74)]),
        new("Ear Height", -0.5f, 0.5f, [new AauSliderId(Face, 1), new AauSliderId(Face, 60)]),
        new("Ear (Split) Spacing", -0.1f, 0.1f, [new AauSliderId(Face, 15), new AauSliderId(Face, 16), new AauSliderId(Face, 56), new AauSliderId(Face, 57)]),
        new("Ear (Split) Depth", -0.1f, 0.1f, [new AauSliderId(Face, 17), new AauSliderId(Face, 18), new AauSliderId(Face, 58), new AauSliderId(Face, 59)]),
        new("Ear (Split) Scale X", -0.3f, 0.3f, [new AauSliderId(Face, 6), new AauSliderId(Face, 7), new AauSliderId(Face, 50), new AauSliderId(Face, 51)]),
        new("Ear (Split) Scale Y", -0.3f, 0.3f, [new AauSliderId(Face, 8), new AauSliderId(Face, 9), new AauSliderId(Face, 52), new AauSliderId(Face, 53)]),
        new("Ear (Split) Scale Z", -0.3f, 0.3f, [new AauSliderId(Face, 13), new AauSliderId(Face, 14), new AauSliderId(Face, 54), new AauSliderId(Face, 55)]),
        new("Mouth Width", -0.9f, 0.5f, [new AauSliderId(Face, 0)]),
        new("Mouth Height", -0.05f, 0.05f, [new AauSliderId(Face, 2)]),
        new("Glasses vertical", -1.0f, 1.0f, [new AauSliderId(Face, 10)]),
        new("Glasses horizontal", -1.0f, 1.0f, [new AauSliderId(Face, 11)]),
        new("Glasses rotation", -1.0f, 1.0f, [new AauSliderId(Face, 12)]),
        new("Ball Size", 0.5f, 1.5f, [new AauSliderId(Skeleton, 29)]),
        new("Strapon/Dick Length", -0.5f, 0.5f, [new AauSliderId(Skeleton, 30), new AauSliderId(Skeleton, 31)]),
        new("Strapon/Dick Girth", 0.5f, 1.5f, [new AauSliderId(Skeleton, 32), new AauSliderId(Skeleton, 33)]),
        new("Glans Size", 0.5f, 1.5f, [new AauSliderId(Skeleton, 34), new AauSliderId(Skeleton, 35)]),
        new("Face Width", -0.1f, 0.1f, [new AauSliderId(Face, 75)]),
        new("Nose Tilt", -0.05f, 0.05f, [new AauSliderId(Face, 19)]),
        new("Nose Width", -0.2f, 0.2f, [new AauSliderId(Face, 20)]),
        new("Nose Height", -0.05f, 0.05f, [new AauSliderId(Face, 21)]),
        new("Nose Length", -0.05f, 0.05f, [new AauSliderId(Face, 22)]),
        new("Nose Bridge Height", -0.05f, 0.05f, [new AauSliderId(Face, 61)]),
        new("Nose Bridge Depth", -0.05f, 0.05f, [new AauSliderId(Face, 23)]),
        new("Chin Height", -0.20f, 0.05f, [new AauSliderId(Face, 24)]),
        new("Chin Depth", -0.1f, 0.1f, [new AauSliderId(Face, 25)]),
        new("Chin Width", -1f, 0f, [new AauSliderId(Face, 49)]),
        new("Jaw Width", -0.1f, 0.1f, [new AauSliderId(Face, 26)]),
        new("Jaw Shape 1", -0.05f, 0.3f, [new AauSliderId(Face, 27)]),
        new("Jaw Shape 2", -0.1f, 0f, [new AauSliderId(Face, 28)]),
        new("Cheek Height", -0.1f, 0.1f, [new AauSliderId(Face, 29)]),
        new("Cheek Depth", -0.1f, 0.1f, [new AauSliderId(Face, 30)]),
        new("Cheek Width", -0.1f, 0.1f, [new AauSliderId(Face, 31)]),
        new("Face Bottom Position?", -0.3f, 0f, [new AauSliderId(Face, 32)]),
        new("Teeth Clipping", -0.05f, 0.05f, [new AauSliderId(Face, 66)]),
        new("Upper Shark Teeth", -0.03f, 0.03f, [new AauSliderId(Face, 33), new AauSliderId(Face, 34)]),
        new("Lower Shark Teeth", -0.03f, 0.03f, [new AauSliderId(Face, 35), new AauSliderId(Face, 36)]),
        new("Upper Left Incisor", -0.05f, 0.05f, [new AauSliderId(Face, 37)]),
        new("Upper Right Incisor", -0.05f, 0.05f, [new AauSliderId(Face, 38)]),
        new("Lower Left Incisor", -0.05f, 0.05f, [new AauSliderId(Face, 39)]),
        new("Lower Right Incisor", -0.05f, 0.05f, [new AauSliderId(Face, 40)]),
        new("Upper Left Canine", -0.05f, 0.05f, [new AauSliderId(Face, 41)]),
        new("Upper Right Canine", -0.05f, 0.05f, [new AauSliderId(Face, 42)]),
        new("Lower Left Canine", -0.05f, 0.05f, [new AauSliderId(Face, 43)]),
        new("Lower Right Canine", -0.05f, 0.05f, [new AauSliderId(Face, 44)]),
        new("*Body Thickness", -0.9f, 1.0f, [new AauSliderId(Skeleton, 2)]),
        new("*Total Body Height", -0.9f, 1.0f, [new AauSliderId(Skeleton, 0)]),
        new("*Total Body Width", -0.9f, 1.0f, [new AauSliderId(Skeleton, 1)]),
        new("*Bottom Width", 0.5f, 1.5f, [new AauSliderId(Skeleton, 7)]),
        new("*Bottom Thickness", 0.5f, 1.5f, [new AauSliderId(Skeleton, 8)]),
        new("*Thighs Width", -0.5f, 0.5f, [new AauSliderId(Skeleton, 19), new AauSliderId(Skeleton, 20)]),
        new("*Hand Length", -0.4f, 0.2f, [new AauSliderId(Skeleton, 5), new AauSliderId(Skeleton, 6), new AauSliderId(Skeleton, 13), new AauSliderId(Skeleton, 14)]),
        new("*Foot Length", -0.15f, 0.2f, [new AauSliderId(Skeleton, 15), new AauSliderId(Skeleton, 16)]),
        new("*Foot Width", -0.2f, 0.2f, [new AauSliderId(Skeleton, 17), new AauSliderId(Skeleton, 18)])
    ];
}