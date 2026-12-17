using Godot;
using static AAReborn.Formats.Original.Models.TtyPreset;

namespace AAReborn.Characters.Rendering.Shared;

internal readonly record struct TtySpring(Vector3 Displacement, Vector3 Velocity)
{
    private const float ParticleMassScale = 0.5f;
    private const int UpperDisplacementIndex = 0;
    private const int LowerDisplacementIndex = 3;
    private const int UpperAngleIndex = 6;
    private const int LowerAngleIndex = 9;
    private const int OutputScaleIndex = 18;
    private const int AnchorMotionGainIndex = 21;
    private const int AnchorMotionLimitSquaredIndex = 22;
    private const int GravityIndex = 24;
    private const int DragIndex = 25;
    private const int StiffnessIndex = 28;
    private const int RadialDampingIndex = 30;
    private const int MassIndex = 31;
    private const int PositiveDepthScaleIndex = 32;
    private const int NegativeDepthScaleIndex = 33;
    private const int NegativeDepthSideScaleIndex = 34;
    private const int PositiveDepthSideScaleIndex = 35;

    internal static bool CanAdvance(Transform3D anchor, float[] parameters) => parameters[MassIndex] * ParticleMassScale > 0 && anchor.IsFinite() && !Mathf.IsZeroApprox(anchor.Basis.Determinant());

    internal TtySpring Advance(Transform3D anchor, float[] parameters, Vector3 motion, float delta)
    {
        float mass = parameters[MassIndex] * ParticleMassScale;
        Basis inverse = anchor.Basis.Inverse();
        var gravity = new Vector3(0, parameters[GravityIndex], 0);
        float maximumMotionSquared = Mathf.Max(0, parameters[AnchorMotionLimitSquaredIndex]);
        Vector3 limitedMotion = motion.LimitLength(Mathf.Sqrt(maximumMotionSquared));
        Vector3 acceleration = inverse * (gravity + limitedMotion * (parameters[AnchorMotionGainIndex] / mass));

        // The installed TTY groups use a zero-length spring with a fixed second particle.
        acceleration -= Displacement * (parameters[StiffnessIndex] / mass) + Velocity * (parameters[DragIndex] / mass);

        if (!Displacement.IsZeroApprox())
        {
            Vector3 direction = Displacement.Normalized();
            acceleration -= direction * (Velocity.Dot(direction) * parameters[RadialDampingIndex] / mass);
        }

        Vector3 velocity = Velocity + acceleration * delta;
        Vector3 displacement = (Displacement + velocity * delta).Clamp(Vector(parameters, LowerDisplacementIndex), Vector(parameters, UpperDisplacementIndex));

        return new TtySpring(displacement, velocity);
    }

    internal Transform3D Evaluate(Group outputGroup, float[] springParameters, Transform3D anchor, Transform3D pose)
    {
        Vector3 displacement = Displacement;
        Vector3 scale = Vector(springParameters, OutputScaleIndex);

        switch (outputGroup.Response)
        {
            case SpringResponse.Combined:
                Translate();
                Rotate();

                break;
            case SpringResponse.RotationOnly:
                Rotate();

                break;
            case SpringResponse.TranslationOnly:
                Translate();

                break;
            default:
                Translate();
                Rotate();

                break;
        }

        pose.Basis = pose.Basis.ScaledLocal(scale);

        return pose;

        void Translate()
        {
            Vector3 translationOffsetLocal = displacement * outputGroup.Translation;

            if (displacement.Y > 0)
                translationOffsetLocal.Y = displacement.Y * outputGroup.UpwardTranslation;

            pose.Origin = anchor * translationOffsetLocal;
            bool positiveDepth = translationOffsetLocal.Z > 0;
            float zDisplacementLimit = Vector(springParameters, positiveDepth ? UpperDisplacementIndex : LowerDisplacementIndex).Z;
            float ratio = zDisplacementLimit == 0 ? 0 : translationOffsetLocal.Z / zDisplacementLimit;
            float targetXyScale = springParameters[positiveDepth ? PositiveDepthSideScaleIndex : NegativeDepthSideScaleIndex];
            float xy = Mathf.Lerp(1, targetXyScale, ratio);
            float targetZScale = springParameters[positiveDepth ? PositiveDepthScaleIndex : NegativeDepthScaleIndex];
            float zScale = Mathf.Lerp(1, targetZScale, ratio);
            scale *= new Vector3(xy, xy, zScale);
        }

        void Rotate()
        {
            Vector3 upper = Vector(springParameters, UpperDisplacementIndex);
            Vector3 lower = Vector(springParameters, LowerDisplacementIndex);
            Vector3 upperAngles = Vector(springParameters, UpperAngleIndex);
            Vector3 lowerAngles = Vector(springParameters, LowerAngleIndex);
            float pitch = -Angle(displacement.Y, upper.Y, lower.Y, upperAngles.X, lowerAngles.X) * outputGroup.Rotation;
            float yaw = Angle(displacement.X, upper.X, lower.X, upperAngles.Y, lowerAngles.Y) * outputGroup.Rotation;
            pose.Basis *= new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch);
        }
    }

    internal static Vector3 Vector(float[] parameters, int firstComponentIndex) => new(parameters[firstComponentIndex], parameters[firstComponentIndex + 1], parameters[firstComponentIndex + 2]);

    private static float Angle(float position, float upper, float lower, float upperAngle, float lowerAngle)
    {
        float limit = position < 0 ? lower : upper;

        return limit == 0 ? 0 : position / limit * (position < 0 ? lowerAngle : upperAngle);
    }
}