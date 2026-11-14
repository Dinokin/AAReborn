using System.Buffers.Binary;
using System.Text;
using Godot;

internal sealed class EncounterMotion
{
    private const string Archive = "jg2p09_02_00";
    private const string Tables = "jg2p09_00_00";
    private const string Neck = "a01_J_Neck_03";
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

    private readonly Role _initiator;
    private readonly Role _recipient;
    private Role _primary;
    private Role _feminineRole;
    private bool _rolesSwapped;
    private int _maleDisplay;
    private EncounterStyle? _style;

    private EncounterMotion(Role primary, Role secondary, bool initiatorPrimary)
    {
        _primary = primary;
        _feminineRole = secondary;
        _initiator = initiatorPrimary ? primary : secondary;
        _recipient = initiatorPrimary ? secondary : primary;
        IntroCameraId = primary.Slot;
    }

    internal Node3D Initiator
    {
        get
        {
            return _initiator.Model;
        }
    }

    internal Node3D Recipient
    {
        get
        {
            return _recipient.Model;
        }
    }

    internal int IntroCameraId
    {
        get;
    }
    internal double Duration
    {
        get
        {
            return Math.Max(_initiator.Duration, _recipient.Duration);
        }
    }

    internal bool InitiatorIsPrimary
    {
        get
        {
            return _primary == _initiator;
        }
    }

    internal static EncounterMotion Build(
        RosterMember initiator,
        RosterMember recipient,
        CampusEncounterRoute route = CampusEncounterRoute.Invitation,
        int useCase = 0,
        CharacterLightingBinding? initiatorLighting = null,
        CharacterLightingBinding? recipientLighting = null)
    {
        if (initiator.Gender is not (0 or 1) || recipient.Gender is not (0 or 1) ||
            initiator.Gender == 0 && recipient.Gender == 0)
        {
            throw new InvalidDataException("The original detailed encounter requires a female participant.");
        }

        // The original selector orders mixed pairs with the female character in the U role (0x48DEE0).
        bool initiatorPrimary = recipient.Gender == 1;
        var primary = initiatorPrimary ? initiator : recipient;
        var secondary = initiatorPrimary ? recipient : initiator;
        var (stem, heightMask) = ReadFilename("【導入】");
        var intro = SelectIntro(
            initiator.Gender,
            secondary,
            primary.Gender == secondary.Gender,
            route);
        // Native intro loader 0x4815B0 orders the two digits by animation role.
        int primaryHeight = (heightMask & 1) == 0 ? 1 : Height(primary);
        int secondaryHeight = (heightMask & 2) == 0 ? 1 : Height(secondary);
        var suffix = FormattableString.Invariant($"{stem}{primaryHeight}{secondaryHeight}.xa");
        var primaryMotion = Motion.Read(Archive, "S" + suffix, intro.Slot);
        var secondaryMotion = Motion.Read(Archive, "U" + suffix, intro.Slot);
        var primaryRole = new Role(
            primary,
            useCase,
            primaryMotion,
            new(BodyVariant: 1, LiftSkirt: intro.LiftSkirt),
            initiatorPrimary ? initiatorLighting : recipientLighting);
        try
        {
            var secondaryRole = new Role(
                secondary,
                useCase,
                secondaryMotion,
                new(BodyVariant: intro.HalfDress ? 2 : 1, LiftSkirt: intro.LiftSkirt),
                initiatorPrimary ? recipientLighting : initiatorLighting);
            var encounter = new EncounterMotion(primaryRole, secondaryRole, initiatorPrimary);
            if (GameSettings.Instance?.GetValue("system", "boy_transparency_enabled").AsBool() == true)
            {
                encounter._maleDisplay = 2;
            }

            encounter.ApplyMaleDisplay();

            return encounter;
        }
        catch
        {
            primaryRole.Model.Free();
            throw;
        }
    }

