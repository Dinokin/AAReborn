using System.Buffers;
using System.Collections.Immutable;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Mmd;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed class Performer(PoserInstance entry, PoserPerformerTracks tracks)
{
    private static readonly string[] CameraSightlineBones = ["a01_J_Neck_03", "a01_J_Spin_020", "a01_J_ArmL_01", "a01_J_ArmR_01", "a01_J_Hip_010", "a01_J_LegL_01", "a01_J_LegR_01"];

    internal readonly PoserInstance Entry = entry;
    internal readonly PoserPerformerTracks Tracks = tracks;
    internal PoserCharacter? Actor;
    internal float AvatarTime;
    internal MotionBinding[] Bindings = [];
    internal PoserMotion.Binding? BlendSource;
    internal NativeSequence.Performer CameraBinding;
    internal MotionBinding? Current;
    internal MotionBinding? Endpoint;
    internal Vector3? FocusOffset;
    internal Vector3? FocusReferencePosition;
    internal bool NeedsRebind;
    internal NativeSequence.ObjectJoint[] Objects = [];
    internal bool Placed;
    internal NativeSequence.JointPose[] Previous = [];
    private double? _faceDuration;
    private Transform3D[] _stillLocals = [];
    internal MmdFaceMotion? Face => Current?.Face;
    internal bool AnimatedGaze { get; set; }
    internal bool Eligible => Tracks.Active && Tracks.HasTracks && Entry.Pivot.IsVisibleInTree();
    internal bool DrivesBody => (Tracks.Channels & MotionChannels.Body) != 0 && !Tracks.Clips.IsEmpty;

    internal unsafe void BindCamera(CharacterSkeleton rig)
    {
        var binding = new NativeSequence.Performer
        {
            Rig = rig.Handle,
            Node = rig.GetInstanceId(),
            Pivot = Entry.PivotId
        };

        for (var index = 0; index < NativeSequence.Performer.SightlineCount; index++)
            binding.Bones[index] = rig.FindBone(CameraSightlineBones[index]);

        CameraBinding = binding;
    }

    internal double PrepareFace(PoserMotionSources sources, PoserCharacter actor)
    {
        foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
        {
            string path = Tracks.Source(layer);

            if (path.Length != 0 && sources.SyncTrack(Entry.Item.Id, layer, path) == null)
                NeedsRebind = true;
        }

        return _faceDuration ??= Tracks.Active ? sources.FaceDuration(actor, Entry.Item, Tracks) : 0;
    }

    internal void Bind(PoserMotionSources sources, Action<string> notice)
    {
        if (Bindings.Length != 0 || !Tracks.Active || !Tracks.HasTracks || Entry.Visual is null)
            return;

        Actor = Entry.Visual as PoserCharacter;
        Entry.Player = this;
        Actor?.ClearFaceSample();

        if (Actor is not null && DrivesBody)
        {
            _stillLocals = new Transform3D[Actor.Rig.GetBoneCount()];
            Actor.Rig.CopyPoses(_stillLocals);
        }

        Bindings = new MotionBinding[Tracks.Clips.Length + 1];
        var builder = new MotionBinding.Builder(sources, this);

        for (var index = 0; index < Bindings.Length; index++)
        {
            SequenceClip? clip = index == 0 ? null : Tracks.Clips[index - 1];
            var binding = new MotionBinding();
            Bindings[index] = binding;

            try
            {
                builder.Bind(binding, clip);
            }
            catch (Exception error) when (PoserAssetSource.IsFileError(error))
            {
                NeedsRebind = true;
                notice(error.Message);
            }
        }

        Objects = builder.Objects;
    }

    internal PhotoFaceSettings PausedFace()
    {
        PhotoFaceSettings face = Entry.Item.Pose.Face;

        if (Current?.EncounterFace is { } encounter)
            face = encounter.InspectorFace(face);
        else if (Current?.Model is { Vrma: true } avatar)
            face = avatar.Face(AvatarTime, face, (PoserMotion.Channels)((int)Tracks.Channels >> 1));

        return Face?.InspectorFace(face) ?? face;
    }

    internal PoserFaceSample? CaptureFace()
    {
        if (Face is null && Current?.EncounterFace is null)
            return null;

        return new PoserFaceSample
        {
            Blend = Face is { UsesPalette: true } motion ? motion.CaptureBlend() : null,
            Position = Current?.EncounterFace?.Capture(),
            Joints = PoserFaceSample.CaptureJoints(Actor!.SequenceRig, AnimatedGaze)
        };
    }

    internal void CaptureJoints()
    {
        if (Actor is not { BodyDriven: true } actor)
            return;

        CharacterSkeleton.JointPose[] rented = ArrayPool<CharacterSkeleton.JointPose>.Shared.Rent(_stillLocals.Length);

        try
        {
            actor.CaptureJoints(_stillLocals, rented.AsSpan(0, _stillLocals.Length), Entry.Item.Pose);
        }
        finally
        {
            ArrayPool<CharacterSkeleton.JointPose>.Shared.Return(rented);
        }
    }

    internal void Release(bool restore)
    {
        Entry.Player = null;

        if (restore && Bindings.Length != 0)
        {
            Entry.Pivot.Transform = Entry.Item.LocalTransform;

            if (Actor is { } actor && Entry.Visual == actor)
            {
                Current?.EncounterFace?.Release(actor);
                Face?.Release();
                actor.RestorePose(Entry.Item.Pose);
            }
            else if (Actor is null)
            {
                BlendSource?.Restore();
                Current?.Binding?.Restore();
                Entry.Parts?.RestoreJoints(Entry.Item.PropJoints);
            }
        }

        _stillLocals = [];
        Actor = null;
        Current = null;
        AnimatedGaze = false;
        Endpoint = null;
        BlendSource = null;
        Placed = false;
        Bindings = [];
        Objects = [];
    }
}

