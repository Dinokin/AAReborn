using AAReborn.Audio;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Campus;

internal sealed record CampusAmbienceObservation(int PlayerSeat, int PlayerRoom, int PlayerGender)
{
    internal int? ConversationPartner { get; init; }
    internal int? ConversationAction { get; init; }
    internal CampusSocialOutcome? FightOutcome { get; init; }
    internal bool FightActive { get; init; }
    internal bool PlayerBusy { get; init; }
    internal Func<CampusMusicPlayback>? ReadPlayback { get; init; }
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
    private const int RandomSampleUpperBound = 32768;

    private readonly Func<int> _draw;
    private double _millisecondFraction;
    internal uint DelayMilliseconds
    {
        get; private set;
    }
    internal uint ElapsedMilliseconds
    {
        get; private set;
    }
    internal uint SampleElapsedMilliseconds
    {
        get; private set;
    }
    internal int LastWinningScore
    {
        get; private set;
    }
    internal int Category
    {
        get;
        private set;
    } = CampusMusicRules.EmptyRoomCategory;

    internal CampusMusicTiming(Func<int>? draw = null)
    {
        _draw = draw ?? (() => Random.Shared.Next(RandomSampleUpperBound));
        Reset();
    }

    internal void Reset()
    {
        LastWinningScore = 0;
        Category = CampusMusicRules.EmptyRoomCategory;
        ResetDelay();
    }

    private void ResetDelay()
    {
        int random = _draw();
        if (random < 0)
        {
            throw new InvalidOperationException("Native rand sample must be nonnegative.");
        }

        DelayMilliseconds = (uint)(MinimumMusicDelayMilliseconds + random % MusicDelayChoices);
        SampleElapsedMilliseconds = 0;
        ElapsedMilliseconds = 0;
    }

    internal CampusMusicRequest? Tick(CampusWorld world, CampusSocialState social, CampusAmbienceObservation observed, double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
            return null;

        double milliseconds = seconds * MillisecondsPerSecond + _millisecondFraction;
        uint elapsedMilliseconds = (uint)Math.Min(milliseconds, uint.MaxValue);
        _millisecondFraction = milliseconds - elapsedMilliseconds;

        return Tick(Capture(world, social, observed), elapsedMilliseconds);
    }

    private static CampusMusicSnapshot Capture(CampusWorld world, CampusSocialState social, CampusAmbienceObservation observed)
    {
        var occupants = new List<CampusMusicOccupant>();
        foreach (var (seat, location) in world.Locations)
        {
            var activity = social.ActiveAutonomy?.ReadAiActivity(seat) ?? CampusAiActivity.Initial;
            if (observed.ConversationPartner == seat && observed.ConversationAction is { } action)
                activity = activity with { AiState = CampusMusicRules.ExecutingAiState, ActionId = action };

            if (observed.FightOutcome is { } fight && (fight.InitiatorSeat == seat || fight.RecipientSeat == seat))
                activity = activity with { AiState = CampusMusicRules.ExecutingAiState, ActionId = (int)CampusAction.Fight };

            occupants.Add(new(seat, location.Room, social.MoodAxis(seat), social.PopularityTier(seat), activity.AiState, activity.ActionId,
                activity.IsEncounterActive, social.LeadingRelationshipAxis(seat, observed.PlayerSeat)));
        }

        var playback = observed.ReadPlayback?.Invoke() ?? new CampusMusicPlayback(CampusMusicRules.DefaultTrack, CampusMusicRules.NoTrack, false, false);
        var playerActivity = social.ActiveAutonomy?.ReadAiActivity(observed.PlayerSeat) ?? CampusAiActivity.Initial;
        if (observed.ConversationAction is { } conversation)
            playerActivity = playerActivity with { AiState = CampusMusicRules.ExecutingAiState, ActionId = conversation };

        if (observed.FightActive)
            playerActivity = playerActivity with { AiState = CampusMusicRules.ExecutingAiState, ActionId = (int)CampusAction.Fight };

        return new(observed.PlayerSeat, observed.PlayerRoom, observed.PlayerGender == FemaleGender, occupants)
        {
            PlayerAiState = playerActivity.AiState,
            PlayerAction = playerActivity.ActionId,
            PlayerAnimationLocked = observed.ConversationAction.HasValue || observed.PlayerBusy,
            IsPlayerEncounterActive = playerActivity.IsEncounterActive,
            ForceMoodSix = CampusSocialRules.AdditionalFlag("everyone_in_mood"),
            CurrentTrack = playback.CurrentTrack,
            PendingTrack = playback.PendingTrack,
            IsPlaying = playback.IsPlaying,
            TransitionPending = playback.TransitionPending
        };
    }

