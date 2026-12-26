using System.Buffers.Binary;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const int AlbumImageSize = 640;
    private readonly List<PoserPage> _album = [];
    private sealed record PageEdit(int Index, PoserPage? BeforePage, PoserPage? AfterPage) : SceneEdit(Index, null, null);

    private void ApplyPageEdit(PageEdit edit, bool undo)
    {
        PoserPage? page = undo ? edit.BeforePage : edit.AfterPage;

        if (page is null)
            _album.RemoveAt(edit.Index);
        else if ((undo ? edit.AfterPage : edit.BeforePage) is null)
            _album.Insert(edit.Index, page);
        else
            _album[edit.Index] = page;
    }

    private void ChangePage(PageEdit edit)
    {
        Record(edit);
        ApplyPageEdit(edit, false);
    }

    private PoserScene AlbumStill()
    {
        var items = new List<PoserItem>(_byId.Count);

        foreach (TreeItem row in DescendantRows(_treeRoot))
        {
            SceneEntry entry = _byId[RowId(row)];
            PoserItem item = VisibleTransform(entry);

            if (entry.Visual is PoserCharacter actor)
            {
                if (entry.Player is { } player && _previewing)
                {
                    player.CaptureJoints();
                    item = item with { Pose = CapturePose(entry, player) };

                    if (player.AnimatedGaze)
                        item = item with { FaceOptions = item.FaceOptions with { Gaze = PoserGazeMode.Manual } };
                }
                else if (!item.Pose.PhysicsPaused)
                {
                    item = item with { Pose = actor.PausePhysics(item.Pose) };
                }
            }
            else if (entry.Player is not null && entry.Parts is { } parts)
            {
                item = parts.Capture(item);
            }
            else if (entry.PreviewOptics is { } lens)
            {
                item = item with { LightColor = lens.LightColor, Intensity = lens.Intensity, LightRange = lens.LightRange, Fov = lens.Fov, FocusDistance = lens.FocusDistance, BlurStrength = lens.BlurStrength };
            }

            items.Add(item);
        }

        Camera3D view = _watchCamera ? _performanceCamera : _editor;

        return new PoserScene(items, _environment)
        {
            Session = new PoserSession(view.GlobalTransform, view.Fov, 0, false, false, Guid.Empty, _selected?.Item.Id ?? Guid.Empty, [])
        };
    }

    private void LoadPage(PoserPage page)
    {
        PoserScene stage = page.Still with { Outfits = _outfits.ToArray(), Album = _album.ToArray() };
        AdoptScene(new LoadedPoserScene(stage, _sceneAssets), _scenePath);
        _savedStep = -1;
    }

    private void OpenAlbum()
    {
        EndInteraction();
        var dialog = new ConfirmationDialog { Title = "Picture album", OkButtonText = "Load still…", CancelButtonText = "Close", Exclusive = true };
        var panel = new VBoxContainer();
        dialog.AddChild(panel);
        var top = new HBoxContainer();
        panel.AddChild(top);
        SpinBox chapter = Field("Chapter", 9999, 1);
        SpinBox number = Field("Page", 9999, 1);
        SpinBox delay = Field("Delay (s)", 3600, .1);
        delay.Value = 3;
        Button capture = new() { Text = "Capture" };
        top.AddChild(capture);
        var viewer = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        panel.AddChild(viewer);
        var list = new ItemList { CustomMinimumSize = new Vector2(128, 160) };
        viewer.AddChild(list);
        var preview = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        viewer.AddChild(preview);
        var bar = new HBoxContainer();
        panel.AddChild(bar);
        Button previous = new() { Text = "Previous" };
        bar.AddChild(previous);
        Button next = new() { Text = "Next" };
        bar.AddChild(next);
        Button play = new() { Text = "Play" };
        bar.AddChild(play);
        var repeat = new CheckBox { Text = "Repeat" };
        bar.AddChild(repeat);
        Button timing = new() { Text = "Set delay" };
        bar.AddChild(timing);
        Button delete = new() { Text = "Delete" };
        bar.AddChild(delete);
        var timer = new Godot.Timer { OneShot = true };
        dialog.AddChild(timer);
        var selected = -1;
        timer.Timeout += Advance;
        capture.Pressed += Capture;
        previous.Pressed += Previous;
        next.Pressed += Next;
        play.Pressed += Toggle;
        timing.Pressed += SetDelay;
        delete.Pressed += Delete;
        list.ItemSelected += Pick;
        dialog.Confirmed += Load;
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        Refresh(0);
        dialog.PopupCenteredClamped(new Vector2I(800, 490));

        SpinBox Field(string label, int maximum, double step)
        {
            top.AddChild(new Label { Text = label });
            var field = new SpinBox { Step = step, MinValue = step, MaxValue = maximum, Value = 1 };
            top.AddChild(field);

            return field;
        }

        void Refresh(int index)
        {
            list.Clear();

            foreach (PoserPage page in _album)
                list.AddItem($"Ch. {page.Chapter}  ·  {page.Number}");

            Pick(_album.Count == 0 ? -1 : Math.Min(index, _album.Count - 1));
        }

        void Pick(long index)
        {
            Pause();
            Display((int)index);
        }

        void Display(int index)
        {
            selected = index;
            bool empty = index < 0;
            dialog.GetOkButton().Disabled = empty;
            delete.Disabled = timing.Disabled = empty;
            previous.Disabled = index <= 0;
            next.Disabled = index + 1 >= _album.Count;
            play.Disabled = _album.Count < 2;
            preview.Texture = null;

            if (empty)
                return;

            PoserPage page = _album[index];
            list.Select(index);
            list.EnsureCurrentIsVisible();
            chapter.Value = page.Chapter;
            number.Value = page.Number;
            delay.Value = page.Delay;
            byte[] thumbnail = page.Still.Preview;
            using Image image = new();

            if (BinaryPrimitives.ReadUInt32BigEndian(thumbnail.AsSpan(16)) <= AlbumImageSize && BinaryPrimitives.ReadUInt32BigEndian(thumbnail.AsSpan(20)) <= AlbumImageSize && image.LoadPngFromBuffer(thumbnail) == Error.Ok)
                preview.Texture = ImageTexture.CreateFromImage(image);
        }

        async void Capture()
        {
            if (_capturing)
                return;

            Pause();
            int section = (int)chapter.Value;
            int page = (int)number.Value;
            float seconds = (float)delay.Value;
            var index = 0;

            while (index < _album.Count && (_album[index].Chapter < section || (_album[index].Chapter == section && _album[index].Number < page)))
                index++;

            if (index < _album.Count && _album[index].Chapter == section && _album[index].Number == page)
            {
                page = _album[index].Number;

                do
                {
                    page++;
                    index++;
                }
                while (index < _album.Count && _album[index].Chapter == section && _album[index].Number == page);
            }

            if (page > number.MaxValue)
            {
                Notice("Choose another chapter or a free page number.");

                return;
            }

            capture.Disabled = true;

            try
            {
                PoserScene still = AlbumStill();
                Vector2I size = _stage.Size;
                float scale = Math.Min(1, (float)AlbumImageSize / Math.Max(size.X, size.Y));
                using Image image = await CaptureImage(null, ((Vector2I)((Vector2)size * scale)).Max(new Vector2I(2, 2)));

                if (!IsInstanceValid(dialog) || !dialog.Visible)
                    return;

                ChangePage(new PageEdit(index, null, new PoserPage(section, page, seconds, still with { Preview = image.SavePngToBuffer() })));
                Refresh(index);
            }
            catch (Exception error) when (IsFileError(error))
            {
                Notice(error.Message);
            }
            finally
            {
                if (IsInstanceValid(capture))
                    capture.Disabled = false;
            }
        }

        void Previous()
        {
            Pick(selected - 1);
        }

        void Next()
        {
            Pick(selected + 1);
        }

        void Pause()
        {
            timer.Stop();
            play.Text = "Play";
        }

        void Toggle()
        {
            if (!timer.IsStopped())
            {
                Pause();

                return;
            }

            if (selected == _album.Count - 1)
                Display(0);

            play.Text = "Pause";
            timer.Start(_album[selected].Delay);
        }

        void Advance()
        {
            if (selected + 1 == _album.Count && !repeat.ButtonPressed)
            {
                Pause();

                return;
            }

            Display((selected + 1) % _album.Count);
            timer.Start(_album[selected].Delay);
        }

        void SetDelay()
        {
            PoserPage page = _album[selected];

            if (page.Delay != (float)delay.Value)
                ChangePage(new PageEdit(selected, page, page with { Delay = (float)delay.Value }));

            Pick(selected);
        }

        void Delete()
        {
            if (_capturing)
                return;

            ChangePage(new PageEdit(selected, _album[selected], null));
            Refresh(selected);
        }

        void Load()
        {
            Pause();
            PoserPage page = _album[selected];
            dialog.QueueFree();
            var warning = new ConfirmationDialog
            {
                Title = "Load still",
                DialogText = "Replace the working stage, animation and undo history with this still? The album will stay available.",
                OkButtonText = "Load still"
            };

            warning.Confirmed += Confirm;
            warning.Canceled += warning.QueueFree;
            AddChild(warning);
            warning.PopupCentered();

            void Confirm()
            {
                warning.QueueFree();
                LoadPage(page);
            }
        }
    }
}