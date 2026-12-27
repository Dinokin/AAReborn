using AAReborn.Poser;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Playback;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly PoserPlayback _playback = new();
    private bool _previewing;

    private PoserSequence Sequence => _performance?.Sequence ?? PoserSequence.Empty;

    private void ResetPlayers(bool restore)
    {
        _previewing = false;

        foreach ((Guid id, Performer player) in _playback.Performers)
            player.Release(restore && _scene.Items.ContainsKey(id));
    }

    private void SampleScene(bool reset, bool starting = false)
    {
        var inspected = Inspected?.Visual as PoserCharacter;
        bool driven = inspected?.BodyDriven == true;
        _playback.SupportId = _scene.SupportId;
        _playback.Sample(_frame, _frame >= _lastFrame, reset);

        bool refreshStill = reset && _characterTab is CharacterTab.Pose or CharacterTab.Face && Inspected is { } entry && PausedPlayer(entry) is not null;

        if (starting || refreshStill || (inspected != null && driven != inspected.BodyDriven))
            RefreshInspector();

        RefreshPerformanceCamera();
        DisplayTransform();

        if (_previewImage is not null && (!_playing || reset))
            _previewPending = true;
    }
}