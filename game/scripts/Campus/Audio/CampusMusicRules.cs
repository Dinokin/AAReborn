using System;
using System.Collections.Generic;

// Static transcription of AA2Play.exe jsCAmbienceCtrl (00567490..00567D80).
// The numeric flags deliberately retain native names where their full semantics are unconfirmed.
internal sealed record CampusMusicOccupant(
    int Seat,
    int Room,
    int Mood,
    int Rank,
    int ActionStage = 0,
    int Action = -1,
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
    } = -1;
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
    } = 7;
    internal int PendingTrack
    {
        get;
        init;
    } = -1;
    internal bool IsPlaying
    {
        get; init;
    }
    internal bool TransitionPending
    {
        get; init;
    }
}

internal sealed record CampusMusicSelection(
    int[] Scores,
    int MoodAxis,
    int Score,
    int Category,
    int TrackId,
    int? ImmediateTrack,
    bool SuppressEvaluation,
    string Reason);

internal readonly record struct CampusMusicRequest(int TrackId, uint FadeMilliseconds, string Reason);

internal static class CampusMusicRules
{
    // 00567794: raw jump-table targets; 0056746C: category-to-track dispatch.
    private static readonly int[] MoodCategories = [2, 7, 5, 5, 3, 4, 0, 1, 6];
    private static readonly int[] CategoryTracks = [5, 6, 0, 3, 4, 2, 7, 1];

    internal static int TrackForMood(int mood)
    {
        return CategoryTracks[CategoryForMood(mood)];
    }

    internal static int CategoryForMood(int mood)
    {
        return (uint)mood < 9 ? MoodCategories[mood] : 6;
    }

    internal static CampusMusicSelection Resolve(CampusMusicSnapshot snapshot)
    {
        int[] scores = new int[9];
        int count = 0;
        bool fight = false, otherAction = false, nativeF79 = false, teacherMood = false;
        int? firstRelationship = null;
        foreach (var occupant in snapshot.Occupants)
        {
            if (occupant.Seat == snapshot.PlayerSeat || occupant.Room != snapshot.PlayerRoom)
            {
                continue;
            }

            count++;
            firstRelationship = occupant.FirstRelationshipKindToPlayer;
            fight |= occupant.ActionStage == 7 && occupant.Action == 0x22;
            otherAction |= occupant.ActionStage == 7 && occupant.Action is 0x3f or 0x42;
            nativeF79 |= occupant.NativeF79;
            int mood = snapshot.ForceMoodSix ? 6 : occupant.Mood;
            if ((uint)mood >= scores.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(snapshot), "Native mood must be in 0..8.");
            }

            scores[mood] = unchecked(scores[mood] + occupant.Rank + 1);
            teacherMood |= occupant.Seat == 0x18 && mood is not (0 or 1 or 6);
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
        bool suppressed = !snapshot.PlayerAvailable || snapshot.PlayerRoom == 0x28 ||
            snapshot.PlayerAction is 0x51 or 0x52;
        string reason = suppressed ? "native-suppression" : "room-mood";
        if (!suppressed)
        {
            if (snapshot.PlayerNativeF79)
            {
                category = 0;
                immediate = snapshot.PlayerAction == 0x26 ? 8 : 9;
                reason = "player-f79";
            }
            else if (snapshot.PlayerActionStage == 7 && snapshot.PlayerAction == 0x22)
            {
                category = 5;
                immediate = 12;
                reason = "player-fight";
            }
            else if (snapshot.PlayerActionStage == 7 && snapshot.PlayerAction is 0x3f or 0x42)
            {
                category = 5;
                immediate = 10;
                reason = "player-action-63-66";
            }
            else if (fight)
            {
                category = 5;
                immediate = 12;
                reason = "room-fight";
            }
            else if (otherAction)
            {
                category = 5;
                immediate = 10;
                reason = "room-action-63-66";
            }
            else if (nativeF79)
            {
                category = 0;
                immediate = 5;
                reason = "room-f79";
            }
            else if (teacherMood)
            {
                category = 1;
                immediate = 6;
                reason = "teacher-mood";
            }
            else if (count == 1 && firstRelationship is 2 or 3)
            {
                category = snapshot.ForceMoodSix ? 0 : 5;
                immediate = CategoryTracks[category];
                reason = "single-relationship";
            }
            else if (count == 0 && IsSexMatchedPrivateRoom(snapshot.PlayerRoom, snapshot.PlayerFemale))
            {
                category = snapshot.ForceMoodSix ? 0 : 5;
                immediate = CategoryTracks[category];
                reason = "private-room-alone";
            }
            else if (count == 0 && !snapshot.PlayerAnimationLocked)
            {
                category = snapshot.ForceMoodSix ? 0 : 6;
                immediate = CategoryTracks[category];
                reason = "unlocked-player-alone";
            }
        }

        return new(
            scores,
            winner,
            scores[winner],
            category,
            immediate ?? CategoryTracks[category],
            immediate,
            suppressed,
            reason);
    }

    internal static bool IsSexMatchedPrivateRoom(int room, bool female)
    {
        return female
        ? room is 4 or 6 or 20 or 45 or 47
        : room is 5 or 7 or 21 or 46 or 48;
    }
}

// This controller contains no audio or Godot dependencies. Tick consumes the original
// engine's elapsed milliseconds, not an accelerated in-game calendar interval.
internal sealed class CampusMusicTiming
{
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
    } = 6;

    internal CampusMusicTiming(Func<int>? draw = null)
    {
        _draw = draw ?? (() => Random.Shared.Next(32768));
        Reset();
    }

    internal void Reset()
    {
        LastWinningScore = 0;
        Category = 6;
        ResetDelay();
    }

    private void ResetDelay()
    {
        int random = _draw();
        if (random < 0)
        {
            throw new InvalidOperationException("Native rand sample must be nonnegative.");
        }

        DelayMilliseconds = (uint)(15000 + random % 10001);
        ElapsedMilliseconds = SampleElapsedMilliseconds = 0;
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
            bool direct = selected.Reason is "player-f79" or "player-fight" or
                "player-action-63-66" or "room-fight" or "room-action-63-66";
            bool matches = snapshot.CurrentTrack == immediate || snapshot.PendingTrack == immediate;
            if (matches && (direct || snapshot.IsPlaying || snapshot.TransitionPending))
            {
                return null;
            }

            ResetDelay();

            return new(immediate, 300, selected.Reason);
        }
        if (!snapshot.IsPlaying)
        {
            if (snapshot.TransitionPending)
            {
                return null;
            }

            ResetDelay();

            return new(snapshot.CurrentTrack, 0, "restart-current");
        }
        SampleElapsedMilliseconds = unchecked(SampleElapsedMilliseconds + elapsedMilliseconds);
        if (SampleElapsedMilliseconds >= 5000)
        {
            long difference = Math.Abs((long)LastWinningScore - selected.Score);
            // Exact float constants in AA2Play: 00711884=0.5f, 00736478=0.3f.
            if (difference >= 10)
            {
                DelayMilliseconds = (uint)(DelayMilliseconds * 0.5f);
            }
            else if (difference >= 5)
            {
                DelayMilliseconds = (uint)(DelayMilliseconds * 0.3f);
            }

            LastWinningScore = selected.Score;
            SampleElapsedMilliseconds = 0;
        }
        ElapsedMilliseconds = unchecked(ElapsedMilliseconds + elapsedMilliseconds);
        bool exitingOverride = snapshot.CurrentTrack is 8 or 9 or 10 or 12;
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

        return request ? new CampusMusicRequest(selected.TrackId, 1500, selected.Reason) : null;
    }
}
