using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Encounters;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;
using static AAReborn.Ui.Encounter.EncounterPositionNames;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private string[]? _encounterNames;

    private string EncounterName(EncounterStyle style)
    {
        if (_encounterNames == null)
        {
            IReadOnlyList<EncounterStyle> positions = _playback.Sources.Positions;
            List<EncounterStyle>[] groups = GroupPositions(positions, null);
            bool extended = IsExtended(groups);
            var names = new string[positions.Count];

            for (var category = 0; category < groups.Length; category++)
            {
                List<EncounterStyle> choices = groups[category];
                int stride = HasClimaxTriplets((EncounterStyleCategory)category, choices) ? ClimaxTripletSize : 1;

                for (var row = 0; row < choices.Count; row += stride)
                {
                    string caption = PositionName(choices[row + stride - 1], extended);

                    for (var offset = 0; offset < stride; offset++)
                        names[choices[row + offset].NativeOrder] = caption;
                }
            }

            _encounterNames = names;
        }

        return $"{_encounterNames[style.NativeOrder]} · {style.Stem}";
    }

    private string EncounterTitle(SequenceClip clip)
    {
        try
        {
            var source = EncounterMotion.PositionSource.Decode(_playback.Sources.Positions, clip.Take);

            return EncounterName(source.Style);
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
                style.AddItem(EncounterName(position));

            var add = new Button
            {
                Text = "Insert motion"
            };

            picker.AddChild(add);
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

                return choice;
            }

            void Insert()
            {
                TryFileAction(Resolve, "");
            }

            void Resolve(string path)
            {
                SceneEntry? first = actors[initiator.Selected];
                SceneEntry? second = actors[recipient.Selected];

                if (first == second)
                    throw new InvalidDataException("Select one or two distinct characters.");

                EncounterStyle position = positions[style.Selected];
                int firstGender = (first?.Visual as PoserCharacter)?.Document.Gender ?? 0;
                int secondGender = (second?.Visual as PoserCharacter)?.Document.Gender ?? 1;
                bool initiatorPrimary = firstGender == secondGender ? position.ForcedPrimaryGender != 1 : firstGender == (position.ForcedPrimaryGender ?? 0);
                SceneEntry? primary = initiatorPrimary ? first : second;
                SceneEntry? secondary = initiatorPrimary ? second : first;
                var source = new EncounterMotion.PositionSource(position, Height(primary), Height(secondary));
                double duration = source.Duration();
                PoserPerformance next = _performance ?? new PoserPerformance();

                var clip = new SequenceClip(SequenceSource.Encounter, "", duration)
                {
                    Take = source.Take,
                    EncounterFace = true,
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