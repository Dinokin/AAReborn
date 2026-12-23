using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private PendingConversationPartner? _conversationPartnerPreparation;

    internal CharacterModel.PreparedEncounterModels? ConversationModel(int seat) => _population.ConversationModel(seat);

    private void PrepareIncomingConversationPartner(int seat)
    {
        if (CanNavigate && !_map.Visible && !InDoorway && Travel.PursuitSeat is null && (_conversationPartnerPreparation is null || _conversationPartnerPreparation.Seat == seat || _conversationPartnerPreparation.Preparation.Completion.IsCompleted))
            PrepareConversationPartner(seat, true);
    }

    private void PrepareConversationPartner(int seat, bool incoming = false)
    {
        Assets assets = Assets.Instance;

        if (_conversationPartnerPreparation is { } existing && existing.Seat == seat && existing.Generation == assets.ClassCacheGeneration && existing.Incoming == incoming)
            return;

        CancelConversationPartner();
        RosterMember member = _details.Roster[seat];
        CancellationTokenSource? stop = null;
        CharacterModel.PreparingCharacter preparation;

        if (ConversationModel(seat) is { } campus && campus.Matches(member, member.ActiveAauAppearance))
        {
            preparation = new CharacterModel.PreparingCharacter(campus);
        }
        else
        {
            CharacterAppearanceState appearance = _world.SchoolDay.Appearance(seat);

            var request = new CharacterModel.EncounterModelRequest(member, member.ActiveAauAppearance, appearance.Outfit, (int)appearance.Clothing)
            {
                Conversation = true
            };

            stop = new CancellationTokenSource();
            preparation = new CharacterModel.PreparingCharacter(assets, request, stop.Token, true);
        }

        _conversationPartnerPreparation = new PendingConversationPartner(seat, assets.ClassCacheGeneration, stop, preparation)
        {
            Incoming = incoming
        };
    }

    private void CancelAbandonedConversationPreparation()
    {
        if (_conversationPartnerPreparation is { } pending && (pending.Incoming ? _autonomy?.IsApproachingPlayerConversation(pending.Seat) != true : Travel.PursuitSeat != pending.Seat))
            CancelConversationPartner();
    }

    private PendingConversationPartner TakeConversationPartner(int seat)
    {
        if (_conversationPartnerPreparation is not { } pending || pending.Seat != seat || pending.Generation != Assets.Instance.ClassCacheGeneration)
            PrepareConversationPartner(seat);

        PendingConversationPartner partner = _conversationPartnerPreparation!;
        _conversationPartnerPreparation = null;

        return partner;
    }

    private void CancelConversationPartner()
    {
        if (_conversationPartnerPreparation is not { } pending)
            return;

        _conversationPartnerPreparation = null;
        pending.Dispose();
    }

    internal sealed record PendingConversationPartner(int Seat, int Generation, CancellationTokenSource? Cancellation, CharacterModel.PreparingCharacter Preparation) : IDisposable
    {
        internal bool Incoming { get; init; }

        public void Dispose()
        {
            Cancellation?.Cancel();
            Cancellation?.Dispose();
        }
    }
}