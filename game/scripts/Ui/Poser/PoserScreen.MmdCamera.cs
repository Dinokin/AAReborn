using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const double CameraClearanceHoldFrames = 0.2 * VmdMotion.FramesPerSecond;
    private const float CameraReturnSeconds = 0.25f;
    private const float CameraFloorClearance = 0.3f;
    private const float MinimumFloorNormalY = 0.7f;
    private const float MaximumLensWideningDegrees = 12f;
    private const int MaximumSightlinePasses = 3;
    private static readonly string[] CameraSightlineBones = ["a01_J_Neck_03", "a01_J_Spin_020", "a01_J_ArmL_01", "a01_J_ArmR_01", "a01_J_Hip_010", "a01_J_LegL_01", "a01_J_LegR_01"];
    private readonly RayCast3D _cameraFloorProbe = new() { Enabled = false, ExcludeParent = false, CollisionMask = PoserObjectPhysics.ObjectLayer, HitBackFaces = false };
    private readonly RayCast3D _cameraSightline = new() { Enabled = false, ExcludeParent = false, CollisionMask = PoserObjectPhysics.ObjectLayer };
    private readonly List<Vector3> _cameraSightlinePoints = [];
    private float _cameraDistanceFraction = 1f;
    private double _cameraLastObstructedFrame;
    private float _cameraSourceFrame;
    private double _cameraSightlineFrame = double.NaN;
    private PoserCharacter? SoloCameraActor => _sceneCharacters.Count == 1 ? _sceneCharacters[0].Visual as PoserCharacter : null;

    private static int[] BindCameraSightlines(CharacterSkeleton rig)
    {
        var joints = new int[CameraSightlineBones.Length];

        for (var index = 0; index < joints.Length; index++)
            joints[index] = rig.FindBone(CameraSightlineBones[index]);

        return joints;
    }

    private Transform3D MotionCameraPlacement() => _performance?.CharacterRelativeCamera == true && SoloCameraActor is { } actor ? actor.GlobalTransform : Transform3D.Identity;

    private void EvaluateMotionCamera()
    {
        if (CameraTrack is not { } track || _performance is not { } performance)
            return;

        Camera3D camera = _performanceCamera;
        float frame = SourceFrame(performance.CameraTiming);

        if (frame < 0)
        {
            camera.GlobalTransform = _editor.GlobalTransform;
            camera.Projection = _editor.Projection;
            camera.Fov = _editor.Fov;
            _cameraSightlineFrame = double.NaN;

            return;
        }

        Transform3D placement = MotionCameraPlacement();
        MmdCameraMotion.Apply(camera, track.Sample(frame), performance.CameraScale, placement);
        Vector3? groupFocus = null;

        if (FindSoloFocusPerformer() is { } solo)
        {
            if (solo.FocusOffset is { } offset)
                camera.Position += placement.Basis * offset;
        }
        else if ((ResolveGroupFocus() ?? ResolveGroupFocus(true)) is { } group)
        {
            camera.Position += group.Current - group.Rest;
            groupFocus = group.Current;
        }

        if (performance.AvoidObstructions)
        {
            Vector3 authoredEye = camera.Position;
            AvoidCameraObstructions(camera, track, groupFocus, frame);
            ClearCameraFloor(camera, authoredEye, Mathf.Max(camera.Near * 2f, performance.CameraScale * CameraFloorClearance));
        }
    }

    private void RefreshCharacterRelativeCamera()
    {
        if (!_watchCamera || _performance?.CharacterRelativeCamera != true)
            return;

        _cameraSightlineFrame = double.NaN;
        EvaluateMotionCamera();
    }

    private void AvoidCameraObstructions(Camera3D camera, VmdMotion.CameraTrack track, Vector3? selectedFocus, float frame)
    {
        if (!_propsActive)
            PreparePropColliders(true);

        List<Vector3> points = _cameraSightlinePoints;
        points.Clear();
        Vector3 fallbackFocus = Vector3.Zero;
        var performersInShot = 0;

        foreach (Performer performer in _performers.Values)
        {
            if (!performer.Eligible || performer.Actor?.MotionRig is not { } motion)
                continue;

            CharacterSkeleton rig = motion.Body;
            Transform3D world = rig.GlobalTransform;
            int firstPoint = points.Count;

            foreach (int joint in performer.SightlineBones)
            {
                if (joint < 0)
                    continue;

                Vector3 point = world * rig.GetBoneGlobalPose(joint).Origin;

                if (camera.IsPositionInFrustum(point))
                    points.Add(point);
            }

            if (points.Count != firstPoint)
            {
                int neck = performer.SightlineBones[0];
                int spine = performer.SightlineBones[1];
                fallbackFocus += neck < 0 && spine < 0 ? points[firstPoint] : world * UpperBodyAnchor(rig, neck, spine, false);
                performersInShot++;
            }
        }

        Transform3D shot = camera.Transform;
        Vector3 back = shot.Basis.Z;
        Vector3? forwardFocus = selectedFocus is { } target && back.Dot(shot.Origin - target) > camera.Near ? selectedFocus : null;

        if (performersInShot == 0 && (forwardFocus is null || _cameraDistanceFraction >= 1f))
        {
            _cameraSightlineFrame = double.NaN;
            _cameraDistanceFraction = 1f;

            return;
        }

        Vector3 focus = forwardFocus ?? fallbackFocus / performersInShot;
        float depth = back.Dot(shot.Origin - focus);

        if (depth <= camera.Near)
        {
            _cameraSightlineFrame = double.NaN;

            return;
        }

        bool perspective = camera.Projection == Camera3D.ProjectionType.Perspective;
        Vector3 travel = perspective ? shot.Origin - focus : back * depth;
        float clearance = Mathf.Max(camera.Near * 2f, _performance!.CameraScale * 0.5f);
        float minimumFraction = Mathf.Min(1f, camera.Near * 2f / depth);
        var fraction = 1f;
        bool continuing = _cameraDistanceFraction < 1f && _frame >= _cameraSightlineFrame && frame >= _cameraSourceFrame && !track.CrossesCut(_cameraSourceFrame, frame);

        if (continuing)
        {
            double releaseFrom = Math.Max(_cameraSightlineFrame, _cameraLastObstructedFrame + CameraClearanceHoldFrames);
            var elapsed = (float)(Math.Max(0, _frame - releaseFrom) / VmdMotion.FramesPerSecond);
            fraction = Mathf.Max(minimumFraction, 1f - (1f - _cameraDistanceFraction) * Mathf.Exp(-elapsed / CameraReturnSeconds));

            if (Mathf.IsEqualApprox(fraction, 1f))
                fraction = 1f;
        }

        float releasedFraction = fraction;

        for (var pass = 0; pass < MaximumSightlinePasses; pass++)
        {
            Vector3 eye = shot.Origin - travel * (1f - fraction);
            float allowed = fraction;

            for (var i = 0; i < points.Count; i++)
            {
                Vector3 point = points[i];
                float eyeDepth = back.Dot(eye - point);

                if (eyeDepth <= camera.Near)
                    continue;

                Vector3 ray = perspective ? eye - point : back * eyeDepth;

                if (!CameraSightlineBlocked(point, ray))
                    continue;

                // Move the eye to the performer's side of the hit plane, including room for the near clip plane.
                Vector3 normal = _cameraSightline.GetCollisionNormal();

                if (normal.Dot(ray) > 0f)
                    normal = -normal;

                float incidence = -normal.Dot(travel);
                Vector3 hit = _cameraSightline.GetCollisionPoint();
                float gap = clearance - normal.Dot(point + ray - hit);

                // A knee can be inside the floor. Ignore planes the camera would have to cross the performer to clear.
                if (incidence * fraction <= gap)
                    continue;

                float retreat = gap / incidence;
                allowed = Mathf.Min(allowed, Mathf.Max(minimumFraction, fraction - retreat));
            }

            if (allowed >= fraction)
                break;

            fraction = allowed;
        }

        if (!continuing || fraction < releasedFraction)
            _cameraLastObstructedFrame = _frame;

        _cameraSourceFrame = frame;
        _cameraSightlineFrame = _frame;
        _cameraDistanceFraction = fraction;

        if (fraction >= 1f)
            return;

        camera.Position = shot.Origin - travel * (1f - fraction);

        if (perspective)
        {
            float fov = camera.Fov;
            float compensated = Mathf.RadToDeg(2f * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(fov) * 0.5f) / fraction));
            camera.Fov = Mathf.Min(compensated, Mathf.Min(fov + MaximumLensWideningDegrees, 179f));
        }
    }

    private void ClearCameraFloor(Camera3D camera, Vector3 authoredEye, float clearance)
    {
        Vector3 eye = camera.Position;
        Vector3 floorEye = LiftCameraAboveFloor(eye, clearance);

        if (floorEye == eye)
            return;

        int fewestBlocked = CountObstructedCameraSightlines(camera, floorEye);

        if (fewestBlocked == 0)
        {
            camera.Position = floorEye;

            return;
        }

        Vector3 right = camera.Basis.X;
        Vector3 sideways = new Vector3(right.X, 0, right.Z).Normalized() * clearance;
        ReadOnlySpan<Vector3> offsets = [-sideways, sideways, Vector3.Up * clearance, Vector3.Up * (2f * clearance)];
        float bestDistance = floorEye.DistanceSquaredTo(authoredEye);
        Vector3? bestAlternative = null;

        foreach (Vector3 offset in offsets)
        {
            Vector3 candidate = LiftCameraAboveFloor(floorEye + offset, clearance);
            int blocked = CountObstructedCameraSightlines(camera, candidate);
            float distance = candidate.DistanceSquaredTo(authoredEye);

            if (blocked > fewestBlocked || (blocked == fewestBlocked && distance >= bestDistance))
                continue;

            bestAlternative = candidate;
            bestDistance = distance;
            fewestBlocked = blocked;
        }

        camera.Position = bestAlternative ?? floorEye;
    }

    private Vector3 LiftCameraAboveFloor(Vector3 eye, float clearance)
    {
        float reach = clearance / MinimumFloorNormalY;
        _cameraFloorProbe.Position = eye + Vector3.Up * (2f * reach);
        _cameraFloorProbe.TargetPosition = Vector3.Down * (3f * reach);
        _cameraFloorProbe.ForceRaycastUpdate();

        if (!_cameraFloorProbe.IsColliding())
            return eye;

        float normalY = _cameraFloorProbe.GetCollisionNormal().Y;

        if (normalY >= MinimumFloorNormalY)
            eye.Y = Mathf.Max(eye.Y, _cameraFloorProbe.GetCollisionPoint().Y + clearance / normalY);

        return eye;
    }

    private int CountObstructedCameraSightlines(Camera3D camera, Vector3 eye)
    {
        Vector3 back = camera.Basis.Z;
        bool perspective = camera.Projection == Camera3D.ProjectionType.Perspective;
        var blocked = 0;

        foreach (Vector3 point in _cameraSightlinePoints)
        {
            Vector3 toEye = eye - point;
            float depth = back.Dot(toEye);

            if (depth <= camera.Near || CameraSightlineBlocked(point, perspective ? toEye : back * depth))
                blocked++;
        }

        return blocked;
    }

    private bool CameraSightlineBlocked(Vector3 point, Vector3 ray)
    {
        _cameraSightline.Position = point;
        _cameraSightline.TargetPosition = ray;
        _cameraSightline.ForceRaycastUpdate();

        return _cameraSightline.IsColliding();
    }
}