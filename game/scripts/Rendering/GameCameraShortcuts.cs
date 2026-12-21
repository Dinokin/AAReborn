using AAReborn.AssetLoading;
using Godot;

namespace AAReborn.Rendering;

internal enum CameraShortcut
{
    None = 0,
    Reset = 1,
    RotateLeft = 2,
    RotateRight = 3,
    RotateUp = 4,
    RotateDown = 5,
    ResetRotation = 6,
    RollLeft = 7,
    RollRight = 8,
    ResetRoll = 9,
    ZoomIn = 10,
    ZoomOut = 11,
    Raise = 12,
    Lower = 13,
    MoveLeft = 14,
    MoveRight = 15,
    MoveForward = 16,
    MoveBack = 17,
    NarrowPerspective = 18,
    WidenPerspective = 19,
    ResetPerspective = 20
}

internal enum CameraFocusPoint
{
    Head = 0,
    Chest = 1,
    Pelvis = 2
}

internal readonly record struct GameCameraPose(Vector3 Angles, Vector3 Target, float Dolly, float Fov);

internal static class GameCameraShortcuts
{
    private const float MoveStep = 0.5f;
    private const float RotationStep = MathF.PI / 90;
    private const float PerspectiveStep = 2;
    private const float MinimumDolly = 1.5f;
    private const float MaximumDolly = 200;
    private const float MinimumFov = 1;
    private const float MaximumFov = 170;

    internal static Key Code(InputEventKey keyEvent)
    {
        Key key = Physical(keyEvent);

        return Assets.Instance?.OpenedFiles is null ? key : Assets.Instance.Appearance.Shortcuts.Resolve(key) ?? Key.None;
    }

    internal static Key Physical(InputEventKey keyEvent)
    {
        if (keyEvent.Keycode == Key.Colon)
            return Key.Apostrophe;

        if (keyEvent.Keycode is Key.Semicolon or Key.Bracketright or Key.Period or Key.Slash or Key.Backslash or Key.Apostrophe)
            return keyEvent.Keycode;

        return keyEvent.PhysicalKeycode == Key.None ? keyEvent.Keycode : keyEvent.PhysicalKeycode;
    }

    internal static CameraShortcut Command(Key keyCode)
    {
        return keyCode switch
        {
            Key.R => CameraShortcut.Reset,
            Key.Kp4 => CameraShortcut.RotateLeft,
            Key.Kp6 => CameraShortcut.RotateRight,
            Key.Kp8 => CameraShortcut.RotateUp,
            Key.Kp2 => CameraShortcut.RotateDown,
            Key.Kp5 => CameraShortcut.ResetRotation,
            Key.Period => CameraShortcut.RollLeft,
            Key.Backslash => CameraShortcut.RollRight,
            Key.Slash => CameraShortcut.ResetRoll,
            Key.Home => CameraShortcut.ZoomIn,
            Key.End => CameraShortcut.ZoomOut,
            Key.Pageup => CameraShortcut.Raise,
            Key.Pagedown => CameraShortcut.Lower,
            Key.Left => CameraShortcut.MoveLeft,
            Key.Right => CameraShortcut.MoveRight,
            Key.Up => CameraShortcut.MoveForward,
            Key.Down => CameraShortcut.MoveBack,
            Key.Semicolon => CameraShortcut.NarrowPerspective,
            Key.Bracketright => CameraShortcut.WidenPerspective,
            Key.Colon or Key.Apostrophe => CameraShortcut.ResetPerspective,
            _ => CameraShortcut.None
        };
    }

    internal static GameCameraPose Apply(GameCameraPose pose, GameCameraPose reset, CameraShortcut command)
    {
        return command switch
        {
            CameraShortcut.None => pose,
            CameraShortcut.Reset => reset,
            CameraShortcut.RotateLeft => pose with
            {
                Angles = pose.Angles + Vector3.Up * RotationStep
            },
            CameraShortcut.RotateRight => pose with
            {
                Angles = pose.Angles - Vector3.Up * RotationStep
            },
            CameraShortcut.RotateUp => pose with
            {
                Angles = pose.Angles - Vector3.Right * RotationStep
            },
            CameraShortcut.RotateDown => pose with
            {
                Angles = pose.Angles + Vector3.Right * RotationStep
            },
            CameraShortcut.ResetRotation => pose with
            {
                Angles = new Vector3(reset.Angles.X, reset.Angles.Y, pose.Angles.Z)
            },
            CameraShortcut.RollLeft => pose with
            {
                Angles = pose.Angles - Vector3.Back * RotationStep
            },
            CameraShortcut.RollRight => pose with
            {
                Angles = pose.Angles + Vector3.Back * RotationStep
            },
            CameraShortcut.ResetRoll => pose with
            {
                Angles = pose.Angles with
                {
                    Z = reset.Angles.Z
                }
            },
            CameraShortcut.ZoomIn => pose with
            {
                Dolly = Math.Clamp(pose.Dolly - MoveStep, MinimumDolly, MaximumDolly)
            },
            CameraShortcut.ZoomOut => pose with
            {
                Dolly = Math.Clamp(pose.Dolly + MoveStep, MinimumDolly, MaximumDolly)
            },
            CameraShortcut.Raise => pose with
            {
                Target = pose.Target + Vector3.Up * MoveStep
            },
            CameraShortcut.Lower => pose with
            {
                Target = pose.Target - Vector3.Up * MoveStep
            },
            CameraShortcut.MoveLeft => pose with
            {
                Target = pose.Target - Basis.FromEuler(pose.Angles).X * MoveStep
            },
            CameraShortcut.MoveRight => pose with
            {
                Target = pose.Target + Basis.FromEuler(pose.Angles).X * MoveStep
            },
            CameraShortcut.MoveForward => pose with
            {
                Target = pose.Target - Basis.FromEuler(pose.Angles).Z * MoveStep
            },
            CameraShortcut.MoveBack => pose with
            {
                Target = pose.Target + Basis.FromEuler(pose.Angles).Z * MoveStep
            },
            CameraShortcut.NarrowPerspective => pose with
            {
                Fov = Math.Clamp(pose.Fov - PerspectiveStep, MinimumFov, MaximumFov)
            },
            CameraShortcut.WidenPerspective => pose with
            {
                Fov = Math.Clamp(pose.Fov + PerspectiveStep, MinimumFov, MaximumFov)
            },
            CameraShortcut.ResetPerspective => pose with
            {
                Fov = reset.Fov
            },
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, null)
        };
    }
}