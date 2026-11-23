using Godot;
using System.Text;
using AAReborn.AssetLoading;

namespace AAReborn.Characters.Rendering.Shared;

internal enum CharacterLiquidRegion
{
    UpperFront = 0,
    UpperBack = 1,
    LowerFront = 2,
    LowerBack = 3,
    Head = 4,
    Unmapped = 99,
}

internal sealed class CharacterLiquidState
{
    private const int MaximumMarks = 10;
    private const int RegionCount = 5;
    private const int MaximumRegionHits = 9;
    private enum HitGroup
    {
        Head = 0,
        Upper = 1,
        Lower = 2,
    }
    private enum HitSide
    {
        PositiveX = 0,
        NegativeX = 1,
        PositiveY = 2,
        NegativeY = 3,
        PositiveZ = 4,
        NegativeZ = 5,
        Front = 6,
        Back = 7,
    }
    private sealed record HitPart(HitGroup Group, HitSide Side);
    private readonly List<CharacterLiquidEffect.State> _marks = [];
    private readonly int[] _regionHits = new int[RegionCount];
    private Dictionary<string, HitPart>? _hitParts;

    internal CharacterSkinLiquidState Skin { get; } = new();

    internal bool Covered
    {
        get
        {
            return _regionHits.All(
                regionHitCount => regionHitCount == MaximumRegionHits);
        }
    }

    internal CharacterLiquidRegion ClassifyHit(string bone, Vector3 localPoint)
    {
        _hitParts ??= ReadHitParts();
        if (!_hitParts.TryGetValue(bone, out var part))
        {
            return CharacterLiquidRegion.Unmapped;
        }

        bool front = part.Side switch
        {
            HitSide.PositiveX => localPoint.X >= 0,
            HitSide.NegativeX => localPoint.X <= 0,
            HitSide.PositiveY => localPoint.Y >= 0,
            HitSide.NegativeY => localPoint.Y <= 0,
            HitSide.PositiveZ => localPoint.Z >= 0,
            HitSide.NegativeZ => localPoint.Z <= 0,
            HitSide.Front => true,
            HitSide.Back => false,
            _ => throw new InvalidDataException("Unknown original liquid contact side."),
        };

        return part.Group switch
        {
            HitGroup.Head => CharacterLiquidRegion.Head,
            HitGroup.Upper => front ? CharacterLiquidRegion.UpperFront : CharacterLiquidRegion.UpperBack,
            HitGroup.Lower => front ? CharacterLiquidRegion.LowerFront : CharacterLiquidRegion.LowerBack,
            _ => throw new InvalidDataException("Unknown original liquid contact group."),
        };
    }

    internal void RecordHit(CharacterLiquidRegion region)
    {
        switch (region)
        {
            case CharacterLiquidRegion.UpperFront:
            case CharacterLiquidRegion.UpperBack:
            case CharacterLiquidRegion.LowerFront:
            case CharacterLiquidRegion.LowerBack:
            case CharacterLiquidRegion.Head:
                int regionIndex = (int)region;
                _regionHits[regionIndex] = Math.Min(_regionHits[regionIndex] + 1, MaximumRegionHits);
                Skin.SetHitCount(region, _regionHits[regionIndex]);
                break;
            case CharacterLiquidRegion.Unmapped:
                return;
            default:
                throw new InvalidDataException("Unknown original liquid contact region.");
        }
    }

    internal void Add(CharacterLiquidEffect.State mark)
    {
        if (!mark.Condom && _marks.Count(
            existing => !existing.Condom) == MaximumMarks)
        {
            var oldest = _marks.First(
                existing => !existing.Condom);
            oldest.Active = false;
            _marks.Remove(oldest);
        }
        _marks.Add(mark);
    }

    internal void Attach(Node3D model)
    {
        foreach (var mark in _marks)
        {
            var effect = CharacterLiquidEffect.Restore(mark, model);
            model.AddChild(effect);
        }
    }

    internal void Clear()
    {
        foreach (var mark in _marks)
        {
            mark.Active = false;
        }
        _marks.Clear();
        Array.Clear(_regionHits);
    }

    private static Dictionary<string, HitPart> ReadHitParts()
    {
        var hitPartTableBytes = Assets.Instance.ReadMember("jg2p09_00_00", "H_EjaHitParts.lst") ??
            throw new FileNotFoundException("The original liquid contact table is missing.");
        var parts = new Dictionary<string, HitPart>(StringComparer.Ordinal);
        foreach (string line in Encoding.ASCII.GetString(hitPartTableBytes).Split('\n'))
        {
            var hitPartColumns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (hitPartColumns.Length == 0)
            {
                continue;
            }

            var group = hitPartColumns[1] switch
            {
                "HEAD" => HitGroup.Head,
                "UPPER" => HitGroup.Upper,
                "LOWER" => HitGroup.Lower,
                _ => throw new InvalidDataException("Unknown original liquid contact group."),
            };
            var side = hitPartColumns[2] switch
            {
                "X+" => HitSide.PositiveX,
                "X-" => HitSide.NegativeX,
                "Y+" => HitSide.PositiveY,
                "Y-" => HitSide.NegativeY,
                "Z+" => HitSide.PositiveZ,
                "Z-" => HitSide.NegativeZ,
                "FF" => HitSide.Front,
                "BB" => HitSide.Back,
                _ => throw new InvalidDataException("Unknown original liquid contact side."),
            };
            parts.Add(hitPartColumns[0], new HitPart(group, side));
        }

        return parts;
    }
}
