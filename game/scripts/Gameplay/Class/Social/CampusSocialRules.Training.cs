using Actor = AAReborn.Gameplay.Class.Social.CampusSocialState.Actor;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialRules
{
    private const int BestTrainingOutcome = 3;
    private const float TrainingMinimumAverage = 0.1f;
    private const float TrainingMaximumAverage = 37.1f;
    private const float TrainingFirstAverageBoundary = 10f;
    private const float TrainingSecondAverageBoundary = 26.1f;
    private const float TrainingThirdAverageBoundary = 30.1f;
    private const int TrainingTicketCount = 100;

    private static readonly int[] TrainingMoodWeights =
    [
        35,
        20,
        25,
        10,
        5,
        0,
        15,
        40,
        30
    ];

    private static readonly int[] TrainingGain =
    [
        -4,
        2,
        4,
        6
    ];

    private static readonly int[] MixedClubGain =
    [
        -1,
        0,
        1,
        2
    ];

    internal void ApplyTrainingMood(int activityMoodRow, Actor moodOwner, Func<int> draw)
    {
        ApplyMood(_trainingMood[activityMoodRow], 0, moodOwner, draw);
    }

    internal int CompleteTraining(int trainingKind, int clubCategory, Actor actor, Func<int> draw)
    {
        // 569370 reads current mood tokens, runs 56A680's outcome lottery, then dispatches 56A880.
        float average = actor.Mood.CurrentAverage(TrainingMoodWeights);
        int outcomeTier = actor.IsPlayer && AdditionalFlag("max_training_bonus") ? BestTrainingOutcome : PickActivityOutcomeTier(average, draw);
        ApplyTrainingGains(trainingKind, clubCategory, outcomeTier, actor);
        int trainingMoodRow = 58 + outcomeTier;
        ApplyTrainingMood(trainingMoodRow, actor, draw);

        return outcomeTier;
    }

    internal static void ApplyTrainingGains(int trainingKind, int clubCategory, int outcomeTier, Actor actor)
    {
        int gain = TrainingGain[outcomeTier];

        (int intelligence, int strength) = (trainingKind, clubCategory) switch
        {
            (0, _) or (2, 5 or 6) => (gain, -2),
            (1, _) or (2, < 5) => (-2, gain),
            _ => (MixedClubGain[outcomeTier], MixedClubGain[outcomeTier])
        };

        actor.Train(intelligence, strength, clubCategory);
    }

    internal static int PickActivityOutcomeTier(float average, Func<int> draw)
    {
        if (average < TrainingMinimumAverage || average >= TrainingMaximumAverage)
            return average >= TrainingMaximumAverage ? BestTrainingOutcome : 0;

        (int high, int highCount) = average switch
        {
            < TrainingFirstAverageBoundary => (1, 50),
            < TrainingSecondAverageBoundary => (2, 30),
            < TrainingThirdAverageBoundary => (2, 70),
            _ => (3, 50)
        };

        Span<int> tickets = stackalloc int[TrainingTicketCount];
        tickets[..highCount].Fill(high);
        tickets[highCount..].Fill(high - 1);
        CampusRandom.ShuffleSpan(tickets, draw);

        return tickets[draw() % tickets.Length];
    }
}