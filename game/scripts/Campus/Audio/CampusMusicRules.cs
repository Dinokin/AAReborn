using System;
using System.Collections.Generic;

// Static transcription of AA2Play.exe jsCAmbienceCtrl (00567490..00567D80).
// The numeric flags deliberately retain native names where their full semantics are unconfirmed.
internal sealed record CampusMusicOccupant(
    int Seat,
    int Room,
    int Mood,
    int Rank,
    int ActionStage = CampusMusicRules.InactiveStage,
    int Action = (int)CampusAction.None,
    bool NativeF79 = false,
    int? FirstRelationshipKindToPlayer = null);

internal sealed record CampusMusicSnapshot(
    int PlayerSeat,
    int PlayerRoom,
    bool PlayerFemale,
    IReadOnlyList<CampusMusicOccupant> Occupants)
{
    internal int PlayerActionStage
    {
        get; init;
    }
    internal int PlayerAction
    {
        get;
        init;
    } = (int)CampusAction.None;
    internal bool PlayerNativeF79
    {
        get; init;
    }
    internal bool ForceMoodSix
    {
        get; init;
    }
    internal bool PlayerAnimationLocked
    {
        get; init;
    }
    internal bool PlayerAvailable
    {
        get;
        init;
    } = true;
    internal int CurrentTrack
    {
        get;
        init;
    } = CampusMusicRules.DefaultTrack;
    internal int PendingTrack
    {
        get;
        init;
    } = CampusMusicRules.NoTrack;
    internal bool IsPlaying
    {
        get; init;
    }
    internal bool TransitionPending
    {
        get; init;
    }
}

internal enum CampusMusicReason
{
    NativeSuppression = 0,
    RoomMood = 1,
    PlayerF79 = 2,
    PlayerFight = 3,
    PlayerOtherAction = 4,
    RoomFight = 5,
    RoomOtherAction = 6,
    RoomF79 = 7,
    TeacherMood = 8,
    SingleRelationship = 9,
    PrivateRoomAlone = 10,
    UnlockedPlayerAlone = 11,
    RestartCurrent = 12,
}

internal sealed record CampusMusicSelection(
    int[] Scores,
    int MoodAxis,
    int Score,
    int Category,
    int TrackId,
    int? ImmediateTrack,
    bool SuppressEvaluation,
    CampusMusicReason Reason);

internal readonly record struct CampusMusicRequest(int TrackId, uint FadeMilliseconds, CampusMusicReason Reason);

internal static class CampusMusicRules
{
    internal const int InactiveStage = (int)CampusAiState.Idle;
    internal const int ExecutingStage = (int)CampusAiState.Executing;
    internal const int DefaultTrack = 7;
    internal const int NoTrack = -1;
    internal const int NativeF79Category = 0;
    internal const int TeacherMoodCategory = 1;
    internal const int ActionCategory = 5;
    internal const int EmptyRoomCategory = 6;
    internal const int PlayerForceTrack = 8;
    internal const int PlayerF79Track = 9;
    internal const int OtherActionTrack = 10;
    internal const int FightTrack = 12;
    private const int RoomF79Track = 5;
    private const int TeacherMoodTrack = 6;
    private const int MoodCount = 9;
    private const int ForcedMood = 6;
    private const int NativeMood0 = 0;
    private const int NativeMood1 = 1;
    private const int TeacherSeat = 24;
    private const int SuppressedRoom = 0x28;
    private const int NativeAction63 = (int)CampusAction.ContestConversation;
    private const int NativeAction66 = (int)CampusAction.ContestEncounter;
    private const int NativeAction81 = 0x51;
    private const int NativeAction82 = 0x52;
    private const int NativeMalePrivateRoom45 = 45;
    private const int NativeMalePrivateRoom47 = 47;
    private const int NativeFemalePrivateRoom46 = 46;
    private const int NativeFemalePrivateRoom48 = 48;
    private const int SingleRelationshipKind2 = 2;
    private const int SingleRelationshipKind3 = 3;
    // 00567794: raw jump-table targets; 0056746C: category-to-track dispatch.
    private static readonly int[] MoodCategories = [2, 7, 5, 5, 3, 4, 0, 1, 6];
    private static readonly int[] CategoryTracks = [5, 6, 0, 3, 4, 2, 7, 1];

