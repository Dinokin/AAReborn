using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using Godot;
using FootwearMode = AAReborn.Content.Original.CampusFootwearMode;

namespace AAReborn.Characters.Rendering.LowDetail;

public partial class CampusAvatar
{
    internal static IReadOnlyList<CharacterMeshPart> DescribeOutfitMeshes(RosterMember member, CharacterAppearanceState appearance, bool applyOverrides = true, FootwearMode footwear = FootwearMode.Indoor)
    {
        var parts = new List<CharacterMeshPart>();
        try
        {
            var selection = new OutfitSelection(member, appearance, appearance.ResolveStyle(member));
            selection.ReadBodies(parts, applyOverrides, footwear);
        }
        catch (FileNotFoundException)
        {
            // A detailed clothing installation may have no campus parts table.
        }

        return parts;
    }

    private sealed class OutfitSelection
    {
        private readonly RosterMember _member;
        private readonly CharacterAppearanceState _state;
        private readonly ReadOnlyMemory<byte> _fields;
        internal ReadOnlySpan<byte> Fields => _fields.Span;
        internal CardModelOverrides? Overrides { get; }
        internal OriginalCampusAvatarTables.PartsTable Parts { get; }
        internal int Gender { get; }
        internal int Height { get; }
        internal int Variant { get; }
        internal string MeshPrefix => Gender == 0 ? "LS00" : "LA00";
        internal string RigPrefix => Gender == 0 ? "LPS" : "LPA";

        internal OutfitSelection(RosterMember member, CharacterAppearanceState state, AauMemberAppearance? style)
        {
            _member = member;
            _state = state with { Style = style, UseStoredStyle = true };
            var card = style?.NativeCard ?? member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
            _fields = card.AsMemory(RosterCard.PreviewLength(card));
            Overrides = CardModelOverrides.FromMember(member, style);
            Gender = style is null ? member.Gender : RosterCard.CardGender(card);
            Height = RosterCard.ReadCampusBodyVariantField(Fields, Gender != 0);
            Variant = Gender == 0 ? Height : Fields[OriginalCardFields.Figure];
            Parts = OriginalCampusAvatarTables.ReadParts(Gender, Overrides);
        }