internal sealed class PoserPlayback
{
    internal readonly Dictionary<Guid, Performer> Performers = [];
    internal readonly PoserMotionSources Sources = new();
    private readonly Dictionary<Guid, PoserInstance> _primaries = [];
    internal ulong SupportId;
    private double _frame;
    private ulong[] _propBindings = [];
    private bool _running;
    internal PlaylistSchedule? Schedule { get; private set; }
    internal double Duration { get; private set; }

    internal bool OpenEnded
    {
        get
        {
            foreach (Performer player in Performers.Values)
            {
                if (!player.Tracks.Active || !player.DrivesBody || player.Tracks.EndBehavior == PlaylistEnd.Restore || player.Entry.Visual is not PoserCharacter)
                    continue;

                if (player.Bindings.Length == 0 ? player.Tracks.Clips[^1].Kind == SequenceSource.Encounter : player.Bindings[^1].Position != null)
                    return true;
            }

            return false;
        }
    }

    internal void Prepare<T>(PoserPerformance? next, PlaylistSchedule? schedule, Dictionary<Guid, T> entries, Action<string> notice) where T : PoserInstance
    {
        Schedule = schedule;
        _primaries.Clear();

        foreach ((Guid id, Performer player) in Performers)
        {
            bool present = entries.GetValueOrDefault(id) == player.Entry;

            if (present && !player.NeedsRebind && ReferenceEquals(player.Tracks, next?.Performers.GetValueOrDefault(id)) && !Sources.Replaced(player.Tracks))
                continue;

            player.Release(present);
            Performers.Remove(id);
        }

        Duration = Math.Max(schedule?.Duration ?? 0, next?.AudioTiming?.End ?? Sources.SoundLength);
        Duration = Math.Max(Duration, next?.CameraTiming?.End ?? (Sources.Camera?.LastFrame ?? 0) / (double)VmdMotion.FramesPerSecond);

        if (next != null)
            foreach ((Guid id, PoserPerformerTracks tracks) in next.Performers)
            {
                if (!entries.TryGetValue(id, out T? entry))
                    continue;

                if (!Performers.TryGetValue(id, out Performer? player))
                {
                    player = new Performer(entry, tracks);
                    Performers.Add(id, player);

                    if (entry.Visual is PoserCharacter actor)
                        player.BindCamera(actor.Rig);
                }

                if (entry.Visual is PoserCharacter character)
                {
                    player.FocusOffset = next.CameraFocusOffset(tracks);
                    player.FocusReferencePosition = tracks.FocusReferencePosition;

                    if (tracks.HasFaceFiles)
                        Duration = Math.Max(Duration, player.PrepareFace(Sources, character));
                }

                foreach (SequenceClip clip in tracks.Clips)
                {
                    if (clip.Link != Guid.Empty && !clip.Secondary)
                        _primaries.Add(clip.Link, entry);

                    try
                    {
                        player.NeedsRebind |= !Sources.Prepare(clip);
                    }
                    catch (Exception error) when (PoserAssetSource.IsFileError(error))
                    {
                        player.NeedsRebind = true;
                        notice(error.Message);
                    }
                }
            }

        Sources.ReleaseUnused();

        if (_propBindings.Length < Performers.Count)
            _propBindings = new ulong[Performers.Count];
    }

