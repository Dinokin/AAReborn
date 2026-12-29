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
    private CampusAssetWorker? _additionalOpeningWorker;
    private PendingConversationPartner? _conversationPartnerPreparation;
    private PendingConversationPartner? _interruptionPartnerPreparation;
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
        _conversationPartnerPreparation = StartPreparingPartner(seat, incoming, publicSlap);

        // Contact is resolved again on arrival. The pair can part before the player reaches them.
        if (!incoming && _autonomy?.ResolvePlayerContact(seat, _currentRoom).PartnerSeat is { } other)
            _interruptionPartnerPreparation = StartPreparingPartner(other);
    }

    private PendingConversationPartner StartPreparingPartner(int seat, bool incoming = false, bool publicSlap = false)
    {
        Assets assets = Assets.Instance;
        RosterMember member = _details.Roster[seat];
        CharacterAppearanceState appearance = _world.SchoolDay.Appearance(seat);
        CancellationTokenSource? stop = null;
        CharacterModel.PreparingCharacter preparation;

        if (ConversationModel(seat, member) is { } ready)
        {
            preparation = new CharacterModel.PreparingCharacter(ready);
        }
        else
        {
            var request = new CharacterModel.EncounterModelRequest(member, member.ActiveAauAppearance, appearance.Outfit, (int)appearance.Clothing)
            {
                Conversation = true
            };

            stop = new CancellationTokenSource();
            preparation = new CharacterModel.PreparingCharacter(assets, request, stop.Token, true);
        }

        return new PendingConversationPartner(seat, assets.ClassCacheGeneration, stop, preparation)
        {
            Campus = this,
            Member = member,
            Appearance = appearance,
            Incoming = incoming,
            SlapDialogue = publicSlap ? new CampusConversationLines(_details, GameSession.Instance.Social, Period) : null,
            // Promised dates open with the greeting's clip instead of the resting pose.
            PrebuildOpening = preparation.ReadyModels?.Resume is null && (publicSlap || _autonomy?.IsPromisedDateContact(incoming ? seat : _details.PlayerSeat, incoming ? _details.PlayerSeat : seat) != true)
        };
    }

    private bool PrepareApproachingPartner(CampusAssetWorker worker, PendingConversationPartner? pending)
    {
        if (pending is not { PrebuildOpening: true, OpeningStarted: false } || !pending.Preparation.Completion.IsCompletedSuccessfully || pending.Preparation.ReadyModels is not { } sources)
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

        return pending.StartOpening(worker, opening, sources);
    }

    private void CancelAbandonedConversationPreparation()
    {
        if (_conversationPartnerPreparation is { } pending && (pending.Incoming ? _autonomy?.IsApproachingPlayerConversation(pending.Seat) != true : Travel.PursuitSeat != pending.Seat))
            CancelConversationPartner();
    }

    private PendingConversationPartner TakeConversationPartner(int seat, bool publicSlap = false)
    {
        if (_conversationPartnerPreparation is not { } pending || pending.SlapDialogue is not null != publicSlap || !pending.MatchesContact(seat))
        {
            CancelConversationPartner();

            return StartPreparingPartner(seat, publicSlap: publicSlap);
        }

        _conversationPartnerPreparation = null;

        return pending;
    }

    private PendingConversationPartner TakeInterruptionPartner(int seat)
    {
        if (_interruptionPartnerPreparation is not { } pending || !pending.MatchesContact(seat))
            return StartPreparingPartner(seat);

        _interruptionPartnerPreparation = null;

        return pending;
    }

    private void CancelConversationPartner()
    {
        _interruptionPartnerPreparation?.Dispose();
        _interruptionPartnerPreparation = null;
        _conversationPartnerPreparation?.Dispose();
        _conversationPartnerPreparation = null;
    }

    internal sealed record PendingConversationPartner(int Seat, int Generation, CancellationTokenSource? Cancellation, CharacterModel.PreparingCharacter Preparation) : IDisposable
    {
        private bool _disposed;
        private CharacterPreview.OpeningModel? _opening;
        private CharacterModel.PreparedEncounterModels? _queuedSources;
        private CampusAssetWorker? _worker;

        internal required CampusScreen Campus { get; init; }
        internal required RosterMember Member { get; init; }
        internal required CharacterAppearanceState Appearance { get; init; }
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

            // Either cancel the queued build or leave its buffers with the worker that already took them.
            if (_worker is null || Interlocked.Exchange(ref _queuedSources, null) is not null)
                Preparation.ReleaseUnclaimedBuffers();
        }

        internal bool MatchesContact(int seat)
        {
            if (seat != Seat || Generation != Assets.Instance.ClassCacheGeneration || !ReferenceEquals(Member, Campus._details.Roster[seat]) || Appearance != Campus._world.SchoolDay.Appearance(seat))
                return false;

            // A borrowed campus rig may have been replaced during the approach.
            return Cancellation is not null || ReferenceEquals(Preparation.ReadyModels, Campus.ConversationModel(seat, Member));
        }

        internal bool StartOpening(CampusAssetWorker worker, CharacterPreview.OpeningModel opening, CharacterModel.PreparedEncounterModels sources)
        {
            _queuedSources = sources;
            int personality = Member.Personality;
            byte[]? playerCard = SlapDialogue is null ? null : Campus._details.Roster[Campus._details.PlayerSeat].NativeCard;

            if (!worker.TryPrepare(Build, ReceiveOpening))
            {
                _queuedSources = null;

                return false;
            }

            OpeningStarted = true;
            _worker = worker;

            return true;

            CharacterPreview.OpeningModel? Build()
            {
                if (Interlocked.Exchange(ref _queuedSources, null) is not { } snapshot)
                    return null;

                try
                {
                    if (SlapDialogue is not null)
                        opening.Clip = SlapDialogue.PublicSlapClip(personality, playerCard);

                    return opening.Build(snapshot);
                }
                finally
                {
                    Preparation.ReleaseUnclaimedBuffers();
                }
            }
        }

        internal bool ReadyForContact()
        {
            // A detached build owns the source buffers until it publishes its result.
            _worker?.InstallPrepared();

            return _opening is not null || (!OpeningStarted && Preparation.Completion.IsCompletedSuccessfully && Preparation.ReadyModels?.Resume is not null);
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

                // Reuse the campus worker before starting another. Both stay alive across conversations.
                CampusAssetWorker worker = Campus._assetWorker is { Busy: false } available ? available : Campus._additionalOpeningWorker ??= new CampusAssetWorker(Assets.Instance);

                if (worker.Busy)
                    return true;

                RosterMember member = details.Roster[Seat];
                CharacterAppearanceState appearance = schoolDay.Appearance(Seat);

                if (!sources.Matches(member, appearance.ResolveStyle(member)))
                    return false;

                CampusFootwearMode footwear = OriginalCampusFootwear.ForRoom(schoolDay.Room(Seat));
                var opening = new CharacterPreview.OpeningModel(member, appearance, footwear, preview.LightingProfile!.Value);

                if (StartOpening(worker, opening, sources.Rendered is null ? sources : sources.SnapshotCampus()))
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