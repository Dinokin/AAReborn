using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Class.Social;

internal enum CampusResponse
{
    Refused = 0,
    Accepted = 1,
    Pardon = 2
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

    private static ReplyOrder OrderReplyEffects(bool manual, ReplySide initiator, ReplySide recipient) =>
        // 458D70 applies incoming manual replies to the recipient first.
        manual ? new ReplyOrder(recipient, initiator) : new ReplyOrder(initiator, recipient);

    private void CompleteModuleNpcReply(int recipient, AauNpcReplyContext? reply, Func<int> draw)
    {
        if (reply is not null)
            Modules?.AfterNpcReply(recipient, reply, draw);
    }

    private bool ModuleReplyParticipantsCurrent(Actor initiator, Actor recipient, Actor? subject = null) => _actors.GetValueOrDefault(initiator.Seat) == initiator && _actors.GetValueOrDefault(recipient.Seat) == recipient && (subject is null || _actors.GetValueOrDefault(subject.Seat) == subject);

    private readonly record struct ReplySide(Actor Owner, CampusSocialRelation Relation, int RelationshipBlock, int MoodBlock);
    private readonly record struct ReplyOrder(ReplySide First, ReplySide Second);
}