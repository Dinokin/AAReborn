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

    private readonly Dictionary<string, VmdMotion> _bodySources = [];
    private readonly Dictionary<SequenceTrack, SequenceCurve> _curves = [];
    private readonly Dictionary<SequenceClip, PoserMotion> _motions = [];
    private readonly Dictionary<Guid, SequencePlayer> _players = [];
    private readonly Dictionary<SkySource, Sky?> _sequenceSkies = [];
    private Sky? _baselineSky;
    private NativeSequence.Key[] _cuts = [];
    private bool _hasCuts;
    private NativeSequence.Placement[] _placements = [];

    private bool _sequenceAudio = true;
    private float _sequenceVolume = 1;
    private SceneEntry[] _shots = [];
    private PoserEnvironment? _skyBaseline;
    private SceneCurves? _skyCurves;

    private static KeySpan? At(SequenceCurve? curve, double seconds)
    {
        if (curve is null)
            return null;

        NativeSequence.Interval interval = NativeSequence.Select(curve.Samples, seconds, PoserSequence.TimeTolerance);

        return interval.First < 0 ? null : new KeySpan(curve.Keys[interval.First], curve.Keys[interval.Last], interval.Weight, interval.Amount);
    }

    private KeySpan? Sample(Guid id, SequenceChannel channel) => At(_curves.GetValueOrDefault(new SequenceTrack(id, channel)), Seconds);

    private void PrepareSequence()
    {
        _encounters.Clear();
        _curves.Clear();
        _hasCuts = false;
        var cached = new Dictionary<MotionSource, PoserMotion>();

        foreach ((SequenceClip clip, PoserMotion motion) in _motions)
            cached.TryAdd(new MotionSource(clip.Source, clip.Take), motion);

        _motions.Clear();

        foreach (string path in _bodySources.Keys.ToArray())
        {
            if (!Sequence.Clips.Any(clip => clip.Source == path))
                _bodySources.Remove(path);
        }

        foreach (SequenceClip clip in Sequence.Clips)
        {
            if (clip.Kind == SequenceSource.Encounter)
                continue;

            try
            {
                if (clip.Kind == SequenceSource.Vmd)
                {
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

        foreach (IGrouping<SequenceTrack, SequenceKey> group in Sequence.Keys.GroupBy(static key => key.Track))
        {
            if (group.Key.Channel.IsSky())
            {
                _curves[new SequenceTrack(Guid.Empty, group.Key.Channel)] = new SequenceCurve(group.ToArray());

                continue;
            }

            _curves.Add(group.Key, new SequenceCurve(group.ToArray()));
            _hasCuts |= group.Key.Channel == SequenceChannel.Cut && Sequence.Roles[group.Key.Role].Target != Guid.Empty;
        }

        _skyCurves = SceneCurves.Bind(_curves, Guid.Empty, SkyChannels);
    }

    private void BeginSequencePreview()
    {
        if (_players.Count != 0 || Sequence.Roles.Count == 0)
            return;

        foreach ((Guid id, SequenceRole role) in Sequence.Roles)
        {
            if (!_byId.TryGetValue(role.Target, out SceneEntry? entry) || entry.Item.Kind != role.Kind)
                continue;

            var player = new SequencePlayer(entry);
            entry.Player = player;
            _players.Add(id, player);

            foreach (SequenceClip clip in Sequence.Clips)
            {
                if (clip.Role == id || clip.Partner == id)
                    player.Clips.Add(clip);
            }

            foreach ((SequenceTrack track, SequenceCurve keys) in _curves)
            {
                if (track.Role == id && track.Channel is SequenceChannel.Pose or SequenceChannel.Joint)
                    player.Layers.Add(new JointLayer(keys));
            }

            foreach (SequenceChannel channel in FaceChannels)
            {
                if (_curves.TryGetValue(new SequenceTrack(id, channel), out SequenceCurve? curve))
                    player.FaceCurves.Add(curve);
            }

            if (entry.Item.Kind is PoserItemKind.Light or PoserItemKind.Camera)
                player.Optics = SceneCurves.Bind(_curves, id, entry.Item.Kind == PoserItemKind.Light ? LightChannels : LensChannels);

            player.Layers.Sort(static (a, b) => a.Channel.CompareTo(b.Channel));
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

        _placements = new NativeSequence.Placement[_players.Count];
    }

    private void BindSequencePlayer(SequencePlayer player)
    {
        SceneEntry entry = player.Entry;
        player.Bindings.Clear();
        player.Bodies.Clear();
        player.PreviousIndex = -1;
        player.Bound = entry.Visual;

        if (entry.Visual is null)
        {
            player.Tracks = [];

            return;
        }

        if (entry.Visual is PoserCharacter actor)
        {
            foreach (JointLayer layer in player.Layers)
                layer.Bind(actor.Rig);

            player.Base = new Transform3D[actor.Rig.GetBoneCount()];
            player.Poses = player.Layers.Count == 0 ? [] : new CharacterSkeleton.JointPose[player.Base.Length];
            actor.Rig.CopyPoses(player.Base);
            player.Underlying = new Transform3D[player.Base.Length];
            player.FullPose = player.Layers.Count > 0 && player.Layers[0].Channel == SequenceChannel.Pose ? new Transform3D[player.Base.Length] : null;
        }

        if (player.Tracks.Length != player.Clips.Count)
            player.Tracks = new NativeSequence.MotionTrack[player.Clips.Count];

        for (var i = 0; i < player.Clips.Count; i++)
        {
            SequenceClip clip = player.Clips[i];
            _motions.TryGetValue(clip, out PoserMotion? motion);

            try
            {
                if (clip.Kind == SequenceSource.Vmd && entry.Visual is PoserCharacter character && _bodySources.TryGetValue(clip.Source, out VmdMotion? body))
                    player.Bodies[clip] = BindBody(character.SequenceRig, new MmdTrackLookup(body));
                else if (motion is not null)
                    player.Bindings[clip] = motion.Bind(entry.Visual);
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

            player.Tracks[i] = new NativeSequence.MotionTrack(clip.Timing, channels & clip.Channels);
        }
    }

    private void ResetSequencePreview()
    {
        _jointDraft = null;

        foreach (SequencePlayer player in _players.Values)
        {
            SceneEntry entry = player.Entry;

            entry.Player = null;

            if (!_byId.ContainsKey(entry.Item.Id))
                continue;

            if (player.Bound == entry.Visual && player.Previous is { } previous)
                player.Bindings.GetValueOrDefault(previous)?.Restore();

            entry.PreviewSettings = null;
            entry.Pivot.Visible = !entry.Item.Hidden;
            entry.SequenceCollision = null;
            ApplyTransform(entry);
            RebuildPropBranch(entry);

            if (entry.Visual is Light3D light)
                ApplySequenceLight(light, entry.Item);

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

        _players.Clear();
        _shots = [];
        _cuts = [];
        _placements = [];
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
        SampleTransforms();

        foreach ((Guid id, SequencePlayer player) in _players)
        {
            SceneEntry entry = player.Entry;
            bool enabled = Sample(id, SequenceChannel.Enabled)?.First.Amount != 0;
            bool visible = Sample(id, SequenceChannel.Visible) is { } visibility ? visibility.First.Amount != 0 : !entry.Item.Hidden;
            entry.Pivot.Visible = enabled && visible;

            if (entry.Item.Kind != PoserItemKind.Object)
                continue;

            if (enabled)
                SampleActor(id, player);

            bool collision = enabled && Sample(id, SequenceChannel.Collision)?.First.Amount != 0;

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

            entry.Deformation?.Update();
        }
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
                SampleActor(id, player);
        }

        foreach (SequenceClip clip in Sequence.Clips)
        {
            if (clip.Kind == SequenceSource.Encounter && clip.Contains(Seconds, _frame >= _lastFrame))
                SampleEncounter(clip, clip.SampleTime(Seconds));
        }

        foreach (SequencePlayer player in _players.Values)
        {
            if (player.Entry.Visual is not PoserCharacter actor)
                continue;

            if (player.Underlying.Length != 0)
                actor.Rig.CopyPoses(player.Underlying);

            player.FullPoseActive = 0;

            foreach (JointLayer layer in player.Layers)
            {
                if (At(layer.Curve, Seconds) is { } span)
                    layer.Apply(player, actor.Rig, span);
            }

            actor.SequenceRig.MoveHead(false);

            if (seek)
                actor.SequenceRig.ResetSprings();
        }

        RefreshPerformanceCamera();

        if (_watchCamera && shot is not null)
            ApplyCameraLens(_performanceCamera, shot.PreviewSettings ?? shot.Item, shot.Pivot);
        else if (_watchCamera)
            NativeSequence.RestoreCamera(_performanceCamera, CameraTrack is null ? _editor : null);

        if (SampleSky() is { } sky)
        {
            if (_skyBaseline is null)
            {
                _skyBaseline = _environment;
                _baselineSky = _stage.World3D.Environment.Sky;
            }

            ApplyEnvironment(sky);
        }
        else if (_skyBaseline is { } baseline)
        {
            ApplyEnvironment(baseline, _baselineSky);
            _skyBaseline = null;
            _baselineSky = null;
        }

        bool audible = Sample(Guid.Empty, SequenceChannel.Audio)?.First.Amount != 0;
        _sequenceVolume = Sample(Guid.Empty, SequenceChannel.Volume)?.Amount ?? 1;

        if (audible != _sequenceAudio)
        {
            _sequenceAudio = audible;
            SyncMusic();
        }
        else
        {
            ApplySequenceVolume();
        }

        if (_previewImage is not null)
            UpdatePreview();
    }

    private void ApplySequenceVolume()
    {
        if (_soundtrack.Playing && _music.ButtonPressed)
        {
            SetMusicEnabled(true);
            _soundtrack.VolumeLinear *= _sequenceVolume;
        }
    }

    private void SampleActor(Guid id, SequencePlayer player)
    {
        SceneEntry entry = player.Entry;
        PoserItem item = entry.Item;

        if (entry.Visual is PoserCharacter character)
        {
            PoserItem clothing = Sample(id, SequenceChannel.Clothing)?.First.Item ?? item;
            WardrobeSlot outfit = Sample(id, SequenceChannel.Outfit)?.First.Item!.Outfit ?? clothing.Outfit;
            ClothingPreviewState state = Sample(id, SequenceChannel.ClothingState)?.First.Item!.Clothing ?? clothing.Clothing;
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

        if (player.Bound != entry.Visual)
            BindSequencePlayer(player);

        double time = Sample(id, SequenceChannel.Animation) is { First.Amount: 0 } frozen ? frozen.First.Time : Seconds;
        NativeSequence.MotionSelection selected = NativeSequence.SelectMotions(player.Tracks, time, _frame >= _lastFrame && time == Seconds, player.PreviousIndex);
        SequenceClip? active = player.Resolve(selected.Body);
        SequenceClip? lips = player.Resolve(selected.Lips);
        SequenceClip? expression = player.Resolve(selected.Expression);
        SequenceClip? gaze = player.Resolve(selected.Gaze);

        if (selected.Restore >= 0 && entry.Visual is not PoserCharacter)
            player.Bindings.GetValueOrDefault(player.Clips[selected.Restore])?.Restore();

        player.PreviousIndex = selected.Body.Index;
        var actor = entry.Visual as PoserCharacter;

        if (actor is not null && player.Base.Length != 0)
            actor.Rig.RestorePoses(player.Base);

        if (active is not null)
        {
            if (player.Bodies.TryGetValue(active, out MmdBodyMotion? body))
                body.Apply(selected.Body.Time * VmdMotion.FramesPerSecond, _propsActive ? _pelvisSupport : null);
            else if (player.Bindings.TryGetValue(active, out PoserMotion.Binding? binding))
                binding.Sample(selected.Body.Time);
        }

        if (actor is null)
            return;

        PhotoFaceSettings face = item.Pose.Face;
        var manual = false;

        if (Sample(id, SequenceChannel.Face) is { } facial)
        {
            face = BlendFace(facial);
            manual = true;
        }
        else
        {
            if (lips is not null)
                face = _motions[lips].Face(selected.Lips.Time, face, PoserMotion.Channels.Lips);

            if (expression is not null)
                face = _motions[expression].Face(selected.Expression.Time, face, PoserMotion.Channels.Expression);

            if (gaze is not null)
                face = _motions[gaze].Face(selected.Gaze.Time, face, PoserMotion.Channels.Gaze);
        }

        PoserMotion? expressionMotion = expression is null ? null : _motions[expression];

        var input = new NativeSequence.FaceInput(manual, lips is not null, expressionMotion?.Blinks == true, expressionMotion?.Brows == true)
        {
            Gaze = gaze is not null
        };

        Span<NativeSequence.FaceOverride> overrides = stackalloc NativeSequence.FaceOverride[player.FaceCurves.Count];
        var count = 0;

        foreach (SequenceCurve curve in player.FaceCurves)
        {
            if (At(curve, Seconds) is not { } span)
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
            actor.Rig.CaptureJoints(captured, first, bound ? player!.LayerBase(channel) : default, settings);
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

    private sealed class SequenceCurve(SequenceKey[] keys)
    {
        internal readonly SequenceKey[] Keys = keys;
        internal readonly NativeSequence.Key[] Samples = Array.ConvertAll(keys, static key => new NativeSequence.Key(key.Time, key.Amount));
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
        internal readonly List<SequenceClip> Clips = [];
        internal readonly SceneEntry Entry = entry;

        internal readonly List<SequenceCurve> FaceCurves = [];
        internal readonly List<JointLayer> Layers = [];
        internal Transform3D[] Base = [];
        internal Node3D? Bound;
        internal NativeSequence.FaceState Face;
        internal Transform3D[]? FullPose;
        internal int FullPoseActive;
        internal SceneCurves? Optics;
        internal CharacterSkeleton.JointPose[] Poses = [];
        internal int PreviousIndex = -1;
        internal bool Replaced;
        internal NativeSequence.MotionTrack[] Tracks = [];
        internal Transform3D[] Underlying = [];
        internal SequenceClip? Previous => PreviousIndex < 0 ? null : Clips[PreviousIndex];

        internal SequenceClip? Resolve(NativeSequence.MotionSample sample) => sample.Index < 0 ? null : Clips[sample.Index];

        internal Transform3D[] LayerBase(SequenceChannel channel) => channel == SequenceChannel.Joint && FullPoseActive != 0 ? FullPose! : Underlying;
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
        private NativeSequence.JointRange[] _ranges = [];

        internal void Bind(CharacterSkeleton rig)
        {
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

            _ranges = new NativeSequence.JointRange[Math.Min(_indices.Count, rig.GetBoneCount())];
        }

        private void SetInterval(KeySpan span)
        {
            _current = span.First;
            _count = 0;
            IReadOnlyDictionary<string, Transform3D> last = span.Last.Item!.Pose.Joints;

            foreach ((string name, Transform3D from) in span.First.Item!.Pose.Joints)
            {
                int index = _indices[name];

                if (index >= 0)
                    _ranges[_count++] = new NativeSequence.JointRange(index, from, last.GetValueOrDefault(name, from));
            }
        }

        internal unsafe void Apply(SequencePlayer player, CharacterSkeleton rig, KeySpan span)
        {
            if (!ReferenceEquals(_current, span.First))
                SetInterval(span);

            fixed (NativeSequence.JointRange* ranges = _ranges)
            {
                fixed (Transform3D* basis = player.Underlying, full = player.FullPose)
                {
                    fixed (CharacterSkeleton.JointPose* output = player.Poses)
                    {
                        var target = new NativeSequence.LayerTarget
                        {
                            Rig = rig.Handle,
                            FullPose = full,
                            Count = player.Underlying.Length,
                            IsPose = Channel == SequenceChannel.Pose ? 1 : 0,
                            FullPoseActive = player.FullPoseActive
                        };

                        var layer = new NativeSequence.Layer
                        {
                            Ranges = ranges,
                            Basis = basis,
                            Output = output,
                            Count = _count,
                            Weight = span.Weight,
                            Influence = span.Amount,
                            AddFrom = span.First.Blend == JointBlend.Additive ? 1 : 0,
                            AddTo = span.Last.Blend == JointBlend.Additive ? 1 : 0
                        };

                        player.FullPoseActive = NativeSequence.Runtime->ApplyLayer(target, ref layer);

                        if (player.FullPoseActive < 0)
                            throw new InvalidOperationException("The bound sequence rig changed during playback.");
                    }
                }
            }
        }
    }
}