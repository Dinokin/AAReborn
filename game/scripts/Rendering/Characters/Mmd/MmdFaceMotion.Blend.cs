using AAReborn.Formats.Mmd;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters.Mmd;

internal sealed unsafe partial class MmdFaceMotion
{
    internal Blend CaptureBlend()
    {
        ReadOnlySpan<float> weights = _weights;

        return new Blend(new AuthoredShapes(_baseFace), weights.ToArray());
    }

    internal PhotoFaceSettings InspectorFace(PhotoFaceSettings face)
    {
        ReadOnlySpan<float> weights = _weights;
        CharacterFaceExpression expression = face.Expression;

        if (HasEyeMotion)
        {
            NativeFace.EyeAngles gaze = expression.PhotoGaze;

            fixed (EyeJoint* joints = _eyes)
            {
                VmdMotion.Native->ReadGaze(_rig.Handle, joints, _eyes.Length, ref gaze);
            }

            var limit = (Vector2)PhotoFaceSettings.GazeLimitDegrees;
            Vector2 left = gaze.Left.Clamp(-limit, limit);
            Vector2 right = gaze.Right.Clamp(-limit, limit);

            expression = expression with
            {
                PhotoGazeDegrees = left,
                PhotoRightGazeDegrees = right == left ? null : right
            };
        }

        if (!UsesPalette)
            return face with
            {
                Expression = expression
            };

        // The single-choice controls summarize the mix. Rendering uses the original weights.
        int mouth = Strongest(weights, Pose.OpenA, Pose.RaisedLeftCorner);
        int eyes = Strongest(weights, Pose.SmileLeft, Pose.WideLeft);
        int brow = Strongest(weights, Pose.RaisedLeftBrow, Pose.AuthoredLeftMouth);
        float openness = mouth < 0 ? face.Mouth * (1 - weights[(int)Pose.ClosedMouth]) : FixedShapes[mouth].Openness * weights[mouth];
        float tongue = weights[(int)Pose.TongueOut];

        return face with
        {
            Expression = expression with
            {
                Mouth = mouth < 0 ? expression.Mouth : FixedShapes[mouth].Expression,
                Eyes = eyes < 0 ? expression.Eyes : FixedShapes[eyes].Expression,
                Brow = brow < 0 ? expression.Brow : FixedShapes[brow].Expression,
                Blush = weights[(int)Pose.Blush] > 0 ? weights[(int)Pose.Blush] : expression.Blush,
                BlushLines = weights[(int)Pose.BlushLines] > 0 ? weights[(int)Pose.BlushLines] : expression.BlushLines,
                TearMode = weights[(int)Pose.Tears] > 0 ? expression.TearMode | (int)CharacterFaceEffects.TearMode.Tears : expression.TearMode
            },
            LeftEye = Eyelid(Pose.BlinkLeft, face.LeftEye),
            RightEye = Eyelid(Pose.BlinkRight, face.RightEye),
            Mouth = openness,
            Tongue = tongue > 0 ? tongue * CharacterFaceAnimation.MaximumOpenness : face.Tongue
        };

        float Eyelid(Pose blink, float initial)
        {
            float amount = initial * (1 - _weights[(int)blink]);

            for (int slot = (int)blink + 2; slot < (int)Pose.WideLeft; slot += 2)
                amount += (FixedShapes[slot].Openness - initial) * _weights[slot];

            return Mathf.Clamp(amount, 0, CharacterFaceAnimation.MaximumOpenness);
        }

        static int Strongest(ReadOnlySpan<float> weights, Pose first, Pose end)
        {
            int selected = -1;
            float strongest = 0;

            for (var slot = (int)first; slot < (int)end; slot++)
            {
                if (weights[slot] <= strongest)
                    continue;

                strongest = weights[slot];
                selected = slot;
            }

            return selected;
        }
    }

