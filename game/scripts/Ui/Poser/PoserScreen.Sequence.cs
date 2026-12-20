using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly Dictionary<string, VmdMotion> _bodySources = [];
    private readonly Dictionary<SequenceClip, PoserMotion> _motions = [];
    private readonly Dictionary<SequenceTrack, SequenceKey[]> _curves = [];
    private readonly Dictionary<Guid, SequencePlayer> _players = [];
    private NativeSequence.Placement[] _placements = [];
    private bool _hasCuts;
    private readonly SequenceKey[]?[] _skyCurves = new SequenceKey[(int)SequenceChannel.MoonStrength + 1][];
    private double _firstSkyKey = double.PositiveInfinity;
    private PoserEnvironment? _skyBaseline;
    private Sky? _baselineSky;
    private readonly Dictionary<SkySource, Sky?> _sequenceSkies = [];

    private readonly record struct SkySource(PoserSkyKind Kind, string Panorama, PoserCubeSources? Faces)
    {
        internal SkySource(PoserEnvironment settings) : this(settings.Sky, settings.PanoramaSource, settings.CubeSources)
        {
        }
    }

    private bool _sequenceAudio = true;
    private float _sequenceVolume = 1;

    private sealed class SequencePlayer(SceneEntry entry)
    {
        internal readonly SceneEntry Entry = entry;
        internal readonly List<SequenceClip> Clips = [];
        internal readonly List<JointLayer> Layers = [];
        internal readonly Dictionary<SequenceClip, PoserMotion.Binding> Bindings = [];
        internal readonly Dictionary<SequenceClip, MmdBodyMotion> Bodies = [];
        internal Node3D? Bound;
        internal SequenceClip? Previous;
        internal Transform3D[] Base = [];
        internal Transform3D[] Underlying = [];
        internal Transform3D[]? FullPose;
        internal bool FullPoseActive;

        internal Transform3D LayerBase(SequenceChannel channel, int index)
        {
            return channel == SequenceChannel.Joint && FullPoseActive ? FullPose![index] : Underlying[index];
        }

        internal bool FaceActive;
        internal CharacterSkeleton.JointPose[] Poses = [];
        internal bool Replaced;
    }

    private readonly record struct KeySpan(SequenceKey First, SequenceKey Last, float Weight)
    {
        internal float Amount => Mathf.Lerp(First.Amount, Last.Amount, Weight);
    }

    private static KeySpan? At(SequenceKey[]? keys, double seconds)
    {
        if (keys is null || keys[0].Time > seconds + PoserSequence.TimeTolerance)
            return null;

        int low = 0;
        int high = keys.Length;

        while (low + 1 < high)
        {
            int mid = (low + high) / 2;

            if (keys[mid].Time <= seconds + PoserSequence.TimeTolerance)
                low = mid;
            else
                high = mid;
        }

        SequenceKey first = keys[low];

        return high == keys.Length ? new KeySpan(first, first, 0) : new KeySpan(first, keys[high], (float)(Math.Max(0, seconds - first.Time) / (keys[high].Time - first.Time)));
    }

    private KeySpan? Sample(Guid id, SequenceChannel channel)
    {
        return At(_curves.GetValueOrDefault(new SequenceTrack(id, channel)), Seconds);
    }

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
            if (!Sequence.Clips.Any(clip => clip.Source == path))
                _bodySources.Remove(path);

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

        Array.Clear(_skyCurves);
        _firstSkyKey = double.PositiveInfinity;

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

        foreach (var group in Sequence.Keys.GroupBy(static key => key.Track))
        {
            if (group.Key.Channel.IsSky())
            {
                SequenceKey[] sky = group.ToArray();
                _skyCurves[(int)group.Key.Channel] = sky;
                _firstSkyKey = Math.Min(_firstSkyKey, sky[0].Time);

                continue;
            }

            _curves.Add(group.Key, group.ToArray());
            _hasCuts |= group.Key.Channel == SequenceChannel.Cut && Sequence.Roles[group.Key.Role].Target != Guid.Empty;
        }
    }

    private readonly record struct MotionSource(string Source, int Take);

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
                if (clip.Role == id || clip.Partner == id)
                    player.Clips.Add(clip);

            foreach ((SequenceTrack track, SequenceKey[] keys) in _curves)
                if (track.Role == id && track.Channel is SequenceChannel.Pose or SequenceChannel.Joint)
                    player.Layers.Add(new JointLayer(keys));

            player.Layers.Sort(static (a, b) => a.Channel.CompareTo(b.Channel));
        }

        _placements = new NativeSequence.Placement[_players.Count];
    }

    private void BindSequencePlayer(SequencePlayer player)
    {
        SceneEntry entry = player.Entry;
        player.Bindings.Clear();
        player.Bodies.Clear();
        player.Previous = null;
        player.Bound = entry.Visual;

        if (entry.Visual is null)
            return;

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

        foreach (SequenceClip clip in player.Clips)
        {
            try
            {
                if (clip.Kind == SequenceSource.Vmd && entry.Visual is PoserCharacter character && _bodySources.TryGetValue(clip.Source, out VmdMotion? body))
                    player.Bodies[clip] = BindBody(character.SequenceRig, new MmdTrackLookup(body));
                else if (_motions.TryGetValue(clip, out PoserMotion? motion))
                    player.Bindings[clip] = motion.Bind(entry.Visual);
            }
            catch (InvalidDataException error)
            {
                Notice($"{entry.Item.Name} — {error.Message}");
            }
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

                if (_propsActive && collision != (entry.PropBody is not null))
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

        SceneEntry? shot = null;
        double cutTime = -1;

        foreach ((Guid id, SequencePlayer player) in _players)
        {
            SceneEntry entry = player.Entry;
            PoserItem item = entry.Item;

            if (item.Kind is PoserItemKind.Light or PoserItemKind.Camera)
            {
                SampleOptics(id, entry);

                if (Sample(id, SequenceChannel.Cut) is { } cut && cut.First.Time > cutTime)
                {
                    cutTime = cut.First.Time;
                    shot = entry;
                }
            }

            if (item.Kind == PoserItemKind.Character)
                SampleActor(id, player);
        }

        foreach (SequenceClip clip in Sequence.Clips)
            if (clip.Kind == SequenceSource.Encounter && clip.Contains(Seconds, _frame >= _lastFrame))
                SampleEncounter(clip, clip.SampleTime(Seconds));

        foreach (SequencePlayer player in _players.Values)
        {
            if (player.Entry.Visual is not PoserCharacter actor)
                continue;

            if (player.Underlying.Length != 0)
                actor.Rig.CopyPoses(player.Underlying);

            player.FullPoseActive = false;

            foreach (JointLayer layer in player.Layers)
            {
                if (At(layer.Keys, Seconds) is not { } span || span.Amount == 0)
                    continue;

                layer.Apply(player, actor.Rig, span);

                if (layer.Channel == SequenceChannel.Pose)
                {
                    actor.Rig.CopyPoses(player.FullPose!);
                    player.FullPoseActive = true;
                }
            }

            actor.SequenceRig.MoveHead(false);

            if (seek)
                actor.SequenceRig.ResetSprings();
        }

        RefreshPerformanceCamera();

        if (_watchCamera && shot is not null)
        {
            _performanceCamera.GlobalTransform = shot.Pivot.GlobalTransform.Orthonormalized();
            ApplyCameraLens(_performanceCamera, shot.PreviewSettings ?? shot.Item);
        }
        else if (_watchCamera)
        {
            _performanceCamera.Attributes = null;

            if (CameraTrack is null)
            {
                _performanceCamera.GlobalTransform = _editor.GlobalTransform;
                _performanceCamera.Projection = _editor.Projection;
                _performanceCamera.Fov = _editor.Fov;
            }
        }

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
            var outfit = Sample(id, SequenceChannel.Outfit)?.First.Item!.Outfit ?? clothing.Outfit;
            var state = Sample(id, SequenceChannel.ClothingState)?.First.Item!.Clothing ?? clothing.Clothing;
            PoserItem previous = entry.PreviewSettings ?? item;

            if (outfit != previous.Outfit || state != previous.Clothing)
            {
                PoserItem costume = item with { Outfit = outfit, Clothing = state };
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
        SequenceClip? active = null;
        SequenceClip? lips = null;
        SequenceClip? expression = null;
        SequenceClip? gaze = null;

        foreach (SequenceClip clip in player.Clips)
        {
            if (!clip.Contains(time, _frame >= _lastFrame && time == Seconds))
                continue;

            if (clip.Kind == SequenceSource.Gltf && !player.Bindings.ContainsKey(clip))
                continue;

            if ((clip.Channels & MotionChannels.Body) != 0 && (active is null || clip.Start >= active.Start))
                active = clip;

            if (!_motions.TryGetValue(clip, out PoserMotion? motion) || !motion.Vrma)
                continue;

            if (motion.Lips && (clip.Channels & MotionChannels.Lips) != 0 && (lips is null || clip.Start >= lips.Start))
                lips = clip;

            if (motion.Expression && (clip.Channels & MotionChannels.Expression) != 0 && (expression is null || clip.Start >= expression.Start))
                expression = clip;

            if (motion.Gaze && (clip.Channels & MotionChannels.Gaze) != 0 && (gaze is null || clip.Start >= gaze.Start))
                gaze = clip;
        }

        if (active != player.Previous && player.Previous is { } previousClip && entry.Visual is not PoserCharacter)
            player.Bindings.GetValueOrDefault(previousClip)?.Restore();

        player.Previous = active;
        PoserCharacter? actor = entry.Visual as PoserCharacter;

        if (actor is not null && player.Base.Length != 0)
            actor.Rig.RestorePoses(player.Base);

        if (active is not null)
        {
            float local = active.SampleTime(time);

            if (player.Bodies.TryGetValue(active, out MmdBodyMotion? body))
                body.Apply(local * VmdMotion.FramesPerSecond, _propsActive ? _pelvisSupport : null);
            else if (player.Bindings.TryGetValue(active, out PoserMotion.Binding? binding))
                binding.Sample(local);
        }

        if (actor is null)
            return;

        PhotoFaceSettings face = item.Pose.Face;
        bool manual = false;

        if (Sample(id, SequenceChannel.Face) is { } facial)
        {
            face = BlendFace(facial);
            manual = true;
        }
        else
        {
            if (lips is not null)
                face = _motions[lips].Face(lips.SampleTime(time), face, PoserMotion.Channels.Lips);

            if (expression is not null)
                face = _motions[expression].Face(expression.SampleTime(time), face, PoserMotion.Channels.Expression);

            if (gaze is not null)
                face = _motions[gaze].Face(gaze.SampleTime(time), face, PoserMotion.Channels.Gaze);
        }

        bool overrideLips = manual || lips is not null;
        PoserMotion? expressionMotion = expression is null ? null : _motions[expression];
        bool overrideEyes = manual || expressionMotion?.Blinks == true;
        bool overrideBrows = manual || expressionMotion?.Brows == true;
        bool overrideGaze = manual || gaze is not null;

        if (Sample(id, SequenceChannel.Eyes) is { } eyes)
        {
            PhotoFaceSettings keyed = BlendFace(eyes);
            face = face with { LeftEye = keyed.LeftEye, RightEye = keyed.RightEye, Expression = face.Expression with { Eyes = keyed.Expression.Eyes } };
            overrideEyes = true;
        }

        if (Sample(id, SequenceChannel.Lips) is { } mouth)
        {
            PhotoFaceSettings keyed = BlendFace(mouth);
            face = face with { Mouth = keyed.Mouth, Tongue = keyed.Tongue, Expression = face.Expression with { Mouth = keyed.Expression.Mouth, PhotoTongueSample = keyed.Expression.PhotoTongueSample } };
            overrideLips = true;
        }

        if (Sample(id, SequenceChannel.Gaze) is { } look)
        {
            face = face with { Expression = face.Expression with { PhotoGazeDegrees = BlendFace(look).Expression.PhotoGazeDegrees } };
            overrideGaze = true;
        }

        if (Sample(id, SequenceChannel.MouthExpression) is { } lipsKey)
        {
            PhotoFaceSettings keyed = BlendFace(lipsKey);
            face = face with { Mouth = keyed.Mouth, Expression = face.Expression with { Mouth = keyed.Expression.Mouth } };
            overrideLips = true;
        }

        if (Sample(id, SequenceChannel.EyeExpression) is { } eyeKey)
        {
            face = face with { Expression = face.Expression with { Eyes = eyeKey.First.Item!.Pose.Face.Expression.Eyes } };
            overrideEyes = true;
        }

        if (Sample(id, SequenceChannel.Brow) is { } browKey)
        {
            face = face with { Expression = face.Expression with { Brow = browKey.First.Item!.Pose.Face.Expression.Brow } };
            overrideBrows = true;
        }

        KeySpan? left = Sample(id, SequenceChannel.LeftEye);
        KeySpan? right = Sample(id, SequenceChannel.RightEye);

        if (left is { } leftKey)
            face = face with { LeftEye = Mathf.Lerp(leftKey.First.Item!.Pose.Face.LeftEye, leftKey.Last.Item!.Pose.Face.LeftEye, leftKey.Weight) };

        if (right is { } rightKey)
            face = face with { RightEye = Mathf.Lerp(rightKey.First.Item!.Pose.Face.RightEye, rightKey.Last.Item!.Pose.Face.RightEye, rightKey.Weight) };

        if (Sample(id, SequenceChannel.HorizontalGaze) is { } yaw)
        {
            face = face with { Expression = face.Expression with { PhotoGazeDegrees = face.Expression.PhotoGazeDegrees with { X = BlendFace(yaw).Expression.PhotoGazeDegrees.X } } };
            overrideGaze = true;
        }

        if (Sample(id, SequenceChannel.VerticalGaze) is { } pitch)
        {
            face = face with { Expression = face.Expression with { PhotoGazeDegrees = face.Expression.PhotoGazeDegrees with { Y = BlendFace(pitch).Expression.PhotoGazeDegrees.Y } } };
            overrideGaze = true;
        }

        KeySpan? blushKey = Sample(id, SequenceChannel.Blush);
        KeySpan? linesKey = Sample(id, SequenceChannel.BlushLines);
        bool effects = false;

        if (blushKey is { } blush)
        {
            face = face with { Expression = face.Expression with { Blush = BlendFace(blush).Expression.Blush } };
            effects = true;
        }

        if (linesKey is { } lines)
        {
            face = face with { Expression = face.Expression with { BlushLines = BlendFace(lines).Expression.BlushLines } };
            effects = true;
        }

        KeySpan? tears = Sample(id, SequenceChannel.Tears);
        KeySpan? shimmer = Sample(id, SequenceChannel.Shimmer);

        if (tears.HasValue || shimmer.HasValue)
        {
            int tearMode = tears?.First.Item!.Pose.Face.Expression.TearMode ?? face.Expression.TearMode;
            int shimmerMode = shimmer?.First.Item!.Pose.Face.Expression.TearMode ?? face.Expression.TearMode;
            int combined = (tearMode & (int)CharacterFaceEffects.TearMode.Tears) | (shimmerMode & (int)CharacterFaceEffects.TearMode.Shimmer);
            face = face with { Expression = face.Expression with { TearMode = combined } };
            effects = true;
        }

        var channels = new CharacterFaceAnimation.SequenceChannels(overrideEyes || left.HasValue, overrideEyes || right.HasValue, overrideLips, overrideBrows);
        bool animateFace = channels != default || overrideGaze || effects;

        if (animateFace || player.FaceActive)
        {
            if (_performers.TryGetValue(item.Id, out Performer? performer) && performer.Face is { } motionFace)
            {
                var keyed = new MmdFaceMotion.Overrides(overrideGaze, manual || blushKey.HasValue, manual || linesKey.HasValue, manual || tears.HasValue);
                motionFace.ApplySequence(face, channels, keyed);
            }
            else
            {
                actor.ApplySequenceFace(face);
            }

            actor.SequenceRig.Controller?.SampleShimmer(CharacterFaceEffects.HighlightShimmer(face.Expression.TearMode), Seconds);
        }

        player.FaceActive = animateFace;
    }

    private sealed class JointLayer(SequenceKey[] keys)
    {
        internal readonly SequenceKey[] Keys = keys;
        internal readonly SequenceChannel Channel = keys[0].Track.Channel;
        private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);
        private SequenceKey? _current;
        private NativeSequence.JointRange[] _ranges = [];
        private int _count;

        internal void Bind(CharacterSkeleton rig)
        {
            _current = null;
            _indices.Clear();

            foreach (SequenceKey key in Keys)
                foreach (string name in key.Item!.Pose.Joints.Keys)
                    if (!_indices.ContainsKey(name))
                        _indices.Add(name, rig.FindBone(name));

            _ranges = new NativeSequence.JointRange[Math.Min(_indices.Count, rig.GetBoneCount())];
        }

        private void SetInterval(KeySpan span)
        {
            _current = span.First;
            _count = 0;
            var last = span.Last.Item!.Pose.Joints;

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
            fixed (Transform3D* basis = Channel == SequenceChannel.Joint && player.FullPoseActive ? player.FullPose! : player.Underlying)
            fixed (CharacterSkeleton.JointPose* output = player.Poses)
            {
                NativeSequence.Runtime->Blend(new NativeSequence.Layer
                {
                    Ranges = ranges,
                    Basis = basis,
                    Output = output,
                    Count = _count,
                    Weight = span.Weight,
                    Influence = span.Amount,
                    AddFrom = span.First.Blend == JointBlend.Additive ? 1 : 0,
                    AddTo = span.Last.Blend == JointBlend.Additive ? 1 : 0
                });
            }

            rig.SetBonePoses(player.Poses.AsSpan(0, _count));
        }
    }

    private void CaptureKey(SceneEntry? entry, SequenceChannel channel, float influence, JointBlend blend)
    {
        PoserItem? item = entry?.Item;
        Guid role = item is null ? Guid.Empty : SequenceRoleId(item);
        string joint = "";

        if (channel is SequenceChannel.Pose or SequenceChannel.Joint)
        {
            if (entry?.Visual is not PoserCharacter actor)
            {
                Notice("Relink the character before keying a pose.");

                return;
            }

            SequencePlayer? player = _players.GetValueOrDefault(role);
            int first = 0;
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

            var poses = new Dictionary<string, Transform3D>(count, StringComparer.Ordinal);

            for (int i = first; i < first + count; i++)
            {
                string name = actor.Rig.GetBoneName(i);

                Transform3D local = actor.Rig.GetBonePose(i);
                if (blend == JointBlend.Additive)
                {
                    Transform3D basis = player?.Bound == actor ? player.LayerBase(channel, i) : actor.MotionRig is null ? actor.Rig.GetBoneRest(i) : local;

                    if (_jointDraft is { } draft && draft.Actor == actor && draft.Index == i && player?.Bound != actor)
                        basis = draft.Initial;

                    local = basis.AffineInverse() * local;
                }

                poses[name] = local;
            }

            item = item! with { Pose = item.Pose with { Joints = poses } };
        }
        else if (item is { Kind: PoserItemKind.Character })
        {
            item = item with { Pose = new PoserPose { Face = item.Pose.Face } };
        }

        PoserEnvironment? sky = channel switch
        {
            SequenceChannel.Backdrop or SequenceChannel.Sky => _environment,
            _ when channel.IsSky() => _environment with { Sky = PoserSkyKind.Solid, PanoramaSource = "", CubeSources = null },
            _ => null
        };
        var key = new SequenceKey(new SequenceTrack(role, channel, joint), Seconds) { Item = item, Amount = influence, Blend = blend, Sky = sky };
        PoserSequence sequence = item is null ? Sequence : WithTarget(Sequence, role, item);

        if (_performance is null)
            sequence = sequence with { Duration = DefaultDuration };

        _jointDraft = null;
        EditSequence(sequence.Put(key));

        if (entry?.Player is null && channel is SequenceChannel.Joint or SequenceChannel.Pose)
            SeekPerformance(_frame);
    }
}