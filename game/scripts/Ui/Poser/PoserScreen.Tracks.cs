using AAReborn.Poser;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Motion;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private void AssignTrack(Guid owner, PerformanceTrack track, string path)
    {
        PoserPerformance next = _performance ?? new PoserPerformance();
        PoserTrackAsset asset = _playback.Sources.LoadTrack(track, path, next.Source(owner, track) == path);

        if (track == PerformanceTrack.Camera && next.CameraScale == 0)
            next = next with
            {
                CameraScale = InitialCameraScale()
            };

        if (owner != Guid.Empty)
        {
            SceneEntry entry = _scene.Items[owner];
            MotionBinding.ValidateFace((PoserCharacter)entry.Visual!, entry.Item, track, asset);
        }

        PoserAssetSource.RememberPick(path);
        ChangePerformance(next.WithSource(owner, track, path), asset);
    }

    private void PickTrack(Guid target, PerformanceTrack track)
    {
        string[] filters = track == PerformanceTrack.Audio ? [PoserTrackAsset.SupportsMp3 ? "*.wav,*.ogg,*.mp3 ; Soundtrack" : "*.wav,*.ogg ; Soundtrack"] : ["*.vmd ; MMD motion"];
        PickFile(track == PerformanceTrack.Audio ? "Choose soundtrack" : $"Choose {track.ToString().ToLowerInvariant()} motion", filters, path => AssignTrack(target, track, path));
    }

    private void ClearTrack(Guid owner, PerformanceTrack track)
    {
        if (_performance is not { } current)
            return;

        PoserPerformance next = current.WithSource(owner, track, "");
        ChangePerformance(next.HasTracks ? next : null);
    }

    private void TrackField(Guid performer, PerformanceTrack track, string source)
    {
        string label = track switch
        {
            PerformanceTrack.Body => "Motion",
            PerformanceTrack.Camera => "Camera motion",
            PerformanceTrack.Audio => "Soundtrack",
            PerformanceTrack.Lips or PerformanceTrack.Expression or PerformanceTrack.Gaze => track.ToString(),
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };

        var row = new HBoxContainer();
        _properties.AddChild(row);

        var choose = new Button
        {
            Text = source.Length == 0 ? $"{label}…" : $"{label} · {Path.GetFileName(source)}",
            TooltipText = source,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        row.AddChild(choose);
        choose.Pressed += () => PickTrack(performer, track);

        if (source.Length == 0)
            return;

        var remove = new Button
        {
            Text = "×",
            TooltipText = $"Remove {label.ToLowerInvariant()}"
        };

        row.AddChild(remove);
        remove.Pressed += () => ClearTrack(performer, track);

        if (_playback.Sources.Error(performer, track) is { } error)
            Wrapped(error);
    }

    private void SetTracks(Guid owner, PoserPerformerTracks tracks)
    {
        PoserPerformance current = _performance ?? new PoserPerformance();

        PoserPerformance next = current with
        {
            Performers = tracks.HasTracks ? current.Performers.SetItem(owner, tracks) : current.Performers.Remove(owner)
        };

        ChangePerformance(next.HasTracks ? next : null);
    }
}