    internal static int TrackForMood(int mood)
    {
        int category = CategoryForMood(mood);

        return CategoryTracks[category];
    }

    internal static int CategoryForMood(int mood)
    {
        return (uint)mood < MoodCount ? MoodCategories[mood] : EmptyRoomCategory;
    }

    internal static CampusMusicSelection Resolve(CampusMusicSnapshot snapshot)
    {
        int[] scores = new int[MoodCount];
        int count = 0;
        bool fight = false;
        bool otherAction = false;
        bool nativeF79 = false;
        bool teacherMood = false;
        int? firstRelationship = null;
        foreach (var occupant in snapshot.Occupants)
        {
            if (occupant.Seat == snapshot.PlayerSeat || occupant.Room != snapshot.PlayerRoom)
            {
                continue;
            }

            count++;
            firstRelationship = occupant.FirstRelationshipKindToPlayer;
            fight |= occupant.ActionStage == ExecutingStage && occupant.Action == (int)CampusAction.Fight;
            otherAction |= occupant.ActionStage == ExecutingStage && occupant.Action is NativeAction63 or NativeAction66;
            nativeF79 |= occupant.NativeF79;
            int mood = snapshot.ForceMoodSix ? ForcedMood : occupant.Mood;
            if ((uint)mood >= scores.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(snapshot), "Native mood must be in 0..8.");
            }

            scores[mood] = unchecked(scores[mood] + occupant.Rank + 1);
            teacherMood |= occupant.Seat == TeacherSeat && mood is not (NativeMood0 or NativeMood1 or ForcedMood);
        }
        // The native comparator uses only a strict signed score comparison; its nine-item
        // insertion-sort preserves ascending input axis order for equal scores.
        int winner = 0;
        for (int mood = 1; mood < scores.Length; mood++)
        {
            if (scores[mood] > scores[winner])
            {
                winner = mood;
            }
        }

        int category = CategoryForMood(winner);
        int? immediate = null;
        bool suppressed = !snapshot.PlayerAvailable || snapshot.PlayerRoom == SuppressedRoom ||
            snapshot.PlayerAction is NativeAction81 or NativeAction82;
        CampusMusicReason reason = suppressed ? CampusMusicReason.NativeSuppression : CampusMusicReason.RoomMood;
        if (!suppressed)
        {
            if (snapshot.PlayerNativeF79)
            {
                category = NativeF79Category;
                immediate = snapshot.PlayerAction == (int)CampusAction.ForceEncounter ? PlayerForceTrack : PlayerF79Track;
                reason = CampusMusicReason.PlayerF79;
            }
            else if (snapshot.PlayerActionStage == ExecutingStage && snapshot.PlayerAction == (int)CampusAction.Fight)
            {
                category = ActionCategory;
                immediate = FightTrack;
                reason = CampusMusicReason.PlayerFight;
            }
            else if (snapshot.PlayerActionStage == ExecutingStage && snapshot.PlayerAction is NativeAction63 or NativeAction66)
            {
                category = ActionCategory;
                immediate = OtherActionTrack;
                reason = CampusMusicReason.PlayerOtherAction;
            }
            else if (fight)
            {
                category = ActionCategory;
                immediate = FightTrack;
                reason = CampusMusicReason.RoomFight;
            }
            else if (otherAction)
            {
                category = ActionCategory;
                immediate = OtherActionTrack;
                reason = CampusMusicReason.RoomOtherAction;
            }
            else if (nativeF79)
            {
                category = NativeF79Category;
                immediate = RoomF79Track;
                reason = CampusMusicReason.RoomF79;
            }
            else if (teacherMood)
            {
                category = TeacherMoodCategory;
                immediate = TeacherMoodTrack;
                reason = CampusMusicReason.TeacherMood;
            }
            else if (count == 1 && firstRelationship is SingleRelationshipKind2 or SingleRelationshipKind3)
            {
                category = snapshot.ForceMoodSix ? NativeF79Category : ActionCategory;
                immediate = CategoryTracks[category];
                reason = CampusMusicReason.SingleRelationship;
            }
            else if (count == 0 && IsSexMatchedPrivateRoom(snapshot.PlayerRoom, snapshot.PlayerFemale))
            {
                category = snapshot.ForceMoodSix ? NativeF79Category : ActionCategory;
                immediate = CategoryTracks[category];
                reason = CampusMusicReason.PrivateRoomAlone;
            }
            else if (count == 0 && !snapshot.PlayerAnimationLocked)
            {
                category = snapshot.ForceMoodSix ? NativeF79Category : EmptyRoomCategory;
                immediate = CategoryTracks[category];
                reason = CampusMusicReason.UnlockedPlayerAlone;
            }
        }

