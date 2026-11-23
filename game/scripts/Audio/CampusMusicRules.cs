using System;
using System.Collections.Generic;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Audio;

// Static transcription of AA2Play.exe jsCAmbienceCtrl (00567490..00567D80).
// The numeric flags deliberately retain native names where their full semantics are unconfirmed.
internal sealed record CampusMusicOccupant(
    int Seat,
    int Room,
    int Mood,
    int PopularityTier,
    int AiState = CampusMusicRules.IdleAiState,
    int Action = (int)CampusAction.None,
    bool IsEncounterActive = false,
    int? FirstRelationshipKindToPlayer = null);

internal sealed record CampusMusicSnapshot(
    int PlayerSeat,
    int PlayerRoom,
    bool PlayerFemale,
    IReadOnlyList<CampusMusicOccupant> Occupants)
{
    internal int PlayerAiState
    {
        get; init;
    }
    internal int PlayerAction
    {
        get;
        init;
    } = (int)CampusAction.None;
    internal bool IsPlayerEncounterActive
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
    EvaluationSuppressed = 0,
    RoomMood = 1,
    PlayerEncounter = 2,
    PlayerFight = 3,
    PlayerOtherAction = 4,
    RoomFight = 5,
    RoomOtherAction = 6,
    RoomEncounter = 7,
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
internal readonly record struct CampusMusicPlayback(int CurrentTrack, int PendingTrack, bool IsPlaying, bool TransitionPending);

internal static class CampusMusicRules
{
    internal const int IdleAiState = (int)CampusAiState.Idle;
    internal const int ExecutingAiState = (int)CampusAiState.Executing;
    internal const int DefaultTrack = 7;
    internal const int NoTrack = -1;
    internal const int EncounterCategory = 0;
    internal const int TeacherMoodCategory = 1;
    internal const int ActionCategory = 5;
    internal const int EmptyRoomCategory = 6;
    internal const int PlayerForceTrack = 8;
    internal const int PlayerEncounterTrack = 9;
    internal const int ContestTrack = 10;
    internal const int FightTrack = 12;
    private const int RoomEncounterTrack = 5;
    private const int TeacherMoodTrack = 6;
    private const int MoodCount = 9;
    private const int ForcedMood = 6;
    private const int EnergeticMood = 0;
    private const int EmbarrassedMood = 1;
    private const int TeacherSeat = 24;
    private const int KaraokeRoom = 0x28;
    private const int ContestConversationAction = (int)CampusAction.ContestConversation;
    private const int ContestEncounterAction = (int)CampusAction.ContestEncounter;
    private const int TogetherForeverAction = 0x51;
    private const int MurderAction = 0x52;
    private const int MaleShowerStallRoom = 45;
    private const int MaleToiletStallRoom = 47;
    private const int FemaleShowerStallRoom = 46;
    private const int FemaleToiletStallRoom = 48;
    private const int DislikeRelationshipAxis = 2;
    private const int HateRelationshipAxis = 3;
    // 00567794: raw jump-table targets; 0056746C: category-to-track dispatch.
    private static readonly int[] MoodCategories = [2, 7, 5, 5, 3, 4, 0, 1, 6];
    private static readonly int[] CategoryTracks = [5, 6, 0, 3, 4, 2, 7, 1];

    internal static int CategoryForMood(int mood)
    {
        return (uint)mood < MoodCount ? MoodCategories[mood] : EmptyRoomCategory;
    }

    internal static CampusMusicSelection Resolve(CampusMusicSnapshot snapshot)
    {
        int[] scores = new int[MoodCount];
        int otherOccupantCount = 0;
        bool fight = false;
        bool roomHasActiveContest = false;
        bool roomHasActiveEncounter = false;
        bool teacherMood = false;
        int? firstRelationship = null;
        foreach (var occupant in snapshot.Occupants)
        {
            if (occupant.Seat == snapshot.PlayerSeat || occupant.Room != snapshot.PlayerRoom)
            {
                continue;
            }

            otherOccupantCount++;
            firstRelationship = occupant.FirstRelationshipKindToPlayer;
            fight |= occupant.AiState == ExecutingAiState && occupant.Action == (int)CampusAction.Fight;
            roomHasActiveContest |= occupant.AiState == ExecutingAiState && occupant.Action is ContestConversationAction or ContestEncounterAction;
            roomHasActiveEncounter |= occupant.IsEncounterActive;
            int effectiveMood = snapshot.ForceMoodSix ? ForcedMood : occupant.Mood;
            if ((uint)effectiveMood >= scores.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(snapshot), "Native mood must be in 0..8.");
            }

            scores[effectiveMood] = unchecked(scores[effectiveMood] + occupant.PopularityTier + 1);
            teacherMood |= occupant.Seat == TeacherSeat && effectiveMood is not (EnergeticMood or EmbarrassedMood or ForcedMood);
        }
        // The native comparator uses only a strict signed score comparison; its nine-item
        // insertion-sort preserves ascending input axis order for equal scores.
        int winner = 0;
        for (int moodAxis = 1; moodAxis < scores.Length; moodAxis++)
        {
            if (scores[moodAxis] > scores[winner])
            {
                winner = moodAxis;
            }
        }

        int category = CategoryForMood(winner);
        int? immediate = null;
        bool suppressed = !snapshot.PlayerAvailable || snapshot.PlayerRoom == KaraokeRoom ||
            snapshot.PlayerAction is TogetherForeverAction or MurderAction;
        CampusMusicReason reason = suppressed ? CampusMusicReason.EvaluationSuppressed : CampusMusicReason.RoomMood;
        if (!suppressed)
        {
            if (snapshot.IsPlayerEncounterActive)
            {
                category = EncounterCategory;
                immediate = snapshot.PlayerAction == (int)CampusAction.ForceEncounter ? PlayerForceTrack : PlayerEncounterTrack;
                reason = CampusMusicReason.PlayerEncounter;
            }
            else if (snapshot.PlayerAiState == ExecutingAiState && snapshot.PlayerAction == (int)CampusAction.Fight)
            {
                category = ActionCategory;
                immediate = FightTrack;
                reason = CampusMusicReason.PlayerFight;
            }
            else if (snapshot.PlayerAiState == ExecutingAiState && snapshot.PlayerAction is ContestConversationAction or ContestEncounterAction)
            {
                category = ActionCategory;
                immediate = ContestTrack;
                reason = CampusMusicReason.PlayerOtherAction;
            }
            else if (fight)
            {
                category = ActionCategory;
                immediate = FightTrack;
                reason = CampusMusicReason.RoomFight;
            }
            else if (roomHasActiveContest)
            {
                category = ActionCategory;
                immediate = ContestTrack;
                reason = CampusMusicReason.RoomOtherAction;
            }
            else if (roomHasActiveEncounter)
            {
                category = EncounterCategory;
                immediate = RoomEncounterTrack;
                reason = CampusMusicReason.RoomEncounter;
            }
            else if (teacherMood)
            {
                category = TeacherMoodCategory;
                immediate = TeacherMoodTrack;
                reason = CampusMusicReason.TeacherMood;
            }
            else if (otherOccupantCount == 1 && firstRelationship is DislikeRelationshipAxis or HateRelationshipAxis)
            {
                category = snapshot.ForceMoodSix ? EncounterCategory : ActionCategory;
                immediate = CategoryTracks[category];
                reason = CampusMusicReason.SingleRelationship;
            }
            else if (otherOccupantCount == 0 && IsOppositeGenderPrivateRoom(snapshot.PlayerRoom, snapshot.PlayerFemale))
            {
                category = snapshot.ForceMoodSix ? EncounterCategory : ActionCategory;
                immediate = CategoryTracks[category];
                reason = CampusMusicReason.PrivateRoomAlone;
            }
            else if (otherOccupantCount == 0 && !snapshot.PlayerAnimationLocked)
            {
                category = snapshot.ForceMoodSix ? EncounterCategory : EmptyRoomCategory;
                immediate = CategoryTracks[category];
                reason = CampusMusicReason.UnlockedPlayerAlone;
            }
        }

        int[] selectedScores = scores;
        int winningMoodAxis = winner;
        int winningMoodScore = scores[winner];
        int selectedCategory = category;
        int selectedTrackId = immediate ?? CategoryTracks[category];

        return new(
            selectedScores,
            winningMoodAxis,
            winningMoodScore,
            selectedCategory,
            selectedTrackId,
            immediate,
            suppressed,
            reason);
    }

    internal static bool IsOppositeGenderPrivateRoom(int room, bool female)
    {
        return female
        ? room is (int)CampusRoom.MaleLockerRoom or (int)CampusRoom.MaleShower or (int)CampusRoom.MaleRestroom or MaleShowerStallRoom or MaleToiletStallRoom
        : room is (int)CampusRoom.FemaleLockerRoom or (int)CampusRoom.FemaleShower or (int)CampusRoom.FemaleRestroom or FemaleShowerStallRoom or FemaleToiletStallRoom;
    }
}
