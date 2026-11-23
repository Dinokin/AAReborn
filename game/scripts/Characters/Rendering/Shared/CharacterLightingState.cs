using Godot;
using Matrix = System.Numerics.Matrix4x4;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

// XL matrices are row-vector Direct3D matrices. The native updater uses their
// third row as the outgoing ray; shading uses its normalized negative.
internal sealed class CharacterLightingState
{
    internal const int MaximumOrdinaryLights = 3;
    private const int MaximumProfileSelector = 99;
    private const int NativeRandomMaximum = 32767;
    private const float NativeRandomReciprocal = 0.000030518509447574615f;
    private const float DegreesPerRevolution = 360f;
    private const float RadiansPerDegree = 0.01745329238474369f;
    private const byte ExcludedOrdinaryLightKind = 14;
    private const byte ShadowLightKind = 15;
    private const int ExcludedOrdinaryLightFlag = 1;
    private const int RedChannelShift = 16;
    private const int GreenChannelShift = 8;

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
        if ((uint)selector > MaximumProfileSelector)
        {
            throw new ArgumentOutOfRangeException(nameof(selector));
        }

        string archive = selector == 0 ? "jg2e01_00_00" : "jg2p01_00_00";
        global::System.FormattableString lightingProfileNameFormat = $"L{selector:00}_00_00_00.xl";
        string member = FormattableString.Invariant(lightingProfileNameFormat);
        var lightingProfileBytes = Assets.Instance.ReadMember(archive, member);
        if (lightingProfileBytes is null)
        {
            string message = $"The original lighting profile '{member}' is missing.";
            throw new FileNotFoundException(message, member);
        }

        global::AAReborn.Formats.Original.Models.XlModel lightingProfile = XlModel.Read(lightingProfileBytes);

        return new CharacterLightingState(lightingProfile);
    }

    internal void Reset()
    {
        for (int lightIndex = 0; lightIndex < _matrices.Length; lightIndex++)
        {
            _matrices[lightIndex] = Profile.Lights[lightIndex].OriginalMatrix;
            _yaw[lightIndex] = Profile.Lights[lightIndex].Yaw ?? 0;
        }
        Changed?.Invoke();
    }

    internal void Rotate(int nativeRandom)
    {
        if ((uint)nativeRandom > NativeRandomMaximum)
        {
            throw new ArgumentOutOfRangeException(nameof(nativeRandom));
        }
        // 483870: one draw for all lights, with the original float32 constants.
        // X87 keeps the products wider until the single FSTP to float32.
        float delta = (float)(nativeRandom * (double)NativeRandomReciprocal * DegreesPerRevolution * RadiansPerDegree);
        for (int lightIndex = 0; lightIndex < _matrices.Length; lightIndex++)
        {
            var light = Profile.Lights[lightIndex];
            _yaw[lightIndex] += delta;
            float yaw = _yaw[lightIndex];
            float pitch = light.Pitch ?? 0;
            float roll = light.Roll ?? 0;
            _matrices[lightIndex] = Matrix.CreateFromYawPitchRoll(yaw, pitch, roll);
            _matrices[lightIndex].Translation = light.Translation ?? System.Numerics.Vector3.Zero;
        }
        Changed?.Invoke();
    }

    internal void CopyOrientationFrom(CharacterLightingState sourceLightingState)
    {
        if (_matrices.Length != sourceLightingState._matrices.Length)
        {
            throw new InvalidDataException("The paired original light sets have different sizes.");
        }

        Array.Copy(sourceLightingState._matrices, _matrices, _matrices.Length);
        Array.Copy(sourceLightingState._yaw, _yaw, _yaw.Length);
        Changed?.Invoke();
    }

    internal Vector3 Direction(int profileLightIndex)
    {
        var matrix = _matrices[profileLightIndex];

        float directionX = -matrix.M31;
        float directionY = -matrix.M32;
        float directionZ = -matrix.M33;

        return new Vector3(directionX, directionY, directionZ).Normalized();
    }

    internal Vector3 ShadowDirection
    {
        get
        {
            for (int lightIndex = 0; lightIndex < Profile.Lights.Count; lightIndex++)
            {
                if (Profile.Lights[lightIndex].EngineKind == ShadowLightKind)
                {
                    return Direction(lightIndex);
                }
            }

            return Vector3.Zero;
        }
    }

    internal Vector3 GlobalAmbient
    {
        get
        {
            float ambientRed = (Profile.GlobalAmbient >> RedChannelShift & byte.MaxValue) / (float)byte.MaxValue;
            float ambientGreen = (Profile.GlobalAmbient >> GreenChannelShift & byte.MaxValue) / (float)byte.MaxValue;
            float ambientBlue = (Profile.GlobalAmbient & byte.MaxValue) / (float)byte.MaxValue;

            return new(ambientRed,
        ambientGreen, ambientBlue);
        }
    }

    internal IEnumerable<int> OrdinaryLights
    {
        get
        {
            return Enumerable.Range(0, Profile.Lights.Count)
        .Where(
            lightIndex => Profile.Lights[lightIndex].EngineKind is not (ExcludedOrdinaryLightKind or ShadowLightKind) && (Profile.Lights[lightIndex].Flags & ExcludedOrdinaryLightFlag) == 0)
                .Take(MaximumOrdinaryLights);
        }
    }
}

internal sealed record CharacterLightingBinding(CharacterLightingState Actor, CharacterLightingState ShadowSource);
