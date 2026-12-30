using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using static AAReborn.Characters.Appearance.AauModelGroup;

namespace AAReborn.Characters.Creator;

internal enum AauSliderCategory
{
    Body,
    Face,
    Hair
}

internal sealed record AauSliderDefinition(string Label, float Minimum, float Maximum, AauSliderId[] Ids)
{
    internal required AauSliderCategory Category { get; init; }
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
    internal static readonly AauSliderDefinition[] Definitions =
    [
        new("Body Size", -0.9f, 1.0f, [new AauSliderId(Skeleton, 55)])
        {
            Category = AauSliderCategory.Body
        },
        new("Chest Size", -0.6f, 0.6f, [
            new AauSliderId(Body, 14),
            new AauSliderId(Skeleton, 42),
            new AauSliderId(Skeleton, 43),
            new AauSliderId(Skeleton, 44),
            new AauSliderId(Skirt, 1)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Chest Width", -0.6f, 0.6f, [
            new AauSliderId(Body, 39),
            new AauSliderId(Skeleton, 68),
            new AauSliderId(Skeleton, 69),
            new AauSliderId(Skirt, 39)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Chest Thickness", -0.6f, 0.6f, [
            new AauSliderId(Body, 40),
            new AauSliderId(Skeleton, 70),
            new AauSliderId(Skeleton, 71),
            new AauSliderId(Skeleton, 72),
            new AauSliderId(Skirt, 40)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Chest Height", -1f, 1f, [
            new AauSliderId(Body, 20),
            new AauSliderId(Skirt, 6)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Neck Thickness", -0.5f, 0.5f, [
            new AauSliderId(Body, 2),
            new AauSliderId(Body, 3),
            new AauSliderId(Skirt, 24),
            new AauSliderId(Skirt, 25)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Neck Height", -1f, 1f, [
            new AauSliderId(Skeleton, 66),
            new AauSliderId(Skeleton, 67)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Shoulders Width", -0.5f, 0.5f, [
            new AauSliderId(Skeleton, 36),
            new AauSliderId(Skeleton, 37)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Shoulders Size", -0.5f, 0.5f, [
            new AauSliderId(Skeleton, 21),
            new AauSliderId(Skeleton, 22)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Shoulders Height", -0.5f, 0.5f, [
            new AauSliderId(Skeleton, 23),
            new AauSliderId(Skeleton, 24)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Arms Size", -0.4f, 0.3f, [
            new AauSliderId(Skeleton, 40),
            new AauSliderId(Skeleton, 41)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Arms Distance", -0.4f, 0.3f, [
            new AauSliderId(Skeleton, 38),
            new AauSliderId(Skeleton, 39)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Arms Thickness", -0.5f, 0.5f, [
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
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Upper Arm Thickness", -0.5f, 0.5f, [
            new AauSliderId(Body, 41),
            new AauSliderId(Body, 42),
            new AauSliderId(Body, 43),
            new AauSliderId(Body, 44),
            new AauSliderId(Body, 45),
            new AauSliderId(Body, 46),
            new AauSliderId(Skirt, 41),
            new AauSliderId(Skirt, 42),
            new AauSliderId(Skirt, 43),
            new AauSliderId(Skirt, 44),
            new AauSliderId(Skirt, 45),
            new AauSliderId(Skirt, 46)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Under Arm Thickness", -0.5f, 0.5f, [
            new AauSliderId(Body, 47),
            new AauSliderId(Body, 48),
            new AauSliderId(Body, 49),
            new AauSliderId(Body, 50),
            new AauSliderId(Skirt, 47),
            new AauSliderId(Skirt, 48),
            new AauSliderId(Skirt, 49),
            new AauSliderId(Skirt, 50)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Breasts Width", -1f, 1f, [
            new AauSliderId(Body, 30),
            new AauSliderId(Body, 31),
            new AauSliderId(Body, 32),
            new AauSliderId(Body, 33),
            new AauSliderId(Skirt, 28),
            new AauSliderId(Skirt, 29),
            new AauSliderId(Skirt, 30),
            new AauSliderId(Skirt, 31)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Breasts Fullness", 0f, 1f, [
            new AauSliderId(Skeleton, 56),
            new AauSliderId(Skeleton, 57),
            new AauSliderId(Body, 34),
            new AauSliderId(Body, 35),
            new AauSliderId(Skirt, 34),
            new AauSliderId(Skirt, 35),
            new AauSliderId(Skirt, 36),
            new AauSliderId(Skirt, 37)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Breasts Size", 0f, 2f, [
            new AauSliderId(Skeleton, 75),
            new AauSliderId(Skeleton, 76),
            new AauSliderId(Skeleton, 77),
            new AauSliderId(Skeleton, 78)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Breasts Pushup", -1f, 1f, [
            new AauSliderId(Skeleton, 64),
            new AauSliderId(Skeleton, 65)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Breasts Distance", -1f, 1f, [
            new AauSliderId(Skeleton, 81),
            new AauSliderId(Skeleton, 82)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Breast Perkiness", -1f, 1f, [
            new AauSliderId(Skeleton, 79),
            new AauSliderId(Skeleton, 80)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Nipple Size", -0.2f, 1f, [
            new AauSliderId(Body, 37),
            new AauSliderId(Body, 38),
            new AauSliderId(Skirt, 64),
            new AauSliderId(Skirt, 65)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Waist Thickness", -1f, 1f, [
            new AauSliderId(Body, 26),
            new AauSliderId(Body, 27),
            new AauSliderId(Skirt, 12),
            new AauSliderId(Skirt, 13),
            new AauSliderId(Legs, 11),
            new AauSliderId(Legs, 12)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Waist Height", -1f, 1f, [
            new AauSliderId(Body, 22),
            new AauSliderId(Skirt, 8),
            new AauSliderId(Legs, 13)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Waist Position", -1f, 1f, [
            new AauSliderId(Body, 23),
            new AauSliderId(Skirt, 9),
            new AauSliderId(Legs, 14)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Hip Size", -0.6f, 0.6f, [
            new AauSliderId(Body, 15),
            new AauSliderId(Skirt, 0),
            new AauSliderId(Legs, 10),
            new AauSliderId(Skeleton, 45),
            new AauSliderId(Skeleton, 46),
            new AauSliderId(Skeleton, 47)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Hip Height", -1f, 1f, [
            new AauSliderId(Body, 21),
            new AauSliderId(Skirt, 7),
            new AauSliderId(Legs, 16)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Hip Width", -0.5f, 0.5f, [
            new AauSliderId(Body, 0),
            new AauSliderId(Skirt, 26),
            new AauSliderId(Legs, 8)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Hip Thickness", -0.5f, 0.5f, [
            new AauSliderId(Body, 1),
            new AauSliderId(Skirt, 27),
            new AauSliderId(Legs, 9)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Hip Depth Correction", -0.5f, 0.5f, [
            new AauSliderId(Body, 36),
            new AauSliderId(Skirt, 38),
            new AauSliderId(Legs, 15)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Butt Size", -0.5f, 1.0f, [
            new AauSliderId(Body, 51),
            new AauSliderId(Skirt, 51),
            new AauSliderId(Legs, 17),
            new AauSliderId(Skeleton, 73),
            new AauSliderId(Skeleton, 74)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Ass Cheeks Width", -0.5f, 0.5f, [
            new AauSliderId(Skeleton, 9),
            new AauSliderId(Skeleton, 10)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Ass Cheeks Thickness", -0.5f, 0.5f, [
            new AauSliderId(Skeleton, 11),
            new AauSliderId(Skeleton, 12)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Legs Distance", -0.5f, 0.5f, [
            new AauSliderId(Skeleton, 48),
            new AauSliderId(Skeleton, 49),
            new AauSliderId(Skeleton, 50),
            new AauSliderId(Skeleton, 51),
            new AauSliderId(Skeleton, 52),
            new AauSliderId(Skeleton, 53)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Leg Depth Correction", -0.5f, 0.5f, [
            new AauSliderId(Skeleton, 58),
            new AauSliderId(Skeleton, 59),
            new AauSliderId(Skeleton, 60),
            new AauSliderId(Skeleton, 61),
            new AauSliderId(Skeleton, 62),
            new AauSliderId(Skeleton, 63)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Upper Thigh Size", -1.0f, 1.0f, [
            new AauSliderId(Body, 16),
            new AauSliderId(Body, 18),
            new AauSliderId(Legs, 2),
            new AauSliderId(Legs, 3),
            new AauSliderId(Skirt, 2),
            new AauSliderId(Skirt, 4)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Upper Thigh Width", -1.0f, 1.0f, [
            new AauSliderId(Body, 52),
            new AauSliderId(Body, 53),
            new AauSliderId(Legs, 18),
            new AauSliderId(Legs, 19),
            new AauSliderId(Skirt, 52),
            new AauSliderId(Skirt, 53)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Upper Thigh Thick", -1.0f, 1.0f, [
            new AauSliderId(Body, 54),
            new AauSliderId(Body, 55),
            new AauSliderId(Legs, 20),
            new AauSliderId(Legs, 21),
            new AauSliderId(Skirt, 54),
            new AauSliderId(Skirt, 55)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Lower Thigh Size", -1.0f, 1.0f, [
            new AauSliderId(Body, 17),
            new AauSliderId(Body, 19),
            new AauSliderId(Legs, 0),
            new AauSliderId(Legs, 1),
            new AauSliderId(Skirt, 3),
            new AauSliderId(Skirt, 5)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Lower Thigh Width", -1.0f, 1.0f, [
            new AauSliderId(Body, 56),
            new AauSliderId(Body, 57),
            new AauSliderId(Legs, 22),
            new AauSliderId(Legs, 23),
            new AauSliderId(Skirt, 56),
            new AauSliderId(Skirt, 57)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Lower Thigh Thick", -1.0f, 1.0f, [
            new AauSliderId(Body, 58),
            new AauSliderId(Body, 59),
            new AauSliderId(Legs, 24),
            new AauSliderId(Legs, 25),
            new AauSliderId(Skirt, 58),
            new AauSliderId(Skirt, 59)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Zetthigh Ryouiki", -3.0f, 3.0f, [
            new AauSliderId(Legs, 6),
            new AauSliderId(Legs, 7),
            new AauSliderId(Body, 24),
            new AauSliderId(Body, 25),
            new AauSliderId(Skirt, 10),
            new AauSliderId(Skirt, 11)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Calves Size", -0.5f, 0.5f, [
            new AauSliderId(Legs, 4),
            new AauSliderId(Legs, 5),
            new AauSliderId(Skirt, 22),
            new AauSliderId(Skirt, 23),
            new AauSliderId(Body, 64),
            new AauSliderId(Body, 65)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Calves Width", -0.5f, 0.5f, [
            new AauSliderId(Legs, 26),
            new AauSliderId(Legs, 27),
            new AauSliderId(Skirt, 60),
            new AauSliderId(Skirt, 61),
            new AauSliderId(Body, 60),
            new AauSliderId(Body, 61)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Calves Thickness", -0.5f, 0.5f, [
            new AauSliderId(Legs, 28),
            new AauSliderId(Legs, 29),
            new AauSliderId(Skirt, 62),
            new AauSliderId(Skirt, 63),
            new AauSliderId(Body, 62),
            new AauSliderId(Body, 63)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Head Size", 0f, 3f, [new AauSliderId(Skeleton, 54)])
        {
            Category = AauSliderCategory.Face
        },
        new("Hair Size", -1f, 1f, [
            new AauSliderId(FrontHair, 0),
            new AauSliderId(FrontHair, 1),
            new AauSliderId(FrontHair, 6),
            new AauSliderId(SideHair, 0),
            new AauSliderId(SideHair, 1),
            new AauSliderId(BackHair, 0),
            new AauSliderId(BackHair, 1),
            new AauSliderId(BackHair, 2),
            new AauSliderId(ExtraHair, 0),
            new AauSliderId(ExtraHair, 1)
        ])
        {
            Category = AauSliderCategory.Hair
        },
        new("Hair Width", -1f, 1f, [
            new AauSliderId(FrontHair, 4),
            new AauSliderId(FrontHair, 5),
            new AauSliderId(FrontHair, 8),
            new AauSliderId(SideHair, 4),
            new AauSliderId(SideHair, 5),
            new AauSliderId(BackHair, 6),
            new AauSliderId(BackHair, 7),
            new AauSliderId(BackHair, 8),
            new AauSliderId(ExtraHair, 4),
            new AauSliderId(ExtraHair, 5)
        ])
        {
            Category = AauSliderCategory.Hair
        },
        new("Hair Height", -2f, 2f, [
            new AauSliderId(FrontHair, 2),
            new AauSliderId(FrontHair, 3),
            new AauSliderId(FrontHair, 7),
            new AauSliderId(SideHair, 2),
            new AauSliderId(SideHair, 3),
            new AauSliderId(BackHair, 3),
            new AauSliderId(BackHair, 4),
            new AauSliderId(BackHair, 5),
            new AauSliderId(ExtraHair, 2),
            new AauSliderId(ExtraHair, 3)
        ])
        {
            Category = AauSliderCategory.Hair
        },
        new("Eyebrow Height", -0.1f, 0.1f, [
            new AauSliderId(Face, 3),
            new AauSliderId(Face, 4)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Eyebrow Depth", -0.1f, 0.1f, [
            new AauSliderId(Face, 62),
            new AauSliderId(Face, 63)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Eyebrow Rotation", -1.0f, 1.0f, [
            new AauSliderId(Face, 64),
            new AauSliderId(Face, 65)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Eyebrow Spacing", -0.1f, 0.2f, [
            new AauSliderId(Face, 76),
            new AauSliderId(Face, 77)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Eye Depth", -0.1f, 0.1f, [new AauSliderId(Face, 5)])
        {
            Category = AauSliderCategory.Face
        },
        new("Iris Horizontal", -0.1f, 0.1f, [
            new AauSliderId(Face, 67),
            new AauSliderId(Face, 68),
            new AauSliderId(Face, 69),
            new AauSliderId(Face, 70)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Iris Depth", -0.05f, 0.05f, [
            new AauSliderId(Face, 71),
            new AauSliderId(Face, 72),
            new AauSliderId(Face, 73),
            new AauSliderId(Face, 74)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Ear Height", -0.5f, 0.5f, [
            new AauSliderId(Face, 1),
            new AauSliderId(Face, 60)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Ear (Split) Spacing", -0.1f, 0.1f, [
            new AauSliderId(Face, 15),
            new AauSliderId(Face, 16),
            new AauSliderId(Face, 56),
            new AauSliderId(Face, 57)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Ear (Split) Depth", -0.1f, 0.1f, [
            new AauSliderId(Face, 17),
            new AauSliderId(Face, 18),
            new AauSliderId(Face, 58),
            new AauSliderId(Face, 59)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Ear (Split) Scale X", -0.3f, 0.3f, [
            new AauSliderId(Face, 6),
            new AauSliderId(Face, 7),
            new AauSliderId(Face, 50),
            new AauSliderId(Face, 51)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Ear (Split) Scale Y", -0.3f, 0.3f, [
            new AauSliderId(Face, 8),
            new AauSliderId(Face, 9),
            new AauSliderId(Face, 52),
            new AauSliderId(Face, 53)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Ear (Split) Scale Z", -0.3f, 0.3f, [
            new AauSliderId(Face, 13),
            new AauSliderId(Face, 14),
            new AauSliderId(Face, 54),
            new AauSliderId(Face, 55)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Mouth Width", -0.9f, 0.5f, [new AauSliderId(Face, 0)])
        {
            Category = AauSliderCategory.Face
        },
        new("Mouth Height", -0.05f, 0.05f, [new AauSliderId(Face, 2)])
        {
            Category = AauSliderCategory.Face
        },
        new("Glasses vertical", -1.0f, 1.0f, [new AauSliderId(Face, 10)])
        {
            Category = AauSliderCategory.Face
        },
        new("Glasses horizontal", -1.0f, 1.0f, [new AauSliderId(Face, 11)])
        {
            Category = AauSliderCategory.Face
        },
        new("Glasses rotation", -1.0f, 1.0f, [new AauSliderId(Face, 12)])
        {
            Category = AauSliderCategory.Face
        },
        new("Ball Size", 0.5f, 1.5f, [new AauSliderId(Skeleton, 29)])
        {
            Category = AauSliderCategory.Body
        },
        new("Strapon/Dick Length", -0.5f, 0.5f, [
            new AauSliderId(Skeleton, 30),
            new AauSliderId(Skeleton, 31)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Strapon/Dick Girth", 0.5f, 1.5f, [
            new AauSliderId(Skeleton, 32),
            new AauSliderId(Skeleton, 33)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Glans Size", 0.5f, 1.5f, [
            new AauSliderId(Skeleton, 34),
            new AauSliderId(Skeleton, 35)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("Face Width", -0.1f, 0.1f, [new AauSliderId(Face, 75)])
        {
            Category = AauSliderCategory.Face
        },
        new("Nose Tilt", -0.05f, 0.05f, [new AauSliderId(Face, 19)])
        {
            Category = AauSliderCategory.Face
        },
        new("Nose Width", -0.2f, 0.2f, [new AauSliderId(Face, 20)])
        {
            Category = AauSliderCategory.Face
        },
        new("Nose Height", -0.05f, 0.05f, [new AauSliderId(Face, 21)])
        {
            Category = AauSliderCategory.Face
        },
        new("Nose Length", -0.05f, 0.05f, [new AauSliderId(Face, 22)])
        {
            Category = AauSliderCategory.Face
        },
        new("Nose Bridge Height", -0.05f, 0.05f, [new AauSliderId(Face, 61)])
        {
            Category = AauSliderCategory.Face
        },
        new("Nose Bridge Depth", -0.05f, 0.05f, [new AauSliderId(Face, 23)])
        {
            Category = AauSliderCategory.Face
        },
        new("Chin Height", -0.20f, 0.05f, [new AauSliderId(Face, 24)])
        {
            Category = AauSliderCategory.Face
        },
        new("Chin Depth", -0.1f, 0.1f, [new AauSliderId(Face, 25)])
        {
            Category = AauSliderCategory.Face
        },
        new("Chin Width", -1f, 0f, [new AauSliderId(Face, 49)])
        {
            Category = AauSliderCategory.Face
        },
        new("Jaw Width", -0.1f, 0.1f, [new AauSliderId(Face, 26)])
        {
            Category = AauSliderCategory.Face
        },
        new("Jaw Shape 1", -0.05f, 0.3f, [new AauSliderId(Face, 27)])
        {
            Category = AauSliderCategory.Face
        },
        new("Jaw Shape 2", -0.1f, 0f, [new AauSliderId(Face, 28)])
        {
            Category = AauSliderCategory.Face
        },
        new("Cheek Height", -0.1f, 0.1f, [new AauSliderId(Face, 29)])
        {
            Category = AauSliderCategory.Face
        },
        new("Cheek Depth", -0.1f, 0.1f, [new AauSliderId(Face, 30)])
        {
            Category = AauSliderCategory.Face
        },
        new("Cheek Width", -0.1f, 0.1f, [new AauSliderId(Face, 31)])
        {
            Category = AauSliderCategory.Face
        },
        new("Face Bottom Position?", -0.3f, 0f, [new AauSliderId(Face, 32)])
        {
            Category = AauSliderCategory.Face
        },
        new("Teeth Clipping", -0.05f, 0.05f, [new AauSliderId(Face, 66)])
        {
            Category = AauSliderCategory.Face
        },
        new("Upper Shark Teeth", -0.03f, 0.03f, [
            new AauSliderId(Face, 33),
            new AauSliderId(Face, 34)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Lower Shark Teeth", -0.03f, 0.03f, [
            new AauSliderId(Face, 35),
            new AauSliderId(Face, 36)
        ])
        {
            Category = AauSliderCategory.Face
        },
        new("Upper Left Incisor", -0.05f, 0.05f, [new AauSliderId(Face, 37)])
        {
            Category = AauSliderCategory.Face
        },
        new("Upper Right Incisor", -0.05f, 0.05f, [new AauSliderId(Face, 38)])
        {
            Category = AauSliderCategory.Face
        },
        new("Lower Left Incisor", -0.05f, 0.05f, [new AauSliderId(Face, 39)])
        {
            Category = AauSliderCategory.Face
        },
        new("Lower Right Incisor", -0.05f, 0.05f, [new AauSliderId(Face, 40)])
        {
            Category = AauSliderCategory.Face
        },
        new("Upper Left Canine", -0.05f, 0.05f, [new AauSliderId(Face, 41)])
        {
            Category = AauSliderCategory.Face
        },
        new("Upper Right Canine", -0.05f, 0.05f, [new AauSliderId(Face, 42)])
        {
            Category = AauSliderCategory.Face
        },
        new("Lower Left Canine", -0.05f, 0.05f, [new AauSliderId(Face, 43)])
        {
            Category = AauSliderCategory.Face
        },
        new("Lower Right Canine", -0.05f, 0.05f, [new AauSliderId(Face, 44)])
        {
            Category = AauSliderCategory.Face
        },
        new("*Body Thickness", -0.9f, 1.0f, [new AauSliderId(Skeleton, 2)])
        {
            Category = AauSliderCategory.Body
        },
        new("*Total Body Height", -0.9f, 1.0f, [new AauSliderId(Skeleton, 0)])
        {
            Category = AauSliderCategory.Body
        },
        new("*Total Body Width", -0.9f, 1.0f, [new AauSliderId(Skeleton, 1)])
        {
            Category = AauSliderCategory.Body
        },
        new("*Bottom Width", 0.5f, 1.5f, [new AauSliderId(Skeleton, 7)])
        {
            Category = AauSliderCategory.Body
        },
        new("*Bottom Thickness", 0.5f, 1.5f, [new AauSliderId(Skeleton, 8)])
        {
            Category = AauSliderCategory.Body
        },
        new("*Thighs Width", -0.5f, 0.5f, [
            new AauSliderId(Skeleton, 19),
            new AauSliderId(Skeleton, 20)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("*Hand Length", -0.4f, 0.2f, [
            new AauSliderId(Skeleton, 5),
            new AauSliderId(Skeleton, 6),
            new AauSliderId(Skeleton, 13),
            new AauSliderId(Skeleton, 14)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("*Foot Length", -0.15f, 0.2f, [
            new AauSliderId(Skeleton, 15),
            new AauSliderId(Skeleton, 16)
        ])
        {
            Category = AauSliderCategory.Body
        },
        new("*Foot Width", -0.2f, 0.2f, [
            new AauSliderId(Skeleton, 17),
            new AauSliderId(Skeleton, 18)
        ])
        {
            Category = AauSliderCategory.Body
        }
    ];
}