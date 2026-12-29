using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusAmbienceObservation(int PlayerSeat, int PlayerRoom, int PlayerGender)
{
    internal int? ConversationPartner { get; init; }
    internal int? ConversationAction { get; init; }
    internal CampusSocialOutcome? FightOutcome { get; init; }
    internal bool FightActive { get; init; }
    internal bool PlayerBusy { get; init; }
    internal bool IsRenderedEncounterForced { get; init; }
    internal Func<CampusMusicPlayback>? ReadPlayback { get; init; }
}

internal sealed record CampusAmbienceCheckpoint(uint Delay, uint Elapsed, uint SampleElapsed, int LastWinningScore)
{
    internal int Category { get; init; }
    internal double MillisecondFraction { get; init; }
    internal bool ResampleAfterOverride { get; init; }
    internal bool Initialized { get; init; }
}

// This controller contains no audio or Godot dependencies. Tick consumes the original
// engine's elapsed milliseconds, not an accelerated in-game calendar interval.
internal sealed class CampusMusicTiming
{
    private const int MillisecondsPerSecond = 1000;
    private const int FemaleGender = 1;
    private const int MinimumMusicDelayMilliseconds = 15000;
    private const int MusicDelayChoices = 10001;
    private const uint MusicSampleIntervalMilliseconds = 5000;
    private const long LargeMusicScoreDifference = 10;
    private const long ModerateMusicScoreDifference = 5;
    private const float LargeMusicDelayScale = 0.5f;
    private const float ModerateMusicDelayScale = 0.3f;
    private const int ImmediateMusicFadeMilliseconds = 300;
    private const int RegularMusicFadeMilliseconds = 1500;
    private readonly Func<int> _draw;

    private readonly List<CampusMusicOccupant> _occupants = new(GameSession.SeatCount);
    private bool _initialized;
    private double _millisecondFraction;
    private bool _resampleAfterOverride;

    internal CampusMusicTiming(Func<int>? draw = null) => _draw = draw ?? CampusRandom.Draw;

    internal uint DelayMilliseconds { get; private set; }

    internal uint ElapsedMilliseconds { get; private set; }

    internal uint SampleElapsedMilliseconds { get; private set; }

    internal int LastWinningScore { get; private set; }

    internal int? UpcomingTrack { get; private set; }

    internal int Category { get; private set; } = CampusMusicRules.EmptyRoomCategory;

    internal CampusAmbienceCheckpoint CaptureCheckpoint() => new(DelayMilliseconds, ElapsedMilliseconds, SampleElapsedMilliseconds, LastWinningScore)
    {
        Category = Category,
        MillisecondFraction = _millisecondFraction,
        ResampleAfterOverride = _resampleAfterOverride,
        Initialized = _initialized
    };

    internal void RestoreCheckpoint(CampusAmbienceCheckpoint checkpoint)
    {
        DelayMilliseconds = checkpoint.Delay;
        ElapsedMilliseconds = checkpoint.Elapsed;
        SampleElapsedMilliseconds = checkpoint.SampleElapsed;
        LastWinningScore = checkpoint.LastWinningScore;
        Category = checkpoint.Category;
        _millisecondFraction = checkpoint.MillisecondFraction;
        _resampleAfterOverride = checkpoint.ResampleAfterOverride;
        _initialized = checkpoint.Initialized;
    }

    internal static CampusMusicRequest? ResolveRestoredTrack(CampusMusicSnapshot snapshot)
    {
        CampusMusicSelection selected = CampusMusicRules.Resolve(snapshot);

        return selected.SuppressEvaluation ? null : new CampusMusicRequest(selected.TrackId, 0);
    }

    private void ResetDelay()
    {
        int random = _draw();

        if (random < 0)
            throw new InvalidOperationException("Native rand sample must be nonnegative.");

        DelayMilliseconds = (uint)(MinimumMusicDelayMilliseconds + random % MusicDelayChoices);
        SampleElapsedMilliseconds = 0;
        ElapsedMilliseconds = 0;
        _initialized = true;
    }

