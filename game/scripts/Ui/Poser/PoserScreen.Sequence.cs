using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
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
    private static readonly SequenceChannel[] FaceChannels = [SequenceChannel.Eyes, SequenceChannel.Lips, SequenceChannel.Gaze, SequenceChannel.MouthExpression, SequenceChannel.EyeExpression, SequenceChannel.Brow, SequenceChannel.LeftEye, SequenceChannel.RightEye, SequenceChannel.HorizontalGaze, SequenceChannel.VerticalGaze, SequenceChannel.Blush, SequenceChannel.BlushLines, SequenceChannel.Tears, SequenceChannel.Shimmer];
    private readonly List<int> _activePairs = [];

    private readonly Dictionary<string, VmdMotion> _bodySources = [];
    private readonly Dictionary<SequenceTrack, SequenceCurve> _curves = [];
    private readonly List<EncounterPair> _encounterPairs = [];
    private readonly Dictionary<SequenceClip, List<int>> _encounterSlots = [];
    private readonly Dictionary<SequenceClip, PoserMotion> _motions = [];
    private readonly Dictionary<Guid, SequencePlayer> _players = [];
    private readonly Dictionary<SkySource, Sky?> _sequenceSkies = [];
    private Sky? _baselineSky;
    private NativeSequence.Key[] _cuts = [];
    private bool _hasCuts;
    private NativeSequence.Placement[] _placements = [];
    private ulong[] _propBindings = [];

    private bool _sequenceAudio = true;
    private bool _sequenceBound;
    private float _sequenceVolume = 1;
    private SceneEntry[] _shots = [];
    private PoserEnvironment? _skyBaseline;
    private SceneCurves? _skyCurves;
    private NativeSequence.SceneCurve[] _timelineCurves = [];
    private NativeSequence.Key[] _timelineKeys = [];

    private KeySpan? At(SequenceCurve? curve)
    {
        if (curve is null)
            return null;

        NativeSequence.Interval interval = _timelineCurves[curve.Index].Sample;

        return interval.First < 0 ? null : new KeySpan(curve.Keys[interval.First], curve.Keys[interval.Last], interval.Weight, interval.Amount);
    }

    private KeySpan? Sample(Guid id, SequenceChannel channel) => At(_curves.GetValueOrDefault(new SequenceTrack(id, channel)));

    private void PrepareSequence()
    {
        _encounters.Clear();
        _curves.Clear();
        _hasCuts = false;
        var cached = new Dictionary<MotionSource, PoserMotion>();

        foreach ((SequenceClip clip, PoserMotion motion) in _motions)
            cached.TryAdd(new MotionSource(clip.Source, clip.Take), motion);

        _motions.Clear();

        var unusedBodies = new HashSet<string>(_bodySources.Keys);

        foreach (SequenceClip clip in Sequence.Clips)
        {
            if (clip.Kind == SequenceSource.Encounter)
                continue;

            try
            {
                if (clip.Kind == SequenceSource.Vmd)
                {
                    unusedBodies.Remove(clip.Source);

                    if (!_bodySources.ContainsKey(clip.Source))
                        _bodySources.Add(clip.Source, PoserTrackAsset.LoadMotion(clip.Source).Motion!);

                    continue;
                }

                var key = new MotionSource(clip.Source, clip.Take);

                if (!cached.TryGetValue(key, out PoserMotion? motion))
                {
                    using var file = new PoserAssetSource(clip.Source);
                    motion = PoserMotion.Read(file.Read(), clip.Take);
                    cached.Add(key, motion);
                }

                _motions[clip] = motion;
            }
            catch (Exception error) when (IsFileError(error))
            {
                Notice(error.Message);
            }
        }

        foreach (string path in unusedBodies)
            _bodySources.Remove(path);

        var unused = new HashSet<SkySource>(_sequenceSkies.Keys);

        _skyCurves = null;

        foreach (SequenceKey key in Sequence.Keys)
        {
            if (key.Sky is not { } sky || sky.Sky == PoserSkyKind.Solid)
                continue;

            var source = new SkySource(sky);
            unused.Remove(source);

            if (_sequenceSkies.ContainsKey(source))
                continue;

            try
            {
                _sequenceSkies.Add(source, PoserSky.Create(sky));
            }
            catch (Exception error) when (IsFileError(error))
            {
                _sequenceSkies.Add(source, null);
                Notice(error.Message);
            }
        }

        foreach (SkySource source in unused)
            _sequenceSkies.Remove(source);

        foreach (SequenceKey key in Sequence.Keys)
        {
            SequenceTrack track = key.Track;

            if (!_curves.TryGetValue(track, out SequenceCurve? curve))
            {
                curve = new SequenceCurve();
                _curves.Add(track, curve);
                _hasCuts |= track.Channel == SequenceChannel.Cut && Sequence.Roles[track.Role].Target != Guid.Empty;
            }

            curve.Index++;
        }

        Dictionary<SequenceTrack, SequenceCurve>? skyTracks = null;

        foreach ((SequenceTrack track, SequenceCurve curve) in _curves)
        {
            curve.Keys = new SequenceKey[curve.Index];
            curve.Index = 0;

            if (track.Channel.IsSky())
            {
                skyTracks ??= [];
                skyTracks[new SequenceTrack(Guid.Empty, track.Channel)] = curve;
            }
        }

        foreach (SequenceKey key in Sequence.Keys)
        {
            SequenceCurve curve = _curves[key.Track];
            curve.Keys[curve.Index++] = key;
        }

        if (skyTracks is not null)
        {
            foreach (SequenceTrack track in _curves.Keys)
            {
                if (track.Channel.IsSky() && track != new SequenceTrack(Guid.Empty, track.Channel))
                    _curves.Remove(track);
            }

            foreach ((SequenceTrack track, SequenceCurve curve) in skyTracks)
                _curves[track] = curve;
        }

        _timelineKeys = new NativeSequence.Key[Sequence.Keys.Length];
        _timelineCurves = new NativeSequence.SceneCurve[_curves.Count];
        var offset = 0;
        var index = 0;

        foreach (SequenceCurve curve in _curves.Values)
        {
            curve.Index = index;

            _timelineCurves[index++] = new NativeSequence.SceneCurve
            {
                Offset = offset,
                Count = curve.Keys.Length
            };

            foreach (SequenceKey key in curve.Keys)
                _timelineKeys[offset++] = new NativeSequence.Key(key.Time, key.Amount);
        }

        _skyCurves = SceneCurves.Bind(this, Guid.Empty, SkyChannels);
    }

    private void BeginSequencePreview()
    {
        if (_sequenceBound || Sequence.Roles.Count == 0)
            return;

        _sequenceBound = true;

        foreach ((Guid id, SequenceRole role) in Sequence.Roles)
        {
            if (!_byId.TryGetValue(role.Target, out SceneEntry? entry) || entry.Item.Kind != role.Kind)
                continue;

            var player = new SequencePlayer(entry);
            entry.Player = player;
            _players.Add(id, player);

            foreach (SequenceChannel channel in FaceChannels)
            {
                if (_curves.TryGetValue(new SequenceTrack(id, channel), out SequenceCurve? curve))
                    player.FaceCurves.Add(curve);
            }

            if (entry.Item.Kind is PoserItemKind.Light or PoserItemKind.Camera)
                player.Optics = SceneCurves.Bind(this, id, entry.Item.Kind == PoserItemKind.Light ? LightChannels : LensChannels);
        }

        if (_players.Count == 0)
            return;

        foreach ((SequenceTrack track, SequenceCurve curve) in _curves)
        {
            if (!_players.TryGetValue(track.Role, out SequencePlayer? rolePlayer))
                continue;

            if (track.Channel is SequenceChannel.Pose or SequenceChannel.Joint)
                rolePlayer.Layers.Add(new JointLayer(curve));
            else if (track == new SequenceTrack(track.Role, track.Channel))
                rolePlayer.Channels[(int)track.Channel] = curve;
        }

        foreach (SequencePlayer player in _players.Values)
            player.Layers.Sort(static (a, b) => a.Channel.CompareTo(b.Channel));

        foreach (SequenceClip clip in Sequence.Clips)
        {
            SequencePlayer? first = _players.GetValueOrDefault(clip.Role);
            SequencePlayer? second = _players.GetValueOrDefault(clip.Partner);
            first?.Clips.Add(clip);

            if (second != first)
                second?.Clips.Add(clip);

            if (clip.Kind != SequenceSource.Encounter)
                continue;

            if (!_encounterSlots.TryGetValue(clip, out List<int>? slots))
            {
                slots = [];
                _encounterSlots.Add(clip, slots);
            }

            slots.Add(_encounterPairs.Count);
            _encounterPairs.Add(new EncounterPair(clip, first, second));
        }

        var cuts = new SortedDictionary<double, SceneEntry>();

        foreach ((Guid id, SequencePlayer player) in _players)
        {
            if (player.Entry.Item.Kind is not (PoserItemKind.Camera or PoserItemKind.Light) || !_curves.TryGetValue(new SequenceTrack(id, SequenceChannel.Cut), out SequenceCurve? curve))
                continue;

            foreach (SequenceKey key in curve.Keys)
            {
                if (key.Time > -1)
                    cuts.TryAdd(key.Time, player.Entry);
            }
        }

        _shots = new SceneEntry[cuts.Count];
        _cuts = new NativeSequence.Key[cuts.Count];
        var slot = 0;

        foreach ((double time, SceneEntry shot) in cuts)
        {
            _shots[slot] = shot;
            _cuts[slot++] = new NativeSequence.Key(time, 1);
        }

        _ambientDirty = true;
        _placements = new NativeSequence.Placement[_players.Count];
        _propBindings = new ulong[_players.Count];
    }

    private void BindSequencePlayer(SequencePlayer player)
    {
        SceneEntry entry = player.Entry;
        player.Bindings.Clear();
        player.Bodies.Clear();
        player.PreviousIndex = -1;
        player.ReleasePoses();
        player.Bound = entry.Visual;

        if (entry.Visual is null)
        {
            player.Tracks = [];

            return;
        }

        if (entry.Visual is PoserCharacter actor)
        {
            var rangeCount = 0;

            foreach (JointLayer layer in player.Layers)
                rangeCount = layer.Bind(actor.Rig, rangeCount);

            player.Ranges = new NativeSequence.JointRange[rangeCount];
            player.ActiveLayers = new NativeSequence.Layer[player.Layers.Count];

            player.Rig = actor.Rig.Handle;
            player.Version = actor.Rig.GetVersion();
            player.BoneCount = actor.Rig.GetBoneCount();
            player.Snapshot(NativeSequence.Snapshot.Bind);
        }

        if (player.Tracks.Length != player.Clips.Count)
            player.Tracks = new NativeSequence.MotionTrack[player.Clips.Count];

        Dictionary<VmdMotion, MmdBodyMotion>? boundBodies = null;
        Dictionary<PoserMotion, PoserMotion.Binding>? boundMotions = null;

        for (var i = 0; i < player.Clips.Count; i++)
        {
            SequenceClip clip = player.Clips[i];
            _motions.TryGetValue(clip, out PoserMotion? motion);

            try
            {
                if (clip.Kind == SequenceSource.Vmd && entry.Visual is PoserCharacter character && _bodySources.TryGetValue(clip.Source, out VmdMotion? body))
                {
                    boundBodies ??= [];

                    if (!boundBodies.TryGetValue(body, out MmdBodyMotion? binding))
                    {
                        binding = BindBody(character.SequenceRig, new MmdTrackLookup(body));
                        boundBodies.Add(body, binding);
                    }

                    player.Bodies[clip] = binding;
                }
                else if (motion is not null)
                {
                    if (player.Clips.Count == 1)
                    {
                        player.Bindings[clip] = motion.Bind(entry.Visual);
                    }
                    else
                    {
                        boundMotions ??= [];

                        if (!boundMotions.TryGetValue(motion, out PoserMotion.Binding? binding))
                        {
                            binding = motion.Bind(entry.Visual);
                            boundMotions.Add(motion, binding);
                        }

                        player.Bindings[clip] = binding;
                    }
                }
            }
            catch (InvalidDataException error)
            {
                Notice($"{entry.Item.Name} — {error.Message}");
            }

            MotionChannels channels = MotionChannels.Body;

            if (motion is { Vrma: true })
            {
                if (motion.Lips)
                    channels |= MotionChannels.Lips;

                if (motion.Expression)
                    channels |= MotionChannels.Expression;

                if (motion.Gaze)
                    channels |= MotionChannels.Gaze;
            }

            if (clip.Kind == SequenceSource.Gltf && !player.Bindings.ContainsKey(clip))
                channels = default;

            player.Tracks[i] = new NativeSequence.MotionTrack(clip.Timing, channels & clip.Channels, clip.Kind == SequenceSource.Encounter ? 1 : 0);
        }
    }

    private void ResetSequencePreview()
    {
        _jointDraft = null;

        foreach (SequencePlayer player in _players.Values)
        {
            SceneEntry entry = player.Entry;

            player.ReleasePoses();


            if (!_byId.ContainsKey(entry.Item.Id))
                continue;

            if (player.Bound == entry.Visual && player.Previous is { } previous)
                player.Bindings.GetValueOrDefault(previous)?.Restore();

            entry.PreviewSettings = null;
            entry.PreviewOptics = null;
            entry.Pivot.Visible = !entry.Item.Hidden;
            entry.SequenceCollision = null;
            ApplyTransform(entry);


            if (entry.Visual is Light3D light)
                ApplySequenceLight(light, SampledOptics.From(entry.Item));

            if (player.Replaced)
            {
                bool performing = _performers.TryGetValue(entry.Item.Id, out Performer? performer);
                InstallVisual(entry, BuildCharacter(entry.Item, (entry.Visual as PoserCharacter)?.Document, performing));

                if (performer is not null)
                    BindPerformer(performer, true, true);
            }
            else if (entry.Visual is PoserCharacter actor && actor.MotionRig is null)
            {
                actor.ApplyStillBody(entry.Item.Pose);
                actor.ApplySequenceFace(entry.Item.Pose.Face);
                actor.SequenceRig.ResetSprings();
            }
        }

        if (_propsActive)
            foreach (SequencePlayer player in _players.Values)
            {
                SceneEntry entry = player.Entry;

                if (!_byId.ContainsKey(entry.Item.Id))
                    continue;

                SceneEntry? parent = _byId.GetValueOrDefault(entry.Item.ParentId);

                while (parent is not null && parent.Player is null)
                    parent = _byId.GetValueOrDefault(parent.Item.ParentId);

                if (parent is null)
                    RebuildPropBranch(entry);
            }

        foreach (SequencePlayer player in _players.Values)
            player.Entry.Player = null;

        _sequenceBound = false;
        _encounterSlots.Clear();
        _activePairs.Clear();
        _encounterPairs.Clear();
        _players.Clear();
        _shots = [];
        _cuts = [];
        _placements = [];
        _propBindings = [];
        _ambientDirty = true;
        _sequenceAudio = true;
        _sequenceVolume = 1;

        if (_skyBaseline is { } original)
        {
            ApplyEnvironment(original, _baselineSky);
            _skyBaseline = null;
            _baselineSky = null;
        }
    }

    private void SampleProps()
    {
        BeginSequencePreview();

        if (_timelineCurves.Length > 0)
            NativeSequence.SampleGroup(_timelineKeys, _timelineCurves, Seconds);

        SampleTransforms();
        var count = 0;

        foreach ((Guid id, SequencePlayer player) in _players)
        {
            SceneEntry entry = player.Entry;

            if (entry.Item.Kind != PoserItemKind.Object)
                continue;

            bool enabled = player.Enabled;

            if (enabled)
                SampleActor(player);

            bool collision = enabled && At(player.Channels[(int)SequenceChannel.Collision])?.First.Amount != 0;

            if (entry.SequenceCollision != collision)
            {
                entry.SequenceCollision = collision;

                if (_propsActive && collision != entry.PropBody is not null)
                {
                    if (collision)
                        SetupProp(entry);
                    else
                        RemoveProp(entry);
                }
            }

            if (entry.Deformation is { } deformation)
                _propBindings[count++] = deformation.Binding;
        }

        if (count > 0)
            NativeSequence.UpdateProps(_propBindings.AsSpan(0, count));
    }

    private void SampleSequence(bool seek = false)
    {
        _jointDraft = null;

        if (Sequence.Roles.Count == 0 && Sequence.Keys.IsEmpty)
        {
            RefreshPerformanceCamera();

            return;
        }

        int cut = _cuts.Length == 0 ? -1 : NativeSequence.Select(_cuts, Seconds, PoserSequence.TimeTolerance).First;
        SceneEntry? shot = cut < 0 ? null : _shots[cut];

        foreach ((Guid id, SequencePlayer player) in _players)
        {
            SceneEntry entry = player.Entry;
            PoserItem item = entry.Item;

            if (item.Kind is PoserItemKind.Light or PoserItemKind.Camera)
                SampleOptics(player, entry);

            if (item.Kind == PoserItemKind.Character)
                SampleActor(player);
        }

        if (_encounterPairs.Count != 0)
        {
            _activePairs.Clear();

            foreach (SequencePlayer player in _players.Values)
            {
                if (player.Previous is { Kind: SequenceSource.Encounter } clip && _encounterSlots.TryGetValue(clip, out List<int>? slots))
                    _activePairs.AddRange(slots);
            }

            _activePairs.Sort();
            int previous = -1;

            foreach (int slot in _activePairs)
            {
                if (slot != previous)
                    SampleEncounter(_encounterPairs[slot]);

                previous = slot;
            }
        }

        foreach (SequencePlayer player in _players.Values)
        {
            if (player.Entry.Visual is not PoserCharacter actor)
                continue;

            if (player.Rig != 0)
                ApplyLayers(player, actor.SequenceRig.Head);
            else
                actor.SequenceRig.MoveHead(false);

            if (seek)
                actor.SequenceRig.ResetSprings();
        }

        if (_watchCamera && shot is not null && _performance?.AvoidObstructions != true)
            PresentCameraFocusPoints();
        else
            RefreshPerformanceCamera();

        if (_watchCamera && shot is not null)
        {
            _performanceCamera.GlobalTransform = shot.Pivot.GlobalTransform.Orthonormalized();
            ApplyCameraLens(_performanceCamera, shot.Optics, ref _performanceLens);
        }
        else if (_watchCamera)
        {
            _performanceLens = null;
            RestoreCamera(_performanceCamera, CameraTrack is null ? _editor : null);
        }

        if (SampleSky() is { } sky)
        {
            if (_skyBaseline is null)
            {
                _skyBaseline = _environment;
                _baselineSky = _stage.World3D.Environment.Sky;
            }

            if (!ReferenceEquals(sky, _environment))
                ApplyEnvironment(sky);
        }
        else if (_skyBaseline is { } baseline)
        {
            ApplyEnvironment(baseline, _baselineSky);
            _skyBaseline = null;
            _baselineSky = null;
        }

        bool audible = Sample(Guid.Empty, SequenceChannel.Audio)?.First.Amount != 0;
        float volume = Sample(Guid.Empty, SequenceChannel.Volume)?.Amount ?? 1;
        bool volumeChanged = volume != _sequenceVolume;
        _sequenceVolume = volume;

        if (audible != _sequenceAudio)
        {
            _sequenceAudio = audible;
            SyncMusic();
        }
        else if (volumeChanged)
        {
            ApplySequenceVolume();
        }

        if ((seek || !_playing) && _previewImage is not null)
            _previewPending = true;
    }

    private void SampleActor(SequencePlayer player)
    {
        SceneEntry entry = player.Entry;
        PoserItem item = entry.Item;

        if (entry.Visual is PoserCharacter character)
        {
            PoserItem clothing = At(player.Channels[(int)SequenceChannel.Clothing])?.First.Item ?? item;
            WardrobeSlot outfit = At(player.Channels[(int)SequenceChannel.Outfit])?.First.Item!.Outfit ?? clothing.Outfit;
            ClothingPreviewState state = At(player.Channels[(int)SequenceChannel.ClothingState])?.First.Item!.Clothing ?? clothing.Clothing;
            PoserItem previous = entry.PreviewSettings ?? item;

            if (outfit != previous.Outfit || state != previous.Clothing)
            {
                PoserItem costume = item with
                {
                    Outfit = outfit,
                    Clothing = state
                };

                InstallVisual(entry, BuildCharacter(costume, character.Document, _performers.ContainsKey(item.Id)));
                entry.Item = item;
                entry.PreviewSettings = costume;
                player.Replaced = true;

                if (_performers.TryGetValue(item.Id, out Performer? performer))
                    BindPerformer(performer, true, true);
            }
        }

        if (player.Bound != entry.Visual || (entry.Visual is PoserCharacter current && (current.Rig.Handle != player.Rig || current.Rig.GetVersion() != player.Version)))
            BindSequencePlayer(player);

        double time = At(player.Channels[(int)SequenceChannel.Animation]) is { First.Amount: 0 } frozen ? frozen.First.Time : Seconds;

        var request = new NativeSequence.MotionRequest(time, Seconds, _frame >= _lastFrame ? 1 : 0, player.PreviousIndex)
        {
            Rig = player.Rig,
            BoneCount = player.BoneCount
        };

        NativeSequence.MotionSelection selected = NativeSequence.SelectMotions(player.Tracks, request);
        SequenceClip? active = player.Resolve(selected.Body);
        SequenceClip? lips = player.Resolve(selected.Lips);
        SequenceClip? expression = player.Resolve(selected.Expression);
        SequenceClip? gaze = player.Resolve(selected.Gaze);

        if (selected.Restore >= 0 && entry.Visual is not PoserCharacter)
            player.Bindings.GetValueOrDefault(player.Clips[selected.Restore])?.Restore();

        player.PreviousIndex = selected.Body.Index;
        player.BodyTime = selected.Body.Time;
        var actor = entry.Visual as PoserCharacter;

        if (active is not null)
        {
            if (player.Bodies.TryGetValue(active, out MmdBodyMotion? body))
                body.Apply(selected.Body.Time * VmdMotion.FramesPerSecond, _propsActive ? _pelvisSupportId : 0);
            else if (player.Bindings.TryGetValue(active, out PoserMotion.Binding? binding))
                binding.Sample(selected.Body.Time);
        }

        if (actor is null)
            return;

        PhotoFaceSettings face = item.Pose.Face;
        var manual = false;
        Span<NativeSequence.FaceOverride> overrides = stackalloc NativeSequence.FaceOverride[player.FaceCurves.Count + 1];
        var count = 0;

        if (At(player.Channels[(int)SequenceChannel.Face]) is { } facial)
        {
            face = facial.First.Item!.Pose.Face;
            overrides[count++] = new NativeSequence.FaceOverride(SequenceChannel.Face, NativeSequence.FaceValue.From(face), NativeSequence.Features.From(facial.Last.Item!.Pose.Face), facial.Weight);
            manual = true;
        }
        else
        {
            if (lips is not null)
            {
                PoserMotion.Channels channels = PoserMotion.Channels.Lips;

                if (selected.Expression.Index == selected.Lips.Index)
                    channels |= PoserMotion.Channels.Expression;

                if (selected.Gaze.Index == selected.Lips.Index)
                    channels |= PoserMotion.Channels.Gaze;

                face = _motions[lips].Face(selected.Lips.Time, face, channels);
            }

            if (expression is not null && selected.Expression.Index != selected.Lips.Index)
            {
                PoserMotion.Channels channels = selected.Gaze.Index == selected.Expression.Index ? PoserMotion.Channels.Expression | PoserMotion.Channels.Gaze : PoserMotion.Channels.Expression;
                face = _motions[expression].Face(selected.Expression.Time, face, channels);
            }

            if (gaze is not null && selected.Gaze.Index != selected.Lips.Index && selected.Gaze.Index != selected.Expression.Index)
                face = _motions[gaze].Face(selected.Gaze.Time, face, PoserMotion.Channels.Gaze);
        }

        PoserMotion? expressionMotion = expression is null ? null : _motions[expression];

        var input = new NativeSequence.FaceInput(manual, lips is not null, expressionMotion?.Blinks == true, expressionMotion?.Brows == true)
        {
            Gaze = gaze is not null
        };

        foreach (SequenceCurve curve in player.FaceCurves)
        {
            if (At(curve) is not { } span)
                continue;

            overrides[count++] = new NativeSequence.FaceOverride(span.First.Track.Channel, NativeSequence.FaceValue.From(span.First.Item!.Pose.Face), NativeSequence.Features.From(span.Last.Item!.Pose.Face), span.Weight);
        }

        if (player.Face.Resolve(ref face, input, overrides[..count]))
        {
            if (_performers.TryGetValue(item.Id, out Performer? performer) && performer.Face is { } motionFace)
                motionFace.ApplySequence(face, player.Face.Channels, player.Face.Keyed);
            else
                actor.ApplySequenceFace(face);

            actor.SequenceRig.Controller?.SampleShimmer(CharacterFaceEffects.HighlightShimmer(face.Expression.TearMode), Seconds);
        }
    }

    private void CaptureKey(SceneEntry? entry, SequenceChannel channel, float influence, JointBlend blend)
    {
        PoserItem? item = entry?.Item;
        Guid role = item is null ? Guid.Empty : SequenceRoleId(item);
        var joint = "";

        if (channel is SequenceChannel.Pose or SequenceChannel.Joint)
        {
            if (entry?.Visual is not PoserCharacter actor)
            {
                Notice("Relink the character before keying a pose.");

                return;
            }

            SequencePlayer? player = _players.GetValueOrDefault(role);
            var first = 0;
            int count = actor.Rig.GetBoneCount();

            if (channel == SequenceChannel.Joint)
            {
                joint = actor.SelectedJoint;
                first = joint.Length == 0 ? -1 : actor.Rig.FindBone(joint);

                if (first < 0)
                {
                    Notice("Select a joint on this character first.");

                    return;
                }

                count = 1;
            }

            bool bound = player?.Bound == actor;
            CharacterSkeleton.CaptureMode mode = blend != JointBlend.Additive ? CharacterSkeleton.CaptureMode.Absolute : bound ? CharacterSkeleton.CaptureMode.Layer : actor.MotionRig is null ? CharacterSkeleton.CaptureMode.Rest : CharacterSkeleton.CaptureMode.Local;
            JointDraft? draft = !bound && _jointDraft?.Actor == actor ? _jointDraft : null;
            var settings = new CharacterSkeleton.CaptureSettings(mode, draft?.Index ?? -1, draft?.Initial ?? default);
            Span<Transform3D> captured = count == 1 ? stackalloc Transform3D[1] : new Transform3D[count];
            actor.Rig.CaptureJoints(captured, first, mode == CharacterSkeleton.CaptureMode.Layer ? player!.LayerBase(channel) : default, settings);
            var poses = new Dictionary<string, Transform3D>(count, StringComparer.Ordinal);

            for (var i = 0; i < count; i++)
                poses[actor.Rig.GetBoneName(first + i)] = captured[i];

            item = item! with
            {
                Pose = item.Pose with
                {
                    Joints = poses
                }
            };
        }
        else if (item is { Kind: PoserItemKind.Character })
        {
            item = item with
            {
                Pose = new PoserPose
                {
                    Face = item.Pose.Face
                }
            };
        }

        PoserEnvironment? sky = channel switch
        {
            SequenceChannel.Backdrop or SequenceChannel.Sky => _environment,
            _ when channel.IsSky() => _environment with
            {
                Sky = PoserSkyKind.Solid,
                PanoramaSource = "",
                CubeSources = null
            },
            _ => null
        };

        var key = new SequenceKey(new SequenceTrack(role, channel, joint), Seconds)
        {
            Item = item,
            Amount = influence,
            Blend = blend,
            Sky = sky
        };

        PoserSequence sequence = item is null ? Sequence : WithTarget(Sequence, role, item);

        if (_performance is null)
            sequence = sequence with
            {
                Duration = DefaultDuration
            };

        _jointDraft = null;
        EditSequence(sequence.Put(key));

        if (entry?.Player is null && channel is SequenceChannel.Joint or SequenceChannel.Pose)
            SeekPerformance(_frame);
    }

    private unsafe void ApplyLayers(SequencePlayer player, NativeAnimation.BoundHead head)
    {
        var count = 0;

        foreach (JointLayer layer in player.Layers)
        {
            if (At(layer.Curve) is { } span && span.Amount != 0)
                player.ActiveLayers[count++] = layer.Sample(player.Ranges, span);
        }

        fixed (NativeAnimation.HeadPiece* pieces = head.Pieces)
        {
            fixed (NativeSequence.JointRange* ranges = player.Ranges)
            {
                fixed (NativeSequence.Layer* layers = player.ActiveLayers)
                {
                    var target = new NativeSequence.LayerTarget
                    {
                        Head = head.Binding,
                        Pieces = pieces,
                        PieceCount = head.Pieces.Length,
                        Ranges = ranges,
                        Rig = player.Rig,
                        BoneCount = player.BoneCount
                    };

                    player.FullPoseActive = NativeSequence.Runtime->ApplyLayers(target, layers, count);

                    if (player.FullPoseActive < 0)
                        throw new InvalidOperationException("The bound sequence rig changed during playback.");
                }
            }
        }
    }

    private sealed class SequenceCurve
    {
        internal int Index;
        internal SequenceKey[] Keys = [];
    }

    private readonly record struct SkySource(PoserSkyKind Kind, string Panorama, PoserCubeSources? Faces)
    {
        internal SkySource(PoserEnvironment settings) : this(settings.Sky, settings.PanoramaSource, settings.CubeSources)
        {
        }
    }

    private sealed class SequencePlayer(SceneEntry entry)
    {
        internal readonly Dictionary<SequenceClip, PoserMotion.Binding> Bindings = [];
        internal readonly Dictionary<SequenceClip, MmdBodyMotion> Bodies = [];

        internal readonly SequenceCurve?[] Channels = new SequenceCurve?[(int)SequenceChannel.MoonStrength + 1];
        internal readonly List<SequenceClip> Clips = [];
        internal readonly SceneEntry Entry = entry;
        internal readonly List<SequenceCurve> FaceCurves = [];
        internal readonly List<JointLayer> Layers = [];
        internal NativeSequence.Layer[] ActiveLayers = [];
        internal float BodyTime;
        internal int BoneCount;
        internal Node3D? Bound;
        internal bool Enabled;
        internal NativeSequence.FaceState Face;
        internal int FullPoseActive;
        internal SceneCurves? Optics;
        internal PoserItem? OpticsSource;
        internal int PreviousIndex = -1;
        internal NativeSequence.JointRange[] Ranges = [];
        internal bool Replaced;
        internal ulong Rig, Version;
        internal NativeSequence.MotionTrack[] Tracks = [];
        internal bool Visible;
        private Transform3D[] _editorBasis = [];
        internal SequenceClip? Previous => PreviousIndex < 0 ? null : Clips[PreviousIndex];

        internal SequenceClip? Resolve(NativeSequence.MotionSample sample) => sample.Index < 0 ? null : Clips[sample.Index];

        internal unsafe void Snapshot(NativeSequence.Snapshot action, Span<Transform3D> destination = default)
        {
            fixed (Transform3D* output = destination)
            {
                if (NativeSequence.Runtime->Poses(Rig, action, BoneCount, output) == 0)
                    throw new InvalidOperationException("The bound sequence rig changed during playback.");
            }
        }

        internal void ReleasePoses()
        {
            if (Rig == 0)
                return;

            Snapshot(NativeSequence.Snapshot.Release);
            Rig = 0;
            FullPoseActive = 0;
        }

        internal Transform3D[] LayerBase(SequenceChannel channel)
        {
            if (_editorBasis.Length != BoneCount)
                _editorBasis = new Transform3D[BoneCount];

            Snapshot(channel == SequenceChannel.Joint && FullPoseActive != 0 ? NativeSequence.Snapshot.ReadFull : NativeSequence.Snapshot.ReadUnderlying, _editorBasis);

            return _editorBasis;
        }
    }

    private readonly record struct KeySpan(SequenceKey First, SequenceKey Last, float Weight, float Amount);

    private readonly record struct MotionSource(string Source, int Take);

    private sealed class JointLayer(SequenceCurve keys)
    {
        internal readonly SequenceChannel Channel = keys.Keys[0].Track.Channel;
        internal readonly SequenceCurve Curve = keys;
        private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);
        private int _count;
        private SequenceKey? _current;
        private int _first;

        internal int Bind(CharacterSkeleton rig, int first)
        {
            _first = first;
            _current = null;
            _indices.Clear();

            foreach (SequenceKey key in Curve.Keys)
            {
                foreach (string name in key.Item!.Pose.Joints.Keys)
                {
                    if (!_indices.ContainsKey(name))
                        _indices.Add(name, rig.FindBone(name));
                }
            }

            return first + Math.Min(_indices.Count, rig.GetBoneCount());
        }

        private void SetInterval(NativeSequence.JointRange[] ranges, KeySpan span)
        {
            _current = span.First;
            _count = 0;
            IReadOnlyDictionary<string, Transform3D> last = span.Last.Item!.Pose.Joints;

            foreach ((string name, Transform3D from) in span.First.Item!.Pose.Joints)
            {
                int index = _indices[name];

                if (index >= 0)
                    ranges[_first + _count++] = new NativeSequence.JointRange(index, from, last.GetValueOrDefault(name, from));
            }
        }

        internal NativeSequence.Layer Sample(NativeSequence.JointRange[] ranges, KeySpan span)
        {
            if (!ReferenceEquals(_current, span.First))
                SetInterval(ranges, span);

            return new NativeSequence.Layer
            {
                First = _first,
                Count = _count,
                IsPose = Channel == SequenceChannel.Pose ? 1 : 0,
                Weight = span.Weight,
                Influence = span.Amount,
                AddFrom = span.First.Blend == JointBlend.Additive ? 1 : 0,
                AddTo = span.Last.Blend == JointBlend.Additive ? 1 : 0
            };
        }
    }
}