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

        internal OutfitBody ReadBody()
        {
            var outfit = _state.ReadOutfit(_member);
            bool undressed = _state.Clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear;
            string name = BodyName(undressed ? 0 : outfit.Style);
            var model = ReadModel(name, "jg2p01_");
            if (model is null)
            {
                name = BodyName(0);
                model = ReadModel(name, null);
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

            var meshes = new List<BodyMesh>(frames.Length);
            var footPrefix = RigPrefix + "_O_foot_";
            foreach (var frame in frames)
                if (frame.Surfaces.Length > 0)
                    AddFrame(frame);

            return new(model, outfit, meshes, supportedModes) { FrameNames = names };

            void AddFrame(XxFrame frame)
            {
                var frameName = frame.Name;
                var visibility = SelectFootwear(frameName, modes);
                if (visibility.RoomModes != 0 && visibility.ShoeModes != 0)
                {
                    if (frameName.StartsWith(footPrefix, StringComparison.Ordinal))
                    {
                        meshes.Add(new(frame, visibility with { OutdoorShoePalette = true }));
                        visibility = visibility with { OutdoorShoePalette = false };
                    }

                    meshes.Add(new(frame, visibility));
                }
            }

            XxModel? ReadModel(string name, string? registry)
            {
                var bytes = CharacterModel.ReadModelBytes(PlayPack, name, registry, Overrides);
                var model = bytes is null ? null : CharacterModel.ParseModel(name, bytes, Overrides);

                return model;
            }
        }

        private string BodyName(int style)
        {
            return FormattableString.Invariant($"{MeshPrefix}_{style:D2}_{Variant:D2}_{(int)_state.Clothing:D2}.xx");
        }
    }

    private static FootwearVisibility SelectFootwear(string frame, BodyVisibility[] modes)
    {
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

    private void AddBody(Skeleton3D rig, Prepared prepared)
    {
        var heightRoot = prepared.RigPrefix + "_N_zentai";
        var body = prepared.Body;
        _outfitFootwear = new(body.Source.SupportedShoeModes);
        AddBones(body.Source.Model.Root, -1, true);
        foreach (var mesh in body.Source.Meshes)
        {
            var frame = mesh.Frame;
            var visibility = mesh.Visibility;
            var palette = visibility.OutdoorShoePalette == true ? body.OutdoorPalette : body.Palette;
            var suffix = visibility.OutdoorShoePalette == true ? "Outdoor" : "";
            int frameBone = rig.FindBone(frame.Name);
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
                    int skeletonBone = rig.FindBone(bone.Name);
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

            var ring = Ring(frame.Name);
            if (frame.Name == "LP_O_bag00")
            {
                _bagMeshes.Add(instance);
                instance.Visible = false;
            }
            else if (ring != CampusRing.None)
            {
                _rings[ring] = instance;
            }
            else if (visibility.RoomModes != AllFootwearModesMask || visibility.ShoeModes != AllFootwearModesMask || visibility.OutdoorShoePalette is not null)
            {
                _outfitFootwear.Meshes.Add(new(instance, visibility));
            }
        }

        void AddBones(XxFrame frame, int parent, bool modelRoot)
        {
            var rest = modelRoot && !frame.AauTransformParent ? Transform3D.Identity : frame.Transform;
            if (frame.Name == heightRoot)
                rest.Basis = Basis.FromScale(Vector3.One * prepared.HeightScale);

            int bone = rig.GetBoneCount();
            rig.AddBone(frame.Name);
            rig.SetBoneParent(bone, parent);
            rig.SetBoneRest(bone, rest);
            rig.SetBonePose(bone, rest);
            foreach (var child in frame.Children)
                AddBones(child, bone, modelRoot && frame.AauTransformParent);
        }
    }
}
