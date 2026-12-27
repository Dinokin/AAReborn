using System.Runtime.InteropServices;

namespace AAReborn.Rendering.Characters.Shared.Physics;

internal sealed partial class JoltGarment
{
    private const string Marker = "a01_J_SK_";
    private const string AuxiliaryMarker = "a01_N_SK_";
    private const int FirstSimulatedRow = 3;

    internal static bool IsSkirt(string name) => name.Contains(Marker, StringComparison.Ordinal) || name.Contains(AuxiliaryMarker, StringComparison.Ordinal);

    private Limb FindLimb(char side) => new(_rig.FindBone($"a01_J_Upleg{side}_010"), _rig.FindBone($"a01_J_Leg{side}_01"), _rig.FindBone($"a01_J_Foot{side}_01"));

    private static int Row(string name) => int.TryParse(name.AsSpan(name.LastIndexOf('_') + 1), out int row) ? row : 0;

    private Joint Classify(string name, Dictionary<string, int> prefixes)
    {
        int start = name.IndexOf(Marker, StringComparison.Ordinal);
        bool held = HoldFront && name.Contains("_SK_F", StringComparison.Ordinal);

        if (start >= 0 || name.Contains(AuxiliaryMarker, StringComparison.Ordinal))
        {
            int row = Row(name);
            var group = (int)SkinRole.ShortChain;

            if (start >= 0 && row >= FirstSimulatedRow)
            {
                string prefix = name[..(start + Marker.Length)];

                if (!prefixes.TryGetValue(prefix, out group))
                {
                    group = prefixes.Count + 1;
                    prefixes.Add(prefix, group);
                }
            }

            return new Joint(held ? Role.None : Role.Row, held ? 0 : row, group);
        }

        if (held)
            return new Joint(Role.None, 0);

        return ClassifyBody(name);
    }

    internal static bool AffectsFit(string name)
    {
        return name switch
        {
            "a01_N_Zentai_010" or "a01_J_Hip_010" or CharacterModel.WaistBone or "a01_J_Spin_020" => true,
            _ => ClassifyBody(name).Role is Role.Waist or Role.Leg or Role.LowerLeg
        };
    }

    private static Joint ClassifyBody(string name)
    {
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
    private readonly record struct Joint(Role Role, int Row, int Group = (int)SkinRole.Body);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Limb(int Hip, int Knee, int Foot)
    {
        internal bool Valid => Hip >= 0 && Knee >= 0 && Foot >= 0;
    }
}