    internal void SetPhysics(bool running)
    {
        _running = running;

        foreach (Performer player in Performers.Values)
        {
            if (player.Actor is { } actor)
            {
                actor.SequenceRig.Physics.Secondary.Runtime?.Hold(false);
                actor.SetPlaybackPhysics(running && actor.BodyDriven && player.Eligible);
            }
        }
    }

    internal static unsafe float SourceFrame(AssignmentTiming? timing, double frame)
    {
        if (timing is null)
            return (float)frame;

        return NativeSequence.Runtime->SourceFrame(timing.Timing, frame / VmdMotion.FramesPerSecond);
    }

    internal void Sample(double frame, bool finished, bool reset)
    {
        if (Schedule is null)
            return;

        _frame = frame;
        double seconds = frame / VmdMotion.FramesPerSecond;
        var count = 0;

        foreach ((Guid id, Performer player) in Performers)
        {
            if (player.Bindings.Length == 0 || player.Actor is not null)
                continue;

            SamplePlayer(player, Schedule.At(id, seconds, finished), reset);

            if (player.Entry.Deformation is { } deformation)
                _propBindings[count++] = deformation.Binding;
        }

        if (count > 0)
            NativeSequence.UpdateProps(_propBindings.AsSpan(0, count));

        foreach ((Guid id, Performer player) in Performers)
        {
            if (player.Actor is not null)
                SamplePlayer(player, Schedule.At(id, seconds, finished), reset);
        }
    }

    internal void Resample(Performer player, bool finished)
    {
        SamplePlayer(player, Schedule!.At(player.Entry.Item.Id, _frame / VmdMotion.FramesPerSecond, finished), true);
    }

