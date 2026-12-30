using System.Text.Json;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;
using Preset = AAReborn.Rendering.Poser.NativeSequence.AvatarPreset;

namespace AAReborn.Rendering.Poser.Motion;

internal sealed partial class PoserGltfMotion
{
    private static readonly string[] Fingers =
    [
        "Thumb",
        "Index",
        "Middle",
        "Ring",
        "Little"
    ];

    private static readonly string[] FingerNames =
    [
        "Oya",
        "Hito",
        "Naka",
        "Kusuri",
        "Ko"
    ];

    private readonly Dictionary<Preset, Curve> _weights = [];
    private NativeSequence.AvatarCurve[] _faceCurves = [];
    private Curve? _look;
    internal bool Gaze => _look != null;
    internal bool Lips { get; private set; }
    internal bool Expression => Blinks || Brows;
    internal bool Blinks { get; private set; }
    internal bool Brows { get; private set; }

    private void Warn(string name)
    {
        if (_warnings.Count < 16)
            _warnings.Add(name);
    }

    private void ReadAvatar(JsonElement metadata, Joint[] joints)
    {
        if (metadata.GetProperty("specVersion").GetString() != "1.0")
            throw new InvalidDataException("Expected VRM Animation 1.0.");

        HashSet<Joint> used = [];

        if (metadata.TryGetProperty("humanoid", out JsonElement humanoid))
        {
            Dictionary<string, Joint> roles = new(StringComparer.Ordinal);

            foreach (JsonProperty mapping in humanoid.GetProperty("humanBones").EnumerateObject())
            {
                Joint source = Resolve(mapping.Value);
                roles.Add(mapping.Name, source);
                source.Human = HumanName(mapping.Name);

                if (source.Scale != null || (source.Position != null && mapping.Name != "hips") || !source.Rest.Basis.Scale.IsEqualApprox(Vector3.One))
                    throw new InvalidDataException($"Invalid VRMA transform channel for {mapping.Name}.");

                if (!source.Animated)
                    continue;

                if (source.Human == null)
                    Warn(mapping.Name);
                else
                    _body.Add(source);
            }

            foreach ((string role, Joint joint) in roles)
            {
                string? parent = ParentRole(role);

                while (parent != null && !roles.ContainsKey(parent))
                    parent = ParentRole(parent);

                if (parent == null)
                    continue;

                Joint? ancestor = joint.Parent;

                while (ancestor != null && !used.Contains(ancestor))
                    ancestor = ancestor.Parent;

                if (ancestor != roles[parent])
                    throw new InvalidDataException($"VRMA {role} must descend from {parent}.");
            }
        }

        if (metadata.TryGetProperty("lookAt", out JsonElement look))
        {
            Joint source = Resolve(look);

            if (source.Position != null || source.Scale != null)
                throw new InvalidDataException("LookAt accepts rotation only.");

            _look = source.Rotation;
        }

        if (metadata.TryGetProperty("expressions", out JsonElement expressions))
            foreach (JsonProperty group in expressions.EnumerateObject())
            {
                foreach (JsonProperty channel in group.Value.EnumerateObject())
                {
                    Joint source = Resolve(channel.Value);

                    if (source.Rotation != null || source.Scale != null)
                        throw new InvalidDataException($"VRMA expression '{channel.Name}' accepts translation only.");

                    if (source.Position == null)
                        continue;

                    if (group.Name != "preset" || !Enum.TryParse(channel.Name, true, out Preset preset) || !Enum.IsDefined(preset))
                    {
                        Warn(channel.Name);

                        continue;
                    }

                    _weights.Add(preset, source.Position);
                    Lips |= preset <= Preset.Oh;
                    Blinks |= preset is Preset.Blink or Preset.BlinkLeft or Preset.BlinkRight;
                    Brows |= preset >= Preset.Happy;
                }
            }

        foreach (Joint joint in joints)
        {
            if (joint.Animated && !used.Contains(joint))
                Warn(joint.Name);
        }

        Joint Resolve(JsonElement mapping)
        {
            Joint joint = joints[mapping.GetProperty("node").GetInt32()];

            if (!used.Add(joint))
                throw new InvalidDataException($"Repeated VRMA node '{joint.Name}'.");

            return joint;
        }
    }

