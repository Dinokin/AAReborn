using Godot;
using Matrix = System.Numerics.Matrix4x4;

// XL matrices are row-vector Direct3D matrices. The native updater uses their
// third row as the outgoing ray; shading uses its normalized negative.
internal sealed class CharacterLightingState
{
    private readonly Matrix[] _matrices;
    private readonly float[] _yaw;
    internal XlModel Profile
    {
        get;
    }
    internal event Action? Changed;

    internal CharacterLightingState(XlModel profile)
    {
        Profile = profile;
        _matrices = new Matrix[profile.Lights.Count];
        _yaw = new float[profile.Lights.Count];
        Reset();
    }

    internal static CharacterLightingState Load(int selector)
    {
        if ((uint)selector > 99)
        {
            throw new ArgumentOutOfRangeException(nameof(selector));
        }

        string archive = selector == 0 ? "jg2e01_00_00" : "jg2p01_00_00";
        string member = FormattableString.Invariant($"L{selector:00}_00_00_00.xl");
        var bytes = Assets.Instance.ReadMember(archive, member) ??
            throw new FileNotFoundException($"The original lighting profile '{member}' is missing.", member);

        return new CharacterLightingState(XlModel.Read(bytes));
    }

    internal void Reset()
    {
        for (int i = 0; i < _matrices.Length; i++)
        {
            _matrices[i] = Profile.Lights[i].OriginalMatrix;
            _yaw[i] = Profile.Lights[i].Yaw ?? 0;
        }
        Changed?.Invoke();
    }

    internal void Rotate(int nativeRandom)
    {
        if ((uint)nativeRandom > 32767)
        {
            throw new ArgumentOutOfRangeException(nameof(nativeRandom));
        }
        // 483870: one draw for all lights, with the original float32 constants.
        // X87 keeps the products wider until the single FSTP to float32.
        float delta = (float)(nativeRandom * (double)0.000030518509447574615f * 360f * 0.01745329238474369f);
        for (int i = 0; i < _matrices.Length; i++)
        {
            var light = Profile.Lights[i];
            _yaw[i] += delta;
            _matrices[i] = Matrix.CreateFromYawPitchRoll(_yaw[i], light.Pitch ?? 0, light.Roll ?? 0);
            _matrices[i].Translation = light.Translation ?? System.Numerics.Vector3.Zero;
        }
        Changed?.Invoke();
    }

    internal void CopyOrientationFrom(CharacterLightingState source)
    {
        if (_matrices.Length != source._matrices.Length)
        {
            throw new InvalidDataException("The paired original light sets have different sizes.");
        }

        Array.Copy(source._matrices, _matrices, _matrices.Length);
        Array.Copy(source._yaw, _yaw, _yaw.Length);
        Changed?.Invoke();
    }

    internal Vector3 Direction(int index)
    {
        var matrix = _matrices[index];

        return new Vector3(-matrix.M31, -matrix.M32, -matrix.M33).Normalized();
    }

    internal Vector3 ShadowDirection
    {
        get
        {
            for (int i = 0; i < Profile.Lights.Count; i++)
            {
                if (Profile.Lights[i].EngineKind == 15)
                {
                    return Direction(i);
                }
            }

            return Vector3.Zero;
        }
    }

    internal Vector3 GlobalAmbient
    {
        get
        {
            return new((Profile.GlobalAmbient >> 16 & 255) / 255f,
        (Profile.GlobalAmbient >> 8 & 255) / 255f, (Profile.GlobalAmbient & 255) / 255f);
        }
    }

    internal IEnumerable<int> OrdinaryLights
    {
        get
        {
            return Enumerable.Range(0, Profile.Lights.Count)
        .Where(
            i => Profile.Lights[i].EngineKind is not (14 or 15) && (Profile.Lights[i].Flags & 1) == 0)
                .Take(3);
        }
    }
}

internal sealed record CharacterLightingBinding(CharacterLightingState Actor, CharacterLightingState ShadowSource);
