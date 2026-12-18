using System.Runtime.InteropServices;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class JoltGarment
{
    private const string Marker = "a01_J_SK_";

    internal static bool IsSkirt(string name)
    {
        return name.Contains(Marker, StringComparison.Ordinal) || name.Contains("a01_N_SK_", StringComparison.Ordinal);
    }

    private Limb FindLimb(char side) => new(_rig.FindBone($"a01_J_Upleg{side}_010"), _rig.FindBone($"a01_J_Leg{side}_01"), _rig.FindBone($"a01_J_Foot{side}_01"));

    private static int Row(string name) => int.TryParse(name.AsSpan(name.LastIndexOf('_') + 1), out int row) ? row : 0;

    private Joint Classify(string name)
    {
        if (HoldFront && name.Contains("_SK_F", StringComparison.Ordinal))
            return new Joint(Role.None, 0);

        if (IsSkirt(name))
            return new Joint(Role.Row, Row(name));

        if (name.Contains("_Leg") || name.Contains("_Foot"))
            return new Joint(Role.LowerLeg, 0);

        if (name.Contains("_Upleg") || name.Contains("_Toes") || name.Contains("_Hiza") || name.Contains("_Hagi") || name.Contains("_Siri"))
            return new Joint(Role.Leg, 0);

        if (name.Contains("_Arm"))
            return new Joint(Role.Arm, 0);

        return new Joint(name.Contains("_Kosi") ? Role.Waist : Role.None, 0);
    }

    private enum Role
    {
        None = 0,
        Leg = 1,
        LowerLeg = 2,
        Arm = 3,
        Waist = 4,
        Row = 5
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Joint(Role Role, int Row);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Limb(int Hip, int Knee, int Foot)
    {
        internal bool Valid => Hip >= 0 && Knee >= 0 && Foot >= 0;
    }
}