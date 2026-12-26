using System.Collections.Immutable;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private static readonly NumberRange SecondsRange = new(0, 86400, .001);
    private static readonly NumberRange SpeedRange = new(.1, 4, .05);

    private int _activeClip;
    private Guid _playlistOwner;

    private PoserSequence Sequence => _performance?.Sequence ?? PoserSequence.Empty;
    private double Seconds => _frame / VmdMotion.FramesPerSecond;

    private void ToggleField(string title, bool enabled, Action<bool> changed)
    {
        var toggle = new CheckBox
        {
            Text = title,
            ButtonPressed = enabled
        };

        _properties.AddChild(toggle);
        toggle.Toggled += changed.Invoke;
    }

    private void SetTracks(Guid owner, PoserPerformerTracks tracks)
    {
        PoserPerformance current = _performance ?? new PoserPerformance();

        PoserPerformance next = current with
        {
            Performers = tracks.HasTracks ? current.Performers.SetItem(owner, tracks) : current.Performers.Remove(owner)
        };

        ChangePerformance(next.HasTracks ? next : null);
    }

    private void MotionInspector(SceneEntry entry)
    {
        Guid id = entry.Item.Id;
        bool character = entry.Visual is PoserCharacter;
        PoserPerformerTracks tracks = _performance?.Performers.GetValueOrDefault(id) ?? new PoserPerformerTracks();
        ImmutableArray<SequenceClip> clips = tracks.Clips;

        if (_playlistOwner != id)
        {
            _activeClip = 0;
            _playlistOwner = id;
        }

        SectionTitle("Animation");

        if (tracks.HasTracks)
            ToggleField("Enable animation", tracks.Enabled, enabled => Save(tracks with
            {
                Enabled = enabled
            }));

        if (character && tracks.HasTracks)
        {
            var toggles = new HBoxContainer();
            _properties.AddChild(toggles);
            AddChannel(toggles, "Body", MotionChannels.Body);
            AddChannel(toggles, "Lips", MotionChannels.Lips);
            toggles = new HBoxContainer();
            _properties.AddChild(toggles);
            AddChannel(toggles, "Expressions", MotionChannels.Expression);
            AddChannel(toggles, "Gaze", MotionChannels.Gaze);
        }

        ActionButton(clips.IsEmpty ? "Load motion" : "Add to playlist", () => PickMotion(clips.Length));

        if (character)
            EncounterClips(entry);

        if (!clips.IsEmpty)
        {
            Number("Start delay (s)", tracks.Delay, SecondsRange, delay => Save(tracks with
            {
                Delay = delay
            }));

            var end = new OptionButton
            {
                AccessibilityName = "When finished"
            };

            end.AddItem(clips[^1].Kind == SequenceSource.Encounter ? "Continue position" : "Hold last pose", (int)PlaylistEnd.Hold);
            end.AddItem("Loop playlist", (int)PlaylistEnd.LoopPlaylist);
            end.AddItem("Loop last entry", (int)PlaylistEnd.LoopLast);
            end.AddItem("Restore original pose", (int)PlaylistEnd.Restore);
            end.Select(end.GetItemIndex((int)tracks.EndBehavior));
            _properties.AddChild(end);
            end.ItemSelected += ChangeEnd;

            _activeClip = Math.Clamp(_activeClip, 0, clips.Length - 1);
            int index = _activeClip;

            var list = new OptionButton
            {
                AccessibilityName = "Playlist entry",
                FitToLongestItem = false
            };

            for (var i = 0; i < clips.Length; i++)
            {
                SequenceClip motion = clips[i];
                string title = motion.Kind == SequenceSource.Encounter ? EncounterTitle(motion) : Path.GetFileName(motion.Source);
                bool continuous = i == clips.Length - 1 && motion.Kind == SequenceSource.Encounter && tracks.EndBehavior == PlaylistEnd.Hold;
                list.AddItem(continuous ? $"{i + 1}. {title} (continuous)" : $"{i + 1}. {title} ({motion.Length:0.###} s)");
            }

            list.Select(index);
            list.ItemSelected += SelectClip;
            list.Disabled = clips.Length == 1;
            _properties.AddChild(list);
            var actions = new HBoxContainer();
            _properties.AddChild(actions);

            if (clips.Length > 1)
            {
                ButtonFor("Up", index == 0, () => Move(index - 1));
                ButtonFor("Down", index == clips.Length - 1, () => Move(index + 1));
            }

            ButtonFor("Replace", false, () => PickMotion(index));

            ButtonFor("Remove", false, () => Save(tracks with
            {
                Clips = clips.RemoveAt(index)
            }));

            ClipInspector(entry, tracks, index);

            void Move(int destination)
            {
                _activeClip = destination;

                Save(tracks with
                {
                    Clips = clips.RemoveAt(index).Insert(destination, clips[index])
                });

                if (_performance!.Performers[id].Clips == clips)
                {
                    _activeClip = index;
                    RefreshInspector();
                }
            }

            void ButtonFor(string label, bool disabled, Action action)
            {
                var button = new Button
                {
                    Text = label,
                    Disabled = disabled,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };

                actions.AddChild(button);
                button.Pressed += action.Invoke;
            }
        }

        if (character)
        {
            SectionTitle("Continuous face motion");

            foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
                TrackField(id, layer, tracks.Source(layer));
        }

        void AddChannel(HBoxContainer row, string title, MotionChannels channel)
        {
            var toggle = new CheckBox
            {
                Text = title,
                ButtonPressed = (tracks.Channels & channel) != 0,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            row.AddChild(toggle);
            toggle.Toggled += ChangeChannel;

            void ChangeChannel(bool enabled)
            {
                Save(tracks with
                {
                    Channels = enabled ? tracks.Channels | channel : tracks.Channels & ~channel
                });
            }
        }

        void Save(PoserPerformerTracks edited)
        {
            SetTracks(id, edited);
        }

        void SelectClip(long selected)
        {
            _activeClip = (int)selected;
            RefreshInspector();
        }

        void ChangeEnd(long selected)
        {
            Save(tracks with
            {
                EndBehavior = (PlaylistEnd)selected
            });
        }

        void PickMotion(int index)
        {
            string[] filters = character ? ["*.vmd,*.glb,*.vrma ; Character motion"] : ["*.glb ; Object motion"];
            PickFile("Load motion", filters, Load);

            void Load(string path)
            {
                SequenceClip motion = _playback.Sources.LoadClip(entry, path, 0, index < clips.Length && clips[index].Source == path);
                PoserAssetSource.RememberPick(path);
                _activeClip = index;

                Save(tracks with
                {
                    Clips = index == clips.Length ? clips.Add(motion) : clips.SetItem(index, motion)
                });
            }
        }
    }

    private void ClipInspector(SceneEntry entry, PoserPerformerTracks tracks, int index)
    {
        SequenceClip clip = tracks.Clips[index];

        if (clip.Link != Guid.Empty)
        {
            SceneEntry? partner = Partner(clip.Link, entry);
            Wrapped(partner is null ? "Independent half" : $"Linked with {partner.Item.Name}");
        }

        if (_playback.Sources.Model(clip) is { } motion)
        {
            if (motion.Takes.Length > 1)
            {
                var takes = new OptionButton
                {
                    AccessibilityName = "Animation take",
                    FitToLongestItem = false
                };

                foreach (string name in motion.Takes)
                    takes.AddItem(name);

                takes.Select(clip.Take);
                _properties.AddChild(takes);
                takes.ItemSelected += ChangeTake;
            }

            if (motion.Warning.Length != 0)
                Wrapped(motion.Warning);
        }

        Number("Entry delay (s)", clip.Delay, SecondsRange, delay => Replace(clip with
        {
            Delay = delay
        }));

        Number("Blend (s)", clip.Blend, SecondsRange, blend => Replace(clip with
        {
            Blend = blend
        }));

        Number("Clip speed", clip.Speed, SpeedRange, speed => Replace(clip with
        {
            Speed = speed
        }));

        if (clip.Kind == SequenceSource.Encounter)
        {
            ToggleField("Encounter expressions", clip.EncounterFace, SetEncounterFace);

            void SetEncounterFace(bool enabled)
            {
                Replace(clip with
                {
                    EncounterFace = enabled
                });
            }

            if (index + 1 < tracks.Clips.Length || tracks.EndBehavior != PlaylistEnd.Hold)
                Number("Duration (s)", clip.Length, SecondsRange with
                {
                    Minimum = Math.Max(SequenceClip.MinimumLength, SequenceClip.MinimumLength / clip.Speed)
                }, SetDuration);
        }
        else
        {
            Number("Source in (s)", clip.In, SecondsRange with
            {
                Maximum = clip.Out - SequenceClip.MinimumLength
            }, start => Replace(clip with
            {
                In = start
            }));

            Number("Source out (s)", clip.Out, SecondsRange with
            {
                Minimum = clip.In + SequenceClip.MinimumLength,
                Maximum = clip.Duration
            }, end => Replace(clip with
            {
                Out = end
            }));
        }

        void SetDuration(double seconds)
        {
            double end = clip.In + seconds * clip.Speed;

            Replace(clip with
            {
                Duration = end,
                Out = end
            });
        }

        if (entry.Visual is PoserCharacter actor && !clip.IsAvatar)
        {
            SectionTitle("Face overrides for this entry");

            foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
            {
                string source = clip.Override(layer);
                string title = source.Length == 0 ? $"{layer} - Auto" : $"{layer} - {Path.GetFileName(source)}";

                var choose = new Button
                {
                    Text = title,
                    TooltipText = source,
                    TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
                };

                _properties.AddChild(choose);
                choose.Pressed += () => PickFile("Face override", ["*.vmd ; MMD motion"], Assign);

                if (source.Length != 0)
                    ActionButton($"Clear {layer}", () => Override(""));

                void Assign(string path)
                {
                    PoserTrackAsset asset = _playback.Sources.LoadTrack(layer, path);
                    MotionBinding.ValidateFace(actor, entry.Item, layer, asset);
                    _playback.Sources.Remember(asset);
                    PoserAssetSource.RememberPick(path);
                    Override(path);
                }

                void Override(string path)
                {
                    Replace(layer switch
                    {
                        PerformanceTrack.Lips => clip with
                        {
                            Lips = path
                        },
                        PerformanceTrack.Expression => clip with
                        {
                            Expression = path
                        },
                        PerformanceTrack.Gaze => clip with
                        {
                            Gaze = path
                        },
                        _ => throw new ArgumentOutOfRangeException(nameof(layer))
                    });
                }
            }
        }

        if (entry.Player is { } player && player.Bindings.Length > index + 1)
            foreach (string line in player.Bindings[index + 1].Coverage)
                Wrapped(line);

        void ChangeTake(long take)
        {
            TryFileAction(Load, clip.Source);

            void Load(string path)
            {
                SequenceClip next = _playback.Sources.LoadClip(entry, path, (int)take);

                Replace(clip with
                {
                    Take = next.Take,
                    In = 0,
                    Out = next.Duration,
                    Duration = next.Duration
                });
            }
        }

        void Replace(SequenceClip edited)
        {
            PoserPerformance next = _performance!;

            ImmutableDictionary<Guid, PoserPerformerTracks> performers = next.Performers.SetItem(entry.Item.Id, tracks with
            {
                Clips = tracks.Clips.SetItem(index, edited)
            });

            if (clip.Link != Guid.Empty && Partner(clip.Link, entry) is { } partner)
            {
                Guid id = partner.Item.Id;
                PoserPerformerTracks other = performers[id];

                for (var i = 0; i < other.Clips.Length; i++)
                {
                    SequenceClip half = other.Clips[i];

                    if (half.Link != clip.Link)
                        continue;

                    half = half with
                    {
                        Duration = edited.Duration,
                        In = edited.In,
                        Out = edited.Out,
                        Speed = edited.Speed
                    };

                    performers = performers.SetItem(id, other with
                    {
                        Clips = other.Clips.SetItem(i, half)
                    });

                    break;
                }
            }

            ChangePerformance(next with
            {
                Performers = performers
            });
        }
    }

    private SceneEntry? Partner(Guid link, SceneEntry entry)
    {
        foreach (Performer player in _playback.Performers.Values)
        {
            if (player.Entry != entry)
                foreach (SequenceClip clip in player.Tracks.Clips)
                {
                    if (clip.Link == link)
                        return _byId[player.Entry.Item.Id];
                }
        }

        return null;
    }
}