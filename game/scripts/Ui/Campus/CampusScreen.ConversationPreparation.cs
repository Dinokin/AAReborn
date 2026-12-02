using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private sealed record PendingConversationPartner(int Seat, int Generation, CancellationTokenSource Cancellation, CharacterModel.PreparingCharacter Preparation)
    {
        internal bool Incoming { get; init; }
    }

    private PendingConversationPartner? _conversationPartnerPreparation;

    private void PrepareIncomingConversationPartner(int seat)
    {
        if (CanNavigate && !_map.Visible && !InDoorway && Travel.PursuitSeat is null &&
            (_conversationPartnerPreparation is null || _conversationPartnerPreparation.Seat == seat || _conversationPartnerPreparation.Preparation.Completion.IsCompleted))
            PrepareConversationPartner(seat, incoming: true);
    }

    private void PrepareConversationPartner(int seat, bool incoming = false)
    {
        var assets = Assets.Instance;
        if (_conversationPartnerPreparation is { } existing && existing.Seat == seat && existing.Generation == assets.ClassCacheGeneration && existing.Incoming == incoming)
            return;

        CancelConversationPartner();
        var member = _details.Roster[seat];
        var appearance = _world.SchoolDay.Appearance(seat);
        var request = new CharacterModel.EncounterModelRequest(member, member.ActiveAauAppearance, appearance.Outfit, (int)appearance.Clothing) { Conversation = true };
        var stop = new CancellationTokenSource();
        _conversationPartnerPreparation = new(seat, assets.ClassCacheGeneration, stop, new(assets, request, stop.Token)) { Incoming = incoming };
    }

    private void CancelAbandonedConversationPreparation()
    {
        if (_conversationPartnerPreparation is { } pending &&
            (pending.Incoming ? _autonomy?.IsApproachingPlayerConversation(pending.Seat) != true : Travel.PursuitSeat != pending.Seat))
            CancelConversationPartner();
    }

    private CharacterModel.PreparedEncounterModels? TakeConversationPartner(int seat)
    {
        var pending = _conversationPartnerPreparation;
        var models = pending is not null && pending.Seat == seat && pending.Generation == Assets.Instance.ClassCacheGeneration ? pending.Preparation.ReadyModels : null;
        CancelConversationPartner();

        return models;
    }

    private void CancelConversationPartner()
    {
        if (_conversationPartnerPreparation is not { } pending)
            return;

        _conversationPartnerPreparation = null;
        pending.Cancellation.Cancel();
        pending.Cancellation.Dispose();
    }
}