        internal List<OutfitBody> ReadBodies(List<CharacterMeshPart>? description = null, bool applyOverrides = true, FootwearMode footwear = FootwearMode.Indoor)
        {
            var baseOutfit = _state.ReadOutfit(_member);
            var additions = _member.Appearance?.OutfitsFor(_state.Outfit) ?? [];
            var bodies = new List<OutfitBody>(additions.Length + 1);
            Dictionary<string, XxModel?>? models = additions.IsEmpty || _state.Clothing == ClothingPreviewState.Naked ? null : new(StringComparer.Ordinal);
            AddBody(baseOutfit, 0);
            if (models is null)
                return bodies;

            var styles = OriginalWardrobeCatalog.Styles(Gender, Assets.Instance.ReadMember, Assets.Instance.MemberPacks);
            for (int index = 0; index < additions.Length; index++)
            {
                var entry = additions[index];
                var style = styles.Find(candidate => candidate.Id == entry.Style);
                if (style is not null)
                    AddBody(entry.Resolve(baseOutfit, style), index + 1);
            }

            return bodies;

            void AddBody(WardrobeOutfit outfit, int outfitIndex)
            {
                bool undressed = _state.Clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear;
                string name = BodyName(undressed ? 0 : outfit.Style);
                var model = ReadModel(name, "jg2p01_");
                if (model is null)
                {
                    if (outfitIndex > 0)
                        return;

                    name = BodyName(0);
                    model = ReadModel(name, null);
                    if (model is null && description is not null)
                        return;
                    if (model is null)
                        throw new InvalidDataException($"Missing character model '{name}'.");
                }

                var frames = CharacterModel.Frames(model.Root).ToArray();
                var names = frames.Select(static frame => frame.Name).ToHashSet(StringComparer.Ordinal);
                var selection = new BodyFrameSelection(names, Parts.FrameGroups, RigPrefix + "_O_", Gender)
                {
                    SkirtLength = !undressed && Gender != 0 && _state.Skirt != -1 ? _state.Skirt ?? outfit.SkirtLength : null,
                    Detail = Fields[OriginalCardFields.TanType]
                };
                bool naked = _state.Clothing == ClothingPreviewState.Naked;
                int socks = naked ? 0 : outfit.Socks;
                BodyVisibility[] modes =
                [
                    HiddenBodyFrames(selection, socks, naked ? 0 : outfit.IndoorShoes),
                    HiddenBodyFrames(selection, socks, naked ? 0 : outfit.OutdoorShoes),
                    HiddenBodyFrames(selection, socks, naked ? 0 : SocksOnlyShoeSelection),
                    HiddenBodyFrames(selection, 0, 0)
                ];
                int supportedModes = 0;
                for (int mode = 0; mode < modes.Length; mode++)
                    if (modes[mode].RequestedShoesAvailable)
                        supportedModes |= 1 << mode;

                var meshes = new List<BodyMesh>(description is null ? frames.Length : 0);
                var footPrefix = RigPrefix + "_O_foot_";
                bool hasRules = applyOverrides && _member.Appearance is { } appearance && !appearance.VisibilityFor(_state.Outfit, outfitIndex).IsEmpty;
                if (description is null && models is null && !hasRules)
                {
                    foreach (var frame in frames)
                        if (frame.Surfaces.Length > 0)
                            AddFrame(frame, null, null);
                }
                else
                {
                    var parts = CharacterMeshVisibility.Describe(model, outfitIndex);
                    var rules = hasRules ? CharacterMeshVisibility.Resolve(model, _member.Appearance, _state.Outfit, parts) : null;
                    foreach (var part in parts)
                    {
                        if (outfitIndex > 0 && IsAvatarControl(part.Frame.Name))
                            continue;

                        bool? edited = rules is not null && rules.TryGetValue(part.Frame, out bool visible) ? visible : null;
                        AddFrame(part.Frame, part, edited);
                    }
                }

                if (description is null)
                    bodies.Add(new(model, outfit, meshes, supportedModes) { OutfitIndex = outfitIndex, FrameNames = names });

                void AddFrame(XxFrame frame, CharacterMeshPart? part, bool? edited)
                {
                    var frameName = frame.Name;
                    var visibility = SelectFootwear(frameName, modes, edited);
                    if (description is not null)
                    {
                        var ring = Ring(frameName);
                        bool active = frameName switch
                        {
                            "LP_O_bag00" => edited ?? false,
                            _ when ring != CampusRing.None => edited ?? ring == CampusRing.Player,
                            _ => visibility.Visible(footwear, footwear, footwear == FootwearMode.Outdoor)
                        };
                        description.Add(part! with { Visible = active });
                    }
                    else if (visibility.RoomModes != 0 && visibility.ShoeModes != 0)
                    {
                        if (frameName.StartsWith(footPrefix, StringComparison.Ordinal))
                        {
                            meshes.Add(new(frame, part, visibility with { OutdoorShoePalette = true }, edited));
                            visibility = visibility with { OutdoorShoePalette = false };
                        }

                        meshes.Add(new(frame, part, visibility, edited));
                    }
                }
            }

            XxModel? ReadModel(string name, string? registry)
            {
                if (models is not null && models.TryGetValue(name, out var cached))
                    return cached;

                var bytes = CharacterModel.ReadModelBytes(PlayPack, name, registry, Overrides);
                var model = bytes is null ? null : CharacterModel.ParseModel(name, bytes, Overrides);
                models?[name] = model;

                return model;
            }
        }

        private string BodyName(int style)
        {
            return FormattableString.Invariant($"{MeshPrefix}_{style:D2}_{Variant:D2}_{(int)_state.Clothing:D2}.xx");
        }
    }

    private static FootwearVisibility SelectFootwear(string frame, BodyVisibility[] modes, bool? edited)
    {
        if (edited is { } visible)
            return new(visible ? AllFootwearModesMask : 0, AllFootwearModesMask);

        int roomModes = 0;
        int shoeModes = 0;
        for (int mode = 0; mode < modes.Length; mode++)
        {
            if (!modes[mode].HiddenBody.Contains(frame))
                roomModes |= 1 << mode;
            if (!modes[mode].HiddenShoes.Contains(frame))
                shoeModes |= 1 << mode;
        }

        return new(roomModes, shoeModes);
    }

    private static bool IsAvatarControl(string name)
    {
        return name is "LP_O_bag00" or "LP_O_karadaatari" || name.StartsWith("LP_O_circle_", StringComparison.Ordinal);
    }

    private static CampusRing Ring(string frame)
    {
        return frame switch
        {
            "LP_O_circle_ao" => CampusRing.Player,
            "LP_O_circle_midori" => CampusRing.Available,
            "LP_O_circle_kiiro" => CampusRing.Busy,
            "LP_O_circle_aka" => CampusRing.Unavailable,
            _ => CampusRing.None
        };
    }