    internal void StartPosition(EncounterStyle style, int? slot = null, bool swapRoles = false)
    {
        var primary = _primary;
        var secondary = primary == _initiator ? _recipient : _initiator;
        var feminine = _feminineRole;
        if (swapRoles != _rolesSwapped)
        {
            (primary, secondary) = (secondary, primary);
            if (primary.Member.Gender == secondary.Member.Gender)
            {
                feminine = feminine == _initiator ? _recipient : _initiator;
            }
        }
        // Style priority uses the native 0/1 role assignment. Both characters can be female.
        if (style.ForcedPrimaryGender is { } gender && (primary == feminine) != (gender == 1))
        {
            (primary, secondary) = (secondary, primary);
        }

        var actSlots = EncounterStyle.LoadMotionSlots("【行為】");
        int motionSlot = slot ?? actSlots[0];
        string archive = FormattableString.Invariant($"jg2p09_{style.Category + 4:00}_00");
        string suffix = FormattableString.Invariant($"{style.Stem}_{Height(primary.Member)}{Height(secondary.Member)}.xa");
        var primaryMotion = ReadPosition("S" + suffix);
        var secondaryMotion = ReadPosition("U" + suffix);
        SetPairMotion(
            primary,
            primaryMotion,
            Outfit(primary, 1, style),
            secondary,
            secondaryMotion,
            Outfit(secondary, 2, style));
        _feminineRole = feminine;
        _rolesSwapped = swapRoles;
        _style = style;

        MotionSet ReadPosition(string member)
        {
            var bytes = Motion.ReadMember(archive, member);
            var main = Motion.Read(bytes, member, motionSlot);
            if (style.Category >= 5)
            {
                return new(main);
            }

            var sequence = new LoopSequence(main);
            int current = motionSlot;
            while (!sequence.Clips.ContainsKey(current))
            {
                var clip = current == motionSlot ? main : Motion.Read(bytes, member, current);
                int index = Array.IndexOf(actSlots, current);
                bool variations = index is 0 or 1 && actSlots.Length == 6;
                sequence.Clips.Add(current, new(
                    clip,
                    variations ? Motion.ReadVariation(bytes, member, actSlots[index + 2]) : null,
                    variations ? Motion.ReadVariation(bytes, member, actSlots[index + 4]) : null,
                    sequence));
                if (clip.Cycles == 0 || clip.NextSlot is not { } next)
                {
                    break;
                }

                current = next;
            }

            return sequence.Clips[motionSlot];
        }

        static CharacterModel.EncounterOutfit Outfit(Role role, int roleBit, EncounterStyle style)
        {
            bool female = role.Member.Gender == 1;
            int body = role.Outfit.BodyVariant;
            // 0x4818F0 promotes a female role from 1/3 to 2/4 once and keeps the new body for later positions.
            if (female && (style.HalfDressRoles & roleBit) != 0 && body is 1 or 3)
            {
                body++;
            }

            return role.Outfit with
            {
                BodyVariant = body,
                LiftSkirt = female && (style.SkirtLiftRoles & roleBit) != 0
            };
        }
    }

    internal void StartOutsideFinish(int slot)
    {
        var primary = _primary;
        var secondary = primary == _initiator ? _recipient : _initiator;
        if (primary == _feminineRole)
        {
            (primary, secondary) = (secondary, primary);
        }

        var (stem, heightMask) = ReadFilename("【ブッカケ】");
        int primaryHeight = (heightMask & 1) == 0 ? 1 : Height(primary.Member);
        int secondaryHeight = (heightMask & 2) == 0 ? 1 : Height(secondary.Member);
        // 0x481770 attaches the same XA to both role rigs.
        string member = FormattableString.Invariant($"{stem}{primaryHeight}{secondaryHeight}.xa");
        var motions = new MotionSet(Motion.Read("jg2p09_03_00", member, slot));
        SetPairMotion(
            primary,
            motions,
            primary.Outfit,
            secondary,
            motions,
            secondary.Outfit);
    }

    private void SetPairMotion(
        Role primary,
        MotionSet primaryMotion,
        CharacterModel.EncounterOutfit primaryOutfit,
        Role secondary,
        MotionSet secondaryMotion,
        CharacterModel.EncounterOutfit secondaryOutfit)
    {
        var first = primary.Prepare(primaryMotion, primaryOutfit);
        Prepared second;
        try
        {
            second = secondary.Prepare(secondaryMotion, secondaryOutfit);
        }
        catch
        {
            if (first.Visual.Model.GetParent() is null)
            {
                first.Visual.Model.Free();
            }

            throw;
        }
        primary.Commit(first);
        secondary.Commit(second);
        primary.ResetLoopSequence(primaryMotion.Sequence);
        secondary.ResetLoopSequence(secondaryMotion.Sequence);
        _primary = primary;
        ApplyMaleDisplay();
        Sample(0);
    }

