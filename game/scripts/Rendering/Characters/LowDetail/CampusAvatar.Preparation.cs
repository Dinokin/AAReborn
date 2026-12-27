using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Settings;

namespace AAReborn.Rendering.Characters.LowDetail;

public partial class CampusAvatar
{
    private const string PlayPack = "jg2p01_00_00";
    private const int HairKindCount = 4;
    private const float ShortFemaleScale = 0.867f;
    private const float TallFemaleScale = 1.131f;

    internal static Preparation CurrentPreparation => GameSettings.Instance.HighPolyCampus ? Preparation.Detailed : Preparation.Original;

    internal static Prepared Prepare(RosterMember member, CharacterAppearanceState state) => Prepare(member, state, state.ResolveStyle(member), CurrentPreparation);

    internal static Prepared Prepare(RosterMember member, CharacterAppearanceState state, AauMemberAppearance? style, Preparation mode)
    {
        using var assetContext = new Assets.CharacterAssetContext(member);
        var selection = new OutfitSelection(member, state, style, mode);
        ReadOnlySpan<byte> appearance = selection.Fields;
        CardModelOverrides? overrides = selection.Overrides;
        int gender = selection.Gender;
        bool male = gender == 0;
        string rigPrefix = selection.RigPrefix;
        OutfitBody body = selection.ReadBody(mode);
        var cardPalette = new CampusAvatarMaterials.CardPalette(appearance, gender, overrides, selection.Parts);

        if (mode != Preparation.Detailed)
            cardPalette.ReadExternalTextures(appearance);

        string? armTexture = mode == Preparation.Detailed ? null : cardPalette.ArmSkinTexture(body.Model);
        var palette = new CampusAvatarMaterials(cardPalette, body.Outfit, false, armTexture);
        CampusAvatarMaterials? outdoor = mode == Preparation.Detailed ? null : new CampusAvatarMaterials(cardPalette, body.Outfit, true, armTexture);
        var preparedBody = new PreparedBody(body, palette, outdoor);
        string headName = rigPrefix + "_N_kao";

        try
        {
            foreach (BodyMesh mesh in body.Meshes)
            {
                CampusAvatarMaterials colors = mesh.Visibility.OutdoorShoePalette == true ? outdoor! : palette;
                colors.Prepare(body.Model, mesh.Frame);
            }

            HashSet<string> boneNames = body.FrameNames;

            if (!boneNames.Contains(headName))
            {
                var missingHeadAttachmentMessage = $"Missing campus avatar attachment '{headName}'.";

                throw new InvalidDataException(missingHeadAttachmentMessage);
            }

            // Ignore invalid animation track names.
            boneNames.RemoveWhere(InvalidBoneName);

            return new Prepared
            {
                Member = member,
                Variant = selection.Variant,
                Appearance = state,
                Gender = gender,
                RigPrefix = rigPrefix,
                HeightScale = !male && selection.Height == 0 ? ShortFemaleScale : !male && selection.Height == 2 ? TallFemaleScale : 1f,
                Body = preparedBody,
                Head = mode == Preparation.Detailed ? null : ReadHead(),
                Motion = mode == Preparation.RestoreOriginal ? null : ReadMotion()
            };
        }
        catch
        {
            preparedBody.Dispose();

            throw;
        }

        PreparedHead ReadHead()
        {
            ReadOnlySpan<byte> appearance = selection.Fields;
            string meshPrefix = selection.MeshPrefix;
            FormattableString faceAssetFormat = $"{meshPrefix}_10_{(male ? appearance[OriginalCardFields.Face] : 0):D2}_00.xx";
            string faceName = FormattableString.Invariant(faceAssetFormat);
            string faceAssetName = faceName;
            string? faceArchivePrefix = male ? "jg2p01_" : null;
            byte[]? faceBytes = CharacterModel.ReadModelBytes(PlayPack, faceAssetName, faceArchivePrefix, overrides);

            if (faceBytes is null)
            {
                faceName = $"{meshPrefix}_10_00_00.xx";
                faceArchivePrefix = null;
                faceBytes = CharacterModel.ReadModelBytes(PlayPack, faceName, null, overrides);
            }

            XxModel face = CharacterModel.ParseModel(faceName, faceBytes, overrides);
            palette.SetFaceModel(faceName);
            HeadPart facePart = PrepareHeadPart(face, headName, palette);
            byte[]? faceAnimation = CharacterModel.ReadModelBytes(PlayPack, Path.ChangeExtension(faceName, ".xa"), faceArchivePrefix, overrides);
            var hairParts = new HeadPart?[HairKindCount];

            for (var hairKindIndex = 0; hairKindIndex < HairKindCount; hairKindIndex++)
            {
                var hairKey = CharacterModel.HairKey.FromCard(appearance, hairKindIndex);

                if (overrides?.ExtraHair(hairKindIndex) is { Count: > 0 } extras)
                {
                    // AA2Play replaces its single low-poly mesh for this kind on each load.
                    AauExtraHair extra = extras[^1];
                    hairKey = CharacterModel.HairKey.FromPiece(hairKindIndex, extra);
                }

                if (CharacterModel.ReadHair(hairKey, overrides, true) is not { Model: var hair } hairPart)
                    continue;

                hairParts[hairKindIndex] = PrepareHeadPart(hair, "LP_NP_kami", palette, hairPart.Kys);
            }

            HeadPart? glassesPart = null;

            if (appearance[OriginalCardFields.Glasses] > 0 && CharacterModel.Frames(facePart.Frame).Skip(1).Any(IsGlassesMount))
            {
                FormattableString glassesAssetFormat = $"L00_3{appearance[OriginalCardFields.Glasses] - 1}_00_00.xx";
                string glassesName = FormattableString.Invariant(glassesAssetFormat);

                if (CharacterModel.ReadModelBytes(PlayPack, glassesName, "jg2p01_", overrides) is { } glassesBytes)
                {
                    XxModel glasses = CharacterModel.ParseModel(glassesName, glassesBytes, overrides);
                    glassesPart = PrepareHeadPart(glasses, "LP_N_megane", palette);
                }
            }

            return new PreparedHead(facePart, ReadFaceShapes(facePart, faceAnimation), hairParts, glassesPart, palette);
        }

        CampusMotion ReadMotion()
        {
            string motionName = MotionAssetName(male, selection.Variant);
            byte[]? motion = overrides is null ? Assets.Instance.ReadSharedMember(PlayPack, motionName) : CharacterModel.ReadModelBytes(PlayPack, motionName, null, overrides);

            if (motion is null)
            {
                var message = $"Missing campus avatar animation '{motionName}'.";

                throw new InvalidDataException(message);
            }

            return CampusMotion.Read(motion, body.FrameNames, member, selection.Height);
        }

        static bool IsGlassesMount(XxFrame frame) => frame.Name == "LP_N_megane";

        static bool InvalidBoneName(string name) => name.Length == 0 || name.AsSpan().IndexOfAny(':', '/') >= 0;
    }

