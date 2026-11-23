using System.Globalization;
using System.Text;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusDoorCrossing(Transform3D Spawn, Vector3? Inward);
