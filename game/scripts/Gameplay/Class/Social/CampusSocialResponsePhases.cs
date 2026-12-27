using AAReborn.Gameplay.Campus;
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

    internal CampusMusicTiming? Ambience { get; private set; }

    internal void AttachAmbience(CampusMusicTiming ambience)
    {
        Ambience = ambience;
    }

    internal void DetachAmbience(CampusMusicTiming ambience)
    {
        if (ReferenceEquals(Ambience, ambience))
            Ambience = null;
    }

    internal int ResponseAmbienceFactorRow()
    {
        const int neutralAmbience = 6;
        int ambienceCategory = Ambience?.Category ?? neutralAmbience;

        return ambienceCategory switch
        {
            0 => 6,
            1 => 7,
            2 => 8,
            3 => 9,
            4 => 12,
            5 => 11,
            6 => 13,
            7 => 10,
            _ => throw new ArgumentOutOfRangeException(nameof(ambienceCategory))
        };
    }

    private void ApplyManualTerminalEffects(CampusSocialOutcome outcome, int moodRow, Func<int> draw, bool repeatedRefusal = false)
    {
        CampusSocialRules rules = _rules!;
        int partner = outcome.InitiatorSeat == _playerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
        Actor player = _actors[_playerSeat];
        Actor partnerActor = _actors[partner];
        bool playerInitiates = outcome.InitiatorSeat == _playerSeat;
        int playerRelationshipColumn = playerInitiates ? InitiatorRelationshipBlock : RecipientRelationshipBlock;
        int otherRelationshipColumn = playerInitiates ? RecipientRelationshipBlock : InitiatorRelationshipBlock;
        int playerMoodColumn = playerInitiates ? InitiatorMoodBlock : RecipientMoodBlock;
        int otherMoodColumn = playerInitiates ? RecipientMoodBlock : InitiatorMoodBlock;
        rules.ApplyRelationship(outcome.EffectRow, playerRelationshipColumn, player, partnerActor, _relationships[(_playerSeat, partner)], draw);
        rules.ApplyRelationship(outcome.EffectRow, otherRelationshipColumn, partnerActor, player, _relationships[(partner, _playerSeat)], draw);

        if (repeatedRefusal)
            _actors[outcome.RecipientSeat].Status.RecordEvent(RepeatedRefusalHistoryType, 0, outcome.InitiatorSeat);

        rules.ApplyMood(moodRow, playerMoodColumn, player, draw, partnerActor);

        if (repeatedRefusal)
            _actors[outcome.RecipientSeat].Status.RecordEvent(RepeatedRefusalHistoryType, 0, outcome.InitiatorSeat);

        rules.ApplyMood(moodRow, otherMoodColumn, partnerActor, draw, player);
    }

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