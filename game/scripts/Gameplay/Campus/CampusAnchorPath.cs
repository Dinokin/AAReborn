using System.Globalization;
using System.Text;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusAnchorPath(IReadOnlyList<Vector3> Points, Transform3D Pose);
