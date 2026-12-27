using Godot;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct RoomCameraFrame
{
    internal const float Near = 0.5f;
    private static readonly Vector2 SpawnFocus = new(0.52f, 0.73f);
    private readonly float _halfHeightScale;
    private readonly Transform3D _inverse;

    internal RoomCameraFrame(float[] camera)
    {
        var xRotation = new Basis(Vector3.Right, Mathf.DegToRad(camera[4]));
        var yRotation = new Basis(Vector3.Up, Mathf.DegToRad(camera[5]));
        var zRotation = new Basis(Vector3.Back, Mathf.DegToRad(camera[6]));
        Transform = new Transform3D(zRotation * yRotation * xRotation, new Vector3(camera[1], camera[2], camera[3]));
        Fov = Mathf.RadToDeg(camera[0]);
        _inverse = Transform.AffineInverse();
        _halfHeightScale = Mathf.Tan(Mathf.DegToRad(Fov) * 0.5f);
    }

    internal Transform3D Transform { get; }

    internal float Fov { get; }

    internal float SpawnDistance(Transform3D pose) => Project(_inverse * pose.Origin, _halfHeightScale).DistanceSquaredTo(SpawnFocus);

    internal static Vector2 Project(Transform3D frame, float fov, Vector3 world) => Project(frame.AffineInverse() * world, Mathf.Tan(Mathf.DegToRad(fov) * 0.5f));

    private static Vector2 Project(Vector3 local, float halfHeightScale)
    {
        if (local.Z >= -Near)
            return new Vector2(float.PositiveInfinity, float.PositiveInfinity);

        float halfHeight = -local.Z * halfHeightScale;
        float halfWidth = halfHeight * OriginalCampusRooms.FrameSize.X / OriginalCampusRooms.FrameSize.Y;

        return new Vector2(0.5f + local.X / (2 * halfWidth), 0.5f - local.Y / (2 * halfHeight));
    }
}