    private void SamplePlayer(Performer player, PlaylistSchedule.Sample sample, bool reset)
    {
        MotionBinding current = player.Bindings[sample.Index + 1];
        SequenceClip? clip = sample.Index < 0 ? null : player.Tracks.Clips[sample.Index];
        bool changed = current != player.Current;
        PoserCharacter? actor = player.Actor;

        if (player.BlendSource is not null)
        {
            player.BlendSource.Restore();
            player.BlendSource = null;
        }

        if (changed)
        {
            if (actor == null)
            {
                player.Current?.Binding?.Restore();
            }
            else if (player.Face is { UsesPalette: true } previousFace && current.Face is { UsesPalette: true })
            {
                previousFace.Release(false);
            }
            else
            {
                player.Face?.Release();

                if (current.EncounterFace is null)
                {
                    player.Current?.EncounterFace?.Release(actor);
                    actor.ApplySequenceFace(player.Entry.Item.Pose.Face);
                }

                if (player.Current?.EncounterFace is null)
                    actor.SequenceRig.Controller?.ApplyEditorGaze();
            }

            player.Current = current;
        }

        double time = clip == null ? 0 : clip.In + sample.Elapsed * clip.Speed;

        if (actor is not null && actor.BodyDriven != current.HasBody)
        {
            actor.BodyDriven = current.HasBody;
            actor.SetPlaybackPhysics(_running && actor.BodyDriven && player.Eligible);
        }

        if (player.DrivesBody)
        {
            double blend = sample.Previous < 0 ? 0 : Math.Min(clip!.Blend, clip.Length);
            bool blending = sample.Elapsed < blend;
            bool restart = changed || reset || blending || player.Endpoint != null;

            if (blending)
            {
                SequenceClip previous = player.Tracks.Clips[sample.Previous];
                MotionBinding outgoing = player.Bindings[sample.Previous + 1];

                if (player.Endpoint != outgoing)
                {
                    if (actor == null)
                        current.Binding?.Restore();
                    else
                        PrepareBody(player, outgoing);

                    double end = outgoing.Position == null ? previous.Out : previous.In + sample.PreviousElapsed * previous.Speed;
                    SampleBody(outgoing, end, true);
                    SaveEndpoint(player);
                    player.Endpoint = outgoing;

                    if (actor == null)
                        outgoing.Binding?.Restore();
                }

                if (actor == null)
                    player.BlendSource = outgoing.Binding;
            }
            else
            {
                // The first unblended frame must replace every joint left by the outgoing clip.
                player.Endpoint = null;
            }

            if (actor != null && restart)
                PrepareBody(player, current);

            SampleBody(current, time, restart);
            bool paired = sample.Paired && clip!.Secondary;
            bool moving = blending && (paired || (sample.PreviousPaired && player.Tracks.Clips[sample.Previous].Secondary));

            if (blending)
            {
                float weight = Mathf.SmoothStep(0, 1, (float)(sample.Elapsed / blend));
                NativeSequence.Transition(actor?.Rig.Handle ?? 0, player.Objects, player.Previous, weight);

                if (moving)
                {
                    Transform3D origin = Placement(player, player.Tracks.Clips[sample.Previous], sample.PreviousPaired);
                    player.Entry.Pivot.Transform = origin.InterpolateWith(Placement(player, clip, sample.Paired), weight);
                }
            }

            if (!moving && (paired || player.Placed))
                player.Entry.Pivot.Transform = Placement(player, clip, sample.Paired);

            player.Placed = moving || paired;
            actor?.SequenceRig.MoveHead(restart);
        }

        if (actor == null)
            return;

        current.EncounterFace?.Apply(actor, current.Clock!.Face, changed);
        player.AnimatedGaze = false;

        if (current.Face != null)
        {
            var frames = new MmdFaceMotion.Frames(Frame(PerformanceTrack.Lips), Frame(PerformanceTrack.Expression), Frame(PerformanceTrack.Gaze));
            player.AnimatedGaze = frames.Gaze >= 0 && current.Face.HasEyeMotion && (player.Tracks.Channels & MotionChannels.Gaze) != 0;
            current.Face.Apply(frames, reset || changed);
        }
        else if (current.Model is { Vrma: true } avatar)
        {
            var channels = (PoserMotion.Channels)((int)player.Tracks.Channels >> 1);
            player.AnimatedGaze = avatar.Gaze && (player.Tracks.Channels & MotionChannels.Gaze) != 0;
            player.AvatarTime = (float)time;
            actor.ApplySequenceFace(avatar.Face(player.AvatarTime, player.Entry.Item.Pose.Face, channels));
        }

        if (current.EncounterFace is null && CharacterFaceEffects.HighlightShimmer(player.Entry.Item.Pose.Face.Expression.TearMode))
            actor.SequenceRig.Controller?.SampleShimmer(true, _frame / VmdMotion.FramesPerSecond);

        if (reset && actor.BodyDriven)
        {
            actor.SequenceRig.ResetSprings();
            actor.SequenceRig.Physics.Cloth?.Refit();
        }

        float Frame(PerformanceTrack track) => (current.Continuous & MotionBinding.Channel(track)) == 0 ? (float)time * VmdMotion.FramesPerSecond : SourceFrame(player.Tracks.Timing(track), _frame);
    }