    internal CampusMusicRequest? Tick(CampusWorld world, CampusSocialState social, CampusAmbienceObservation observed, double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
            return null;

        double milliseconds = seconds * MillisecondsPerSecond + _millisecondFraction;
        var elapsedMilliseconds = (uint)Math.Min(milliseconds, uint.MaxValue);
        _millisecondFraction = milliseconds - elapsedMilliseconds;

        _occupants.Clear();

        return Tick(Observe(world, social, observed, _occupants), elapsedMilliseconds);
    }

    internal static CampusMusicSnapshot Observe(CampusWorld world, CampusSocialState social, CampusAmbienceObservation observed) => Observe(world, social, observed, new List<CampusMusicOccupant>());

    private static CampusMusicSnapshot Observe(CampusWorld world, CampusSocialState social, CampusAmbienceObservation observed, List<CampusMusicOccupant> occupants)
    {
        foreach ((int seat, CampusActorLocation location) in world.Locations)
        {
            if (seat == observed.PlayerSeat || location.Room != observed.PlayerRoom)
                continue;

            CampusAiActivity activity = social.ActiveAutonomy?.ReadAiActivity(seat) ?? CampusAiActivity.Initial;

            if (observed.ConversationPartner == seat && observed.ConversationAction is { } action)
                activity = activity with
                {
                    AiState = CampusMusicRules.ExecutingAiState,
                    ActionId = action
                };

            if (observed.FightOutcome is { } fight && (fight.InitiatorSeat == seat || fight.RecipientSeat == seat))
                activity = activity with
                {
                    AiState = CampusMusicRules.ExecutingAiState,
                    ActionId = (int)CampusAction.Fight
                };

            occupants.Add(new CampusMusicOccupant(seat, location.Room, social.MoodAxis(seat), social.PopularityTier(seat), activity.AiState, activity.ActionId, activity.IsEncounterActive, social.LeadingRelationshipAxis(seat, observed.PlayerSeat)));
        }

        CampusMusicPlayback playback = observed.ReadPlayback?.Invoke() ?? new CampusMusicPlayback(CampusMusicRules.DefaultTrack, CampusMusicRules.NoTrack, false, false);
        CampusAiActivity playerActivity = social.ActiveAutonomy?.ReadAiActivity(observed.PlayerSeat) ?? CampusAiActivity.Initial;

        if (observed.ConversationAction is { } conversation)
            playerActivity = playerActivity with
            {
                AiState = CampusMusicRules.ExecutingAiState,
                ActionId = conversation
            };

        if (observed.FightActive)
            playerActivity = playerActivity with
            {
                AiState = CampusMusicRules.ExecutingAiState,
                ActionId = (int)CampusAction.Fight
            };

        return new CampusMusicSnapshot(observed.PlayerSeat, observed.PlayerRoom, observed.PlayerGender == FemaleGender, occupants)
        {
            PlayerAiState = playerActivity.AiState,
            PlayerAction = playerActivity.ActionId,
            PlayerAnimationLocked = observed.ConversationAction.HasValue || observed.PlayerBusy,
            IsPlayerEncounterActive = playerActivity.IsEncounterActive,
            IsEncounterForced = observed.IsRenderedEncounterForced || (playerActivity.IsEncounterActive && (playerActivity.ForcedEncounterAggressor || playerActivity.ForcedEncounterRecipient)),
            ForceMoodSix = CampusSocialRules.AdditionalFlag("everyone_in_mood"),
            CurrentTrack = playback.CurrentTrack,
            PendingTrack = playback.PendingTrack,
            IsPlaying = playback.IsPlaying,
            TransitionPending = playback.TransitionPending
        };
    }