    internal EncounterWardrobeState WardrobeState(EncounterWardrobeControl control)
    {
        // 47F9A0 keeps visibility separate from enabled state. The selected female
        // role may change in a same-gender pair, so query it after each role swap.
        bool female = _feminineRole.Member.Gender == 1;
        bool visible = control switch
        {
            EncounterWardrobeControl.MaleDisplay => _initiator.Member.Gender != _recipient.Member.Gender,
            EncounterWardrobeControl.Skirt => female && _feminineRole.HasSkirt,
            _ => female,
        };
        if (control == EncounterWardrobeControl.Underwear)
        {
            int roleBit = _feminineRole == _primary ? 1 : 2;
            // 47F9A0 clears visibility byte ESP+37 here, not the enabled array
            // beginning at ESP+3C. Available clothing controls remain enabled.
            visible = visible && _feminineRole.Outfit.BodyVariant != 0 && _feminineRole.WardrobeStyle != 5 &&
                ((_style?.HalfDressRoles ?? 0) & roleBit) == 0;
        }

        return new(visible, true);
    }

    internal void ChangeWardrobe(EncounterWardrobeControl control)
    {
        if (WardrobeState(control) is not { Visible: true, Enabled: true })
        {
            return;
        }

        if (control == EncounterWardrobeControl.MaleDisplay)
        {
            var male = _initiator.Member.Gender == 0 ? _initiator : _recipient;
            if (male.Member.Gender != 0)
            {
                return;
            }

            int mode = (_maleDisplay + 1) % 4;
            bool sameBody = male.Outfit.BodyVariant == (mode == 0 ? 1 : 0);
            // 0x47EB50 cycles dressed, bare, translucent and hidden.
            if (mode != 3)
            {
                male.ChangeOutfit(male.Outfit with
                {
                    BodyVariant = mode == 0 ? 1 : 0,
                    Socks = mode == 0 ? null : 0,
                    Shoes = mode == 0 ? null : 0,
                });
            }

            if (mode != 3 && sameBody)
            {
                male.ResetLighting();
            }

            _maleDisplay = mode;
            ApplyMaleDisplay();

            return;
        }

        var female = _feminineRole;
        var outfit = female.Outfit;
        switch (control)
        {
            case EncounterWardrobeControl.Skirt:
                outfit = outfit with
                {
                    HideSkirt = !outfit.HideSkirt
                };
                break;
            case EncounterWardrobeControl.Shoes:
                female.CycleFootwear();

                return;
            case EncounterWardrobeControl.Underwear:
                outfit = outfit with
                {
                    BodyVariant = outfit.BodyVariant switch
                    {
                        1 => 2,
                        2 => 1,
                        3 => 4,
                        4 => 3,
                        _ => 0
                    }
                };
                break;
            case EncounterWardrobeControl.Outfit:
                female.CycleOutfit();

                return;
            default:
                return;
        }
        female.ChangeOutfit(outfit);
    }

    private void ApplyMaleDisplay()
    {
        var male = _initiator.Member.Gender == 0 ? _initiator : _recipient;
        if (male.Member.Gender == 0)
        {
            male.ApplyDisplay(_maleDisplay);
        }
    }

    internal void Sample(double elapsed)
    {
        _initiator.SampleCurrent(elapsed);
        _recipient.SampleCurrent(elapsed);
    }

    internal void SampleLoop(double elapsed, float variation, float axis)
    {
        variation = Mathf.Clamp(variation, 0, 1);
        axis = Mathf.Clamp(axis, 0, 1);
        // 0x495820 blends the two variation tracks in sequence using clip-relative frames.
        _initiator.SampleLoop(elapsed, variation * axis, variation * (1 - axis));
        _recipient.SampleLoop(elapsed, variation * axis, variation * (1 - axis));
    }