    private Dictionary<int, List<int>>? AddBodies(Skeleton3D rig, Prepared prepared)
    {
        var heightRoot = prepared.RigPrefix + "_N_zentai";
        Dictionary<int, List<int>>? outfitBonesBySource = null;
        foreach (var body in prepared.Bodies)
        {
            if (body.Source.Meshes.Count == 0 && body.Source.OutfitIndex > 0)
                continue;

            var footwear = new OutfitFootwear(body.Source.SupportedShoeModes);
            _outfitFootwear.Add(footwear);
            int outfitIndex = body.Source.OutfitIndex;
            Dictionary<string, int>? outfitBones = outfitIndex == 0 ? null : new(StringComparer.Ordinal);
            AddBones(body.Source.Model.Root, -1, true);
            foreach (var mesh in body.Source.Meshes)
            {
                var frame = mesh.Frame;
                var visibility = mesh.Visibility;
                var palette = visibility.OutdoorShoePalette == true ? body.OutdoorPalette : body.Palette;
                var suffix = visibility.OutdoorShoePalette == true ? "Outdoor" : "";
                int frameBone = BoneIndex(frame.Name);
                Node3D instance;
                if (frame.Bones.Length == 0)
                {
                    var mount = new BoneAttachment3D { Name = frame.Name + suffix + "Mount", BoneName = rig.GetBoneName(frameBone) };
                    rig.AddChild(mount);
                    mount.AddChild(Mesh(body.Source.Model, frame, palette));
                    instance = mount;
                }
                else
                {
                    var skin = new Skin();
                    var slots = new Dictionary<int, int>(frame.Bones.Length);
                    foreach (var bone in frame.Bones)
                    {
                        int skeletonBone = BoneIndex(bone.Name);
                        if (skeletonBone >= 0)
                        {
                            slots[bone.VertexBoneIndex] = skin.GetBindCount();
                            skin.AddBind(skeletonBone, bone.Bind);
                        }
                    }

                    int fallback = skin.GetBindCount();
                    skin.AddBind(frameBone, Transform3D.Identity);
                    var skinned = Mesh(body.Source.Model, frame, palette, new MeshBones(slots, fallback));
                    skinned.Name = frame.Name + suffix;
                    skinned.Skin = skin;
                    skinned.Skeleton = new NodePath("..");
                    rig.AddChild(skinned);
                    instance = skinned;
                }

                if (mesh.Part is { } part)
                    CharacterMeshVisibility.Tag(instance, part);
                if (mesh.VisibilityOverride is { } edited)
                    CharacterMeshVisibility.SetOverride(instance, edited);

                var ring = Ring(frame.Name);
                if (frame.Name == "LP_O_bag00")
                {
                    _bagMeshes.Add(instance);
                    instance.Visible = CharacterMeshVisibility.Visible(instance, false);
                }
                else if (ring != CampusRing.None)
                {
                    _rings[ring] = instance;
                }
                else if (visibility.RoomModes != AllFootwearModesMask || visibility.ShoeModes != AllFootwearModesMask || visibility.OutdoorShoePalette is not null)
                {
                    footwear.Meshes.Add(new(instance, visibility));
                }
            }

            int BoneIndex(string name)
            {
                return outfitBones is not null && outfitBones.TryGetValue(name, out int bone) ? bone : rig.FindBone(name);
            }

            void AddBones(XxFrame frame, int parent, bool modelRoot)
            {
                var rest = modelRoot && !frame.AauTransformParent ? Transform3D.Identity : frame.Transform;
                if (frame.Name == heightRoot)
                    rest.Basis = Basis.FromScale(Vector3.One * prepared.HeightScale);

                int bone = outfitBones is null ? -1 : rig.FindBone(frame.Name);
                bool separate = bone >= 0 && (rig.GetBoneParent(bone) != parent || !rig.GetBoneRest(bone).IsEqualApprox(rest));
                if (bone < 0 || separate)
                {
                    string name = frame.Name;
                    int nextBone = rig.GetBoneCount();
                    if (separate)
                    {
                        name = $"Outfit{outfitIndex + 1}_{name}";
                        while (rig.FindBone(name) >= 0)
                            name += "_";

                        outfitBonesBySource ??= [];
                        if (!outfitBonesBySource.TryGetValue(bone, out var bindings))
                            outfitBonesBySource.Add(bone, bindings = []);
                        bindings.Add(nextBone);
                    }

                    bone = nextBone;
                    rig.AddBone(name);
                    rig.SetBoneParent(bone, parent);
                    rig.SetBoneRest(bone, rest);
                    rig.SetBonePose(bone, rest);
                }

                outfitBones?[frame.Name] = bone;
                foreach (var child in frame.Children)
                    AddBones(child, bone, modelRoot && frame.AauTransformParent);
            }
        }

        return outfitBonesBySource;
    }
}
