using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed class PhotoJointMarkers
{
    private const float JointRadius = 6;
    private const float FingerRadius = 3.5f;
    private static readonly Color MarkerFill = new(1, 1, 1, .84f);
    private static readonly Color MarkerOutline = new(.12f, .16f, .17f, .86f);
    private static readonly Color SelectedMarker = new(.48f, .94f, .81f);
    private const float MarkerTextureRadius = FingerRadius + 2;
    private static GradientTexture2D? _allBonesMarkerTexture;
    private static readonly string[] MainPhotoJoints =
    [
        "a01_J_Neck_03", "a01_J_Spin_020", "a01_J_Spin_010", "a01_J_Hip_010", "a01_J_Kosi_020",
        "a01_J_ArmL_01", "a01_J_UdeL_01", "a01_J_HandL_01",
        "a01_J_ArmR_01", "a01_J_UdeR_01", "a01_J_HandR_01",
        "a01_J_UplegL_010", "a01_J_LegL_01", "a01_J_FootL_02",
        "a01_J_UplegR_010", "a01_J_LegR_01", "a01_J_FootR_02"
    ];
    private static readonly string[] FingerBones = ["Hito", "Naka", "Kusuri", "Ko", "Oya"];
    private readonly record struct PhotoMarker(string Bone, int Index, float Radius);
    private readonly List<PhotoMarker> _jointMarkers = [];
    private Skeleton3D? _markerRig;
    private ulong _markerVersion;
    private string? _markerSelection;
    internal bool ShowAll { get; private set; }

    internal void SetShowAll(bool enabled)
    {
        ShowAll = enabled;
        _markerRig = null;
    }

    private static char SelectedHand(string bone)
    {
        if (!bone.StartsWith("a01_J_", StringComparison.Ordinal))
            return default;

        var part = bone.AsSpan("a01_J_".Length);
        int separator = part.IndexOf('_');
        if (separator < 2 || part[separator - 1] is not ('L' or 'R'))
            return default;

        var name = part[..(separator - 1)];
        if (name is "Hand" or "Tekubi")
            return part[separator - 1];
        foreach (string finger in FingerBones)
            if (name.SequenceEqual(finger))
                return part[separator - 1];

        return default;
    }

    private void CollectPhotoMarkers(Skeleton3D rig, string selected)
    {
        ulong version = rig.GetVersion();
        if (rig == _markerRig && version == _markerVersion && (ShowAll || selected == _markerSelection))
            return;

        _markerRig = rig;
        _markerVersion = version;
        _markerSelection = selected;
        _jointMarkers.Clear();
        if (ShowAll)
        {
            for (int index = 0, count = rig.GetBoneCount(); index < count; index++)
                _jointMarkers.Add(new(rig.GetBoneName(index), index, FingerRadius));

            return;
        }
        bool includesSelection = false;
        foreach (string bone in MainPhotoJoints)
            Add(bone, JointRadius);

        char side = SelectedHand(selected);
        if (side != default)
            foreach (string finger in FingerBones)
                for (int joint = 1; joint <= 3; joint++)
                    Add($"a01_J_{finger}{side}_0{joint}", FingerRadius);

        if (!includesSelection)
            Add(selected, JointRadius);

        void Add(string bone, float radius)
        {
            int index = rig.FindBone(bone);
            if (index < 0)
                return;
            _jointMarkers.Add(new(bone, index, radius));
            includesSelection |= bone == selected;
        }
    }

    private readonly record struct MarkerView(Transform3D RigToCamera, Projection CameraToClip, Vector2 HalfSize, float Near)
    {
        internal Vector2 Project(Skeleton3D rig, int index)
        {
            var point = RigToCamera * rig.GetBoneGlobalPose(index).Origin;
            if (-point.Z < Near)
                return Vector2.Inf;
            var ndc = CameraToClip * point;
            return HalfSize * new Vector2(1 + ndc.X, 1 - ndc.Y);
        }
    }

    private static MarkerView PhotoMarkerView(Skeleton3D rig, Camera3D camera, Vector2 size)
    {
        return new(camera.GetCameraTransform().AffineInverse() * rig.GlobalTransform, camera.GetCameraProjection(), size / 2, camera.Near);
    }

    internal void Draw(Control canvas, Skeleton3D rig, Camera3D camera, string selected)
    {
        CollectPhotoMarkers(rig, selected);
        var view = PhotoMarkerView(rig, camera, canvas.Size);
        var selectedCenter = Vector2.Inf;
        float selectedRadius = JointRadius;
        var texture = ShowAll ? _allBonesMarkerTexture ??= CreateAllBonesMarkerTexture() : null;
        var halfSize = new Vector2(MarkerTextureRadius, MarkerTextureRadius);
        foreach (var marker in _jointMarkers)
        {
            var center = view.Project(rig, marker.Index);
            if (!center.IsFinite())
                continue;
            if (marker.Bone == selected)
            {
                selectedCenter = center;
                selectedRadius = marker.Radius;
                continue;
            }
            if (texture != null)
            {
                canvas.DrawTextureRect(texture, new Rect2(center - halfSize, halfSize * 2), false);
            }
            else
            {
                canvas.DrawCircle(center, marker.Radius + 1, MarkerOutline, antialiased: true);
                canvas.DrawCircle(center, marker.Radius, MarkerFill, antialiased: true);
            }
        }
        if (selectedCenter.IsFinite())
        {
            canvas.DrawCircle(selectedCenter, selectedRadius + 1, MarkerOutline, antialiased: true);
            canvas.DrawCircle(selectedCenter, selectedRadius, SelectedMarker, antialiased: true);
        }
    }

    private static GradientTexture2D CreateAllBonesMarkerTexture()
    {
        return new()
        {
            Width = 64,
            Height = 64,
            Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new(.5f, .5f),
            FillTo = new(1, .5f),
            Gradient = new Gradient
            {
                Offsets = [(FingerRadius - .25f) / MarkerTextureRadius, (FingerRadius + .75f) / MarkerTextureRadius, (FingerRadius + 1.75f) / MarkerTextureRadius],
                Colors = [MarkerOutline.Blend(MarkerFill), MarkerOutline, MarkerOutline with { A = 0 }]
            }
        };
    }

    internal readonly record struct View(Camera3D Camera, Vector2 Size);

    internal string? Pick(Vector2 point, Skeleton3D rig, View viewArea, string selected)
    {
        CollectPhotoMarkers(rig, selected);
        var view = PhotoMarkerView(rig, viewArea.Camera, viewArea.Size);
        float nearest = float.PositiveInfinity;
        string? picked = null;
        foreach (var marker in _jointMarkers)
        {
            float distance = point.DistanceSquaredTo(view.Project(rig, marker.Index));
            float radius = marker.Radius + 2;
            if (distance <= radius * radius && distance < nearest)
            {
                nearest = distance;
                picked = marker.Bone;
            }
        }
        return picked;
    }
}
