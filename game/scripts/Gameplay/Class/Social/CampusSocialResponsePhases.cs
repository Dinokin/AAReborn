using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Class.Social;

internal enum CampusResponse
{
    Refused = 0,
    Accepted = 1,
    Pardon = 2,
}

internal sealed partial class CampusSocialState
{
    private const int PardonRelationshipRow = 184;
    private const int RepeatedRelationshipRow = 185;
    private const int PardonMoodRow = 189;
    private const int PardonHistoryType = 71;
    private const int RepeatedMoodRow = 190;
    private const int RepeatedRefusalHistoryType = 69;
    private const int RepeatedAttemptBoundary = 4;
    private const int ResponseLotterySize = 101;
    private const int GuaranteedResponseChance = 100;
    private const int ForcedPlayerResponseChance = 1000;
    private const int PardonTraitIndex = 34;
    private const int InitiatorRelationshipBlock = 0;
    private const int RecipientRelationshipBlock = 4;
    private const int InitiatorMoodBlock = 0;
    private const int RecipientMoodBlock = 9;
    private const int RomanceMoodRowOffset = 5;

    private AauNpcReplyContext? ApplyModuleNpcReply(int? playerResponse, AauNpcReplyContext reply, int recipient, Func<int> draw)
    {
        if (playerResponse.HasValue || Modules is not { WatchesNpcReply: true } modules)
            return null;

        modules.BeforeNpcReply(recipient, reply, draw);

        return reply;
    }

    private void CompleteModuleNpcReply(int recipient, AauNpcReplyContext? reply, Func<int> draw)
    {
        if (reply is not null)
            Modules?.AfterNpcReply(recipient, reply, draw);
    }

    private bool ModuleReplyParticipantsCurrent(Actor initiator, Actor recipient, Actor? subject = null)
    {
        return _actors.GetValueOrDefault(initiator.Seat) == initiator && _actors.GetValueOrDefault(recipient.Seat) == recipient &&
            (subject is null || _actors.GetValueOrDefault(subject.Seat) == subject);
    }
}
