using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Actions.Conversations;

internal sealed partial class CampusConversationSession
{
    private const int LoveAxis = 0;
    private const int LikeAxis = 1;
    private const int GustReactionRelationshipLevel = 2;
    private const int GustChance = 10;
    private const int GustDrawRange = 100;
    private const int GustDelayChoices = 1001;
    private const int GustMinimumDelayMilliseconds = 1000;
    private const double GustMillisecondsPerSecond = 1000;
    private double? _gustDelay;
    private double _gustElapsed;

    internal bool GustReaction { get; private set; }

    internal bool TryArmGust(int room, Func<int>? readDraw = null)
    {
        Func<int> draw = readDraw ?? CampusRandom.Draw;
        int roll = draw() % GustDrawRange;

        RosterMember member = details.Roster[Partner];
        int outfitSlot = social.SchoolDay?.Outfit(Partner) ?? (int)WardrobeSlot.Uniform;

        if (roll >= GustChance || Action is < (int)CampusAction.Encourage or > (int)CampusAction.GoToKaraoke || !CampusRoomRules.IsOutdoor(room) || member.Gender == 0 || social.GustOccurred(Partner) || !CharacterAppearanceState.HasSkirt(member, outfitSlot))
            return false;

        _gustDelay = (GustMinimumDelayMilliseconds + draw() % GustDelayChoices) / GustMillisecondsPerSecond;
        _gustElapsed = 0;

        return true;
    }

    internal void CancelPendingGust()
    {
        _gustDelay = null;
    }

    internal bool AdvancePendingGust(double delta, bool lineFinished)
    {
        if (!_gustDelay.HasValue)
            return false;

        _gustElapsed += delta;

        return TryBeginGust(lineFinished);
    }

    internal bool TryBeginGust(bool lineFinished)
    {
        if (_gustDelay is not { } delay || _gustElapsed < delay || !lineFinished)
            return false;

        _gustDelay = null;
        Action = (int)CampusAction.GustOfWind;
        social.MarkGustOccurred(Partner);

        return true;
    }

    internal void BeginGustChoice()
    {
        ObserveTalk(AauPlayerTalkState.Reply, 0);
        _gustElapsed = 0;
    }

    internal CampusResponse? TickGustChoice(double delta)
    {
        _gustElapsed += delta;

        if (_gustElapsed < IncomingTimeout)
            return null;

        return CanPardon ? CampusResponse.Pardon : CampusResponse.Refused;
    }

    internal void ResolveGust(CampusResponse response, int room)
    {
        _playerAnswer = (int)NativeAnswer(response);
        Outcome = social.ResolveConflict((int)CampusAction.GustOfWind, Partner, details.PlayerSeat, conversationRoom: room, cycleDay: details.CycleDay, playerResponse: (int)response);
        GustReaction = response == CampusResponse.Accepted && social.RelationshipLevel(Partner, details.PlayerSeat, LoveAxis) == GustReactionRelationshipLevel && social.RelationshipLevel(Partner, details.PlayerSeat, LikeAxis) == GustReactionRelationshipLevel;
    }
}