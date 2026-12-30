using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed record CampusConversationInterruptionOutcome(int ActionId, int Observer, int Selected, int OtherSeat, int SelectedResponse, int OtherResponse, int ChallengeResponse, int ContestResult, int? Winner);

internal sealed partial class CampusSocialState
{
    private float[][]? _conversationInterruptRelations, _conversationContestRelations, _conversationInterruptMoods, _conversationInterruptTraits;
    private float[][]? _conversationInterruptResponses, _conversationContestResponse, _conversationContestWeights;
    private float[][]? _conversationResponseMoods;
    private bool _loadedConversationInterruptions;

    internal bool CanResolveConversationInterruption(int actionId, int observer, int selected, int otherSeat)
    {
        const int responseMoodRows = 191;
        const int responseMoodColumns = 18;

        if (actionId is not ((int)CampusAction.ContestConversation or (int)CampusAction.ConversationIntervention or (int)CampusAction.ContestEncounter or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter) || observer == selected || observer == otherSeat || selected == otherSeat || !_actors.ContainsKey(observer) || !_actors.TryGetValue(selected, out Actor? selectedActor) || !_actors.ContainsKey(otherSeat))
            return false;

        if (!_loadedConversationInterruptions)
        {
            _loadedConversationInterruptions = true;
            _conversationInterruptResponses = ReadActivityTable("jg2_01_00_16.lst", InterruptionResponseRows, InterruptionResponseColumns);
            _conversationContestResponse = ReadActivityTable("jg2_01_00_15.lst", ContestResponseRows, ContestResponseColumns, true);
            _conversationContestWeights = ReadActivityTable("jg2_01_00_14.lst", ContestWeightRows, ContestOutcomeCount);
            _conversationInterruptRelations = ReadInterruptionNoticeRelationships();
            _conversationContestRelations = ReadInterruptionContestRelationships();
            _conversationInterruptMoods = ReadInterruptionMoods();
            _conversationInterruptTraits = ReadInterruptionTraits();
            _conversationResponseMoods = ReadActivityTable("jg2_01_01_00.lst", responseMoodRows, responseMoodColumns);
        }

        return _conversationInterruptMoods is not null &&
            _conversationInterruptTraits is not null &&
            GetRules() is not null &&
            (actionId is (int)CampusAction.ConversationIntervention or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter ? _conversationInterruptResponses is not null && _conversationInterruptRelations is not null : _conversationContestResponse is not null && _conversationContestWeights is not null && _conversationContestRelations is not null && _conversationResponseMoods is not null) &&
            //43C610's provisional two-person Ignore888 continuation is separate.
            (actionId is (int)CampusAction.ContestEncounter or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter || !selectedActor.HasAcceptedIgnoreRequest(observer));
    }

