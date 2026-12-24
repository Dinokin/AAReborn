using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.LowDetail;

public partial class CampusAvatar
{
    private const int HiddenSkirt = -1;
    private const int BindingBatchSize = 32;
    private const string BagFrame = "LP_O_bag00";

    internal bool CanReuseAppearance(CharacterAppearanceState appearance) => Appearance == appearance || CanChangeWardrobe(appearance);

    private bool CanChangeWardrobe(CharacterAppearanceState appearance)
    {
        if (Appearance !=
            appearance with
            {
                Skirt = Appearance.Skirt,
                Clothing = Appearance.Clothing
            })
            return false;

        if (CurrentPreparation == Preparation.Detailed)
            return !UsesOriginal && _campusModel is not null && _campusModel.Sources.Matches(_member, appearance.ResolveStyle(_member));

        return !LoadingModel && UsesOriginal && Appearance.Clothing == appearance.Clothing && OriginalSkirt(Appearance, _gender, _member) == OriginalSkirt(appearance, _gender, _member);
    }

    internal bool TryApplyAppearance(CharacterAppearanceState appearance)
    {
        if (Appearance == appearance)
        {
            _pendingWardrobe = null;

            return true;
        }

        if (!CanChangeWardrobe(appearance))
            return false;

        if (Appearance.Clothing != appearance.Clothing || LoadingModel)
        {
            _pendingWardrobe = appearance;

            return true;
        }

        _pendingWardrobe = null;

        if (!UsesOriginal && !_campusModel!.TryChangeClothing(this, appearance))
            return false;

        Appearance = appearance;

        return true;
    }

    private static SkirtLength? OriginalSkirt(CharacterAppearanceState appearance, int gender, RosterMember member, WardrobeOutfit? outfit = null)
    {
        if (gender == 0 || appearance.Clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear || appearance.Skirt == HiddenSkirt)
            return null;

        // The original campus model shares the long mesh with the raised skirt.
        int length = appearance.Skirt ?? (outfit ?? appearance.ReadOutfit(member)).SkirtLength;

        return length == (int)SkirtLength.Standard ? SkirtLength.Standard : SkirtLength.Long;
    }

    private static FootwearVisibility SelectFootwear(string frame, BodyVisibility[] modes)
    {
        var roomModes = 0;
        var shoeModes = 0;

        for (var mode = 0; mode < modes.Length; mode++)
        {
            if (!modes[mode].HiddenBody.Contains(frame))
                roomModes |= 1 << mode;

            if (!modes[mode].HiddenShoes.Contains(frame))
                shoeModes |= 1 << mode;
        }

        return new FootwearVisibility(roomModes, shoeModes);
    }

    private static bool IsProp(string frame) => frame == BagFrame || Ring(frame) != CampusRing.None;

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

    private static void AddBones(CharacterSkeleton rig, Prepared prepared)
    {
        string heightRoot = prepared.RigPrefix + "_N_zentai";
        Span<CharacterSkeleton.CampusFrame> frames = stackalloc CharacterSkeleton.CampusFrame[BindingBatchSize];
        var pending = 0;
        AddFrame(prepared.Body.Source.Model.Root, -1, true, frames);

        if (pending != 0)
            rig.AddCampusFrames(frames[..pending]);

        void AddFrame(XxFrame frame, int parent, bool modelRoot, Span<CharacterSkeleton.CampusFrame> batch)
        {
            int bone = rig.GetBoneCount();
            rig.RegisterName(frame.Name);

            batch[pending++] = new CharacterSkeleton.CampusFrame
            {
                Local = frame.Transform,
                Parent = parent,
                Identity = modelRoot && !frame.AauTransformParent ? 1 : 0,
                ScaleHeight = frame.Name == heightRoot ? 1 : 0,
                Height = prepared.HeightScale
            };

            if (pending == batch.Length)
            {
                rig.AddCampusFrames(batch);
                pending = 0;
            }

            foreach (XxFrame child in frame.Children)
                AddFrame(child, bone, modelRoot && frame.AauTransformParent, batch);
        }
    }

