using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const int LaneHeight = 22;
    private const int NameWidth = 110;
    private const int MarkerWidth = 2;
    private const int VisibleLanes = 4;
    private readonly List<AssignmentRow> _assignments = [];

    private readonly Control _keyHighlight = new()
    {
        MouseFilter = MouseFilterEnum.Ignore
    };

    private readonly Control _lanes = new()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        MouseFilter = MouseFilterEnum.Pass
    };

    private readonly ColorRect _marker = new()
    {
        Color = new Color("ffcf78"),
        MouseFilter = MouseFilterEnum.Ignore
    };

    private readonly ScrollContainer _overview = new()
    {
        HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
    };

    private readonly Dictionary<Guid, int> _rows = [];
    private SpinBox? _timeInput;

    private void BuildAssignmentTiming(VBoxContainer parent)
    {
        foreach (AssignmentRow row in _assignments)
        {
            TrackSlot slot = row.Slot;
            AssignmentTiming timing = row.Timing;

            parent.AddChild(new Label
            {
                Text = $"{row.Name} · {row.File}",
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
            });

            Number("Start (s)", timing.Start, SecondsRange, start => Replace(timing with
            {
                Start = start
            }));

            Number("Length (s)", timing.Length, SecondsRange with
            {
                Minimum = SecondsRange.Step
            }, length => Replace(timing with
            {
                Length = length
            }));

            Number("Source in (s)", timing.In, SecondsRange with
            {
                Maximum = timing.Out - SecondsRange.Step
            }, start => Retime(timing with
            {
                In = start
            }));

            Number("Source out (s)", timing.Out, SecondsRange with
            {
                Minimum = timing.In + SecondsRange.Step,
                Maximum = row.Limit
            }, end => Retime(timing with
            {
                Out = end
            }));

            Number("Speed", timing.Speed, SpeedRange, speed => Retime(timing with
            {
                Speed = speed
            }));

            ToggleField("Repeat clip", timing.Repeat, repeat => Replace(timing with
            {
                Repeat = repeat
            }));

            ActionButton("Remove clip", () => ClearTrack(slot.Actor, slot.Kind));

            void Retime(AssignmentTiming edited)
            {
                if (!(edited.Out > edited.In))
                    return;

                if (!timing.Repeat && Math.Abs(timing.Length - (timing.Out - timing.In) / timing.Speed) < SecondsRange.Step)
                    edited = edited with
                    {
                        Length = Math.Max(SecondsRange.Step, (edited.Out - edited.In) / edited.Speed)
                    };

                Replace(edited);
            }

            void Replace(AssignmentTiming edited)
            {
                PoserPerformance current = _performance!;

                PoserPerformance next = slot.Kind switch
                {
                    PerformanceTrack.Camera => current with
                    {
                        CameraTiming = edited
                    },
                    PerformanceTrack.Audio => current with
                    {
                        AudioTiming = edited
                    },
                    PerformanceTrack.Body or PerformanceTrack.Lips or PerformanceTrack.Expression or PerformanceTrack.Gaze => current with
                    {
                        Performers = current.Performers.SetItem(slot.Actor, current.Performers[slot.Actor].WithTiming(slot.Kind, edited))
                    },
                    _ => throw new ArgumentOutOfRangeException()
                };

                ChangePerformance(next);
            }
        }
    }

    private void RefreshAssignments()
    {
        _assignments.Clear();

        if (_performance is not { } performance)
            return;

        Add(CameraSlot, performance.CameraTiming, CameraTrack?.LastFrame);
        Add(AudioSlot, performance.AudioTiming, null);

        foreach ((Guid actor, PoserPerformerTracks tracks) in performance.Performers)
        {
            Performer performer = _performers[actor];
            Add(new TrackSlot(actor, PerformanceTrack.Body), tracks.BodyTiming, performer.Body?.LastFrame);
            Add(new TrackSlot(actor, PerformanceTrack.Lips), tracks.LipsTiming, performer.Face?.LipLastFrame);
            Add(new TrackSlot(actor, PerformanceTrack.Expression), tracks.ExpressionTiming, performer.Face?.ExpressionLastFrame);
            Add(new TrackSlot(actor, PerformanceTrack.Gaze), tracks.GazeTiming, performer.Face?.GazeLastFrame);
        }

        void Add(TrackSlot slot, AssignmentTiming? timing, int? lastFrame)
        {
            if (!_tracks.TryGetValue(slot, out PoserTrackAsset? asset))
                return;

            double duration = slot == AudioSlot ? _soundLength : (double)(lastFrame ?? asset.Motion!.LastFrame) / VmdMotion.FramesPerSecond;
            duration = Math.Max(SecondsRange.Step, duration);
            timing ??= new AssignmentTiming(0, duration, 0, duration, 1, false);
            string name = slot.Actor == Guid.Empty ? slot.Kind.ToString() : $"{slot.Kind} · {_byId[slot.Actor].Item.Name}";

            _assignments.Add(new AssignmentRow(slot, name, Path.GetFileName(asset.Source), timing)
            {
                Limit = Math.Max(duration, timing.Out)
            });
        }
    }

    private void BuildTrackOverview(VBoxContainer stack)
    {
        stack.AddChild(_overview);
        _overview.AddChild(_lanes);
        _lanes.AddChild(_keyHighlight);
        _keyHighlight.Draw += DrawKeyHighlight;
        _lanes.AddChild(_marker);
        _lanes.TooltipText = "Click a name to select the item or click a track to seek. Double-click a key to edit it.";
        _lanes.Draw += DrawTracks;
        _lanes.GuiInput += SeekTrack;
        _lanes.Resized += ResizeTracks;
    }

    private void ResizeTracks()
    {
        _marker.Position = new Vector2(TimelineX(Seconds, _lanes.Size.X), 0);
        _lanes.QueueRedraw();
        _keyHighlight.QueueRedraw();
    }

    private void RefreshTrackOverview()
    {
        _rows.Clear();

        foreach (Guid id in Sequence.Roles.Keys)
            _rows.Add(id, _rows.Count);

        foreach (SequenceKey key in Sequence.Keys)
        {
            if (key.Track.Role != Guid.Empty)
                continue;

            _rows.Add(Guid.Empty, _rows.Count);

            break;
        }

        RefreshAssignments();
        int count = _rows.Count + _assignments.Count;
        _overview.Visible = count > 0;
        _overview.CustomMinimumSize = new Vector2(0, Math.Min(VisibleLanes, count) * LaneHeight);
        _lanes.CustomMinimumSize = new Vector2(0, count * LaneHeight);
        _marker.Size = new Vector2(MarkerWidth, count * LaneHeight);
        _lanes.QueueRedraw();
        _keyHighlight.QueueRedraw();
    }

    private float TimelineX(double seconds, float width) => NameWidth + (_lastFrame <= 0 ? 0 : (float)(seconds * VmdMotion.FramesPerSecond / _lastFrame) * (width - NameWidth - MarkerWidth));

    private void SeekTrack(InputEvent input)
    {
        if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click)
            return;

        if (click.Position.X < NameWidth)
        {
            int index = (int)click.Position.Y / LaneHeight;

            if (index >= _rows.Count && index < _rows.Count + _assignments.Count)
            {
                TrackSlot slot = _assignments[index - _rows.Count].Slot;

                if (_byId.TryGetValue(slot.Actor, out SceneEntry? actor))
                    Select(actor);
                else
                    OpenPlayerInspector();
            }

            foreach ((Guid id, int row) in _rows)
            {
                if (row == index && Sequence.Roles.TryGetValue(id, out SequenceRole? role) && _byId.TryGetValue(role.Target, out SceneEntry? target))
                    Select(target);
            }
        }
        else
        {
            if (click.DoubleClick && TryEditKey(click.Position))
            {
                _lanes.AcceptEvent();

                return;
            }

            if (_lastFrame > 0)
                SeekPerformance(_lastFrame * (click.Position.X - NameWidth) / (_lanes.Size.X - NameWidth - MarkerWidth));
        }

        _lanes.AcceptEvent();
    }

    private bool TryEditKey(Vector2 position)
    {
        const float hitRadius = 6;
        int lane = (int)position.Y / LaneHeight;
        float best = hitRadius;
        SequenceKey? closest = null;

        float laneWidth = _lanes.Size.X;
        var index = 0;
        int end = Sequence.Keys.Length;

        if (laneWidth > NameWidth + MarkerWidth && _lastFrame > 0)
            while (index < end)
            {
                int middle = index + (end - index) / 2;

                if (TimelineX(Sequence.Keys[middle].Time, laneWidth) < position.X - hitRadius)
                    index = middle + 1;
                else
                    end = middle;
            }

        for (; index < Sequence.Keys.Length; index++)
        {
            SequenceKey key = Sequence.Keys[index];
            float x = TimelineX(key.Time, laneWidth);

            if (laneWidth > NameWidth + MarkerWidth && x > position.X + hitRadius)
                break;

            if (_rows[key.Track.Role] != lane)
                continue;

            float distance = Mathf.Abs(x - position.X);

            if (distance < best)
            {
                closest = key;
                best = distance;
            }
        }

        if (closest is null)
            return false;

        SeekPerformance(closest.Time * VmdMotion.FramesPerSecond);
        _sequencePage = SequencePage.Keys;
        SelectKey(closest.Track, closest.Time);
        OpenPlayerInspector();

        return true;
    }

    private void DrawTracks()
    {
        float laneWidth = _lanes.Size.X;
        Font font = _lanes.GetThemeDefaultFont();
        int fontSize = _lanes.GetThemeDefaultFontSize();

        foreach ((Guid id, int row) in _rows)
        {
            int y = row * LaneHeight;
            SequenceRole? role = Sequence.Roles.GetValueOrDefault(id);
            string name = role == null ? "Scene" : _byId.GetValueOrDefault(role.Target)?.Item.Name ?? role.Name;
            Color tint = role?.Target == Guid.Empty ? Colors.Gray : Colors.White;
            _lanes.DrawString(font, new Vector2(6, y + LaneHeight * .75f), name, HorizontalAlignment.Left, NameWidth - 10, fontSize, tint);
            _lanes.DrawRect(new Rect2(NameWidth, y + 1, laneWidth - NameWidth, LaneHeight - 2), new Color("35363d"));
        }

        for (var index = 0; index < _assignments.Count; index++)
        {
            AssignmentRow row = _assignments[index];
            int y = (_rows.Count + index) * LaneHeight;
            float start = TimelineX(row.Timing.Start, laneWidth);
            float width = Mathf.Max(1, TimelineX(row.Timing.End, laneWidth) - start);
            _lanes.DrawString(font, new Vector2(6, y + LaneHeight * .75f), row.Name, HorizontalAlignment.Left, NameWidth - 10, fontSize);
            _lanes.DrawRect(new Rect2(NameWidth, y + 1, laneWidth - NameWidth, LaneHeight - 2), new Color("35363d"));
            _lanes.DrawRect(new Rect2(start, y + 2, width, LaneHeight - 4), new Color("316879"));

            if (width > 32)
                _lanes.DrawString(font, new Vector2(start + 4, y + LaneHeight * .75f), row.Timing.Repeat ? "↻ " + row.File : row.File, HorizontalAlignment.Left, width - 6, fontSize);
        }

        foreach (SequenceClip clip in Sequence.Clips)
        {
            float start = TimelineX(clip.Start, laneWidth);
            float width = Mathf.Max(1, TimelineX(clip.Start + clip.Length, laneWidth) - start);
            var title = "";

            if (width > 32)
            {
                title = clip.Kind == SequenceSource.Encounter ? EncounterTitle(clip).Split('\n', 2)[0] : Path.GetFileName(clip.Source);

                if (_motions.TryGetValue(clip, out PoserMotion? motion) && motion.Takes.Length > 1)
                    title = motion.Takes[clip.Take];

                if (clip.Repeat)
                    title = "↻ " + title;
            }

            DrawClip(clip.Role);

            if (clip.Partner != Guid.Empty)
                DrawClip(clip.Partner);

            void DrawClip(Guid id)
            {
                int y = _rows[id] * LaneHeight;
                Color tint = Sequence.Roles[id].Target == Guid.Empty ? new Color("575860") : new Color("316879");
                _lanes.DrawRect(new Rect2(start, y + 2, width, LaneHeight - 4), tint);

                if (width > 32)
                    _lanes.DrawString(font, new Vector2(start + 4, y + LaneHeight * .75f), title, HorizontalAlignment.Left, width - 6, fontSize);
            }
        }

        var keyColor = new Color("ffd58c");

        foreach (SequenceKey key in Sequence.Keys)
            _lanes.DrawCircle(new Vector2(TimelineX(key.Time, laneWidth), (_rows[key.Track.Role] + .5f) * LaneHeight), 3, keyColor);
    }

    private void DrawKeyHighlight()
    {
        if (_selectedKey is { } selected && _rows.TryGetValue(selected.Track.Role, out int selectedRow))
            _keyHighlight.DrawCircle(new Vector2(TimelineX(selected.Time, _lanes.Size.X), (selectedRow + .5f) * LaneHeight), 5, Colors.White);
    }

    private sealed record AssignmentRow(TrackSlot Slot, string Name, string File, AssignmentTiming Timing)
    {
        internal double Limit { get; init; }
    }
}