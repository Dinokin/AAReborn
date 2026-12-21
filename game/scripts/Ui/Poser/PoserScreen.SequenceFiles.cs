using System.Collections.Immutable;
using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.Mmd;
using AAReborn.Formats.Original;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Installation;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const string SequenceExtension = ".aarseq";
    private static readonly string[] SequenceFilters = ["*.aarseq ; Poser sequence"];
    private readonly List<DirectoryInfo> _sequenceAssets = [];
    private bool _exportAudio = true;

    private void ReleaseSequenceFiles()
    {
        foreach (DirectoryInfo directory in _sequenceAssets)
            directory.Delete(true);

        _sequenceAssets.Clear();
        _sequencePage = SequencePage.Scene;
        _itemChannel = SequenceChannel.Transform;
        _sceneChannel = SequenceChannel.Sky;
    }

    private void SequenceFiles()
    {
        ActionButton("Import sequence", ImportFile);

        if (_performance is null)
            return;

        if (_performance.Audio.Length != 0)
            ToggleField("Include audio", _exportAudio, enabled => _exportAudio = enabled);

        ActionButton("Export sequence", ExportFile);

        void ImportFile()
        {
            if (Assets.Files is AndroidInstallationFiles android)
                ChooseAndroidScene(android, FileDialog.FileModeEnum.OpenFile, true);
            else
                PickFile("Import sequence", SequenceFilters, ImportSequence);
        }

        void ExportFile()
        {
            if (Assets.Files is AndroidInstallationFiles android)
                ChooseAndroidScene(android, FileDialog.FileModeEnum.SaveFile, true);
            else
                PickFile("Export sequence", SequenceFilters, ExportSequence, FileDialog.FileModeEnum.SaveFile);
        }
    }

    private void ExportSequence(string path)
    {
        PoserPerformance performance = _performance!;
        var roles = Sequence.Roles.ToBuilder();

        foreach ((Guid target, PoserPerformerTracks tracks) in performance.Performers)
        {
            PoserItem item = _byId[target].Item;
            Guid id = SequenceRoleId(item);

            roles[id] = new SequenceRole(target, item.Kind, item.Name)
            {
                Pending = tracks
            };
        }

        foreach ((Guid id, SequenceRole role) in roles.ToArray())
        {
            roles[id] = role with
            {
                Target = Guid.Empty
            };
        }

        PoserSequence sequence = Sequence with
        {
            Roles = roles.ToImmutable(),
            Duration = _lastFrame / VmdMotion.FramesPerSecond
        };

        if (!_exportAudio && performance.Audio.Length != 0)
        {
            sequence = sequence with
            {
                Keys = sequence.Keys.RemoveAll(static key => key.Track.Channel is SequenceChannel.Audio or SequenceChannel.Volume)
            };

            performance = performance with
            {
                AudioTiming = null,
                Audio = ""
            };
        }

        performance = performance with
        {
            Sequence = sequence,
            Performers = ImmutableDictionary<Guid, PoserPerformerTracks>.Empty
        };

        if (!path.EndsWith(SequenceExtension, StringComparison.OrdinalIgnoreCase))
            path += SequenceExtension;

        var package = new PoserScene([], PoserEnvironment.Default, performance);

        if (Assets.Files is AndroidInstallationFiles android)
            AndroidPoserSceneFile.Save(android, path, package, true);
        else
            PoserSceneStore.Save(path, package);

        Notice("Sequence exported.");
    }

    private void ImportSequence(string path)
    {
        using var source = new PoserAssetSource(path);
        LoadedPoserScene loaded = AndroidPoserSceneFile.Read(source);

        try
        {
            if (loaded.Scene.Items.Count != 0 || loaded.Scene.Performance is not { } imported || imported.Performers.Count != 0 || imported.Sequence.Roles.Values.Any(static role => role.Target != Guid.Empty))
                throw new InvalidDataException("Choose an exported sequence.");

            Dictionary<MotionSource, PoserMotion> motions = ValidateImportedMotions(imported);
            PoserPerformance next = imported;

            if (_performance is { } current)
            {
                if ((current.Audio.Length != 0 && imported.Audio.Length != 0) || (current.CameraMotion.Length != 0 && imported.CameraMotion.Length != 0))
                    throw new InvalidDataException("Clear the conflicting soundtrack or camera before importing.");

                var roles = Sequence.Roles.ToBuilder();
                var mapping = new Dictionary<Guid, Guid>();

                foreach ((Guid id, SequenceRole role) in imported.Sequence.Roles)
                {
                    var fresh = Guid.NewGuid();
                    roles.Add(fresh, role);
                    mapping.Add(id, fresh);
                }

                var clips = Sequence.Clips.ToBuilder();

                foreach (SequenceClip clip in imported.Sequence.Clips)
                {
                    clips.Add(clip with
                    {
                        Role = mapping[clip.Role],
                        Partner = mapping.GetValueOrDefault(clip.Partner)
                    });
                }

                ImmutableArray<SequenceKey>.Builder keys = ImmutableArray.CreateBuilder<SequenceKey>(Sequence.Keys.Length + imported.Sequence.Keys.Length);
                var occupied = new HashSet<SequenceChannel>();
                var cuts = new HashSet<double>();

                foreach (SequenceKey key in Sequence.Keys)
                {
                    if (key.Track.Role == Guid.Empty)
                        occupied.Add(key.Track.Channel);
                    else if (key.Track.Channel == SequenceChannel.Cut)
                        cuts.Add(key.Time);
                }

                var index = 0;

                foreach (SequenceKey key in imported.Sequence.Keys)
                {
                    if (key.Track.Role == Guid.Empty && occupied.Contains(key.Track.Channel))
                        throw new InvalidDataException($"Clear the existing {key.Track.Channel} track before importing.");

                    if (key.Track.Channel == SequenceChannel.Cut && cuts.Contains(key.Time))
                        throw new InvalidDataException($"Move the existing camera cut at {key.Time:0.###}s before importing.");

                    while (index < Sequence.Keys.Length && Sequence.Keys[index].Time <= key.Time)
                        keys.Add(Sequence.Keys[index++]);

                    keys.Add(key with
                    {
                        Track = key.Track with
                        {
                            Role = mapping.GetValueOrDefault(key.Track.Role)
                        }
                    });
                }

                while (index < Sequence.Keys.Length)
                    keys.Add(Sequence.Keys[index++]);

                PoserSequence merged = Sequence with
                {
                    Roles = roles.ToImmutable(),
                    Clips = clips.ToImmutable(),
                    Keys = keys.MoveToImmutable(),
                    Duration = Math.Max(Sequence.Duration, imported.Sequence.Duration)
                };

                next = current with
                {
                    Sequence = merged
                };

                if (imported.CameraMotion.Length != 0)
                    next = next with
                    {
                        CameraMotion = imported.CameraMotion,
                        CameraScale = imported.CameraScale,
                        CameraTiming = imported.CameraTiming,
                        AvoidObstructions = imported.AvoidObstructions,
                        CharacterRelativeCamera = imported.CharacterRelativeCamera
                    };

                if (imported.Audio.Length != 0)
                    next = next with
                    {
                        Audio = imported.Audio,
                        AudioTiming = imported.AudioTiming
                    };
            }

            PreviewImport(next, loaded.AssetDirectory, motions);
        }
        catch
        {
            loaded.AssetDirectory?.Delete(true);

            throw;
        }
    }

    private static Dictionary<MotionSource, PoserMotion> ValidateImportedMotions(PoserPerformance imported)
    {
        var sources = new HashSet<string>(StringComparer.Ordinal);
        var motions = new Dictionary<MotionSource, PoserMotion>();

        if (imported.Audio.Length != 0)
            PoserTrackAsset.LoadSound(imported.Audio);

        if (imported.CameraMotion.Length != 0)
            ValidateTrack(CameraSlot, PoserTrackAsset.LoadMotion(imported.CameraMotion));

        foreach (SequenceRole role in imported.Sequence.Roles.Values)
        {
            if (role.Pending is not { } performer)
                continue;

            foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
            {
                string path = performer.Source(layer);

                if (path.Length != 0 && sources.Add(path))
                    PoserTrackAsset.LoadMotion(path);
            }
        }

        foreach (SequenceClip clip in imported.Sequence.Clips)
        {
            if (clip.Kind == SequenceSource.Encounter)
                continue;

            if (clip.Kind == SequenceSource.Vmd)
            {
                if (sources.Add(clip.Source))
                    PoserTrackAsset.LoadMotion(clip.Source);

                continue;
            }

            var key = new MotionSource(clip.Source, clip.Take);

            if (motions.ContainsKey(key))
                continue;

            using var source = new PoserAssetSource(clip.Source);
            motions.Add(key, PoserMotion.Read(source.Read(), clip.Take));
        }

        return motions;
    }

    private void PreviewImport(PoserPerformance next, DirectoryInfo? directory, Dictionary<MotionSource, PoserMotion> motions)
    {
        var dialog = new ConfirmationDialog
        {
            Title = "Import sequence",
            OkButtonText = "Import",
            Exclusive = true
        };

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };

        var rows = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        dialog.AddChild(scroll);
        scroll.AddChild(rows);

        rows.AddChild(new Label
        {
            Text = "Unassigned roles stay inactive until assigned."
        });

        var checkedTakes = new HashSet<int>();

        foreach (SequenceClip clip in next.Sequence.Clips)
        {
            if (clip.Kind != SequenceSource.Encounter || !checkedTakes.Add(clip.Take))
                continue;

            try
            {
                var source = EncounterMotion.PositionSource.Decode(Positions, clip.Take);

                if (!source.Segments().ContainsKey(clip.Take % CharacterPose.ClipCount))
                    throw new InvalidDataException($"Unavailable segment for {source.Style.Name}.");
            }
            catch (Exception error) when (IsFileError(error))
            {
                rows.AddChild(new Label
                {
                    Text = $"Encounter motion unavailable. {error.Message} The clip will be kept.",
                    AutowrapMode = TextServer.AutowrapMode.WordSmart
                });
            }
        }

        var choices = new Dictionary<Guid, Guid>();
        var problems = new Dictionary<Guid, string>();

        var errorLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };

        rows.AddChild(errorLabel);
        var taken = new HashSet<Guid>(next.Performers.Keys);

        foreach (SequenceRole role in Sequence.Roles.Values)
            taken.Add(role.Target);

        foreach ((Guid id, SequenceRole role) in next.Sequence.Roles)
        {
            if (Sequence.Roles.ContainsKey(id))
                continue;

            rows.AddChild(new Label
            {
                Text = $"{role.Name} · {role.Kind}"
            });

            var picker = new OptionButton
            {
                FitToLongestItem = false
            };

            rows.AddChild(picker);
            picker.AddItem("Unassigned");

            var targets = new List<Guid>
            {
                Guid.Empty
            };

            foreach ((Guid target, SceneEntry entry) in _byId)
            {
                if (entry.Item.Kind != role.Kind || taken.Contains(target))
                    continue;

                picker.AddItem(entry.Item.Name);
                targets.Add(target);
            }

            picker.ItemSelected += Choose;

            void Choose(long index)
            {
                Guid picked = targets[(int)index];
                choices[id] = picked;
                problems.Remove(id);

                if (picked != Guid.Empty)
                    try
                    {
                        foreach (SequenceClip clip in next.Sequence.Clips)
                        {
                            if (clip.Role == id && clip.Kind == SequenceSource.Gltf)
                                motions[new MotionSource(clip.Source, clip.Take)].Bind(_byId[picked].Visual ?? throw new InvalidDataException("Relink the model first."));
                        }
                    }
                    catch (InvalidDataException error)
                    {
                        problems[id] = $"{role.Name} — {error.Message}";
                    }

                var used = new HashSet<Guid>();
                bool conflict = choices.Values.Any(target => target != Guid.Empty && !used.Add(target));
                errorLabel.Text = conflict ? "Choose a different item for each role." : problems.Values.FirstOrDefault() ?? "";
                dialog.GetOkButton().Disabled = conflict || problems.Count != 0;
            }
        }

        dialog.Confirmed += Accept;
        dialog.Canceled += Cancel;
        AddChild(dialog);
        dialog.PopupCenteredClamped(new Vector2I(460, 340));

        void Accept()
        {
            var roles = next.Sequence.Roles.ToBuilder();
            var performers = next.Performers.ToBuilder();

            foreach ((Guid id, Guid target) in choices)
            {
                if (target == Guid.Empty)
                    continue;

                SequenceRole role = roles[id];

                if (role.Pending is { } pending)
                    performers.Add(target, pending);

                roles[id] = role with
                {
                    Target = target,
                    Pending = null
                };
            }

            foreach (SequenceClip clip in next.Sequence.Clips)
            {
                if (motions.TryGetValue(new MotionSource(clip.Source, clip.Take), out PoserMotion? motion))
                    _motions[clip] = motion;
            }

            if (directory is not null)
                _sequenceAssets.Add(directory);

            dialog.Hide();
            dialog.QueueFree();

            ChangePerformance(next with
            {
                Performers = performers.ToImmutable(),
                Sequence = next.Sequence with
                {
                    Roles = roles.ToImmutable()
                }
            });
        }

        void Cancel()
        {
            dialog.QueueFree();
            directory?.Delete(true);
        }
    }

    private void RoleControls()
    {
        foreach ((Guid id, SequenceRole role) in Sequence.Roles)
        {
            Wrapped(role.Name);

            var picker = new OptionButton
            {
                FitToLongestItem = false,
                AccessibilityName = role.Name
            };

            _properties.AddChild(picker);
            picker.AddItem("Unassigned");

            var targets = new List<Guid>
            {
                Guid.Empty
            };

            foreach ((Guid target, SceneEntry entry) in _byId)
            {
                if (entry.Item.Kind != role.Kind || (target != role.Target && Sequence.Roles.Values.Any(other => other.Target == target)))
                    continue;

                picker.AddItem(entry.Item.Name);
                targets.Add(target);

                if (target == role.Target)
                    picker.Select(targets.Count - 1);
            }

            picker.ItemSelected += Assign;

            void Assign(long index)
            {
                Guid target = targets[(int)index];

                if (target != Guid.Empty)
                    try
                    {
                        foreach (SequenceClip clip in Sequence.Clips)
                        {
                            if (clip.Role == id && _motions.TryGetValue(clip, out PoserMotion? source))
                                source.Bind(_byId[target].Visual ?? throw new InvalidDataException("Relink the model first."));
                        }
                    }
                    catch (InvalidDataException error)
                    {
                        Notice(error.Message);
                        RefreshInspector();

                        return;
                    }

                PoserPerformance performance = _performance!;
                PoserPerformerTracks? motion = performance.Performers.GetValueOrDefault(role.Target) ?? role.Pending;
                ImmutableDictionary<Guid, PoserPerformerTracks> performers = performance.Performers.Remove(role.Target);

                if (motion is not null && target != Guid.Empty)
                {
                    if (performers.ContainsKey(target))
                    {
                        Notice("The selected character already has motion tracks.");
                        RefreshInspector();

                        return;
                    }

                    performers = performers.Add(target, motion);
                    motion = null;
                }

                SequenceRole assigned = role with
                {
                    Target = target,
                    Pending = motion
                };

                ChangePerformance(performance with
                {
                    Performers = performers,
                    Sequence = Sequence with
                    {
                        Roles = Sequence.Roles.SetItem(id, assigned)
                    }
                });
            }
        }
    }
}