    private void AddBody(CharacterSkeleton rig, PreparedBody body)
    {
        if (UsesOriginal)
            _outfitFootwear = new OutfitFootwear(body.Source.SupportedShoeModes);

        Span<NativeAnimation.RestBind> bindings = stackalloc NativeAnimation.RestBind[BindingBatchSize];
        MeshInstance3D? outdoorFoot = null;

        foreach (BodyMesh mesh in body.Source.Meshes)
        {
            XxFrame frame = mesh.Frame;
            FootwearVisibility visibility = mesh.Visibility;
            CampusAvatarMaterials palette = visibility.OutdoorShoePalette == true ? body.OutdoorPalette! : body.Palette;
            string suffix = visibility.OutdoorShoePalette == true ? "Outdoor" : "";
            int frameBone = rig.FindBone(frame.Name);
            Node3D instance;

            if (frame.Bones.Length == 0)
            {
                var mount = new CharacterMount
                {
                    Name = frame.Name + suffix + "Mount",
                    BoneName = rig.GetBoneName(frameBone)
                };

                rig.AddChild(mount);
                MeshInstance3D rigid = outdoorFoot is null ? Mesh(body.Source.Model, frame, palette) : IndoorFoot(frame, outdoorFoot);
                mount.AddChild(rigid);
                outdoorFoot = visibility.OutdoorShoePalette == true ? rigid : null;
                instance = mount;
            }
            else if (outdoorFoot is not null)
            {
                MeshInstance3D indoor = IndoorFoot(frame, outdoorFoot);
                indoor.Skin = outdoorFoot.Skin;
                indoor.Skeleton = outdoorFoot.Skeleton;
                rig.AddChild(indoor);
                instance = indoor;
                outdoorFoot = null;
            }
            else
            {
                var skin = new Skin();
                var slots = new Dictionary<int, int>(frame.Bones.Length);

                var fallback = 0;
                var count = 0;

                foreach (XxBone bone in frame.Bones)
                {
                    int skeletonBone = rig.FindBone(bone.Name);

                    if (skeletonBone < 0)
                        continue;

                    slots[bone.VertexBoneIndex] = fallback++;
                    bindings[count++] = new NativeAnimation.RestBind(bone.Bind, skeletonBone);

                    if (count == BindingBatchSize)
                    {
                        NativeAnimation.BindRest(skin, bindings);
                        count = 0;
                    }
                }

                bindings[count++] = new NativeAnimation.RestBind(Transform3D.Identity, frameBone);
                NativeAnimation.BindRest(skin, bindings[..count]);
                MeshInstance3D skinned = Mesh(body.Source.Model, frame, palette, new MeshBones(slots, fallback));
                skinned.Name = frame.Name + suffix;
                skinned.Skin = skin;
                skinned.Skeleton = new NodePath("..");
                rig.AddChild(skinned);
                instance = skinned;
                outdoorFoot = visibility.OutdoorShoePalette == true ? skinned : null;
            }

            CampusRing ring = Ring(frame.Name);

            if (frame.Name == BagFrame)
            {
                _bagMeshes.Add(instance);
                instance.Visible = _bagVisible;
            }
            else if (ring != CampusRing.None)
            {
                _rings[ring] = instance;
                instance.Visible = _ring == ring;
            }
            else
            {
                _originalMeshes.Add(instance);

                if (visibility.RoomModes != AllFootwearModesMask || visibility.ShoeModes != AllFootwearModesMask || visibility.OutdoorShoePalette is not null)
                    _outfitFootwear.Meshes.Add(new FootwearMesh(instance, visibility));
            }
        }

        MeshInstance3D IndoorFoot(XxFrame frame, MeshInstance3D outdoor)
        {
            var indoor = new CharacterSurface
            {
                Name = frame.Name,
                Mesh = outdoor.Mesh
            };

            var index = 0;

            foreach (XxSurface surface in frame.Surfaces)
            {
                if (surface.MaterialIndex < 0 || surface.Vertices.Length == 0 || surface.Indices.Length == 0)
                    continue;

                Material material = body.Palette.Get(body.Source.Model, body.Source.Model.Materials[surface.MaterialIndex], surface);
                indoor.SetSurfaceOverrideMaterial(index++, material);
            }

            return indoor;
        }
    }

    private sealed class OutfitSelection
    {
        private readonly ReadOnlyMemory<byte> _fields;
        private readonly RosterMember _member;
        private readonly CharacterAppearanceState _state;

        internal OutfitSelection(RosterMember member, CharacterAppearanceState state, AauMemberAppearance? style, Preparation preparation)
        {
            _member = member;

            _state = state with
            {
                Style = style,
                UseStoredStyle = true
            };

            byte[] card = style?.NativeCard ?? member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
            _fields = card.AsMemory(RosterCard.PreviewLength(card));
            Overrides = CardModelOverrides.FromMember(member, style);
            Gender = style is null ? member.Gender : RosterCard.CardGender(card);
            Height = RosterCard.ReadCampusBodyVariantField(Fields, Gender != 0);
            Variant = Gender == 0 ? Height : Fields[OriginalCardFields.Figure];
            Parts = OriginalCampusAvatarTables.ReadParts(Gender, Overrides, preparation != Preparation.Detailed);
        }

