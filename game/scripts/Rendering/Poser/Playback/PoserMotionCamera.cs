using System.Collections.Immutable;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.Mmd;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Objects;
using Godot;

namespace AAReborn.Rendering.Poser.Playback;

internal readonly record struct CameraFocus(Vector3 Current, Vector3 Rest);

internal sealed class PoserMotionCamera
{
    private readonly RayCast3D _cameraFloorProbe = new()
    {
        Enabled = false,
        ExcludeParent = false,
        CollisionMask = PoserObjectPhysics.ObjectLayer,
        HitBackFaces = false
    };

    private readonly ulong _cameraFloorProbeId;

    private readonly RayCast3D _cameraSightline = new()
    {
        Enabled = false,
        ExcludeParent = false,
        CollisionMask = PoserObjectPhysics.ObjectLayer
    };

    private readonly ulong _cameraSightlineId;

    private readonly ulong _performanceCameraId;

    private readonly PoserPlayback _playback;

    internal NativeSequence.CameraState Clearance = new()
    {
        Frame = double.NaN,
        Fraction = 1
    };

    private NativeSequence.Performer[] _cameraActors = [];

    private Vector3[] _cameraSightlinePoints = [];

    internal PoserMotionCamera(SubViewport stage, Camera3D camera, PoserPlayback playback)
    {
        _playback = playback;
        _performanceCameraId = camera.GetInstanceId();
        stage.AddChild(_cameraSightline);
        _cameraSightlineId = _cameraSightline.GetInstanceId();
        stage.AddChild(_cameraFloorProbe);
        _cameraFloorProbeId = _cameraFloorProbe.GetInstanceId();
    }

    internal unsafe void Apply(PoserPerformance performance, Transform3D placement, double sceneFrame, float frame)
    {
        VmdMotion.CameraTrack track = _playback.Sources.Camera!;

        var shot = new NativeMmd.CameraPlacement
        {
            Placement = placement,
            Scale = performance.CameraScale
        };

        int count = CollectCameraActors(ref shot);

        if (count == 1)
            shot.Offset = _cameraActors[0].Offset;
        else
            shot.ActorCount = count;

        fixed (NativeSequence.Performer* actors = _cameraActors)
        {
            shot.Actors = actors;
            Vector3? groupFocus = MmdCameraMotion.Apply(_performanceCameraId, track, frame, ref shot);

            if (performance.AvoidObstructions)
            {
                var view = new NativeSequence.Sightlines
                {
                    Camera = _performanceCameraId,
                    Actors = actors,
                    ActorCount = count
                };

                AvoidCameraObstructions(new CameraSample(sceneFrame, frame, performance.CameraScale), groupFocus, ref view);
            }
        }
    }

    private unsafe int CollectCameraActors(ref NativeMmd.CameraPlacement shot)
    {
        if (_cameraActors.Length < _playback.Performers.Count)
            _cameraActors = new NativeSequence.Performer[_playback.Performers.Count];

        var count = 0;

        foreach (Performer performer in _playback.Performers.Values)
        {
            if (performer.Entry.Visual is not PoserCharacter actor || !performer.Eligible)
                continue;

            if (performer.CameraBinding.Rig != actor.Rig.Handle)
                performer.BindCamera(actor.Rig);

            ref NativeSequence.Performer subject = ref _cameraActors[count++];
            subject = performer.CameraBinding;
            subject.Offset = performer.FocusOffset.GetValueOrDefault();
            subject.Reference = performer.FocusReferencePosition.GetValueOrDefault();
            subject.FocusGroup = performer.FocusOffset.HasValue ? NativeMmd.FocusGroup.Manual : NativeMmd.FocusGroup.Automatic;
            subject.HasReference = performer.FocusReferencePosition.HasValue ? 1 : 0;
            subject.Clearance = performer.Actor is null ? 0 : 1;

            if (subject.FocusGroup == NativeMmd.FocusGroup.Manual && (subject.Bones[0] >= 0 || subject.Bones[1] >= 0))
                shot.Group = NativeMmd.FocusGroup.Manual;
        }

        return count;
    }

    private unsafe void AvoidCameraObstructions(CameraSample sample, Vector3? selectedFocus, ref NativeSequence.Sightlines view)
    {
        int capacity = view.ActorCount * NativeSequence.Performer.SightlineCount;

        if (_cameraSightlinePoints.Length < capacity)
            _cameraSightlinePoints = new Vector3[capacity];

        fixed (Vector3* points = _cameraSightlinePoints)
        {
            view.Points = points;

            var request = new NativeSequence.CameraRequest
            {
                Sight = _cameraSightlineId,
                Floor = _cameraFloorProbeId,
                Frame = sample.SceneFrame,
                Focus = selectedFocus.GetValueOrDefault(),
                Selected = selectedFocus.HasValue ? 1 : 0,
                Cut = Clearance.Fraction < 1 && MmdCameraMotion.CrossesCut(_playback.Sources.Camera!, Clearance.Source, sample.SourceFrame) ? 1 : 0,
                Source = sample.SourceFrame,
                Scale = sample.Scale
            };

            NativeSequence.Runtime->ClearCamera(ref Clearance, request, ref view);
        }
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

    internal Performer? FindSoloFocusPerformer()
    {
        Performer? solo = null;

        foreach (Performer performer in _playback.Performers.Values)
        {
            if (performer.Entry.Visual is not PoserCharacter || !performer.Eligible)
                continue;

            if (solo is not null)
                return null;

            solo = performer;
        }

        return solo;
    }

    internal static unsafe CameraFocus? ResolveFocus(Performer performer, Basis offsetBasis)
    {
        if (performer.FocusOffset is not { } local || performer.Entry.Visual is not PoserCharacter actor || performer.CameraBinding.Rig == 0 || !performer.Eligible)
            return null;

        NativeSequence.Performer binding = performer.CameraBinding;
        int neck = binding.Bones[0];
        int spine = binding.Bones[1];

        if (neck < 0 && spine < 0)
            return null;

        CharacterSkeleton rig = actor.Rig;
        var request = new FocusRequest(rig.GlobalTransform, offsetBasis, local, default);
        rig.Send(CharacterSkeleton.Command.CameraFocus, neck, &request, spine);

        return request.Result;
    }

    private readonly record struct CameraSample(double SceneFrame, float SourceFrame, float Scale);

    private readonly record struct FocusRequest(Transform3D World, Basis Basis, Vector3 Offset, CameraFocus Result)
    {
        internal Vector3 Reference { get; init; }
        internal Vector3 Pivot { get; init; }
    }
}