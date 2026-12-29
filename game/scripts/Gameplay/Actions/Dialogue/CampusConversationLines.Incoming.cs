using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal sealed partial class CampusConversationLines
{
    private const string ReactionConditions = "ReactReact.lst";
    private ILookup<(int Action, string Role), OriginalDialogueCondition>? _reactions;

    internal CampusConversationLine[] IncomingReply(int actionId, int speaker, int? subject, int responseCode, CampusSocialOutcome? outcome = null)
    {
        // 458910 uses 460C90's ReactReact path, which preserves 460CF0's opening flags.
        if (actionId == (int)CampusAction.InviteToEncounter && responseCode == (int)CampusResponse.Accepted && outcome is not null)
            outcome.ReplyFlags = _openingEncounterFlags;

        if (responseCode == (int)CampusResponse.Pardon)
            return ReadDialogueRow(speaker, PardonReplyRow, subject);

        // 460C90 disables the repeated-refusal override when selecting the NPC's follow-up.
        return SelectIncomingReaction(actionId, speaker, subject, responseCode);
    }

    internal CampusConversationLine[] GustReply(int speaker, int responseCode)
    {
        if (responseCode == (int)CampusResponse.Pardon)
            return ReadDialogueRow(speaker, PardonResultRow, null);

        return SelectIncomingReaction((int)CampusAction.GustOfWind, speaker, null, responseCode);
    }

    private CampusConversationLine[] SelectIncomingReaction(int actionId, int speaker, int? subject, int responseCode)
    {
        int listener = details.PlayerSeat;
        _reactions ??= DialogueConditions(ReactionConditions);
        string replyRole = responseCode == (int)CampusResponse.Accepted ? "Ｙｅｓ" : "Ｎｏ";

        foreach (OriginalDialogueCondition conditionRecord in _reactions[(actionId, replyRole)])
        {
            if (MatchesAll(conditionRecord.Conditions))
                return actionId == (int)CampusAction.ExchangeItems ? ReadDialogueRow(speaker, conditionRecord.Row, subject, new ExchangeParticipants(speaker, listener)) : ReadDialogueRow(speaker, conditionRecord.Row, subject);
        }

        return [];

        bool MatchesAll(string[] conditions)
        {
            foreach (string condition in conditions)
            {
                if (CampusDialogueConditions.Matches(condition, speaker, listener, subject, details, social) != true)
                    return false;
            }

            return true;
        }
    }

    internal CampusConversationLine[] GustOpening(int speaker)
    {
        const int openingClip = 36;
        const int openingCameraPreset = 14;
        string? prefix = CampusLowTalk.VoiceCode(details.Roster[speaker].Personality);

        return
        [
            new CampusConversationLine("", prefix is null ? "" : prefix + "_k0_110_00_00.wav", openingClip)
            {
                CameraMode = openingCameraPreset
            }
        ];
    }

    internal CampusConversationLine[] GustQuestion(int speaker)
    {
        const int questionRow = 406;

        return ReadDialogueRow(speaker, questionRow, null);
    }
}