        internal ReadOnlySpan<byte> Fields => _fields.Span;
        internal CardModelOverrides? Overrides { get; }
        internal OriginalCampusAvatarTables.PartsTable Parts { get; }
        internal int Gender { get; }
        internal int Height { get; }
        internal int Variant { get; }
        internal string MeshPrefix => Gender == 0 ? "LS00" : "LA00";
        internal string RigPrefix => Gender == 0 ? "LPS" : "LPA";

        internal OutfitBody ReadBody(Preparation preparation)
        {
            WardrobeOutfit outfit = _state.ReadOutfit(_member);
            bool undressed = _state.Clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear;
            string name = BodyName(undressed ? 0 : outfit.Style);
            XxModel? model = ReadModel(name, "jg2p01_");

            if (model is null)
            {
                name = BodyName(0);
                model = ReadModel(name, null);

                if (model is null)
                    throw new InvalidDataException($"Missing character model '{name}'.");
            }

            if (preparation == Preparation.Detailed)
            {
                // DEVIATION: AA2 renders the whole low-detail model. High-detail mode only needs its source rig, bag and selection rings.
                var props = new List<BodyMesh>();
                var boneNames = new HashSet<string>(StringComparer.Ordinal);

                foreach (XxFrame frame in CharacterModel.Frames(model.Root))
                {
                    boneNames.Add(frame.Name);

                    if (frame.Surfaces.Length != 0 && IsProp(frame.Name))
                        props.Add(new BodyMesh(frame, default));
                }

                return new OutfitBody(model, outfit, props, 0)
                {
                    FrameNames = boneNames
                };
            }

            XxFrame[] frames = CharacterModel.Frames(model.Root).ToArray();
            var names = frames.Select(static frame => frame.Name).ToHashSet(StringComparer.Ordinal);

            var selection = new BodyFrameSelection(names, Parts.FrameGroups!, RigPrefix + "_O_", Gender)
            {
                SkirtLength = OriginalSkirt(_state, Gender, _member, outfit),
                Detail = Fields[OriginalCardFields.TanType]
            };

            bool naked = _state.Clothing == ClothingPreviewState.Naked;
            int socks = naked ? 0 : outfit.Socks;
            int indoor = naked ? 0 : outfit.IndoorShoes;
            int outdoor = naked ? 0 : outfit.OutdoorShoes;
            int socksOnly = naked ? 0 : SocksOnlyShoeSelection;
            BodyVisibility[] modes = socks == 0 ? BodyModes(selection, socks, [indoor, outdoor, socksOnly, 0]) : [.. BodyModes(selection, socks, [indoor, outdoor, socksOnly]), BodyModes(selection, 0, [0])[0]];
            var supportedModes = 0;

            for (var mode = 0; mode < modes.Length; mode++)
            {
                if (modes[mode].RequestedShoesAvailable)
                    supportedModes |= 1 << mode;
            }

            var meshes = new List<BodyMesh>(frames.Length);
            string footPrefix = RigPrefix + "_O_foot_";

            foreach (XxFrame frame in frames)
            {
                if (frame.Surfaces.Length > 0 && (preparation != Preparation.RestoreOriginal || !IsProp(frame.Name)))
                    AddFrame(frame);
            }

            return new OutfitBody(model, outfit, meshes, supportedModes)
            {
                FrameNames = names
            };

            void AddFrame(XxFrame frame)
            {
                string frameName = frame.Name;
                FootwearVisibility visibility = SelectFootwear(frameName, modes);

                if (visibility.RoomModes != 0 && visibility.ShoeModes != 0)
                {
                    if (frameName.StartsWith(footPrefix, StringComparison.Ordinal))
                    {
                        meshes.Add(new BodyMesh(frame, visibility with
                        {
                            OutdoorShoePalette = true
                        }));

                        visibility = visibility with
                        {
                            OutdoorShoePalette = false
                        };
                    }

                    meshes.Add(new BodyMesh(frame, visibility));
                }
            }

            XxModel? ReadModel(string name, string? registry)
            {
                byte[]? bytes = CharacterModel.ReadModelBytes(PlayPack, name, registry, Overrides);
                XxModel? model = bytes is null ? null : CharacterModel.ParseModel(name, bytes, Overrides);

                return model;
            }
        }

        private string BodyName(int style) => FormattableString.Invariant($"{MeshPrefix}_{style:D2}_{Variant:D2}_{(int)_state.Clothing:D2}.xx");
    }
}