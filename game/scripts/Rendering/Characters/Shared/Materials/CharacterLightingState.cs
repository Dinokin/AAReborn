using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Models;
using Godot;
using Matrix = System.Numerics.Matrix4x4;

namespace AAReborn.Rendering.Characters.Shared.Materials;

// XL matrices are row-vector Direct3D matrices. The native updater uses their
// third row as the outgoing ray; shading uses its normalized negative.
internal sealed class CharacterLightingState
{
    internal const int MaximumOrdinaryLights = 3;
    private const int ConversationDayLighting = 3;
    private const int ConversationEveningLighting = 4;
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
    private readonly int[] _ordinaryLights;
    private readonly Basis _orientation;
    private readonly int _shadowLight = -1;
    private readonly float[] _yaw;

    internal CharacterLightingState(XlModel profile, Basis? orientation = null)
    {
        Profile = profile;
        _orientation = orientation ?? Basis.Identity;
        _matrices = new Matrix[profile.Lights.Count];
        _yaw = new float[profile.Lights.Count];
        Span<int> ordinary = stackalloc int[MaximumOrdinaryLights];
        var count = 0;

        for (var index = 0; index < profile.Lights.Count; index++)
        {
            XlLight light = profile.Lights[index];

            if (light.EngineKind == ShadowLightKind)
            {
                if (_shadowLight < 0)
                    _shadowLight = index;
            }
            else if (count < ordinary.Length && light.EngineKind != ExcludedOrdinaryLightKind && (light.Flags & ExcludedOrdinaryLightFlag) == 0)
            {
                ordinary[count++] = index;
            }
        }

        _ordinaryLights = ordinary[..count].ToArray();
        Reset();
    }

    internal XlModel Profile { get; }

    internal Vector3 ShadowDirection { get; private set; }

    internal Vector3 GlobalAmbient
    {
        get
        {
            float ambientRed = ((Profile.GlobalAmbient >> RedChannelShift) & byte.MaxValue) / (float)byte.MaxValue;
            float ambientGreen = ((Profile.GlobalAmbient >> GreenChannelShift) & byte.MaxValue) / (float)byte.MaxValue;
            float ambientBlue = (Profile.GlobalAmbient & byte.MaxValue) / (float)byte.MaxValue;

            return new Vector3(ambientRed, ambientGreen, ambientBlue);
        }
    }

    internal ReadOnlySpan<int> OrdinaryLights => _ordinaryLights;

    internal event Action? Changed;
    internal event Action<CharacterLightingState?, CharacterLightingState?>? ShadowChanged;

    internal static int ConversationProfile(bool evening) => evening ? ConversationEveningLighting : ConversationDayLighting;

    internal static CharacterLightingState Load(int selector) => new(ReadProfile(selector));

    internal static XlModel ReadProfile(int selector)
    {
        if ((uint)selector > MaximumProfileSelector)
            throw new ArgumentOutOfRangeException(nameof(selector));

        string archive = selector == 0 ? "jg2e01_00_00" : "jg2p01_00_00";
        FormattableString lightingProfileNameFormat = $"L{selector:00}_00_00_00.xl";
        string member = FormattableString.Invariant(lightingProfileNameFormat);
        byte[]? lightingProfileBytes = Assets.Instance.ReadMember(archive, member);

        if (lightingProfileBytes is null)
        {
            var message = $"The original lighting profile '{member}' is missing.";

            throw new FileNotFoundException(message, member);
        }

        return XlModel.Read(lightingProfileBytes);
    }

    internal void Reset()
    {
        for (var lightIndex = 0; lightIndex < _matrices.Length; lightIndex++)
        {
            _matrices[lightIndex] = Profile.Lights[lightIndex].OriginalMatrix;
            _yaw[lightIndex] = Profile.Lights[lightIndex].Yaw ?? 0;
        }

        PublishDirections();
    }

    internal void Rotate(int nativeRandom, CharacterLightingState? pairedActor = null, CharacterLightingState? pairedProp = null)
    {
        if ((uint)nativeRandom > NativeRandomMaximum)
            throw new ArgumentOutOfRangeException(nameof(nativeRandom));

        // 483870: one draw for all lights, with the original float32 constants.
        // X87 keeps the products wider until the single FSTP to float32.
        var delta = (float)(nativeRandom * (double)NativeRandomReciprocal * DegreesPerRevolution * RadiansPerDegree);

        for (var lightIndex = 0; lightIndex < _matrices.Length; lightIndex++)
        {
            XlLight light = Profile.Lights[lightIndex];
            _yaw[lightIndex] += delta;
            float yaw = _yaw[lightIndex];
            float pitch = light.Pitch ?? 0;
            float roll = light.Roll ?? 0;
            _matrices[lightIndex] = Matrix.CreateFromYawPitchRoll(yaw, pitch, roll);
            _matrices[lightIndex].Translation = light.Translation ?? System.Numerics.Vector3.Zero;
        }

        PublishDirections(pairedActor, pairedProp);
    }

    internal void CopyOrientationFrom(CharacterLightingState sourceLightingState)
    {
        if (_matrices.Length != sourceLightingState._matrices.Length)
            throw new InvalidDataException("The paired original light sets have different sizes.");

        Array.Copy(sourceLightingState._matrices, _matrices, _matrices.Length);
        Array.Copy(sourceLightingState._yaw, _yaw, _yaw.Length);
        PublishDirections();
    }

    private void PublishDirections(CharacterLightingState? pairedActor = null, CharacterLightingState? pairedProp = null)
    {
        if (_shadowLight >= 0)
            ShadowDirection = Direction(_shadowLight);

        Changed?.Invoke();
        ShadowChanged?.Invoke(pairedActor, pairedProp);
    }

    internal Vector3 Direction(int profileLightIndex)
    {
        Matrix matrix = _matrices[profileLightIndex];

        float directionX = -matrix.M31;
        float directionY = -matrix.M32;
        float directionZ = -matrix.M33;

        return (_orientation * new Vector3(directionX, directionY, directionZ)).Normalized();
    }
}

internal sealed record CharacterLightingBinding(CharacterLightingState Actor, CharacterLightingState ShadowSource);