    internal CampusMusicRequest? Tick(CampusMusicSnapshot snapshot, uint elapsedMilliseconds)
    {
        var selected = CampusMusicRules.Resolve(snapshot);
        if (selected.SuppressEvaluation)
        {
            return null;
        }

        if (selected.ImmediateTrack is int immediate)
        {
            Category = selected.Category;
            bool direct = selected.Reason switch
            {
                CampusMusicReason.PlayerEncounter or CampusMusicReason.PlayerFight or CampusMusicReason.PlayerOtherAction or CampusMusicReason.RoomFight or CampusMusicReason.RoomOtherAction => true,
                CampusMusicReason.EvaluationSuppressed or CampusMusicReason.RoomMood or CampusMusicReason.RoomEncounter or CampusMusicReason.TeacherMood or CampusMusicReason.SingleRelationship or CampusMusicReason.PrivateRoomAlone or CampusMusicReason.UnlockedPlayerAlone or CampusMusicReason.RestartCurrent => false,
                _ => throw new ArgumentOutOfRangeException(nameof(selected.Reason)),
            };
            bool matches = snapshot.CurrentTrack == immediate || snapshot.PendingTrack == immediate;
            if (matches && (direct || snapshot.IsPlaying || snapshot.TransitionPending))
            {
                return null;
            }

            ResetDelay();

            return new(immediate, ImmediateMusicFadeMilliseconds, selected.Reason);
        }
        if (!snapshot.IsPlaying)
        {
            if (snapshot.TransitionPending)
            {
                return null;
            }

            ResetDelay();

            return new(snapshot.CurrentTrack, 0, CampusMusicReason.RestartCurrent);
        }
        SampleElapsedMilliseconds = unchecked(SampleElapsedMilliseconds + elapsedMilliseconds);
        if (SampleElapsedMilliseconds >= MusicSampleIntervalMilliseconds)
        {
            long scoreChange = (long)LastWinningScore - selected.Score;
            long difference = Math.Abs(scoreChange);
            // Exact float constants in AA2Play: 00711884=0.5f, 00736478=0.3f.
            if (difference >= LargeMusicScoreDifference)
            {
                DelayMilliseconds = (uint)(DelayMilliseconds * LargeMusicDelayScale);
            }
            else if (difference >= ModerateMusicScoreDifference)
            {
                DelayMilliseconds = (uint)(DelayMilliseconds * ModerateMusicDelayScale);
            }

            LastWinningScore = selected.Score;
            SampleElapsedMilliseconds = 0;
        }
        ElapsedMilliseconds = unchecked(ElapsedMilliseconds + elapsedMilliseconds);
        bool exitingOverride = snapshot.CurrentTrack is CampusMusicRules.PlayerForceTrack or CampusMusicRules.PlayerEncounterTrack or CampusMusicRules.ContestTrack or CampusMusicRules.FightTrack;
        if (!exitingOverride && ElapsedMilliseconds < DelayMilliseconds)
        {
            return null;
        }

        LastWinningScore = selected.Score;
        Category = selected.Category;
        bool request = snapshot.CurrentTrack != selected.TrackId && snapshot.PendingTrack != selected.TrackId;
        // 00567370 resets on a changed track; 00567D60 then resets again unconditionally.
        if (request)
        {
            ResetDelay();
        }

        ResetDelay();

        return request ? new CampusMusicRequest(selected.TrackId, RegularMusicFadeMilliseconds, selected.Reason) : null;
    }
}
