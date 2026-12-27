using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Materials;
using Godot;
using CharacterDisplaySettings = AAReborn.Rendering.Characters.Shared.Materials.CharacterDisplaySettings;
using CharacterLighting = AAReborn.Rendering.Characters.Shared.Materials.CharacterLighting;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const float ThumbnailHeadHeight = 18;

    private static readonly Transform3D CatalogHeadTransform = new(Basis.Identity, new Vector3(0, ThumbnailHeadHeight, 0));

    private static Appearance CatalogAppearance(RosterMember member, ReadOnlySpan<byte> cardFields) => new(cardFields, CharacterAppearanceState.Uniform.ReadOutfit(member), member.ModelGender == 0, 1, 0, CardModelOverrides.FromMember(member), false, false);

    internal static void AddCatalogHair(Node3D model, RosterMember member, int part)
    {
        using var assetContext = new Assets.CharacterAssetContext(member);
        byte[] card = member.ModelCard!;
        Span<byte> fields = card.AsSpan(RosterCard.PreviewLength(card));

        if (ReadHair(HairKey.FromCard(fields, part) with
        {
            Flip = 0
        }, null) is not { } hair)
            return;

        XxFrame root = Attachment(hair.Model, "AS00_N_kami");
        Dictionary<string, Transform3D>? pose = CharacterAppearanceMotion.BindHair(Frames(root), hair.Motion)?.Sample(fields[OriginalCardFields.HairAdjust0 + part]);
        AddMeshes(model, hair.Model, root, CatalogHeadTransform, CatalogAppearance(member, fields), static name => name.StartsWith("A00_O_kami", StringComparison.Ordinal), pose: pose);
    }

    internal static CatalogModel BuildCatalogHead(RosterMember member, CharacterLightingBinding lighting, string field)
    {
        using var assetContext = new Assets.CharacterAssetContext(member);
        byte[] nativeCardBytes = member.ModelCard!;
        int previewLength = RosterCard.PreviewLength(nativeCardBytes);
        Span<byte> cardFields = nativeCardBytes.AsSpan(previewLength);
        bool male = member.ModelGender == 0;
        Appearance colors = CatalogAppearance(member, cardFields);

        var model = new Node3D
        {
            Name = "CatalogHead"
        };

        try
        {
            string prefix = male ? "S00" : "A00";
            var faceName = $"{prefix}_10_{cardFields[CardFaceSlotOffset]:00}_00.xx";
            byte[]? faceModelBytes = ReadModelBytes(Maker, faceName, "jg2e01_", null);
            XxModel face = ParseModel(faceName, faceModelBytes);
            string faceAttachmentName = prefix + "_N_kao";
            XxFrame faceRoot = Attachment(face, faceAttachmentName);
            string faceMotionName = Path.ChangeExtension(faceName, ".xa");
            byte[]? faceMotion = ReadModelBytes(Maker, faceMotionName, "jg2e01_", null);
            string faceEditName = male ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa";
            byte[]? faceEdit = Assets.Instance.ReadMember(Maker, faceEditName);
            var variableFrames = new HashSet<string>(StringComparer.Ordinal);
            Action<int>? applyBrows = field == "eyebrow" ? CharacterAppearanceMotion.PrepareCatalogBrows(faceMotion, Frames(faceRoot), variableFrames) : null;
            var frameOrder = new Dictionary<string, int>(StringComparer.Ordinal);

            if (field is not ("hair" or "glasses" or "face"))
            {
                bool textureChoice = field is "eyeTexture" or "eyeHighlight" or "lipColor";

                foreach (XxFrame frame in Frames(faceRoot))
                {
                    if (frame.Surfaces.Length == 0)
                        continue;

                    frameOrder.TryAdd(frame.Name, frameOrder.Count);

                    if (textureChoice ? UsesCatalogTexture(face, frame, field) : frame.Name.Length > FramePartNameOffset && NumberedFaceLayer(frame.Name.AsSpan(FramePartNameOffset))?.Field == field)
                        variableFrames.Add(frame.Name);
                }
            }

            Dictionary<string, Transform3D> facePose = CharacterAppearanceMotion.ApplyFace(Frames(faceRoot), faceMotion, faceEdit, cardFields, null).Pose;
            var fixedMeshes = new List<MeshInstance3D>();
            Dictionary<string, Transform3D> anchors = AddMeshes(model, face, faceRoot, CatalogHeadTransform, colors, IsFixedFrame, pose: facePose, created: fixedMeshes);

            var light = new CharacterLighting
            {
                Name = "CharacterLighting"
            };

            light.Configure(lighting);
            model.AddChild(light);
            model.AddChild(new CharacterDisplaySettings());

            if (field != "glasses")
                AddGlasses(member);

            if (field == "glasses")
                return new CatalogModel(model, AddGlasses);

            return new CatalogModel(model, variableFrames.Count == 0 ? null : AddFaceChoice);

            bool IsFixedFrame(string name) => !variableFrames.Contains(name) && FaceFrame(name, prefix, colors);

            void AddFaceChoice(RosterMember selection)
            {
                byte[] card = selection.ModelCard!;
                Span<byte> fields = card.AsSpan(RosterCard.PreviewLength(card));
                applyBrows?.Invoke(fields[OriginalCardFields.Eyebrow]);
                Appearance palette = CatalogAppearance(selection, fields);
                var added = new List<MeshInstance3D>();
                AddMeshes(model, face, faceRoot, CatalogHeadTransform, palette, SelectedFrame, created: added, positionedFrames: anchors);
                var fixedIndex = 0;

                foreach (MeshInstance3D mesh in added)
                {
                    int order = frameOrder[SourceFrame(mesh)];

                    while (fixedIndex < fixedMeshes.Count && frameOrder[SourceFrame(fixedMeshes[fixedIndex])] < order)
                        fixedIndex++;

                    model.MoveChild(mesh, fixedIndex < fixedMeshes.Count ? fixedMeshes[fixedIndex].GetIndex() : light.GetIndex());
                }

                bool SelectedFrame(string name) => variableFrames.Contains(name) && FaceFrame(name, prefix, palette);
            }

            void AddGlasses(RosterMember selection)
            {
                byte[] card = selection.ModelCard!;
                int slot = card[RosterCard.PreviewLength(card) + OriginalCardFields.Glasses];

                if (slot == 0 || !anchors.TryGetValue(GlassesAnchorName, out Transform3D anchor))
                    return;

                var name = $"AS00_3{slot - 1}_00_00.xx";

                if (ReadModelBytes(Maker, name, "jg2e01_", null) is { } glassesBytes)
                {
                    XxModel glasses = ParseModel(name, glassesBytes);
                    AddMeshes(model, glasses, Attachment(glasses, GlassesAnchorName), anchor, colors, ModelVisibility(glasses, static frame => frame.Contains("_O_", StringComparison.Ordinal)));
                }
            }
        }
        catch
        {
            model.Free();

            throw;
        }
    }

    private static bool UsesCatalogTexture(XxModel model, XxFrame frame, string field)
    {
        foreach (XxSurface surface in frame.Surfaces)
        {
            if (surface.MaterialIndex < 0)
                continue;

            string material = model.Materials[surface.MaterialIndex].Name;
            int separator = material.IndexOf("_M_", StringComparison.Ordinal);
            ReadOnlySpan<char> part = material.AsSpan(separator < 0 ? 0 : separator + 3);

            if (field switch
            {
                "eyeTexture" => part is "meL" or "meR",
                "eyeHighlight" => part is "mehi",
                "lipColor" => part is "kutibil",
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            })
                return true;
        }

        return false;
    }

    internal sealed record CatalogModel(Node3D Model, Action<RosterMember>? Select);
}