    private static HeadPart PrepareHeadPart(XxModel model, string name, CampusAvatarMaterials palette, byte[]? kys = null)
    {
        XxFrame root = FindFrame(model, name);

        foreach (XxFrame frame in CharacterModel.Frames(root))
            palette.Prepare(model, frame);

        return new HeadPart(model, root, kys);
    }

    private static XxFrame FindFrame(XxModel model, string name)
    {
        // AA2Play attaches from the named source frame, below any AAU transform parent.
        XxFrame? frame = CharacterModel.Frames(model.Root).FirstOrDefault(frame => frame.Name == name);

        if (frame is null)
        {
            var message = $"Missing campus avatar attachment '{name}' in '{model.Name}'.";

            throw new InvalidDataException(message);
        }

        return frame;
    }

    internal enum Preparation
    {
        Original,
        Detailed,
        RestoreOriginal
    }

    internal sealed record PreparedBody(OutfitBody Source, CampusAvatarMaterials Palette, CampusAvatarMaterials? OutdoorPalette) : IDisposable
    {
        public void Dispose()
        {
            Palette.Dispose();
            OutdoorPalette?.Dispose();
        }
    }

    internal sealed record HeadPart(XxModel Model, XxFrame Frame, byte[]? Kys);

    internal sealed record PreparedHead(HeadPart Face, Dictionary<string, FaceShapes> FaceMorphs, HeadPart?[] Hair, HeadPart? Glasses, CampusAvatarMaterials Palette);

    internal sealed class Prepared : IDisposable
    {
        internal required CharacterAppearanceState Appearance { get; init; }
        internal required RosterMember Member { get; init; }
        internal required int Variant { get; init; }
        internal required int Gender { get; init; }
        internal required string RigPrefix { get; init; }
        internal required float HeightScale { get; init; }
        internal required PreparedBody Body { get; init; }
        internal required PreparedHead? Head { get; init; }
        internal required CampusMotion? Motion { get; set; }

        public void Dispose()
        {
            Body.Dispose();

            Motion = null;
        }
    }
}