    private static int Height(RosterMember member)
    {
        if (member.NativeCard is not { } card)
        {
            throw new InvalidDataException("Encounter character card data is missing.");
        }

        int offset = RosterCard.PreviewLength(card) + 0x42a;
        if ((uint)offset >= card.Length || card[offset] > 2)
        {
            throw new InvalidDataException("Encounter character height has no original intro animation.");
        }

        return card[offset];
    }

    private static (string Stem, int HeightMask) ReadFilename(string section)
    {
        foreach (string[] row in ReadTable("H_FileName.lst"))
        {
            if (row.Length >= 3 && row[0] == section && row[1].Length > 0 && int.TryParse(row[2], out int mask))
            {
                return (row[1], mask);
            }
        }
        throw new InvalidDataException($"The original encounter filename '{section}' is missing.");
    }

    private readonly record struct Intro(int Slot, bool HalfDress, bool LiftSkirt);

    private static Intro SelectIntro(
        int initiatorGender,
        RosterMember secondary,
        bool femalePair,
        CampusEncounterRoute route)
    {
        int personalityGroup = CampusMotion.PersonalityMotionGroup(secondary.Personality);
        bool forced = route is CampusEncounterRoute.Forced or CampusEncounterRoute.ForcedByLovedOne;
        bool rut = GameSettings.Instance?.GetValue("additional", "everyone_in_mood").AsBool() ?? false;
        int highest = -1;
        var candidates = new List<Intro>();
        foreach (string[] row in ReadTable("H_Intro.lst"))
        {
            // 0x48DEE0 checks the recipient's motion group, force/interest flags and initiating gender.
            // Scene flags at +0x50/+0x60 and extra saved character conditions remain unset here.
            if (row.Length < 20 || row[2] is not ("着" or "半") || row[6 + personalityGroup] == "0" ||
                !Matches(row[11], forced) ||
                (row[12] != "-" && row[12] != (initiatorGender == 0 ? "男" : "女")) ||
                !Matches(row[13], rut) || !Matches(row[14], false) || row[15] != "-" ||
                !Matches(row[16], femalePair) || row[17] != "-" || row[18] != "-" ||
                !int.TryParse(row[19], out int priority) || priority < highest ||
                !int.TryParse(row[0], out int slot) || !CharacterPose.IsClipIndex(slot))
            {
                continue;
            }

            if (priority > highest)
            {
                candidates.Clear();
                highest = priority;
            }
            candidates.Add(new(slot, row[2] == "半", row[3] == "1"));
        }
        if (candidates.Count == 0)
        {
            throw new InvalidDataException("No original encounter intro matches the pair and route.");
        }

        return candidates[Random.Shared.Next(candidates.Count)];

        static bool Matches(string field, bool value)
        {
            return field == "-" || field == (value ? "1" : "0");
        }
    }

    private static IEnumerable<string[]> ReadTable(string member)
    {
        var bytes = Assets.Instance.ReadMember(Tables, member) ??
            throw new FileNotFoundException($"Original encounter table '{member}' is missing.", member);
        using var rows = new StringReader(ShiftJis.GetString(bytes));
        while (rows.ReadLine() is { } row)
        {
            yield return row.Split('\t', StringSplitOptions.TrimEntries);
        }
    }

    private sealed class Role
    {
        private readonly int _useCase;
        private readonly CharacterLightingBinding? _lighting;
        private Visual _visual = null!;
        private MotionSet _motions = null!;
        private double _elapsed;
        private float _firstWeight;
        private float _secondWeight;
        private int _footwear;
        private int _outerwear;
        private LoopSequence? _loopSequence;
        private double _loopAbsolute;
        private double _loopElapsed;

        internal Role(
            RosterMember member,
            int useCase,
            Motion motion,
            CharacterModel.EncounterOutfit outfit,
            CharacterLightingBinding? lighting)
        {
            Member = member;
            _useCase = useCase;
            _lighting = lighting;
            Model = new Node3D
            {
                Name = "EncounterParticipant"
            };
            try
            {
                Commit(Prepare(new MotionSet(motion), outfit));
            }
            catch
            {
                Model.Free();
                throw;
            }
        }

        internal RosterMember Member
        {
            get;
        }
        internal Node3D Model
        {
            get;
        }
        internal CharacterModel.EncounterOutfit Outfit
        {
            get
            {
                return _visual.Outfit;
            }
        }

