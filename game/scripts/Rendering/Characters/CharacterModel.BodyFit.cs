using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const int FigureCount = 3;
    internal const string RibbonBone = "a01_J_ribon_01";
    internal const string AlternateRibbonBone = "a01_J_ribon_n_01";
    private const int SizeMidpoint = 50;
    internal const string WaistBone = "a01_J_Spin_010";

    private static readonly string[] ClothingStems =
    [
        "sailor",
        "huku",
        "mizugi",
        "suit"
    ];

    private static PreparedBody ReadFittedBody(BodyModelKey key, BodyFit fit, CardModelOverrides? overrides)
    {
        BodyAsset asset = ReadBodyAsset(key, overrides);

        XxModel fitted = FitBodyModel(ParseModelAsset(asset.Name, asset.File, overrides), key with
        {
            Slot = asset.Slot
        }, fit, overrides);

        return new PreparedBody(key, asset with
        {
            File = null
        }, fitted);
    }

    private static XxModel FitBodyModel(XxModel model, BodyModelKey key, BodyFit fit, CardModelOverrides? overrides)
    {
        if (key.Male)
            return model;

        if (fit.Figure < FigureCount)
            model = ApplyBodyFigures(model, key, fit, overrides);

        if (key.Slot == 5 || key.Variant is 0 or 2 or 4)
            ApplyBodyDetailUv(model, fit.Areola);

        return model;
    }

    private static XxModel FitLegs(XxModel legs, string suffix, CardModelOverrides? overrides)
    {
        byte[]? carrier = ReadModelBytes("jg2e04_00_00", $"A01_00_O_body{suffix}.sviex", null, overrides);

        return CharacterFigure.Apply(legs, carrier, overrides).Model;
    }

    private static void ApplyChestSize(Dictionary<string, Transform3D> frames, Dictionary<string, Transform3D> pose, int figure, int chestSize)
    {
        // The dressed rig interpolates the TTY endpoints on either side of the neutral setting.
        string suffix = figure switch
        {
            0 => "s",
            1 => "",
            2 => "d",
            _ => ""
        };

        bool upperHalf = chestSize > SizeMidpoint;

        ReadOnlySpan<string> bones =
        [
            "a01_J_MuneL_01",
            "a01_J_MuneL_02",
            "a01_J_ChikuL_01",
            "a01_J_MuneR_01",
            "a01_J_MuneR_02",
            "a01_J_ChikuR_01"
        ];

        Span<NativeModel.ChestRange> ranges = stackalloc NativeModel.ChestRange[bones.Length];
        var count = 0;

        foreach (char side in "LR")
        {
            var endpoint = $"AP_N_mune{side}";
            ranges[count++] = Range(endpoint, "01", suffix);
            ranges[count++] = Range(endpoint, "02", "s");
            ranges[count++] = Range(endpoint + "T", "01", "s");
        }

        NativeModel.FitChest(ranges, chestSize);

        for (var i = 0; i < ranges.Length; i++)
        {
            if (ranges[i].Present != 0)
                pose[bones[i]] = ranges[i].First;
        }

        NativeModel.ChestRange Range(string endpoint, string segment, string upperSuffix)
        {
            var middle = $"{endpoint}B_{segment}{suffix}";
            string low = upperHalf ? middle : $"{endpoint}_S_{segment}{suffix}";
            string high = upperHalf ? $"{endpoint}B_D_{segment}{upperSuffix}" : middle;

            return frames.TryGetValue(low, out Transform3D from) && frames.TryGetValue(high, out Transform3D to) ? new NativeModel.ChestRange(from, to, 1) : default;
        }
    }

    private static XxModel ApplyBodyFigures(XxModel model, BodyModelKey key, BodyFit fit, CardModelOverrides? overrides)
    {
        int slot = key.Variant == 0 ? NakedFemaleOutfitSlot : key.Slot;
        using IEnumerator<FigureCarrier> carriers = BodyFigureCarriers(slot, key.Variant).GetEnumerator();
        string suffix = BodyFigureSuffix(fit.Figure);
        byte[]? body = null;
        byte[]? smallChest = null;
        byte[]? largeChest = null;
        bool needsSmallChest = fit.Chest <= SizeMidpoint;

        List<FigureCarrier>? visited = suffix.Length > 0 && slot > 3 ? [] : null;

        while (carriers.MoveNext())
        {
            FigureCarrier carrier = carriers.Current;
            visited?.Add(carrier);
            // A mod can supply each surface from a different pack. Keep the first match for each.
            string stem = carrier.Stem + suffix;
            body ??= ReadModelBytes(carrier.Pack, stem + ".sviex", null, overrides);

            if (needsSmallChest)
                smallChest ??= ReadModelBytes(carrier.Pack, stem + "_S.sviex", null, overrides);

            largeChest ??= ReadModelBytes(carrier.Pack, stem + "_D.sviex", null, overrides);

            if (body is not null && largeChest is not null && (!needsSmallChest || smallChest is not null))
                break;
        }

        CharacterFigure.ApplyResult application = CharacterFigure.Apply(model, body, overrides);
        XxModel fitted = application.Model;

        // 0x52C8C0 retries the standard fit when any section of the selected fit fails to match.
        if (!application.AllSectionsMatched && suffix.Length > 0)
            foreach (FigureCarrier carrier in StandardCarriers())
            {
                if (ReadModelBytes(carrier.Pack, carrier.Stem + ".sviex", null, overrides) is not { } standardBody)
                    continue;

                fitted = CharacterFigure.Apply(fitted, standardBody, overrides).Model;

                break;
            }

        CharacterFigure.ApplyChestSurface(fitted, smallChest, largeChest, fit.Chest);

        return fitted;

        IEnumerable<FigureCarrier> StandardCarriers()
        {
            if (visited is null)
                return BodyFigureCarriers(slot, key.Variant);

            return ContinueSearch(visited);
        }

        IEnumerable<FigureCarrier> ContinueSearch(List<FigureCarrier> prior)
        {
            foreach (FigureCarrier carrier in prior)
                yield return carrier;

            while (carriers.MoveNext())
                yield return carriers.Current;
        }
    }

    private static IEnumerable<FigureCarrier> BodyFigureCarriers(int slot, int bodyVariant)
    {
        if (slot == NakedFemaleOutfitSlot)
        {
            yield return new FigureCarrier("jg2e04_00_00", "A00_00_O_body");

            yield break;
        }

        if (slot is >= 0 and <= 3)
        {
            yield return new FigureCarrier("jg2p04_00_00", FormattableString.Invariant($"A00_{bodyVariant:00}_O_{ClothingStems[slot]}"));

            yield break;
        }

        Assets assets = Assets.Instance;

        foreach (string pack in assets.MemberPacks("jg2p04_", OriginalTableFiles.Registry))
        {
            if (pack == "jg2p04_00_00" || assets.ReadMember(pack, OriginalTableFiles.Registry) is not { } registryBytes)
                continue;

            foreach (string model in OriginalWardrobeCatalog.CarrierModels(registryBytes, slot))
                yield return new FigureCarrier(pack, FormattableString.Invariant($"A00_{bodyVariant:00}_O_{model}"));
        }
    }

    private static string BodyFigureSuffix(int figure)
    {
        return figure switch
        {
            0 => "_ho",
            1 => "",
            2 => "_de",
            _ => ""
        };
    }

    private static void ApplyBodyDetailUv(XxModel model, byte bodyDetailSize)
    {
        const string archive = "jg2e04_00_00";
        const string normal = "A00_O_tikubi00_uv.sviex";
        bool small = bodyDetailSize < SizeMidpoint;
        Assets lowerEndpointAssets = Assets.Instance;
        string lowerUvCarrierName = small ? "A00_O_tikubi00S_uv.sviex" : normal;
        byte[]? from = lowerEndpointAssets.ReadSharedMember(archive, lowerUvCarrierName);
        Assets upperEndpointAssets = Assets.Instance;
        string upperUvCarrierName = small ? normal : "A00_O_tikubi00D_uv.sviex";
        byte[]? to = upperEndpointAssets.ReadSharedMember(archive, upperUvCarrierName);
        int halfRangeSize;

        if (small)
        {
            halfRangeSize = bodyDetailSize;
        }
        else
        {
            int upperSize = bodyDetailSize - SizeMidpoint;
            halfRangeSize = Math.Min(upperSize, SizeMidpoint);
        }

        CharacterFigure.ApplyChestSurface(model, from, to, halfRangeSize, false);
    }

    // AA2Play 0x52DBC0: adjust only this global frame, leaving descendant globals intact.
    internal static void ApplyWaist(Dictionary<string, Transform3D> frames, bool male, int figure, int waistSize)
    {
        if (frames.TryGetValue(WaistBone, out Transform3D frame))
            frames[WaistBone] = FitWaist(frame, male, figure, waistSize);
    }

    private static Transform3D FitWaist(Transform3D frame, bool male, int figure, int waistSize)
    {
        frame.Basis = frame.Basis.ScaledLocal(WaistScale(male, figure, waistSize));

        return frame;
    }

    private static Vector3 WaistScale(bool male, int figure, int waistSize)
    {
        if (male || figure is < 0 or >= FigureCount)
            return Vector3.One;

        return NativeModel.FitWaist(figure, waistSize);
    }

    internal readonly record struct RibbonFit(Basis Regular, Basis Alternate)
    {
        internal static RibbonFit Create(int figure, ReadOnlySpan<byte> fields) => NativeModel.FitRibbons(figure, fields[OriginalCardFields.ChestSize], fields[OriginalCardFields.ChestHeight]);

        internal void Apply(Dictionary<string, Transform3D> rest, Dictionary<string, Transform3D> pose)
        {
            Rotate(RibbonBone, Regular);
            Rotate(AlternateRibbonBone, Alternate);

            void Rotate(string name, Basis rotation)
            {
                if (pose.TryGetValue(name, out Transform3D local) || rest.TryGetValue(name, out local))
                    pose[name] = NativeRig.Compose(local, new Transform3D(rotation, Vector3.Zero));
            }
        }
    }

    private readonly record struct BodyFit(int Figure, int Chest, byte Areola);

    private readonly record struct FigureCarrier(string Pack, string Stem);
}