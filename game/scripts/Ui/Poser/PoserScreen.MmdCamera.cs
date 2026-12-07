using AAReborn.Formats.Mmd;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const float CameraReturnSeconds = 0.18f;
    private const float MaximumLensWideningDegrees = 12f;
    private const int MaximumSightlinePasses = 3;
    private readonly RayCast3D _cameraSightline = new() { Enabled = false, ExcludeParent = false, CollisionMask = PoserObjectPhysics.ObjectLayer };
    private static readonly string[] CameraSightlineBones = ["a01_J_Neck_03", "a01_J_Spin_020", "a01_J_ArmL_01", "a01_J_ArmR_01", "a01_J_Hip_010", "a01_J_LegL_01", "a01_J_LegR_01"];
    private readonly int[] _cameraJoints = new int[CameraSightlineBones.Length];
    private double _cameraSightlineFrame = double.NaN;
    private float _cameraDistanceFraction = 1f;

    private void BindCameraSightlines(Skeleton3D rig)
    {
        for (int i = 0; i < CameraSightlineBones.Length; i++)
            _cameraJoints[i] = rig.FindBone(CameraSightlineBones[i]);
    }

    private void AvoidCameraObstructions(Camera3D camera, VmdMotion.CameraTrack track)
    {
        if (!_propsActive)
            PreparePropColliders(forCameraOnly: true);
        var rig = _dancer!.Rig;
        var world = rig.GlobalTransform;
        Span<Vector3> points = stackalloc Vector3[_cameraJoints.Length];
        int count = 0;
        foreach (int joint in _cameraJoints)
            if (joint >= 0)
                points[count++] = world * rig.GetBoneGlobalPose(joint).Origin;
        if (count == 0)
            return;

        var focus = count > 1 ? (points[0] + points[1]) * 0.5f : points[0];
        var shot = camera.Transform;
        var back = shot.Basis.Z;
        float depth = back.Dot(shot.Origin - focus);
        if (depth <= camera.Near)
        {
            _cameraSightlineFrame = double.NaN;
            return;
        }

        bool perspective = camera.Projection == Camera3D.ProjectionType.Perspective;
        var travel = perspective ? shot.Origin - focus : back * depth;
        float clearance = Mathf.Max(camera.Near * 2f, _cameraScale * _dancer.GlobalBasis.Y.Length() * 0.5f);
        float minimumFraction = Mathf.Min(1f, camera.Near * 2f / depth);
        float fraction = 1f;
        if (_cameraDistanceFraction < 1f && _frame >= _cameraSightlineFrame && !track.CrossesCut(_cameraSightlineFrame, (float)_frame))
        {
            float elapsed = (float)((_frame - _cameraSightlineFrame) / VmdMotion.FramesPerSecond);
            fraction -= (1f - _cameraDistanceFraction) * Mathf.Exp(-elapsed / CameraReturnSeconds);
            if (Mathf.IsEqualApprox(fraction, 1f))
                fraction = 1f;
        }

        for (int pass = 0; pass < MaximumSightlinePasses; pass++)
        {
            var eye = shot.Origin - travel * (1f - fraction);
            float allowed = fraction;
            for (int i = 0; i < count; i++)
            {
                var point = points[i];
                float eyeDepth = back.Dot(eye - point);
                if (eyeDepth <= camera.Near)
                    continue;
                var ray = perspective ? eye - point : back * eyeDepth;
                _cameraSightline.Position = point;
                _cameraSightline.TargetPosition = ray;
                _cameraSightline.ForceRaycastUpdate();
                if (!_cameraSightline.IsColliding())
                    continue;

                // Move the eye to the performer's side of the hit plane, including room for the near clip plane.
                var normal = _cameraSightline.GetCollisionNormal();
                if (normal.Dot(ray) > 0f)
                    normal = -normal;
                float incidence = -normal.Dot(travel);
                var hit = _cameraSightline.GetCollisionPoint();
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
}
