using System.Collections.Immutable;
using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const double DefaultDuration = 10;
    private static readonly NumberRange SecondsRange = new(0, 86400, .001);
    private static readonly NumberRange SpeedRange = new(.1, 4, .05);
    private readonly List<KeyLabel> _keyLabels = [];

    private readonly HSlider _rangeIn = new()
    {
        Step = 0,
        AccessibilityName = "Loop start",
        SizeFlagsHorizontal = SizeFlags.ExpandFill
    };

    private readonly HSlider _rangeOut = new()
    {
        Step = 0,
        AccessibilityName = "Loop end",
        SizeFlagsHorizontal = SizeFlags.ExpandFill
    };

    private readonly CheckBox _rangeToggle = new()
    {
        Text = "Range"
    };

    private bool _additiveKeys;
    private SequenceChannel _itemChannel;
    private JointDraft? _jointDraft;

    private ItemList? _keyList;
    private SequenceChannel _sceneChannel = SequenceChannel.Sky;
    private KeySelection? _selectedKey;

    private SequencePage _sequencePage;

    private bool _trackEditor;
    private double Seconds => _frame / VmdMotion.FramesPerSecond;
    private PoserSequence Sequence => _performance?.Sequence ?? PoserSequence.Empty;

    private PlaybackRange CurrentRange()
    {
        if (_rangeToggle.ButtonPressed)
        {
            double start = _rangeIn.Value;
            double end = _rangeOut.Value;

            if (end > start)
                return new PlaybackRange(start, end, true);
        }

        return new PlaybackRange(0, _lastFrame, Sequence.Loop);
    }

    private void BuildRangeControls(VBoxContainer stack)
    {
        var row = new HBoxContainer();
        stack.AddChild(row);
        row.AddChild(_rangeToggle);
        row.AddChild(_rangeIn);
        row.AddChild(_rangeOut);
        _rangeIn.TooltipText = "Loop start";
        _rangeOut.TooltipText = "Loop end";
        _rangeIn.ValueChanged += ShowBounds;
        _rangeOut.ValueChanged += ShowBounds;

        void ShowBounds(double position)
        {
            _rangeToggle.Disabled = _rangeOut.Value <= _rangeIn.Value;
            _rangeToggle.Text = $"Loop range {_rangeIn.Value / VmdMotion.FramesPerSecond:0.##}–{_rangeOut.Value / VmdMotion.FramesPerSecond:0.##}s";
        }
    }

    private void EditSequence(PoserSequence sequence, bool playbackEdit = false)
    {
        ChangePerformance((_performance ?? new PoserPerformance()) with
        {
            Sequence = sequence
        }, playbackEdit: playbackEdit);
    }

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

    private void SequenceInspector()
    {
        var tabs = new HBoxContainer();
        _properties.AddChild(tabs);

        foreach (SequencePage page in Enum.GetValues<SequencePage>())
        {
            var tab = new Button
            {
                Text = page.ToString(),
                ToggleMode = true,
                ButtonPressed = page == _sequencePage,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            tabs.AddChild(tab);
            tab.Pressed += ShowPage;

            void ShowPage()
            {
                _sequencePage = page;
                RefreshInspector();
            }
        }

        _timeInput = Number("Playhead (s)", Seconds, SecondsRange, seconds => SeekPerformance(seconds * VmdMotion.FramesPerSecond));

        switch (_sequencePage)
        {
            case SequencePage.Scene:
                Number("Minimum length (s)", Sequence.Duration, SecondsRange, duration => EditSequence(Sequence with
                {
                    Duration = duration
                }));

                Number("Playback speed", Sequence.Speed, SpeedRange, ChangeSpeed);
                ToggleField("Loop timeline", Sequence.Loop, ChangeLoop);

                SequenceFiles();
                EncounterClips();
                AddKeyControls(null);
                PlayerInspector(_performance ?? new PoserPerformance());

                if (Sequence.Roles.Count == 0)
                    Wrapped("Select a character or object and turn on Animation tracks to add a clip or key a pose.");

                break;
            case SequencePage.Roles:
                Wrapped("Assign each role to a scene item. Unassigned roles stay inactive.");
                RoleControls();

                break;
            case SequencePage.Clips:
                BuildAssignmentTiming(_properties);
                EncounterClips();

                if (Sequence.Clips.IsEmpty && _assignments.Count == 0)
                    Wrapped("Select a character or object and turn on Animation tracks to add a motion file.");

                ClipControls();

                break;
            case SequencePage.Keys:
                if (Sequence.Keys.IsEmpty)
                    Wrapped("Use Key at playhead in the Scene tab or on an item's Animation tracks.");

                KeyControls();

                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    private void ChangeSpeed(double speed)
    {
        EditSequence(Sequence with
        {
            Speed = speed
        }, true);
    }

    private void ChangeLoop(bool loop)
    {
        EditSequence(Sequence with
        {
            Loop = loop
        }, true);
    }

    private void ItemSequenceControls(SceneEntry entry)
    {
        var show = new CheckButton
        {
            Text = "Animation tracks",
            ButtonPressed = _trackEditor
        };

        _properties.AddChild(show);
        show.Toggled += ToggleEditor;

        if (!_trackEditor)
            return;

        if (entry.Item.Kind is PoserItemKind.Character or PoserItemKind.Object)
        {
            ActionButton(entry.Item.Kind == PoserItemKind.Character ? "Add GLB / VRMA / VMD clip" : "Add GLB clip", ChooseMotion);

            if (entry.Item.Kind == PoserItemKind.Object && entry.Item.Source.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
                ActionButton("Use embedded animation", () => TryFileAction(AddMotion, entry.Item.Source));

            void ChooseMotion()
            {
                PickFile("Load skeletal motion", entry.Item.Kind == PoserItemKind.Character ? ["*.glb,*.vrma,*.vmd ; Skeletal animation"] : ["*.glb ; Skeletal animation"], AddMotion);
            }

            void AddMotion(string source)
            {
                AddMotionClip(entry, source);
            }
        }

        AddKeyControls(entry);
        ActionButton("Edit timeline", OpenPlayerInspector);

        void ToggleEditor(bool enabled)
        {
            _trackEditor = enabled;
            RefreshInspector();
        }
    }

    private void PropertyKey(HBoxContainer row, SequenceChannel channel)
    {
        if (!_trackEditor && !channel.IsSky())
            return;

        var label = $"Key {channel} at the playhead";

        var key = new Button
        {
            Text = "Key",
            TooltipText = label,
            AccessibilityName = label
        };

        row.AddChild(key);
        key.Pressed += RecordProperty;

        void RecordProperty()
        {
            CaptureKey(channel.IsSky() ? null : _selected, channel, 1, JointBlend.Override);
        }
    }

    private void KeyActions(params ReadOnlySpan<SequenceChannel> channels)
    {
        if (!_trackEditor)
            return;

        var row = new HBoxContainer();
        _properties.AddChild(row);

        foreach (SequenceChannel channel in channels)
        {
            string label = channel == SequenceChannel.Cut ? "Cut here" : $"Key {channel.ToString().ToLowerInvariant()}";

            var key = new Button
            {
                Text = label,
                TooltipText = $"Record {channel} at the playhead",
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            row.AddChild(key);
            key.Pressed += RecordProperty;

            void RecordProperty()
            {
                CaptureKey(_selected, channel, 1, JointBlend.Override);
            }
        }
    }

    private Guid SequenceRoleId(PoserItem item)
    {
        foreach ((Guid id, SequenceRole role) in Sequence.Roles)
        {
            if (role.Target == item.Id)
                return id;
        }

        return Guid.NewGuid();
    }

    private static PoserSequence WithTarget(PoserSequence sequence, Guid id, PoserItem item) => sequence with
    {
        Roles = sequence.Roles.SetItem(id, new SequenceRole(item.Id, item.Kind, item.Name))
    };

    private void AddMotionClip(SceneEntry entry, string source)
    {
        if (entry.Visual is null)
            throw new InvalidDataException("Relink the model before adding motion.");

        using var file = new PoserAssetSource(source);
        Guid role = SequenceRoleId(entry.Item);
        double length;
        var clip = new SequenceClip(role, source, 0, Seconds);

        if (file.Name.EndsWith(".vmd", StringComparison.OrdinalIgnoreCase) && entry.Visual is PoserCharacter character)
        {
            using Stream stream = file.OpenRead();
            var vmd = VmdMotion.Read(stream);
            MmdBodyMotion body = BindBody(character.SequenceRig, new MmdTrackLookup(vmd));
            length = Math.Max(.001, (double)body.LastFrame / VmdMotion.FramesPerSecond);

            clip = clip with
            {
                Kind = SequenceSource.Vmd,
                Channels = MotionChannels.Body
            };

            _bodySources[source] = vmd;
        }
        else
        {
            var motion = PoserMotion.Read(file.Read());
            motion.Bind(entry.Visual);
            length = Math.Max(motion.Duration, .001);
            _motions[clip] = motion;
        }

        PoserAssetSource.RememberPick(source);

        clip = clip with
        {
            Length = length,
            Out = length
        };

        PoserSequence sequence = WithTarget(Sequence, role, entry.Item);
        _sequencePage = SequencePage.Clips;

        EditSequence(sequence with
        {
            Clips = sequence.Clips.Add(clip)
        });

        OpenPlayerInspector();
    }

    private void ClipControls()
    {
        foreach (SequenceClip clip in Sequence.Clips)
        {
            _properties.AddChild(new HSeparator());
            Wrapped(clip.Kind == SequenceSource.Encounter ? EncounterTitle(clip) : $"{Sequence.Roles[clip.Role].Name} · {Path.GetFileName(clip.Source)}");

            if (_motions.TryGetValue(clip, out PoserMotion? motion))
            {
                if (motion.Warning.Length != 0)
                    Wrapped(motion.Warning);

                if (motion.Takes.Length > 1)
                {
                    var takes = new OptionButton
                    {
                        FitToLongestItem = false
                    };

                    _properties.AddChild(takes);

                    foreach (string take in motion.Takes)
                        takes.AddItem(take);

                    takes.Select(clip.Take);
                    takes.ItemSelected += SelectTake;
                }

                if (motion.Vrma)
                {
                    if (motion.Body)
                        Channel("Body", MotionChannels.Body);

                    if (motion.Lips)
                        Channel("Lips", MotionChannels.Lips);

                    if (motion.Expression)
                        Channel("Expression", MotionChannels.Expression);

                    if (motion.Gaze)
                        Channel("Gaze", MotionChannels.Gaze);
                }
            }

            Number("Start (s)", clip.Start, SecondsRange, start => Replace(clip with
            {
                Start = start
            }));

            Number("Length (s)", clip.Length, SecondsRange with
            {
                Minimum = .001
            }, length => Replace(clip with
            {
                Length = length
            }));

            double limit = motion == null ? SecondsRange.Maximum : Math.Max(.001, motion.Duration);

            Number("Source in (s)", clip.In, SecondsRange with
            {
                Maximum = clip.Out - .001
            }, start => Retime(clip with
            {
                In = start
            }));

            Number("Source out (s)", clip.Out, SecondsRange with
            {
                Minimum = clip.In + .001,
                Maximum = limit
            }, end => Retime(clip with
            {
                Out = end
            }));

            Number("Speed", clip.Speed, SpeedRange, speed => Retime(clip with
            {
                Speed = speed
            }));

            ToggleField("Repeat clip", clip.Repeat, repeat => Replace(clip with
            {
                Repeat = repeat
            }));

            ActionButton("Remove clip", RemoveClip);

            void Channel(string title, MotionChannels channel)
            {
                ToggleField(title, (clip.Channels & channel) != 0, enabled => Replace(clip with
                {
                    Channels = enabled ? clip.Channels | channel : clip.Channels & ~channel
                }));
            }

            void SelectTake(long index)
            {
                TryFileAction(ReadTake, clip.Source);

                if (Sequence.Clips.Contains(clip))
                    RefreshInspector();

                void ReadTake(string source)
                {
                    using var file = new PoserAssetSource(source);
                    var selected = PoserMotion.Read(file.Read(), (int)index);
                    Guid target = Sequence.Roles[clip.Role].Target;

                    if (_byId.TryGetValue(target, out SceneEntry? assigned) && assigned.Visual is { } visual)
                        selected.Bind(visual);

                    double duration = Math.Max(.001, selected.Duration);

                    Retime(clip with
                    {
                        Take = (int)index,
                        In = 0,
                        Out = duration
                    });
                }
            }

            void Retime(SequenceClip edited)
            {
                if (!clip.Repeat && Math.Abs(clip.Length - (clip.Out - clip.In) / clip.Speed) < SecondsRange.Step)
                    edited = edited with
                    {
                        Length = Math.Max(SecondsRange.Step, (edited.Out - edited.In) / edited.Speed)
                    };

                Replace(edited);
            }

            void Replace(SequenceClip edited)
            {
                EditSequence(Sequence with
                {
                    Clips = Sequence.Clips.Replace(clip, edited)
                });
            }

            void RemoveClip()
            {
                EditSequence(Sequence with
                {
                    Clips = Sequence.Clips.Remove(clip)
                });
            }
        }
    }

    private void AddKeyControls(SceneEntry? entry)
    {
        var channel = new OptionButton
        {
            AccessibilityName = "Keyframe property",
            FitToLongestItem = false
        };

        _properties.AddChild(channel);

        if (entry is null)
        {
            Add(SequenceChannel.Sky);
            Add(SequenceChannel.Volume);
            Add(SequenceChannel.Audio);
        }
        else
        {
            Add(SequenceChannel.Transform);
            Add(SequenceChannel.Visible);

            switch (entry.Item.Kind)
            {
                case PoserItemKind.Object:
                    Add(SequenceChannel.Enabled);
                    Add(SequenceChannel.Animation);
                    Add(SequenceChannel.Collision);

                    break;
                case PoserItemKind.Character:
                    if (entry.Visual is PoserCharacter)
                    {
                        Add(SequenceChannel.Pose);
                        Add(SequenceChannel.Joint);
                    }

                    Add(SequenceChannel.Face);
                    Add(SequenceChannel.Eyes);
                    Add(SequenceChannel.Lips);
                    Add(SequenceChannel.Gaze);
                    Add(SequenceChannel.Clothing);

                    break;
                case PoserItemKind.Camera:
                    Add(SequenceChannel.Lens);
                    Add(SequenceChannel.Cut);

                    break;
                case PoserItemKind.Light:
                    Add(SequenceChannel.Light);

                    break;
                case PoserItemKind.Group:
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        var state = new CheckBox
        {
            Text = "On",
            ButtonPressed = true
        };

        _properties.AddChild(state);

        var additive = new CheckBox
        {
            Text = "Additive",
            ButtonPressed = _additiveKeys
        };

        additive.Toggled += enabled => _additiveKeys = enabled;
        _properties.AddChild(additive);

        var amount = new SpinBox
        {
            MinValue = 0,
            MaxValue = 100,
            Value = 100,
            AccessibilityName = "Influence or volume"
        };

        _properties.AddChild(amount);
        var jointPanel = new VBoxContainer();
        _properties.AddChild(jointPanel);
        channel.Select(Math.Max(0, channel.GetItemIndex((int)(entry is null ? _sceneChannel : _itemChannel))));
        channel.ItemSelected += UpdateOptions;
        UpdateOptions(channel.Selected);
        ActionButton("Key at playhead", Capture);

        void Add(SequenceChannel property)
        {
            channel.AddItem(property.ToString(), (int)property);
        }

        void UpdateOptions(long index)
        {
            var property = (SequenceChannel)channel.GetSelectedId();

            if (entry is null)
                _sceneChannel = property;
            else
                _itemChannel = property;

            state.Visible = property is SequenceChannel.Enabled or SequenceChannel.Animation or SequenceChannel.Visible or SequenceChannel.Collision or SequenceChannel.Audio;
            additive.Visible = property is SequenceChannel.Pose or SequenceChannel.Joint;
            amount.Visible = additive.Visible || property == SequenceChannel.Volume;
            amount.Format = additive.Visible ? "Influence %s %%" : "Volume %s %%";
            jointPanel.Visible = property == SequenceChannel.Joint;

            if (jointPanel.Visible && jointPanel.GetChildCount() == 0 && entry?.Visual is PoserCharacter actor)
                BuildKeyJoint(jointPanel, actor);
        }

        void Capture()
        {
            var property = (SequenceChannel)channel.GetSelectedId();
            float influence = state.Visible ? state.ButtonPressed ? 1 : 0 : (float)amount.Value / 100;
            CaptureKey(entry, property, influence, additive.Visible && additive.ButtonPressed ? JointBlend.Additive : JointBlend.Override);
        }
    }

    private void BuildKeyJoint(VBoxContainer panel, PoserCharacter actor)
    {
        var picker = new OptionButton
        {
            FitToLongestItem = false,
            AccessibilityName = "Joint to key"
        };

        panel.AddChild(picker);

        for (var i = 0; i < actor.Rig.GetBoneCount(); i++)
            picker.AddItem(actor.Rig.GetBoneName(i));

        picker.Select(actor.Rig.FindBone(actor.SelectedJoint));
        var row = new HBoxContainer();
        panel.AddChild(row);
        SpinBox x = Axis("X");
        SpinBox y = Axis("Y");
        SpinBox z = Axis("Z");
        picker.ItemSelected += SelectJoint;
        x.ValueChanged += Rotate;
        y.ValueChanged += Rotate;
        z.ValueChanged += Rotate;

        SpinBox Axis(string axis)
        {
            var input = new SpinBox
            {
                MinValue = -180,
                MaxValue = 180,
                Step = .1,
                Format = $"{axis} %s°",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                AccessibilityName = $"Rotation offset {axis}"
            };

            row.AddChild(input);

            return input;
        }

        void SelectJoint(long index)
        {
            actor.SelectedJoint = picker.GetItemText((int)index);
            x.SetValueNoSignal(0);
            y.SetValueNoSignal(0);
            z.SetValueNoSignal(0);
            _jointDraft = null;
        }

        void Rotate(double degrees)
        {
            if (_playing || !IsInstanceValid(actor) || !actor.IsInsideTree())
                return;

            int index = picker.Selected;

            if (_jointDraft is null || _jointDraft.Actor != actor || _jointDraft.Index != index)
                _jointDraft = new JointDraft(actor, index, actor.Rig.GetBonePose(index));

            actor.Rig.RotateJoint(index, _jointDraft.Initial, new Vector3((float)x.Value, (float)y.Value, (float)z.Value));
            actor.SequenceRig.MoveHead(false);
        }
    }

    private string KeyOwner(SequenceKey key)
    {
        if (!Sequence.Roles.TryGetValue(key.Track.Role, out SequenceRole? role))
            return "Scene";

        return _byId.GetValueOrDefault(role.Target)?.Item.Name ?? role.Name;
    }

    private void SelectKey(SequenceTrack track, double time)
    {
        _selectedKey = new KeySelection(track, time);
        _keyHighlight.QueueRedraw();
    }

    private void KeyControls()
    {
        if (Sequence.Keys.IsEmpty)
            return;

        const int listHeight = 180;
        ImmutableArray<SequenceKey> keys = Sequence.Keys;

        if (_keyLabels.Count > keys.Length)
            _keyLabels.RemoveRange(keys.Length, _keyLabels.Count - keys.Length);

        var owners = new Dictionary<Guid, string>();

        ItemList list = _keyList ??= new ItemList
        {
            AccessibilityName = "Sequence keys",
            CustomMinimumSize = new Vector2(0, listHeight),
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        _properties.AddChild(list);
        list.ItemCount = keys.Length;
        var nearest = 0;
        int selected = -1;
        double seconds = Seconds;

        for (var index = 0; index < keys.Length; index++)
        {
            SequenceKey key = keys[index];

            if (!owners.TryGetValue(key.Track.Role, out string? owner))
            {
                owner = KeyOwner(key);
                owners.Add(key.Track.Role, owner);
            }

            if (index == _keyLabels.Count)
                _keyLabels.Add(default);

            KeyLabel cached = _keyLabels[index];

            if (cached.Track != key.Track || cached.Time != key.Time || cached.Owner != owner)
            {
                var label = $"{key.Time:0.###}s  ·  {key.Track.Channel}  ·  {owner} {key.Track.Joint}";
                _keyLabels[index] = new KeyLabel(key.Track, key.Time, owner);
                list.SetItemText(index, label);
            }

            if (_selectedKey is { } focus && key.Track == focus.Track && Math.Abs(key.Time - focus.Time) <= PoserSequence.TimeTolerance)
                selected = index;

            if (Math.Abs(key.Time - seconds) < Math.Abs(keys[nearest].Time - seconds))
                nearest = index;
        }

        int initial = selected < 0 ? nearest : selected;
        list.Select(initial);
        list.EnsureCurrentIsVisible();

        var nearestButton = new Button
        {
            Text = "Select nearest key"
        };

        _properties.AddChild(nearestButton);
        int detailStart = _properties.GetChildCount();
        list.TreeExiting += Disconnect;

        void Disconnect()
        {
            list.TreeExiting -= Disconnect;
            list.ItemSelected -= Choose;
            list.ItemActivated -= Jump;
        }

        list.ItemSelected += Choose;
        list.ItemActivated += Jump;
        nearestButton.Pressed += Nearest;
        Choose(initial);

        void Choose(long index)
        {
            while (_properties.GetChildCount() > detailStart)
            {
                Node child = _properties.GetChild(detailStart);
                _properties.RemoveChild(child);
                child.QueueFree();
            }

            SequenceKey key = keys[(int)index];
            SelectKey(key.Track, key.Time);
            KeyDetails(key);
            _inspector.Fit();
        }

        void Jump(long index)
        {
            SeekPerformance(keys[(int)index].Time * VmdMotion.FramesPerSecond);
        }

        void Nearest()
        {
            double playhead = Seconds;
            var closest = 0;

            for (var index = 1; index < keys.Length; index++)
            {
                if (Math.Abs(keys[index].Time - playhead) < Math.Abs(keys[closest].Time - playhead))
                    closest = index;
            }

            list.Select(closest);
            list.EnsureCurrentIsVisible();
            Choose(closest);
        }
    }

    private void KeyDetails(SequenceKey key)
    {
        string name = KeyOwner(key);
        _properties.AddChild(new HSeparator());
        Wrapped($"{name} · {key.Track.Channel} {key.Track.Joint}");

        if (key.Track.Channel is SequenceChannel.Pose or SequenceChannel.Joint)
            ToggleField("Additive", key.Blend == JointBlend.Additive, ChangeBlend);

        if (key.Track.Channel is SequenceChannel.Enabled or SequenceChannel.Visible or SequenceChannel.Animation or SequenceChannel.Collision or SequenceChannel.Audio)
            ToggleField("On", key.Amount != 0, ChangeState);

        Number("Time (s)", key.Time, SecondsRange, MoveKey);

        if (key.Track.Channel is SequenceChannel.Joint or SequenceChannel.Pose or SequenceChannel.Volume)
            Number(key.Track.Channel == SequenceChannel.Volume ? "Volume %" : "Influence %", key.Amount * 100, new NumberRange(0, 100, 1), ChangeAmount);

        ActionButton("Go to key", () => SeekPerformance(key.Time * VmdMotion.FramesPerSecond));
        ActionButton("Delete key", () => EditSequence(WithoutKey()));

        PoserSequence WithoutKey() => Sequence with
        {
            Keys = Sequence.Keys.Remove(key)
        };

        void ChangeBlend(bool additive)
        {
            SeekPerformance(key.Time * VmdMotion.FramesPerSecond);

            if (!_players.TryGetValue(key.Track.Role, out SequencePlayer? player) || player.Entry.Visual is not PoserCharacter actor)
            {
                Notice("Assign a character before changing the blend mode.");
                RefreshInspector();

                return;
            }

            int jointCount = key.Item!.Pose.Joints.Count;
            Span<CharacterSkeleton.JointPose> joints = jointCount == 1 ? stackalloc CharacterSkeleton.JointPose[1] : new CharacterSkeleton.JointPose[jointCount];
            var count = 0;

            foreach ((string name, Transform3D local) in key.Item.Pose.Joints)
            {
                int index = actor.Rig.FindBone(name);

                if (index < 0)
                {
                    Notice($"Missing joint {name}.");
                    RefreshInspector();

                    return;
                }

                joints[count++] = new CharacterSkeleton.JointPose(index, local);
            }

            actor.Rig.Offsets(joints, additive ? CharacterSkeleton.OffsetMode.ToAdditive : CharacterSkeleton.OffsetMode.ToAbsolute, player.LayerBase(key.Track.Channel));

            var poses = new Dictionary<string, Transform3D>(count, StringComparer.Ordinal);
            count = 0;

            foreach (string name in key.Item.Pose.Joints.Keys)
                poses.Add(name, joints[count++].Local);

            PoserItem item = key.Item with
            {
                Pose = key.Item.Pose with
                {
                    Joints = poses
                }
            };

            EditSequence(Sequence.Put(key with
            {
                Item = item,
                Blend = additive ? JointBlend.Additive : JointBlend.Override
            }));
        }

        void ChangeState(bool enabled)
        {
            ChangeAmount(enabled ? 100 : 0);
        }

        void ChangeAmount(double amount)
        {
            EditSequence(Sequence.Put(key with
            {
                Amount = (float)amount / 100
            }));
        }

        void MoveKey(double time)
        {
            PoserSequence moved = WithoutKey().Put(key with
            {
                Time = time
            });

            if (moved.Keys.Length != Sequence.Keys.Length)
            {
                Notice("Another key already uses that time on this track.");
                RefreshInspector();

                return;
            }

            SelectKey(key.Track, time);
            EditSequence(moved);
        }
    }

    private readonly record struct KeyLabel(SequenceTrack Track, double Time, string Owner);

    private readonly record struct PlaybackRange(double Start, double End, bool Loop);

    private enum SequencePage
    {
        Scene,
        Roles,
        Clips,
        Keys
    }

    private sealed record JointDraft(PoserCharacter Actor, int Index, Transform3D Initial);

    private readonly record struct KeySelection(SequenceTrack Track, double Time);
}