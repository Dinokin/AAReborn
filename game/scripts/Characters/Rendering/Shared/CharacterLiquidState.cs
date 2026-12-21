using Godot;
using static AAReborn.Content.Original.OriginalLiquidContacts;

namespace AAReborn.Characters.Rendering.Shared;

internal enum CharacterLiquidRegion
{
    UpperFront = 0,
    UpperBack = 1,
    LowerFront = 2,
    LowerBack = 3,
    Head = 4,
    Unmapped = 99
}

internal sealed class CharacterLiquidState
{
    internal const string EffectsName = "LiquidEffects";
    private const int MaximumMarks = 10;
    private const int RegionCount = 5;
    private const int MaximumRegionHits = 9;
    private readonly List<CharacterLiquidEffect.State> _marks = [];
    private readonly int[] _regionHits = new int[RegionCount];
    private Dictionary<string, HitPart>? _hitParts;

    internal CharacterSkinLiquidState Skin { get; } = new();

    internal bool Covered
    {
        get { return _regionHits.All(regionHitCount => regionHitCount == MaximumRegionHits); }
    }

    internal CharacterLiquidRegion ClassifyHit(string bone, Vector3 localPoint)
    {
        _hitParts ??= ReadHitParts();

        if (!_hitParts.TryGetValue(bone, out HitPart? part))
            return CharacterLiquidRegion.Unmapped;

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
            _ => throw new InvalidDataException("Unknown original liquid contact side.")
        };

        return part.Group switch
        {
            HitGroup.Head => CharacterLiquidRegion.Head,
            HitGroup.Upper => front ? CharacterLiquidRegion.UpperFront : CharacterLiquidRegion.UpperBack,
            HitGroup.Lower => front ? CharacterLiquidRegion.LowerFront : CharacterLiquidRegion.LowerBack,
            _ => throw new InvalidDataException("Unknown original liquid contact group.")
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
                var regionIndex = (int)region;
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
        if (!mark.Condom)
        {
            var eligible = 0;
            int oldest = -1;

            for (var index = 0; index < _marks.Count; index++)
            {
                if (_marks[index].Condom)
                    continue;

                if (eligible++ == 0)
                    oldest = index;
            }

            if (eligible == MaximumMarks)
            {
                _marks[oldest].Active = false;
                _marks.RemoveAt(oldest);
            }
        }

        _marks.Add(mark);
    }

    internal void Attach(Node3D model)
    {
        var effects = new Node3D
        {
            Name = EffectsName
        };

        model.AddChild(effects);

        foreach (CharacterLiquidEffect.State mark in _marks)
        {
            var effect = CharacterLiquidEffect.Restore(mark, model);
            effects.AddChild(effect);
        }
    }

    internal void Clear()
    {
        foreach (CharacterLiquidEffect.State mark in _marks)
            mark.Active = false;

        _marks.Clear();
        Array.Clear(_regionHits);
    }
}