    internal CampusConversationInterruptionOutcome? ResolveConversationInterruption(int actionId, int observer, int selected, int otherSeat, Func<int> draw)
    {
        if (!CanResolveConversationInterruption(actionId, observer, selected, otherSeat))
            return null;

        const int controllerRecordedResponse = 0;
        const int responseCombinationStride = (int)CampusResponse.Pardon + 1;
        const int refusedMoodRow = 2;
        const int acceptedMoodRow = 3;
        const int pardonMoodRow = 4;
        const int contestOtherOpinionOffset = 0x45;
        const int contestWinnerOpinionOffset = 0x46;
        const int relationshipWidth = 4;

        Actor[] roles =
        [
            _actors[observer],
            _actors[selected],
            _actors[otherSeat]
        ];

        CampusSocialRules rules = _rules!;
        //4397E0 reuses the old pair controller via43C0E0/43C610 before43C280.
        //587C00 returns0 for63..68 before its lottery/effects.43DC30 contacts
        //a second time; the ordinary action tally therefore records response0.
        RecordPublicPairContact(roles[(int)EncounterInterruptionRole.Observer], roles[(int)EncounterInterruptionRole.Target]);
        RecordPublicPairContact(roles[(int)EncounterInterruptionRole.Observer], roles[(int)EncounterInterruptionRole.Target]);
        RecordPairAction(roles[(int)EncounterInterruptionRole.Observer], roles[(int)EncounterInterruptionRole.Target], actionId, controllerRecordedResponse);
        roles[(int)EncounterInterruptionRole.Observer].RefreshContactHistory(selected);
        roles[(int)EncounterInterruptionRole.Target].RefreshContactHistory(observer);
        roles[(int)EncounterInterruptionRole.Target].RefreshGrievance(observer);
        int selectedResponse = 0, otherResponse = 0, challenge = 0, contestResult = -1;
        int? winner = null;

        if (actionId == (int)CampusAction.ConversationIntervention)
        {
            //588840: four ordered strong-love bits, then neutral additions.
            int interventionEffectRow = (Love(selected, otherSeat) == 0 ? 0 : 8) + (Love(otherSeat, selected) == 0 ? 0 : 4) + (Love(selected, observer) == 0 ? 0 : 2) + (Love(otherSeat, observer) == 0 ? 0 : 1);
            selectedResponse = (int)_conversationInterruptResponses![interventionEffectRow][0] + (Neutral(selected, observer) ? 1 : 0);
            otherResponse = (int)_conversationInterruptResponses[interventionEffectRow][1] + (Neutral(otherSeat, observer) ? 1 : 0);
            interventionEffectRow = selectedResponse is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon && otherResponse is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon ? selectedResponse * responseCombinationStride + otherResponse : -1;
            ApplyRelation(_conversationInterruptRelations!, interventionEffectRow, 0, (int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
            ApplyRelation(_conversationInterruptRelations!, interventionEffectRow, 1, (int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Other);
            ApplyRelation(_conversationInterruptRelations!, interventionEffectRow, 2, (int)EncounterInterruptionRole.Target, (int)EncounterInterruptionRole.Observer);
            ApplyRelation(_conversationInterruptRelations!, interventionEffectRow, 3, (int)EncounterInterruptionRole.Other, (int)EncounterInterruptionRole.Observer);
            int observerMoodRow = !Neutral(observer, selected) || !Neutral(observer, otherSeat) ? 0 : 1;
            ApplyMood((int)EncounterInterruptionRole.Observer, observerMoodRow);

            int selectedMoodRow = selectedResponse switch
            {
                (int)CampusResponse.Refused => refusedMoodRow,
                (int)CampusResponse.Accepted => acceptedMoodRow,
                (int)CampusResponse.Pardon => pardonMoodRow,
                _ => pardonMoodRow
            };

            ApplyMood((int)EncounterInterruptionRole.Target, selectedMoodRow);

            int otherMoodRow = otherResponse switch
            {
                (int)CampusResponse.Refused => refusedMoodRow,
                (int)CampusResponse.Accepted => acceptedMoodRow,
                (int)CampusResponse.Pardon => pardonMoodRow,
                _ => pardonMoodRow
            };

            ApplyMood((int)EncounterInterruptionRole.Other, otherMoodRow);
            RecordInterruptionContacts(roles);
        }
        else
        {
            RecordInterruptionContacts(roles);

            //43CF30..3E/5882E0: response owner is role2 (+24). Preserve the
            //native roles even though the subsequent Ans voice belongs to1.
            if (ResolveConversationChallenge(observer, selected, otherSeat, draw) is not { } resolvedChallenge)
                return null;

            challenge = resolvedChallenge;

            switch ((CampusResponse)challenge)
            {
                case CampusResponse.Accepted:
                    contestResult = ConversationContestResult(observer, selected, otherSeat, draw);

                    if (contestResult == (int)CampusConversationContestResult.Unresolved)
                        contestResult = (int)CampusConversationContestResult.Pardon;

                    break;
                case CampusResponse.Refused:
                    contestResult = -1;

                    break;
                case CampusResponse.Pardon:
                default:
                    contestResult = ContestFallbackResult;

                    break;
            }

            if (contestResult is (int)EncounterInterruptionRole.Observer or (int)EncounterInterruptionRole.Target)
            {
                winner = contestResult == (int)EncounterInterruptionRole.Observer ? observer : selected;
                int losingActor = contestResult == (int)EncounterInterruptionRole.Observer ? selected : observer;
                _actors[losingActor].SetOpinion(otherSeat, contestOtherOpinionOffset, true);
                _actors[losingActor].RefreshGrievance(otherSeat);
                _actors[losingActor].SetOpinion(winner.Value, contestWinnerOpinionOffset, true);
                _actors[losingActor].RefreshGrievance(winner.Value);
            }

            ApplyConversationContestEffects(roles, (CampusConversationContestResult)contestResult, draw);
            RecordConversationContestDecision(observer, selected, otherSeat, winner);
        }

        if (actionId == (int)CampusAction.ContestConversation)
            foreach (Actor contactOwner in roles)
            {
                foreach (Actor recipient in roles.Where(recipient => recipient != contactOwner))
                    contactOwner.RefreshContactHistory(recipient.Seat);
            }

        return new CampusConversationInterruptionOutcome(actionId, observer, selected, otherSeat, selectedResponse, otherResponse, challenge, contestResult, winner);

        int Love(int ownerSeat, int targetSeat) => RelationshipLevel(ownerSeat, targetSeat, 0);

        bool Neutral(int ownerSeat, int targetSeat) => Love(ownerSeat, targetSeat) == 2 && RelationshipLevel(ownerSeat, targetSeat, 1) == 2;

        void ApplyRelation(float[][] table, int effectRow, int block, int ownerRole, int recipient)
        {
            if ((uint)effectRow >= table.Length)
                return;

            float[] relationshipRow = table[effectRow];
            int relationshipBlockOffset = block * relationshipWidth;
            Span<int> points = stackalloc int[ReactionRelationshipColumns];

            if (ReadRelationshipPoints(relationshipRow.AsSpan(relationshipBlockOffset, relationshipWidth), points))
            {
                Actor ownerActor = roles[ownerRole];
                Actor recipientActor = roles[recipient];
                CampusSocialRelation relation = _relationships[(roles[ownerRole].Seat, roles[recipient].Seat)];
                rules.ApplyRelationshipValues(points, ownerActor, recipientActor, relation, draw, requireTransformedSum: false);
            }
        }

        void ApplyMood(int ownerRole, int moodRow)
        {
            Actor moodOwner = roles[ownerRole];
            int[] points = ReactionMoodPoints(_conversationInterruptMoods![moodRow], _conversationInterruptTraits!, moodOwner.HasTrait);
            IEnumerable<Actor> moodSourceActors = roles.Where(recipient => recipient != moodOwner);
            ApplyMoodValues(moodOwner, points, moodSourceActors);
        }

        void ApplyMoodValues(Actor moodOwner, int[] points, IEnumerable<Actor> recipients)
        {
            if (points.Sum() == 0)
                return;

            moodOwner.Mood.Apply(points, draw);

            foreach (Actor recipient in recipients)
                moodOwner.RecordMoodSources(recipient, points);
        }
    }

    private void RecordInterruptionContacts(Actor[] roles)
    {
        RecordPublicPairContact(roles[(int)EncounterInterruptionRole.Observer], roles[(int)EncounterInterruptionRole.Target]);
        RecordPublicPairContact(roles[(int)EncounterInterruptionRole.Observer], roles[(int)EncounterInterruptionRole.Other]);
        RecordPublicPairContact(roles[(int)EncounterInterruptionRole.Target], roles[(int)EncounterInterruptionRole.Other]);
    }
}