        internal bool HasSkirt
        {
            get
            {
                return _visual.Model.GetMeta("encounter_skirt_available", false).AsBool();
            }
        }

        internal int WardrobeStyle
        {
            get
            {
                return WardrobeFile.StyleId(WardrobeFile.Read(Member), _useCase);
            }
        }

        internal int Slot
        {
            get
            {
                return _motions.Main.Slot;
            }
        }

        internal double Duration
        {
            get
            {
                return _motions.Main.Duration;
            }
        }

        internal void ResetLoopSequence(LoopSequence? sequence)
        {
            _loopSequence = sequence;
            _loopAbsolute = 0;
            _loopElapsed = 0;
            _firstWeight = 0;
            _secondWeight = 0;
        }

        internal void SampleCurrent(double elapsed)
        {
            Sample(_loopSequence is null ? elapsed : _loopElapsed, _firstWeight, _secondWeight);
        }

        internal void SampleLoop(double elapsed, float firstWeight, float secondWeight)
        {
            if (_loopSequence is null)
            {
                Sample(elapsed, firstWeight, secondWeight);

                return;
            }
            _loopElapsed += Math.Max(0, elapsed - _loopAbsolute);
            _loopAbsolute = elapsed;
            var main = _motions.Main;
            if (main.Duration > 0 && main.Cycles > 0 && _loopElapsed > main.Duration * main.Cycles &&
                main.NextSlot is { } next && _loopSequence.Clips.TryGetValue(next, out var following))
            {
                // 6010F0 -> 600FF0 starts the configured successor at its own
                // boundary and resets the repeat counter; elapsed overshoot is discarded.
                Commit(Prepare(following, Outfit));
                _loopElapsed = 0;
            }
            Sample(_loopElapsed, firstWeight, secondWeight);
        }

        internal Prepared Prepare(MotionSet motions, CharacterModel.EncounterOutfit outfit)
        {
            if (_visual is { } existing && existing.Outfit == outfit)
            {
                return Bind(existing);
            }
            // Rebuilding clothing midway through a chained cycle must retain
            // the position's original fitting anchor, rather than refitting the
            // body against whichever half happens to be active at that instant.
            var visual = new Visual(
                Member,
                _useCase,
                motions.Sequence?.Initial ?? motions.Main,
                outfit,
                _lighting);
            try
            {
                return Bind(visual);
            }
            catch
            {
                visual.Model.Free();
                throw;
            }

            Prepared Bind(Visual visual)
            {
                return new(
                    visual,
                    motions,
                    visual.Bind(motions.Main),
                    motions.First is { } first ? visual.Bind(first) : [],
                    motions.Second is { } second ? visual.Bind(second) : []);
            }
        }

        internal void Commit(Prepared prepared)
        {
            if (_visual != prepared.Visual)
            {
                // A full body Spawn reloads XL. Skirt/footwear controls only
                // update parts in AA2; our technical rebuild must retain lights.
                if (_visual is null || _visual.Outfit.BodyVariant != prepared.Visual.Outfit.BodyVariant)
                {
                    ResetLighting();
                }

                if (_visual is { } prior)
                {
                    Model.RemoveChild(prior.Model);
                    prior.Model.Free();
                }
                _visual = prepared.Visual;
                Model.AddChild(_visual.Model);
            }
            _motions = prepared.Motions;
            _visual.SetTracks(prepared.Tracks, prepared.First, prepared.Second);
            Model.SetMeta("native_encounter_member", _motions.Main.Member);
            Model.SetMeta("native_encounter_slot", _motions.Main.Slot);
            Model.SetMeta("native_encounter_body_variant", Outfit.BodyVariant);
        }

        internal void ChangeOutfit(CharacterModel.EncounterOutfit outfit)
        {
            if (outfit == Outfit)
            {
                return;
            }

            Commit(Prepare(_motions, outfit));
            Sample(_elapsed, _firstWeight, _secondWeight);
        }

        internal void ResetLighting()
        {
            _lighting?.Actor.Reset();
        }