    private static string? ParentRole(string role)
    {
        string side = role.StartsWith("left", StringComparison.Ordinal) ? "left" : "right";

        return role switch
        {
            "hips" => null,
            "spine" or "leftUpperLeg" or "rightUpperLeg" => "hips",
            "chest" => "spine",
            "upperChest" => "chest",
            "neck" or "leftShoulder" or "rightShoulder" => "upperChest",
            "head" => "neck",
            "leftUpperArm" or "rightUpperArm" => side + "Shoulder",
            "leftLowerArm" or "rightLowerArm" => side + "UpperArm",
            "leftHand" or "rightHand" => side + "LowerArm",
            "leftLowerLeg" or "rightLowerLeg" => side + "UpperLeg",
            "leftFoot" or "rightFoot" => side + "LowerLeg",
            "leftToes" or "rightToes" => side + "Foot",
            _ => null
        };
    }

    private static string? HumanName(string role)
    {
        string? center = role switch
        {
            "hips" => "Hip_010",
            "spine" => "Spin_010",
            "chest" => "Spin_020",
            "upperChest" => "Spin_021",
            "neck" => "Neck_01",
            "head" => "Neck_03",
            _ => null
        };

        if (center != null)
            return "a01_J_" + center;

        bool left = role.StartsWith("left", StringComparison.Ordinal);

        if (!left && !role.StartsWith("right", StringComparison.Ordinal))
            return null;

        char side = left ? 'L' : 'R';
        string limb = role[(left ? 4 : 5)..];

        return limb switch
        {
            "UpperLeg" => $"a01_J_Upleg{side}_010",
            "LowerLeg" => $"a01_J_Leg{side}_01",
            "Foot" => $"a01_J_Foot{side}_02",
            "Toes" => $"a01_J_Toes{side}_01",
            "Shoulder" => $"a01_J_Arm{side}_00",
            "UpperArm" => $"a01_J_Arm{side}_01",
            "LowerArm" => $"a01_J_Ude{side}_01",
            "Hand" => $"a01_J_Hand{side}_01",
            _ => Finger(limb, side)
        };
    }

    private static string? Finger(string limb, char side)
    {
        for (var index = 0; index < Fingers.Length; index++)
        {
            if (!limb.StartsWith(Fingers[index], StringComparison.Ordinal))
                continue;

            int joint = limb[Fingers[index].Length..] switch
            {
                "Metacarpal" when index == 0 => 1,
                "Proximal" => index == 0 ? 2 : 1,
                "Intermediate" when index != 0 => 2,
                "Distal" => 3,
                _ => 0
            };

            return joint == 0 ? null : $"a01_J_{FingerNames[index]}{side}_0{joint}";
        }

        return null;
    }

    private void BindFace()
    {
        _faceCurves = new NativeSequence.AvatarCurve[_weights.Count];
        var index = 0;

        foreach ((Preset preset, Curve curve) in _weights)
            _faceCurves[index++] = new NativeSequence.AvatarCurve(curve.Range, preset);
    }

    internal unsafe PhotoFaceSettings Face(float seconds, PhotoFaceSettings face, Channels channels)
    {
        CharacterFaceExpression shape = face.Expression;
        var pose = new NativeSequence.AvatarPose(shape.PhotoGazeDegrees, face.LeftEye, face.RightEye, face.Mouth, shape.Mouth, shape.Brow);

        fixed (float* times = _times)
        {
            fixed (Vector4* samples = _samples)
            {
                fixed (NativeSequence.AvatarCurve* curves = _faceCurves)
                {
                    var request = new NativeSequence.Face
                    {
                        Times = times,
                        Samples = samples,
                        Curves = curves,
                        Count = _faceCurves.Length,
                        Seconds = seconds,
                        Channels = channels,
                        Look = _look?.Range ?? default,
                        Limit = PhotoFaceSettings.GazeLimitDegrees
                    };

                    NativeSequence.Runtime->Expressions(request, ref pose);
                }
            }
        }

        shape = shape with
        {
            Mouth = pose.Mouth,
            Brow = pose.Brow,
            PhotoGazeDegrees = pose.Gaze,
            PhotoRightGazeDegrees = Gaze && (channels & Channels.Gaze) != 0 ? null : shape.PhotoRightGazeDegrees
        };

        return face with
        {
            Expression = shape,
            LeftEye = pose.Left,
            RightEye = pose.Right,
            Mouth = pose.Openness
        };
    }

    [Flags]
    internal enum Channels
    {
        None = 0,
        Lips = 1,
        Expression = 2,
        Gaze = 4
    }
}