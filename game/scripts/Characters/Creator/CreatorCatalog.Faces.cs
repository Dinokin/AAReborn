using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;

namespace AAReborn.Characters.Creator;

internal static partial class CreatorCatalog
{
    private const int ShiftJisCodePage = 932;
    private static readonly Encoding Text = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    private static readonly Dictionary<int, List<Choice>> FaceCache = [];
    private static HashSet<string>? _modelNames;

    private static HashSet<string> ModelNames => _modelNames ??= Assets.Instance.MemberNames("jg2e01_").ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static List<Choice> Faces(int gender)
    {
        CheckOwner();

        if (FaceCache.TryGetValue(gender, out List<Choice>? cached))
            return cached;

        const int faceCount = 256;
        var faces = new List<Choice>();
        var labels = new Dictionary<int, string>();

        if (Assets.Instance.ReadFaceNames() is { } names)
            foreach (string line in Text.GetString(names).Split('\n'))
            {
                int colon = line.IndexOf(':');

                if (colon < 0)
                    continue;

                string idText = line[..colon].Trim();

                if (!int.TryParse(idText, out int faceId))
                    continue;

                string label = line[(colon + 1)..].Trim();

                if (label.Length > 0 && label != "--NOT SPECIFIED--")
                    labels[faceId] = label;
            }

        string prefix = gender == 0 ? "S" : "A";

        for (var faceId = 0; faceId < faceCount; faceId++)
        {
            var name = $"{prefix}00_10_{faceId:00}_00.xx";

            if (ModelNames.Contains(name))
            {
                string label = labels.TryGetValue(faceId, out string? registeredLabel) ? $"{faceId}: {registeredLabel}" : $"Face {faceId:00}";
                var face = new Choice(faceId, label);
                faces.Add(face);
            }
        }

        return FaceCache[gender] = faces;
    }

    internal static List<Choice> PackedFaceChoices(string field, int gender)
    {
        CheckOwner();
        HashSet<string> names = field == "glasses" ? ModelNames : TextureNames;
        string label = CreatorDocument.FieldsByKey[field].Label;
        var choices = new List<Choice>();

        for (var slot = 0; slot <= byte.MaxValue; slot++)
        {
            if (field == "glasses" && slot == 0)
            {
                choices.Add(new Choice(0, "None")
                {
                    IsEmpty = true
                });

                continue;
            }

            string member = field switch
            {
                "glasses" => $"AS00_3{slot - 1}_00_00.xx",
                "eyeTexture" => CharacterEyeTextures.StockIrisFile(gender, slot),
                "lipColor" => $"A00_14_00_00_{slot:D2}.tga",
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };

            if (names.Contains(member))
                choices.Add(new Choice(slot, $"{label} {slot:00}"));
        }

        return choices;
    }

    internal static Dictionary<string, SortedSet<int>> ReadFaceSlots(int gender, int face, CardModelOverrides? overrides)
    {
        string prefix = gender == 0 ? "S00" : "A00";
        var modelName = $"{prefix}_10_{face:D2}_00.xx";
        var slots = new Dictionary<string, SortedSet<int>>();

        if (CharacterModel.ReadModelBytes("jg2e01_00_00", modelName, "jg2e01_", overrides) is { } bytes)
        {
            XxModel model = CharacterModel.ParseModel(modelName, bytes, overrides);
            string framePrefix = prefix + "_O_";

            foreach (XxFrame frame in CharacterModel.Frames(model.Root))
            {
                if (frame.Surfaces.Length != 0 && frame.Name.StartsWith(framePrefix, StringComparison.Ordinal) && CharacterModel.NumberedFaceLayer(frame.Name.AsSpan(framePrefix.Length)) is { } layer)
                    Add(layer.Field, layer.Id);
            }
        }

        if (CharacterModel.ReadModelBytes("jg2e01_00_00", Path.ChangeExtension(modelName, ".xa"), "jg2e01_", overrides) is { } motion)
        {
            using BinaryReader? reader = XaAppearance.Open(motion);

            if (reader is not null)
                foreach (XaAppearance.MorphTrack track in XaAppearance.ReadMorphTracks(reader))
                {
                    if ((CharacterMorphMode)track.Mode == CharacterMorphMode.Brows)
                        foreach (KeyValuePair<int, string> reference in track.References)
                        {
                            int id = reference.Key / CharacterAppearanceMotion.BrowStyleKeySpan;

                            if (reference.Key >= 0 && id <= byte.MaxValue && track.Keys.ContainsKey(reference.Value))
                                Add("eyebrow", id);
                        }
                }
        }

        return slots;

        void Add(string field, int slot)
        {
            if (!slots.TryGetValue(field, out SortedSet<int>? ids))
                slots.Add(field, ids = []);

            ids.Add(slot);
        }
    }
}