        internal void CycleFootwear()
        {
            var record = WardrobeFile.Read(Member).Slice(_useCase * WardrobeFile.RecordSize, WardrobeFile.RecordSize);
            int defaultSocks = record[5];
            int socks = Outfit.Socks ?? defaultSocks;
            int shoes = Outfit.Shoes ?? record[6];
            int mode = _footwear;
            while ((mode = (mode + 1) % 4) != 0)
            {
                if (mode == 1 ? shoes > 0 : mode == 2 ? socks > 0 || shoes > 0 : socks != defaultSocks || shoes > 0)
                {
                    break;
                }
            }
            ChangeOutfit(Outfit with
            {
                Socks = mode switch
                {
                    1 => socks,
                    2 => 0,
                    _ => null
                },
                Shoes = mode == 0 ? null : 0,
            });
            _footwear = mode;
        }

        internal void CycleOutfit()
        {
            var record = WardrobeFile.Read(Member).Slice(_useCase * WardrobeFile.RecordSize, WardrobeFile.RecordSize);
            int mode = (_outerwear + 1) % 4;
            if (record[0x49] == 0 && mode is 1 or 3)
            {
                mode = (mode + 1) % 4;
            }

            bool reduced = Outfit.BodyVariant is 2 or 4;
            ChangeOutfit(Outfit with
            {
                BodyVariant = mode switch
                {
                    0 => reduced ? 2 : 1,
                    2 => 0,
                    _ => reduced ? 4 : 3
                },
                HideSkirt = mode != 0,
                Socks = mode == 2 ? 0 : null,
                Shoes = mode != 0 ? 0 : null,
            });
            _outerwear = mode;
        }

        internal void ApplyDisplay(int mode)
        {
            _visual.Model.Visible = mode != 3;
            float transparency = mode == 2
                ? 1f - (GameSettings.Instance?.GetValue("system", "boy_opacity").AsSingle() ?? 80f) / 100f
                : 0f;
            foreach (var mesh in _visual.Model.GetChildren().OfType<MeshInstance3D>())
            {
                mesh.Transparency = transparency;
            }
        }

        internal void Sample(double elapsed, float firstWeight = 0, float secondWeight = 0)
        {
            _elapsed = elapsed;
            _firstWeight = firstWeight;
            _secondWeight = secondWeight;
            float frame = _motions.Main.Frame(elapsed);
            _visual.Sample(
                frame,
                Relative(_motions.First),
                Relative(_motions.Second),
                firstWeight,
                secondWeight);

            float Relative(Motion? variant)
            {
                return variant is null ? 0 :
                Mathf.Clamp(frame - _motions.Main.Start + variant.Start, variant.Start, variant.End);
            }
        }
    }

    private sealed class LoopSequence(Motion initial)
    {
        internal Motion Initial
        {
            get;
        } = initial;
        internal Dictionary<int, MotionSet> Clips
        {
            get;
        } = [];
    }

    private sealed record MotionSet(
        Motion Main,
        Motion? First = null,
        Motion? Second = null,
        LoopSequence? Sequence = null);
    private sealed record Prepared(
        Visual Visual,
        MotionSet Motions,
        BoundTrack[] Tracks,
        BoundTrack[] First,
        BoundTrack[] Second);
    private readonly record struct BoundTrack(int Bone, Track Track, Transform3D? Fit);

    private sealed class Visual
    {
        private Skeleton3D _rig = null!;
        private Node3D[] _attachments = [];
        private Transform3D[] _baseline = [];
        private readonly Dictionary<int, Transform3D> _fit = [];
        private BoundTrack[] _tracks = [];
        private BoundTrack[] _first = [];
        private BoundTrack[] _second = [];
        private int _neck;
        private Transform3D _neckInverse;