        int[] computedScores = scores;
        int computedMoodAxis = winner;
        int computedScore = scores[winner];
        int computedCategory = category;
        int computedTrackId = immediate ?? CategoryTracks[category];

        return new(
            computedScores,
            computedMoodAxis,
            computedScore,
            computedCategory,
            computedTrackId,
            immediate,
            suppressed,
            reason);
    }

    internal static bool IsSexMatchedPrivateRoom(int room, bool female)
    {
        return female
        ? room is (int)CampusRoom.MaleLockerRoom or (int)CampusRoom.MaleShower or (int)CampusRoom.MaleRestroom or NativeMalePrivateRoom45 or NativeMalePrivateRoom47
        : room is (int)CampusRoom.FemaleLockerRoom or (int)CampusRoom.FemaleShower or (int)CampusRoom.FemaleRestroom or NativeFemalePrivateRoom46 or NativeFemalePrivateRoom48;
    }
}

// This controller contains no audio or Godot dependencies. Tick consumes the original
// engine's elapsed milliseconds, not an accelerated in-game calendar interval.
internal sealed class CampusMusicTiming
{
    private const int MinimumMusicDelayMilliseconds = 15000;
    private const int MusicDelayChoices = 10001;
    private const uint MusicSampleIntervalMilliseconds = 5000;
    private const long LargeMusicScoreDifference = 10;
    private const long ModerateMusicScoreDifference = 5;
    private const float LargeMusicDelayScale = 0.5f;
    private const float ModerateMusicDelayScale = 0.3f;
    private const int ImmediateMusicFadeMilliseconds = 300;
    private const int RegularMusicFadeMilliseconds = 1500;
    private const int NativeRandomRange = 32768;

    private readonly Func<int> _draw;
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
        _draw = draw ?? (() => Random.Shared.Next(NativeRandomRange));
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
                CampusMusicReason.PlayerF79 or CampusMusicReason.PlayerFight or CampusMusicReason.PlayerOtherAction or CampusMusicReason.RoomFight or CampusMusicReason.RoomOtherAction => true,
                CampusMusicReason.NativeSuppression or CampusMusicReason.RoomMood or CampusMusicReason.RoomF79 or CampusMusicReason.TeacherMood or CampusMusicReason.SingleRelationship or CampusMusicReason.PrivateRoomAlone or CampusMusicReason.UnlockedPlayerAlone or CampusMusicReason.RestartCurrent => false,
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
            long computedValue = (long)LastWinningScore - selected.Score;
            long difference = Math.Abs(computedValue);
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
        bool exitingOverride = snapshot.CurrentTrack is CampusMusicRules.PlayerForceTrack or CampusMusicRules.PlayerF79Track or CampusMusicRules.OtherActionTrack or CampusMusicRules.FightTrack;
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