    private Transform3D Placement(Performer player, SequenceClip? clip, bool paired)
    {
        if (paired && clip is { Secondary: true } && _primaries.TryGetValue(clip.Link, out PoserInstance? primary))
        {
            Transform3D origin = primary.Item.LocalTransform;

            if (primary.Pivot.GetParent() is Node3D parent)
                origin = parent.GlobalTransform * origin;

            return player.Entry.Pivot.GetParent() is Node3D container ? container.GlobalTransform.AffineInverse() * origin : origin;
        }

        return player.Entry.Item.LocalTransform;
    }

    private static void PrepareBody(Performer player, MotionBinding binding)
    {
        if (binding.HasBody)
            player.Actor!.Rig.ResetBonePoses();
        else
            player.Actor!.ApplyStillBody(player.Entry.Item.Pose);
    }

    private void SampleBody(MotionBinding binding, double seconds, bool reset)
    {
        binding.Binding?.Sample((float)seconds);
        binding.Body?.Apply((float)seconds * VmdMotion.FramesPerSecond, SupportId, reset: reset);

        binding.Position?.Sample(seconds, binding.Clock!);
    }

    private static void SaveEndpoint(Performer player)
    {
        int count = player.Actor?.Rig.GetBoneCount() ?? player.Objects.Length;

        if (player.Previous.Length != count)
            player.Previous = new NativeSequence.JointPose[count];

        NativeSequence.Transition(player.Actor?.Rig.Handle ?? 0, player.Objects, player.Previous);
    }

    internal static PoserPerformance CaptureCameraFocusReferences<T>(PoserPerformance performance, Dictionary<Guid, T> entries) where T : PoserInstance
    {
        if (performance.CameraMotion.Length == 0)
            return performance;

        ImmutableDictionary<Guid, PoserPerformerTracks> performers = performance.Performers;

        foreach ((Guid actor, PoserPerformerTracks tracks) in performance.Performers)
        {
            if (tracks.FocusReferencePosition is null && entries[actor] is { Visual: PoserCharacter } entry)
                performers = performers.SetItem(actor, tracks with
                {
                    FocusReferencePosition = entry.Pivot.GlobalPosition
                });
        }

        return performers == performance.Performers
            ? performance
            : performance with
            {
                Performers = performers
            };
    }

    internal PoserPerformance ResolveBodyMotions<T>(PoserPerformance performance, Dictionary<Guid, T> entries, Action<string> notice) where T : PoserInstance
    {
        ImmutableDictionary<Guid, PoserPerformerTracks> performers = performance.Performers;

        foreach ((Guid id, PoserPerformerTracks tracks) in performance.Performers)
        {
            if (tracks.Clips is not [{ Kind: SequenceSource.Vmd, Duration: 0 } body, ..])
                continue;

            SequenceClip resolved;

            try
            {
                resolved = Sources.ResolveBody(body, entries[id].Visual as PoserCharacter);
            }
            catch (Exception error) when (PoserAssetSource.IsFileError(error))
            {
                notice(error.Message);

                resolved = body with
                {
                    Duration = SequenceClip.MinimumLength,
                    Out = SequenceClip.MinimumLength
                };
            }

            performers = performers.SetItem(id, tracks with
            {
                Clips = tracks.Clips.SetItem(0, resolved)
            });
        }

        return performers == performance.Performers
            ? performance
            : performance with
            {
                Performers = performers
            };
    }
}