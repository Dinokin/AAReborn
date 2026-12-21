using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly Dictionary<SequenceClip, EncounterBinding> _encounters = [];
    private IReadOnlyList<EncounterStyle>? _positions;
    private IReadOnlyList<EncounterStyle> Positions => _positions ??= OriginalEncounterCatalog.LoadStyles(Assets.Instance.ReadMember);

    private string EncounterTitle(SequenceClip clip)
    {
        try
        {
            var source = EncounterMotion.PositionSource.Decode(Positions, clip.Take);

            return $"{source.Style.Name} · XA {clip.Take % CharacterPose.ClipCount} · {source.PrimaryHeight}{source.SecondaryHeight}\nS · {Sequence.Roles[clip.Role].Name}\nU · {Sequence.Roles[clip.Partner].Name}";
        }
        catch (Exception error) when (IsFileError(error))
        {
            return error.Message;
        }
    }

    private void EncounterClips()
    {
        var open = new Button
        {
            Text = "Add encounter motion"
        };

        _properties.AddChild(open);
        open.Pressed += Open;

        void Open()
        {
            TryFileAction(BuildPicker, "");
        }

        void BuildPicker(string unused)
        {
            IReadOnlyList<EncounterStyle> positions = Positions;
            var picker = new VBoxContainer();
            _properties.AddChild(picker);
            _properties.MoveChild(picker, open.GetIndex());
            open.Hide();

            var actors = new List<SceneEntry?>
            {
                null
            };

            foreach (SceneEntry entry in _byId.Values)
            {
                if (entry.Visual is PoserCharacter)
                    actors.Add(entry);
            }

            var order = new Label();

            var segments = new OptionButton
            {
                FitToLongestItem = false,
                AccessibilityName = "Encounter segment"
            };

            var add = new Button
            {
                Text = "Insert segment",
                Disabled = true
            };

            OptionButton initiator = RolePicker("Initiator");
            OptionButton recipient = RolePicker("Recipient");

            var style = new OptionButton
            {
                FitToLongestItem = false,
                AccessibilityName = "Position"
            };

            picker.AddChild(style);

            foreach (EncounterStyle position in positions)
                style.AddItem($"{position.Name} · {position.Stem}");

            style.ItemSelected += ClearSegments;

            var check = new Button
            {
                Text = "Find available segments"
            };

            picker.AddChild(check);
            picker.AddChild(order);
            picker.AddChild(segments);
            picker.AddChild(add);
            SceneEntry? primary = null;
            SceneEntry? secondary = null;
            var initiatorPrimary = false;
            EncounterMotion.PositionSource source = default;
            Dictionary<int, float> durations = [];
            check.Pressed += FindSegments;
            add.Pressed += Insert;

            OptionButton RolePicker(string title)
            {
                picker.AddChild(new Label
                {
                    Text = title
                });

                var choice = new OptionButton
                {
                    AccessibilityName = title,
                    FitToLongestItem = false
                };

                picker.AddChild(choice);

                foreach (SceneEntry? actor in actors)
                    choice.AddItem(actor?.Item.Name ?? "Unassigned");

                choice.ItemSelected += ClearSegments;

                return choice;
            }

            void ClearSegments(long index)
            {
                order.Text = "";
                segments.Clear();
                add.Disabled = true;
            }

            void FindSegments()
            {
                TryFileAction(Resolve, "");
            }

            void Resolve(string path)
            {
                ClearSegments(0);
                SceneEntry? first = actors[initiator.Selected];
                SceneEntry? second = actors[recipient.Selected];

                if (first == second)
                    throw new InvalidDataException("Select one or two distinct characters.");

                EncounterStyle position = positions[style.Selected];
                int firstGender = (first?.Visual as PoserCharacter)?.Document.Gender ?? 0;
                int secondGender = (second?.Visual as PoserCharacter)?.Document.Gender ?? 1;
                initiatorPrimary = firstGender == secondGender ? position.ForcedPrimaryGender != 1 : firstGender == (position.ForcedPrimaryGender ?? 0);
                primary = initiatorPrimary ? first : second;
                secondary = initiatorPrimary ? second : first;
                source = new EncounterMotion.PositionSource(position, Height(primary), Height(secondary));
                durations = source.Segments();
                order.Text = initiatorPrimary ? "S · Initiator   U · Recipient" : "S · Recipient   U · Initiator";

                foreach ((int slot, float duration) in durations)
                    segments.AddItem($"XA {slot} · {duration:0.###} s", slot);

                add.Disabled = false;
            }

            void Insert()
            {
                int slot = segments.GetSelectedId();
                float duration = durations[slot];
                PoserSequence sequence = Sequence;
                Guid primaryId = Assign(primary, initiatorPrimary ? "Initiator" : "Recipient");
                Guid secondaryId = Assign(secondary, initiatorPrimary ? "Recipient" : "Initiator");

                var clip = new SequenceClip(primaryId, "", source.Take(slot), Seconds)
                {
                    Kind = SequenceSource.Encounter,
                    Partner = secondaryId,
                    Out = duration,
                    Length = duration
                };

                _sequencePage = SequencePage.Clips;

                EditSequence(sequence with
                {
                    Clips = sequence.Clips.Add(clip)
                });

                Guid Assign(SceneEntry? entry, string name)
                {
                    if (entry != null)
                    {
                        Guid role = SequenceRoleId(entry.Item);
                        sequence = WithTarget(sequence, role, entry.Item);

                        return role;
                    }

                    var id = Guid.NewGuid();

                    sequence = sequence with
                    {
                        Roles = sequence.Roles.Add(id, new SequenceRole(Guid.Empty, PoserItemKind.Character, name))
                    };

                    return id;
                }
            }

            static int Height(SceneEntry? entry) => entry?.Visual is PoserCharacter actor ? (int)actor.Document.Get("height") : 1;
        }
    }

    private void SampleEncounter(in EncounterPair pair)
    {
        SequenceClip clip = pair.Clip;
        SequencePlayer? first = pair.First;
        SequencePlayer? second = pair.Second;
        bool sampleFirst = first?.Previous == clip;
        bool sampleSecond = second?.Previous == clip;

        if (!sampleFirst && !sampleSecond)
            return;

        float seconds = sampleFirst ? first!.BodyTime : second!.BodyTime;

        if (float.IsNaN(seconds))
            return;

        SceneEntry? primary = first?.Entry;
        SceneEntry? secondary = second?.Entry;
        var rigs = new EncounterMotion.PositionRigs((primary?.Visual as PoserCharacter)?.Rig, (secondary?.Visual as PoserCharacter)?.Rig);

        if (rigs == default)
            return;

        if (!_encounters.TryGetValue(clip, out EncounterBinding? binding) || binding.Rigs != rigs)
        {
            EncounterMotion.PositionSegment? segment = null;

            try
            {
                segment = EncounterMotion.PositionSource.Decode(Positions, clip.Take).Bind(clip.Take, rigs.Primary, rigs.Secondary);
            }
            catch (Exception error) when (IsFileError(error))
            {
                Notice(error.Message);
            }

            _encounters[clip] = binding = new EncounterBinding(rigs, segment);
        }

        if (binding.Segment == null)
            return;

        if (sampleSecond && rigs.Primary != null && rigs.Secondary != null)
            secondary!.Pivot.GlobalTransform = primary!.Pivot.GlobalTransform;

        binding.Segment.Sample(seconds, sampleFirst, sampleSecond);
    }

    private readonly record struct EncounterPair(SequenceClip Clip, SequencePlayer? First, SequencePlayer? Second);

    private sealed record EncounterBinding(EncounterMotion.PositionRigs Rigs, EncounterMotion.PositionSegment? Segment);
}