using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.HighDetail.Encounter;
using AAReborn.Rendering.Characters.Shared.Materials;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private PendingConversationPartner? _conversationPartnerPreparation;
    private CharacterModel.PreparedEncounterModels? _lastConversationPartner;
    private Node? _parkedConversationPartner;

    internal void StoreConversationPartner(CharacterModel.PreparedEncounterModels? partner)
    {
        ReleaseConversationPartner();

        if (partner is not { Rendered: { } rendered, Suspend: { } suspend })
            return;

        _parkedConversationPartner = rendered.Park();
        suspend();
        _lastConversationPartner = partner;
    }

    internal EncounterMotion.PreparedPair TakeRestartModels(int winner)
    {
        // The winner initiates the new scene. Both rigs move out of their parked parents during the covered swap.
        EncounterMotion.PreparedPair models = winner == _details.PlayerSeat ? new EncounterMotion.PreparedPair(EncounterPlayer, _lastConversationPartner, null, null) : new EncounterMotion.PreparedPair(_lastConversationPartner, EncounterPlayer, null, null);

        ReleaseConversationPartner();
        ReleaseEncounterPlayer();

        return models;
    }

    internal void ReleaseConversationPartner()
    {
        _parkedConversationPartner?.QueueFree();
        _parkedConversationPartner = null;
        _lastConversationPartner = null;
    }

    private CharacterModel.PreparedEncounterModels? ConversationModel(int seat, RosterMember member)
    {
        if (_lastConversationPartner is { } last && last.Matches(member, member.ActiveAauAppearance))
            return last;

        CharacterModel.PreparedEncounterModels? resident = _population.ConversationModel(seat);

        return resident?.Matches(member, member.ActiveAauAppearance) == true ? resident : null;
    }

    internal CharacterModel.PreparedEncounterModels? TakeConversationModel(int seat, CharacterModel.PreparedEncounterModels? prepared)
    {
        prepared ??= ConversationModel(seat, _details.Roster[seat]);

        // Wait for actual contact, since an approach can be cancelled. Display moves a reused actor out before queued deletion.
        if (_lastConversationPartner is not null)
            ReleaseConversationPartner();

        return prepared;
    }

    private void PrepareIncomingConversationPartner(int seat, int action)
    {
        if (ReadControlAvailability().CanUseRoomControls && Travel.PursuitSeat is null && (_conversationPartnerPreparation is null || _conversationPartnerPreparation.Seat == seat || _conversationPartnerPreparation.Preparation.Completion.IsCompleted))
            PrepareConversationPartner(seat, true, action == (int)CampusAction.PublicSlap);
    }

    private void PrepareConversationPartner(int seat, bool incoming = false, bool publicSlap = false)
    {
        Assets assets = Assets.Instance;

        if (_conversationPartnerPreparation is { } existing && existing.Seat == seat && existing.Generation == assets.ClassCacheGeneration && existing.Incoming == incoming && existing.SlapDialogue is not null == publicSlap)
            return;

        CancelConversationPartner();
        RosterMember member = _details.Roster[seat];
        CancellationTokenSource? stop = null;
        CharacterModel.PreparingCharacter preparation;

        if (ConversationModel(seat, member) is { } ready)
        {
            preparation = new CharacterModel.PreparingCharacter(ready);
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
            Incoming = incoming,
            SlapDialogue = publicSlap ? new CampusConversationLines(_details, GameSession.Instance.Social, Period) : null,
            // Promised dates open with the greeting's clip instead of the resting pose.
            PrebuildOpening = preparation.ReadyModels?.Resume is null && (publicSlap || _autonomy?.IsPromisedDateContact(incoming ? seat : _details.PlayerSeat, incoming ? _details.PlayerSeat : seat) != true)
        };
    }

    private bool PrepareApproachingPartner(CampusAssetWorker worker)
    {
        if (_conversationPartnerPreparation is not { PrebuildOpening: true, OpeningStarted: false } pending || !pending.Preparation.Completion.IsCompletedSuccessfully || pending.Preparation.ReadyModels is not { } sources)
            return false;

        if (pending.Generation != Assets.Instance.ClassCacheGeneration || _world.SchoolDay.Room(pending.Seat) != _currentRoom)
            return false;

        RosterMember member = _details.Roster[pending.Seat];

        if (!sources.Matches(member, member.ActiveAauAppearance))
            return false;

        if (sources.Rendered is not null)
        {
            if (!ReferenceEquals(_population.ConversationModel(pending.Seat), sources))
                return false;

            // The campus actor continues animating while its detached preview is built.
            sources = sources.SnapshotCampus();
        }

        var opening = new CharacterPreview.OpeningModel(member, _world.SchoolDay.Appearance(pending.Seat), OriginalCampusFootwear.ForRoom(_currentRoom), CharacterLightingState.ConversationProfile(Period == CampusPeriod.Evening));

        if (pending.SlapDialogue is not null)
        {
            CampusConversationLines dialogue = pending.SlapDialogue;
            int personality = member.Personality;
            byte[]? playerCard = _details.Roster[_details.PlayerSeat].NativeCard;

            return pending.StartOpening(worker, opening, sources, () => dialogue.PublicSlapClip(personality, playerCard));
        }

        return pending.StartOpening(worker, opening, sources);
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

    private PendingConversationPartner? TakeReadyPublicSlap(int seat)
    {
        if (_conversationPartnerPreparation is not { SlapDialogue: not null } pending || pending.Seat != seat || pending.Generation != Assets.Instance.ClassCacheGeneration || !pending.ReadyForContact())
            return null;

        _conversationPartnerPreparation = null;

        return pending;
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
        private bool _disposed;
        private CharacterPreview.OpeningModel? _opening;
        private CampusAssetWorker? _worker;

        internal bool Incoming { get; init; }
        internal CampusConversationLines? SlapDialogue { get; init; }
        internal bool PrebuildOpening { get; init; }
        internal bool OpeningStarted { get; private set; }

        public void Dispose()
        {
            _disposed = true;
            _opening?.Dispose();
            Cancellation?.Cancel();
            Cancellation?.Dispose();
        }

        internal bool StartOpening(CampusAssetWorker worker, CharacterPreview.OpeningModel opening, CharacterModel.PreparedEncounterModels sources, Func<int>? readClip = null)
        {
            if (!worker.TryPrepare(Build, ReceiveOpening))
                return false;

            OpeningStarted = true;
            _worker = worker;

            return true;

            CharacterPreview.OpeningModel Build()
            {
                if (readClip is not null)
                    opening.Clip = readClip();

                return opening.Build(sources);
            }
        }

        internal bool ReadyForContact()
        {
            // A detached build owns the source buffers until it publishes its result.
            _worker?.InstallPrepared();

            return Preparation.Completion.IsCompletedSuccessfully && (!OpeningStarted || _opening is not null);
        }

        private void ReceiveOpening(CharacterPreview.OpeningModel? opening)
        {
            _worker = null;

            if (_disposed)
                opening?.Dispose();
            else
                _opening = opening;
        }

        internal bool AwaitingOpening(CharacterPreview preview, ClassData details, CampusSchoolDay schoolDay, bool prebuild)
        {
            if (!Preparation.Completion.IsCompleted)
                return true;

            if (!OpeningStarted)
            {
                if (!prebuild || Preparation.ReadyModels is not { Resume: null } sources)
                    return false;

                CampusFootwearMode footwear = OriginalCampusFootwear.ForRoom(schoolDay.Room(Seat));

                if (preview.PreparingOpening(details.Roster[Seat], schoolDay.Appearance(Seat), footwear, sources))
                    return true;

                OpeningStarted = true;

                return false;
            }

            _worker?.InstallPrepared();

            if (_worker is { Busy: true })
                return true;

            TransferOpening(preview);

            return false;
        }

        internal void TransferOpening(CharacterPreview preview)
        {
            if (_opening is not null)
            {
                preview.AcceptOpening(_opening);
                _opening = null;
            }
        }
    }
}