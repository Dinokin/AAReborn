using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private string EncounterTitle(SequenceClip clip)
    {
        try
        {
            var source = EncounterMotion.PositionSource.Decode(_playback.Sources.Positions, clip.Take);

            return $"{source.Style.Name} · XA {clip.Take % CharacterPose.ClipCount} · {source.PrimaryHeight}{source.SecondaryHeight}";
        }
        catch (Exception error) when (IsFileError(error))
        {
            return error.Message;
        }
    }

    private void EncounterClips(SceneEntry owner)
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
            IReadOnlyList<EncounterStyle> positions = _playback.Sources.Positions;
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
            initiator.Select(actors.IndexOf(owner));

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
                PoserPerformance next = _performance ?? new PoserPerformance();

                var clip = new SequenceClip(SequenceSource.Encounter, "", duration)
                {
                    Take = source.Take(slot),
                    Link = Guid.NewGuid()
                };

                Append(primary, clip);

                Append(secondary, clip with
                {
                    Secondary = true
                });

                _activeClip = next.Performers.GetValueOrDefault(owner.Item.Id)?.Clips.Length - 1 ?? 0;
                ChangePerformance(next);

                void Append(SceneEntry? entry, SequenceClip motion)
                {
                    if (entry == null)
                        return;

                    Guid id = entry.Item.Id;
                    PoserPerformerTracks tracks = next.Performers.GetValueOrDefault(id) ?? new PoserPerformerTracks();

                    next = next with
                    {
                        Performers = next.Performers.SetItem(id, tracks with
                        {
                            Clips = tracks.Clips.Add(motion)
                        })
                    };
                }
            }

            static int Height(SceneEntry? entry) => entry?.Visual is PoserCharacter actor ? (int)actor.Document.Get("height") : 1;
        }
    }
}