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
    private static async Task<EncounterScreen?> PrepareViewportAsync(CampusEncounterSession session, CancellationToken cancellation)
    {
        // First use registers the screen's C# script. Keep scene nodes on the main thread.
        CSharpScript? script = await Assets.Instance.PrepareInBackground(LoadScript, cancellation);

        if (cancellation.IsCancellationRequested || script is null)
            return null;

        return PrepareViewport(session);

        static CSharpScript? LoadScript(CancellationToken stop) => GD.Load<CSharpScript>("res://game/scripts/Ui/Encounter/EncounterScreen.cs");
    }

    internal readonly record struct Presentation(CampusEncounterSession Session, CampusEncounterActors Actors, IReadOnlyList<EncounterStyle> Styles);

    internal readonly record struct PreparedAssets(PreparedRoomArt? Room, EncounterScreen? Viewport);

    internal sealed class Preparation
    {
        private readonly CampusScreen _campus;
        private readonly CancellationTokenSource _cancellation = new();
        private readonly int _generation = Assets.Instance.ClassCacheGeneration;
        private Task<PreparedRoomArt?>? _backdrop;
        private EncounterMotion.PreparingPair? _models;
        private Node? _parked;
        private Task<EncounterScreen?>? _viewport;

        internal Preparation(CampusScreen campus, Presentation presentation, CampusScreen.EncounterAppearances appearances, CharacterModel.PreparedEncounterModels? partner)
        {
            _campus = campus;
            CampusEncounterSession session = presentation.Session;
            CampusEncounterRequest request = session.Request;
            CampusEncounterActors actors = presentation.Actors;
            CancellationToken cancellation = _cancellation.Token;
            bool playerInitiates = request.InitiatorSeat == actors.PlayerSeat;
            CharacterModel.EncounterModelRequest initiator = new CharacterModel.EncounterModelRequest(actors.Initiator, actors.Initiator.ActiveAauAppearance, appearances.Initiator.Outfit, (int)appearances.Initiator.Clothing).WithPartner(playerInitiates ? campus.EncounterPlayer : partner);
            CharacterModel.EncounterModelRequest recipient = new CharacterModel.EncounterModelRequest(actors.Recipient, actors.Recipient.ActiveAauAppearance, appearances.Recipient.Outfit, (int)appearances.Recipient.Clothing).WithPartner(playerInitiates ? partner : campus.EncounterPlayer);
            var intro = new EncounterMotion.IntroSetup(session.PlaybackRoles, request.UsesForcedIntro(actors.PlayerSeat));
            _models = EncounterMotion.PreparePair(initiator, recipient, intro, cancellation);
            _backdrop = campus.PrepareEncounterBackdrop(request, cancellation);
            _parked = (playerInitiates ? recipient : initiator).Partner?.Rendered?.Park();
            campus.TreeExiting += Cancel;
            _viewport = PrepareViewportAsync(session, cancellation);
        }

        internal PreparedAssets TakeReady()
        {
            bool current = Assets.Instance.ClassCacheGeneration == _generation;
            PreparedRoomArt? room = current && _backdrop is { IsCompletedSuccessfully: true } ? _backdrop.Result : null;

            if (room is not null)
                _backdrop = null;

            EncounterScreen? preparedViewport = _viewport is { IsCompletedSuccessfully: true } ? _viewport.Result : null;
            _viewport = null;

            if (_models is not null)
                _campus.ReleaseEncounterPlayer();

            return new PreparedAssets(room, preparedViewport);
        }

        internal EncounterMotion.PreparedPair? TakeModels()
        {
            if (_models is null || Assets.Instance.ClassCacheGeneration != _generation)
            {
                Cancel();

                return null;
            }

            EncounterMotion.PreparedPair models = _models.ReadyModels();
            _cancellation.Cancel();

            return models;
        }

        internal void Cancel()
        {
            if (_models is null)
                return;

            _campus.TreeExiting -= Cancel;
            _parked?.QueueFree();
            _parked = null;

            if (_viewport is { IsCompletedSuccessfully: true })
                _viewport.Result?.QueueFree();

            _viewport = null;
            _models.CancelSecondary();
            _cancellation.Cancel();
            _models.Initiator.ReleasePublishedBuffers();
            _models.Recipient.ReleasePublishedBuffers();
            _models = null;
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