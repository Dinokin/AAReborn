using AAReborn.AssetLoading;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.HighDetail.Encounter;
using AAReborn.Rendering.Rooms;
using AAReborn.Ui.Campus;
using Godot;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private static async Task<EncounterScreen?> PrepareViewportAsync(Presentation presentation, CancellationToken cancellation)
    {
        // First use registers the screen's C# script. Keep scene nodes on the main thread.
        OpeningAudio? audio = await Assets.Instance.PrepareInBackground(LoadOpening, cancellation);

        if (cancellation.IsCancellationRequested || audio is null)
            return null;

        EncounterScreen screen = PrepareViewport(presentation.Session);

        try
        {
            screen.SetEncounterVoices(presentation.Actors, audio);
            screen.PrepareOpeningVoices();

            return screen;
        }
        catch
        {
            screen.DiscardViewport();

            throw;
        }

        static OpeningAudio? LoadOpening(CancellationToken stop)
        {
            if (GD.Load<CSharpScript>("res://game/scripts/Ui/Encounter/EncounterScreen.cs") is null || stop.IsCancellationRequested)
                return null;

            return LoadEncounterVoices();
        }
    }

    internal void DiscardViewport()
    {
        foreach (EncounterSpeaker speaker in _encounterSpeakers)
            DiscardPreparedEncounterVoices(speaker);

        Free();
    }

    internal readonly record struct Presentation(CampusEncounterSession Session, CampusEncounterActors Actors, IReadOnlyList<EncounterStyle> Styles);

    internal readonly record struct PreparedAssets(PreparedRoomArt? Room, EncounterScreen? Viewport);

    internal sealed class Preparation
    {
        private readonly CampusScreen _campus;
        private readonly CancellationTokenSource _cancellation = new();
        private readonly int _generation = Assets.Instance.ClassCacheGeneration;
        private readonly CharacterModel.PreparedEncounterModels? _player;
        private Task<PreparedRoomArt?>? _backdrop;
        private EncounterMotion.PreparingPair? _models;
        private Node? _parked;
        private Task<EncounterScreen?>? _viewport;

        internal Preparation(CampusScreen campus, Presentation presentation, CampusScreen.EncounterAppearances appearances, CharacterModel.PreparedEncounterModels? partner)
        {
            _campus = campus;
            _player = campus.EncounterPlayer;
            CampusEncounterSession session = presentation.Session;
            CampusEncounterRequest request = session.Request;
            CampusEncounterActors actors = presentation.Actors;
            CancellationToken cancellation = _cancellation.Token;
            bool playerInitiates = request.InitiatorSeat == actors.PlayerSeat;
            CharacterModel.EncounterModelRequest initiator = new CharacterModel.EncounterModelRequest(actors.Initiator, actors.Initiator.ActiveAauAppearance, appearances.Initiator.Outfit, (int)appearances.Initiator.Clothing).WithPartner(playerInitiates ? _player : partner);
            CharacterModel.EncounterModelRequest recipient = new CharacterModel.EncounterModelRequest(actors.Recipient, actors.Recipient.ActiveAauAppearance, appearances.Recipient.Outfit, (int)appearances.Recipient.Clothing).WithPartner(playerInitiates ? partner : _player);
            var intro = new EncounterMotion.IntroSetup(session.PlaybackRoles, request.UsesForcedIntro(actors.PlayerSeat));
            _models = EncounterMotion.PreparePair(initiator, recipient, intro, cancellation);
            _backdrop = campus.PrepareEncounterBackdrop(request, cancellation);
            _parked = (playerInitiates ? recipient : initiator).Partner?.Rendered?.Park();
            campus.TreeExiting += Cancel;
            _viewport = PrepareViewportAsync(presentation, cancellation);
        }

        internal async ValueTask FinishColdModels()
        {
            if (_models is not { } models)
                throw new OperationCanceledException();

            // Both reads are already running. A transferred actor can use its existing sources.
            if (models.Initiator.ReadyModels?.Rendered is null)
                await models.Initiator.Completion;

            if (models.Recipient.ReadyModels?.Rendered is null)
                await models.Recipient.Completion;

            if (_models is null)
                throw new OperationCanceledException();
        }

        internal PreparedAssets TakeReady()
        {
            bool current = Assets.Instance.ClassCacheGeneration == _generation;
            PreparedRoomArt? room = current && _backdrop is { IsCompletedSuccessfully: true } ? _backdrop.Result : null;

            if (room is not null)
                _backdrop = null;

            EncounterScreen? preparedViewport = _viewport is { IsCompletedSuccessfully: true } ? _viewport.Result : null;
            _viewport = null;

            if (!current)
            {
                preparedViewport?.DiscardViewport();
                preparedViewport = null;
            }

            return new PreparedAssets(room, preparedViewport);
        }

        internal EncounterMotion.PreparedPair? TakeModels()
        {
            if (_models is null || Assets.Instance.ClassCacheGeneration != _generation)
            {
                Cancel();

                return null;
            }

            EncounterMotion.PreparedPair models = _models.ReadyModels(_campus.GetTree());
            _cancellation.Cancel();

            return models;
        }

        internal void Cancel()
        {
            if (_models is not { } models)
                return;

            _models = null;
            _campus.TreeExiting -= Cancel;
            models.CancelOpening();

            // A cold primary can span frames before the second actor leaves its parking node.
            if (_player is not null && ReferenceEquals(_campus.EncounterPlayer, _player))
                _campus.ReleaseEncounterPlayer();

            _parked?.QueueFree();
            _parked = null;

            if (_viewport is { IsCompletedSuccessfully: true })
                _viewport.Result?.DiscardViewport();

            _viewport = null;
            _cancellation.Cancel();
            models.Initiator.ReleasePublishedBuffers();
            models.Recipient.ReleasePublishedBuffers();
            _cancellation.Dispose();

            if (_backdrop is not null)
            {
                _ = _backdrop.ContinueWith(DisposeBackdrop, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                _backdrop = null;
            }

            static void DisposeBackdrop(Task<PreparedRoomArt?> read)
            {
                read.Result?.Dispose();
            }
        }
    }
}