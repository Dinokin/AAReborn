using AAReborn.Content.Original;
using AAReborn.Gameplay.Encounters;
using AAReborn.Poser;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.HighDetail.Encounter;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Rendering.Poser.Motion;
using AAReborn.Rendering.Poser.Playback;

namespace AAReborn.Rendering.Poser.Actors;

internal sealed class PoserEncounterFace
{
    private readonly CharacterFaceExpression[] _expressions;
    private readonly bool _highlights;
    private readonly bool _lips;
    private readonly float _mouth;
    private readonly ulong _seed;
    private readonly float _tongue;
    private readonly float? _tongueSample;
    private NativeFace.PositionFace _clock;
    private float _mouthSample;
    private EncounterEndingPhase _phase;

    internal PoserEncounterFace(PoserMotionSources sources, Performer player, SequenceClip clip, EncounterMotion.PositionSource source)
    {
        int gender = player.Actor!.Document.Gender;
        EncounterExpressions expressions = sources.Expressions(gender);
        var role = new EncounterFaceRole(source.Style, !clip.Secondary);
        EncounterExpressionAction action = role.Action();
        int seed = clip.Link.GetHashCode() ^ player.Entry.Item.Id.GetHashCode();
        var random = new Random(seed);
        _seed = (uint)seed;
        _lips = (player.Tracks.Channels & MotionChannels.Lips) != 0;
        _highlights = gender == 1;
        _expressions = new CharacterFaceExpression[source.Ending ? (int)EncounterEndingPhase.Recovery + 1 : 1];
        PhotoFaceSettings pose = player.Entry.Item.Pose.Face;
        _mouth = _lips ? 0 : pose.Mouth;
        _tongue = pose.Tongue;
        _tongueSample = pose.Expression.PhotoTongueSample;
        CharacterFaceExpression expression = pose.Expression;
        EncounterEyeOpenness eyes = sources.EncounterEyes;

        // DEVIATION: Poser has no relationship, mood or voice session. Use the neutral table choices for each role.
        for (var index = 0; index < _expressions.Length; index++)
        {
            var phase = (EncounterEndingPhase)index;
            EncounterExpressionState state = role.State(phase, action);
            EncounterEyeTiming timing = role.Timing(phase, (float)clip.Speed);
            int? limit = eyes.SelectLimit(role, timing, EncounterEyeCondition.Neutral, random);
            expression = expressions.SelectState(state, action, EncounterExpressionCondition.None, random) ?? expression;

            _expressions[index] = expression with
            {
                EyeOpenness = limit ?? expression.EyeOpenness,
                PhotoGazeDegrees = pose.Expression.PhotoGazeDegrees,
                PhotoRightGazeDegrees = pose.Expression.PhotoRightGazeDegrees,
                Mouth = _lips ? expression.Mouth : pose.Expression.Mouth,
                MouthOpenness = _lips ? expression.MouthOpenness : pose.Expression.MouthOpenness,
                MouthMinimum = _lips ? expression.MouthMinimum : pose.Expression.MouthMinimum,
                TimedMouthStart = _lips ? expression.TimedMouthStart : null
            };
        }
    }

    internal unsafe void Apply(PoserCharacter actor, EncounterMotion.FaceSample sample, bool changed)
    {
        ref readonly CharacterFaceExpression expression = ref _expressions[(int)sample.Phase];

        if (changed || _phase != sample.Phase)
        {
            _phase = sample.Phase;
            _clock = default;
            actor.SelectEncounterFace(expression);
        }

        float mouth = _mouth;

        if (expression.TimedMouthStart is { } start)
        {
            var transition = new CharacterExpressionTransition();
            transition.Advance(0, new NativeFace.MouthTiming(start, sample.RelativeFrame, CharacterFaceAnimation.TimedMouthCycleFrames));
            mouth = transition.MouthSample;
        }

        _mouthSample = mouth;
        CharacterModel.MotionRig rig = actor.SequenceRig;

        var input = new NativeFace.ExpressionInput
        {
            Rig = rig.Face.Handle,
            Limits = new NativeFace.Width(expression.MouthWidthMaximum, expression.MouthWidthMinimum, _lips ? mouth : 0),
            EyeScale = expression.NarrowEyes ? CharacterConversationGaze.NarrowEyeScale : 1,
            Mode = _highlights ? NativeFace.HighlightMode.Seek : NativeFace.HighlightMode.Clear
        };

        NativeFace.Runtime->SamplePositionFace(ref _clock, sample.Seconds, _seed, input);
        rig.Controller?.ApplyEditorExpression(_clock.Openness, mouth, rig.FaceAnimation, 0);

        if (rig.Tongue is { } tongue)
        {
            if (_lips)
                tongue.Apply(mouth);
            else
                tongue.ApplyPhoto(mouth, _tongue, _tongueSample);
        }
    }

    internal PoserFaceSample.Encounter Capture()
    {
        ref readonly CharacterFaceExpression expression = ref _expressions[(int)_phase];

        return new PoserFaceSample.Encounter
        {
            Eyes = expression.Eyes,
            Brow = expression.Brow,
            Mouth = expression.Mouth,
            EyeLimit = expression.EyeOpenness,
            Blink = _clock.Openness,
            MouthLimit = expression.MouthOpenness,
            MouthMinimum = expression.MouthMinimum,
            MouthSample = _mouthSample,
            Timed = expression.TimedMouthStart.HasValue
        };
    }

    internal PhotoFaceSettings InspectorFace(PhotoFaceSettings pose)
    {
        ref readonly CharacterFaceExpression sampled = ref _expressions[(int)_phase];
        const float maximum = CharacterFaceAnimation.MaximumOpenness;
        float eyes = _clock.Openness * sampled.EyeOpenness / maximum;

        return pose with
        {
            Expression = pose.Expression with
            {
                Blush = sampled.Blush,
                BlushLines = sampled.BlushLines,
                TearMode = sampled.TearMode == 0 && sampled.Tears ? (int)CharacterFaceEffects.TearMode.Tears : sampled.TearMode,
                EyeHighlights = sampled.EyeHighlights,
                Eyes = (uint)sampled.Eyes < PhotoFaceSettings.EyeExpressionCount ? sampled.Eyes : pose.Expression.Eyes,
                Brow = (uint)sampled.Brow < PhotoFaceSettings.BrowExpressionCount ? sampled.Brow : pose.Expression.Brow,
                Mouth = (uint)sampled.Mouth < PhotoFaceSettings.MouthExpressionCount ? sampled.Mouth : pose.Expression.Mouth
            },
            LeftEye = eyes,
            RightEye = eyes,
            Mouth = _lips ? sampled.MouthMinimum : pose.Mouth,
            Tongue = _lips ? 0 : pose.Tongue
        };
    }

    internal unsafe void Release(PoserCharacter actor)
    {
        _clock = default;

        var input = new NativeFace.ExpressionInput
        {
            Rig = actor.SequenceRig.Face.Handle,
            EyeScale = 1
        };

        NativeFace.Runtime->SamplePositionFace(ref _clock, 0, _seed, input);
    }
}