    internal CampusMusicRequest? Tick(CampusMusicSnapshot snapshot, uint elapsedMilliseconds)
    {
        UpcomingTrack = null;
        CampusMusicSelection selected = CampusMusicRules.Resolve(snapshot);

        if (selected.SuppressEvaluation)
            return null;

        if (!_initialized)
            ResetDelay();

        if (selected.ImmediateTrack is int immediate)
        {
            bool priorityTrack = IsPriorityOverride(immediate);

            if (Category != selected.Category || _resampleAfterOverride != priorityTrack)
                ResetDelay();

            Category = selected.Category;
            _resampleAfterOverride = priorityTrack;

            bool direct = selected.Reason switch
            {
                CampusMusicReason.PlayerEncounter or CampusMusicReason.PlayerFight or CampusMusicReason.PlayerOtherAction or CampusMusicReason.RoomFight or CampusMusicReason.RoomOtherAction => true,
                CampusMusicReason.EvaluationSuppressed or CampusMusicReason.RoomMood or CampusMusicReason.RoomEncounter or CampusMusicReason.TeacherMood or CampusMusicReason.SingleRelationship or CampusMusicReason.PrivateRoomAlone or CampusMusicReason.UnlockedPlayerAlone or CampusMusicReason.RestartCurrent => false,
                _ => throw new ArgumentOutOfRangeException(nameof(selected.Reason))
            };

            bool matches = snapshot.CurrentTrack == immediate || snapshot.PendingTrack == immediate;

            if (matches && (direct || snapshot.IsPlaying || snapshot.TransitionPending))
                return null;

            return new CampusMusicRequest(immediate, ImmediateMusicFadeMilliseconds);
        }

        SampleElapsedMilliseconds = unchecked(SampleElapsedMilliseconds + elapsedMilliseconds);

        if (SampleElapsedMilliseconds >= MusicSampleIntervalMilliseconds)
        {
            long scoreChange = (long)LastWinningScore - selected.Score;
            long difference = Math.Abs(scoreChange);

            // Exact float constants in AA2Play: 00711884=0.5f, 00736478=0.3f.
            if (difference >= LargeMusicScoreDifference)
                DelayMilliseconds = (uint)(DelayMilliseconds * LargeMusicDelayScale);
            else if (difference >= ModerateMusicScoreDifference)
                DelayMilliseconds = (uint)(DelayMilliseconds * ModerateMusicDelayScale);

            LastWinningScore = selected.Score;
            SampleElapsedMilliseconds = 0;
        }

        ElapsedMilliseconds = unchecked(ElapsedMilliseconds + elapsedMilliseconds);

        if (!_resampleAfterOverride && ElapsedMilliseconds < DelayMilliseconds)
        {
            if (DelayMilliseconds - ElapsedMilliseconds <= RegularMusicFadeMilliseconds && snapshot.CurrentTrack != selected.TrackId && snapshot.PendingTrack != selected.TrackId)
                UpcomingTrack = selected.TrackId;

            return snapshot.IsPlaying || snapshot.TransitionPending ? null : new CampusMusicRequest(snapshot.CurrentTrack, 0);
        }

        LastWinningScore = selected.Score;

        // DEVIATION: the original keys the sampling delay to audio transitions; AAReborn keys it to the gameplay ambience. Reason: rebuilt playback must not change greeting or door timing.
        if (_resampleAfterOverride || Category != selected.Category)
            ResetDelay();

        Category = selected.Category;
        _resampleAfterOverride = false;
        bool request = snapshot.CurrentTrack != selected.TrackId && snapshot.PendingTrack != selected.TrackId;
        ResetDelay();

        if (!request && !snapshot.IsPlaying && !snapshot.TransitionPending)
            return new CampusMusicRequest(selected.TrackId, 0);

        return request ? new CampusMusicRequest(selected.TrackId, RegularMusicFadeMilliseconds) : null;
    }

    private static bool IsPriorityOverride(int track) => track is CampusMusicRules.PlayerForceTrack or CampusMusicRules.PlayerEncounterTrack or CampusMusicRules.ContestTrack or CampusMusicRules.FightTrack;
}