    internal readonly record struct AuthoredShapes
    {
        internal AuthoredShapes(PhotoFaceSettings face)
        {
            Mouth = face.Expression.Mouth;
            Eyes = face.Expression.Eyes;
            Brow = face.Expression.Brow;
            Opening = face.Mouth;
            LeftEye = BrowOpening = face.LeftEye;
            RightEye = face.RightEye;
        }

        internal int Mouth { get; init; }
        internal int Eyes { get; init; }
        internal int Brow { get; init; }
        internal float Opening { get; init; }
        internal float LeftEye { get; init; }
        internal float RightEye { get; init; }
        internal float BrowOpening { get; init; }
    }

    internal sealed record Blend(AuthoredShapes Shapes, float[] Weights)
    {
        internal const int WeightCount = (int)Pose.Count;

        internal void Apply(CharacterModel.MotionRig rig, CharacterFaceExpression expression)
        {
            rig.FaceAnimation?.PreparePalette(Shapes);
            rig.FaceAnimation?.ApplyPalette(Weights.AsSpan(0, (int)Pose.ClosedMouth));
            rig.FaceEffects?.Apply(expression, Effects(Weights));
        }

        internal Blend Edit(PhotoFaceSettings before, PhotoFaceSettings after)
        {
            var edits = new AuthoredShapes(after);
            bool eyes = before.Expression.Eyes != edits.Eyes;
            bool left = eyes || before.LeftEye != edits.LeftEye;
            bool right = eyes || before.RightEye != edits.RightEye;
            bool brow = before.Expression.Brow != edits.Brow;
            bool mouth = before.Expression.Mouth != edits.Mouth || before.Mouth != edits.Opening;
            bool blush = before.Expression.Blush != after.Expression.Blush;
            bool lines = before.Expression.BlushLines != after.Expression.BlushLines;
            bool tears = CharacterFaceEffects.TearsVisible(before.Expression.TearMode) != CharacterFaceEffects.TearsVisible(after.Expression.TearMode);

            if (!left && !right && !brow && !mouth && !blush && !lines && !tears)
                return this;

            var weights = (float[])Weights.Clone();
            AuthoredShapes shapes = Shapes;

            if (mouth)
            {
                weights.AsSpan(0, (int)Pose.BlinkLeft).Clear();
                weights[(int)Pose.AuthoredLeftMouth] = 1;
                weights[(int)Pose.AuthoredRightMouth] = 1;

                shapes = shapes with
                {
                    Mouth = edits.Mouth,
                    Opening = edits.Opening
                };
            }

            if (left)
            {
                OverrideSide(Pose.BlinkLeft, Pose.RaisedLeftBrow, Pose.AuthoredLeftEye);

                shapes = shapes with
                {
                    LeftEye = edits.LeftEye
                };
            }

            if (right)
            {
                OverrideSide(Pose.BlinkRight, Pose.RaisedLeftBrow, Pose.AuthoredRightEye);

                shapes = shapes with
                {
                    RightEye = edits.RightEye
                };
            }

            if (eyes)
                shapes = shapes with
                {
                    Eyes = edits.Eyes
                };

            if (brow)
            {
                weights.AsSpan((int)Pose.RaisedLeftBrow, Pose.AuthoredLeftMouth - Pose.RaisedLeftBrow).Clear();
                weights[(int)Pose.AuthoredLeftBrow] = 1;
                weights[(int)Pose.AuthoredRightBrow] = 1;

                shapes = shapes with
                {
                    Brow = edits.Brow,
                    BrowOpening = edits.BrowOpening
                };
            }

            if (blush)
                weights[(int)Pose.Blush] = 0;

            if (lines)
                weights[(int)Pose.BlushLines] = 0;

            if (tears)
                weights[(int)Pose.Tears] = 0;

            return new Blend(shapes, weights);

            void OverrideSide(Pose first, Pose end, Pose authored)
            {
                for (var slot = (int)first; slot < (int)end; slot += 2)
                    weights[slot] = 0;

                weights[(int)authored] = 1;
            }
        }
    }
}