        internal Visual(
            RosterMember member,
            int useCase,
            Motion motion,
            CharacterModel.EncounterOutfit outfit,
            CharacterLightingBinding? lighting)
        {
            Outfit = outfit;
            var pose = motion.Tracks.ToDictionary(
                track => track.Name,
                track => track.At(motion.InitialFrame),
                StringComparer.Ordinal);
            Model = CharacterModel.Build(
                RosterCard.PreviewMember(member),
                useCase,
                outdoorShoes: false,
                editingPose: false,
                out _,
                conversationClip: null,
                out _,
                new CharacterModel.EncounterBinding(pose, BindRig, outfit),
                lighting: lighting);

            void BindRig(Skeleton3D rig, Node3D[] attachments, Transform3D initialNeck)
            {
                _rig = rig;
                _neck = rig.FindBone(Neck);
                _neckInverse = initialNeck.AffineInverse();
                _attachments = attachments;
                _baseline = Enumerable.Range(0, rig.GetBoneCount())
                    .Select(rig.GetBonePose)
                    .ToArray();
                if (member.Gender != 1)
                {
                    return;
                }

                foreach (var (name, unscaled) in pose)
                {
                    if (!name.StartsWith("a01_J_Mune", StringComparison.Ordinal) &&
                        !name.StartsWith("a01_J_Chiku", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int bone = rig.FindBone(name);
                    if (bone >= 0)
                    {
                        _fit[bone] = unscaled.AffineInverse() * _baseline[bone];
                    }
                }
            }
        }

        internal Node3D Model
        {
            get;
        }
        internal CharacterModel.EncounterOutfit Outfit
        {
            get;
        }

        internal BoundTrack[] Bind(Motion motion)
        {
            var bound = new List<BoundTrack>();
            foreach (var track in motion.Tracks)
            {
                int bone = _rig.FindBone(track.Name);
                if (bone >= 0)
                {
                    bound.Add(new(bone, track, _fit.TryGetValue(bone, out var fit) ? fit : null));
                }
            }
            if (_neck < 0 || bound.Count == 0)
            {
                throw new InvalidDataException($"Encounter animation '{motion.Member}' does not match its character rig.");
            }

            return bound.ToArray();
        }

        internal void SetTracks(BoundTrack[] tracks, BoundTrack[] first, BoundTrack[] second)
        {
            foreach (var track in _tracks)
            {
                _rig.SetBonePose(track.Bone, _baseline[track.Bone]);
            }

            foreach (var track in _first)
            {
                _rig.SetBonePose(track.Bone, _baseline[track.Bone]);
            }

            foreach (var track in _second)
            {
                _rig.SetBonePose(track.Bone, _baseline[track.Bone]);
            }

            _tracks = tracks;
            _first = first;
            _second = second;
        }

        internal void Sample(
            float frame,
            float firstFrame,
            float secondFrame,
            float firstWeight,
            float secondWeight)
        {
            foreach (var (bone, track, fit) in _tracks)
            {
                var pose = track.At(frame);
                _rig.SetBonePose(bone, fit is { } correction ? pose * correction : pose);
            }
            Blend(_first, firstFrame, firstWeight);
            Blend(_second, secondFrame, secondWeight);
            var neck = _rig.GetBoneGlobalPose(_neck);
            CharacterModel.MoveHead(_attachments, neck * _neckInverse);

            void Blend(BoundTrack[] tracks, float overlayFrame, float weight)
            {
                if (weight <= 0)
                {
                    return;
                }

                foreach (var (bone, track, fit) in tracks)
                {
                    var pose = track.At(overlayFrame);
                    if (fit is { } correction)
                    {
                        pose *= correction;
                    }

                    _rig.SetBonePose(bone, _rig.GetBonePose(bone).InterpolateWith(pose, weight));
                }
            }
        }
    }

    private sealed record Motion(
        string Member,
        int Slot,
        float Duration,
        float Start,
        float End,
        int Cycles,
        bool Reverse,
        Track[] Tracks,
        int? NextSlot = null)
    {
        internal float InitialFrame
        {
            get
            {
                return Reverse ? End : Start;
            }
        }

        internal float Frame(double elapsed)
        {
            double time = Math.Max(0, elapsed);
            double fraction = Duration == 0 ? 0 : Cycles > 0 && time >= Duration * Cycles ? 1 : time % Duration / Duration;

            return Mathf.Lerp(Start, End, (float)(Reverse ? 1 - fraction : fraction));
        }

        internal static byte[] ReadMember(string archive, string member)
        {
            return Assets.Instance.ReadMember(archive, member) ??
                throw new FileNotFoundException($"Original encounter animation '{member}' is missing.", member);
        }

        internal static Motion Read(string archive, string member, int slot)
        {
            return Read(ReadMember(archive, member), member, slot);
        }

        internal static Motion? ReadVariation(byte[] bytes, string member, int slot)
        {
            var clip = bytes.AsSpan(10 + slot * CharacterPose.ClipSize, CharacterPose.ClipSize);

            return clip.IndexOfAnyExcept((byte)0) < 0 ? null : Read(bytes, member, slot);
        }

        internal static Motion Read(byte[] bytes, string member, int slot)
        {
            if (!CharacterPose.IsAnimationOnly(bytes) || !CharacterPose.IsClipIndex(slot))
            {
                throw new InvalidDataException($"Original encounter animation '{member}' has an unsupported format.");
            }

            var clip = bytes.AsSpan(10 + slot * CharacterPose.ClipSize, CharacterPose.ClipSize);
            float duration = BinaryPrimitives.ReadSingleLittleEndian(clip[64..]);
            float start = BinaryPrimitives.ReadSingleLittleEndian(clip[72..]);
            float end = BinaryPrimitives.ReadSingleLittleEndian(clip[76..]);
            if (!float.IsFinite(duration) || !float.IsFinite(start) || !float.IsFinite(end) ||
                duration < 0 || start < 0 || end < start || duration == 0 && start == 0 && end == 0)
            {
                throw new InvalidDataException($"Original encounter animation '{member}' has an invalid clip window.");
            }

            int cycles = clip[80] != 1 ? 1 : clip[82] == 1 ? Math.Max(1, (int)clip[81]) : 0;
            int? nextSlot = clip[82] == 1 ? BinaryPrimitives.ReadInt32LittleEndian(clip[83..87]) : null;
            if (nextSlot is { } successor && !CharacterPose.IsClipIndex(successor))
            {
                throw new InvalidDataException($"Original encounter animation '{member}' has an invalid successor clip.");
            }

            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new BinaryReader(stream);
            stream.Position = 10 + CharacterPose.ClipCount * CharacterPose.ClipSize;
            int count = reader.ReadInt32();
            if (count is < 1 or > 8192)
            {
                throw new InvalidDataException($"Original encounter animation '{member}' has an invalid track count.");
            }

            var tracks = new List<Track>(count);
            for (int track = 0; track < count; track++)
            {
                var (name, keys, _) = CharacterPose.ReadTrackHeader(reader);
                long next = stream.Position + keys * (long)CharacterPose.KeySize;
                var retained = new List<Key>();
                Key? before = null;
                for (int index = 0; index < keys; index++)
                {
                    int frame = reader.ReadInt32();
                    var key = ReadKey(reader, frame);
                    if (frame < start)
                    {
                        before = key;
                        continue;
                    }
                    if (before is { } previous)
                    {
                        retained.Add(previous);
                        before = null;
                    }
                    retained.Add(key);
                    if (frame >= end)
                    {
                        break;
                    }
                }
                if (before is { } last)
                {
                    retained.Add(last);
                }

                if (retained.Count > 0)
                {
                    tracks.Add(new Track(name, retained.ToArray()));
                }

                stream.Position = next;
            }

            return new Motion(
                member,
                slot,
                duration,
                start,
                end,
                cycles,
                clip[87] == 1,
                tracks.ToArray(),
                nextSlot);
        }

        private static Key ReadKey(BinaryReader reader, int frame)
        {
            var rotation = new Quaternion(
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle());
            reader.BaseStream.Position += 8;

            return new Key(
                frame,
                rotation.Normalized(),
                CharacterPose.ReadVector(reader),
                CharacterPose.ReadVector(reader));
        }
    }

    private sealed record Track(string Name, Key[] Keys)
    {
        internal Transform3D At(float frame)
        {
            int upper = 0;
            while (upper < Keys.Length - 1 && Keys[upper].Frame < frame)
            {
                upper++;
            }

            var after = Keys[upper];
            var before = upper > 0 && after.Frame >= frame ? Keys[upper - 1] : after;
            float blend = before.Frame == after.Frame ? 0 : (frame - before.Frame) / (after.Frame - before.Frame);
            var rotation = before.Rotation.Slerp(after.Rotation, blend).Normalized();
            var scale = before.Scale.Lerp(after.Scale, blend);

            return new Transform3D(new Basis(rotation) * Basis.FromScale(scale), before.Position.Lerp(after.Position, blend));
        }
    }

    private readonly record struct Key(
        int Frame,
        Quaternion Rotation,
        Vector3 Position,
        Vector3 Scale);
}
