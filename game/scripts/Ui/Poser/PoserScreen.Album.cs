using AAReborn.Formats.Original.Cards;
using AAReborn.Poser;
using AAReborn.Storage.Poser;
using AAReborn.Ui.Editors;
using Godot;
using Timer = Godot.Timer;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const int AlbumImageSize = 640;
    private readonly List<PoserPage> _album = [];
    private CardSheet? _albumSheet;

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
        var items = new List<PoserItem>(_scene.Items.Count);

        foreach (SceneEntry entry in _scene.Hierarchy.Descendants())
            items.Add(entry.CaptureStill(_previewing));

        Camera3D view = _watchCamera ? _performanceCamera : _editor;

        return new PoserScene(items, _environment)
        {
            Session = new PoserSession(view.GlobalTransform, view.Fov, 0, false, false, Guid.Empty, _selected?.Item.Id ?? Guid.Empty, [])
        };
    }

    private void LoadPage(PoserPage page)
    {
        PoserScene stage = page.Still with
        {
            Outfits = _scene.Outfits.ToArray(),
            Album = _album.ToArray()
        };

        AdoptScene(new LoadedPoserScene(stage, _sceneAssets), _scenePath);
        _savedStep = -1;
    }

    private void OpenAlbum()
    {
        EndInteraction();
        CardSheet sheet = EditorDialogs.OpenSheet(this, new EditorDialogs.SheetOptions("Picture album", new Vector2I(800, 490), "Close"), () => _albumSheet = null);
        _albumSheet = sheet;
        sheet.Content.SizeFlagsVertical = SizeFlags.ExpandFill;

        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", EditorTheme.PanelHorizontalMargin);
        sheet.Content.AddChild(top);
        SpinBox chapter = Field(top, "Chapter", PoserPage.MaximumNumber, 1);
        SpinBox number = Field(top, "Page", PoserPage.MaximumNumber, 1);

        var capture = new Button
        {
            Text = "Capture",
            Icon = EditorIcons.Get("photo"),
            TooltipText = "Capture the current view. If this page is taken, use the next free page."
        };

        capture.AddThemeConstantOverride("icon_max_width", EditorTheme.ToolbarIconSize);
        top.AddChild(capture);

        top.AddChild(new Control
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        });

        var delete = new Button
        {
            Text = "Delete page"
        };

        top.AddChild(delete);

        var viewer = new HBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill
        };

        sheet.Content.AddChild(viewer);

        var list = new ItemList
        {
            AccessibilityName = "Album pages",
            CustomMinimumSize = new Vector2(156, 128)
        };

        viewer.AddChild(list);

        var frame = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        frame.AddThemeStyleboxOverride("panel", list.GetThemeStylebox("panel"));
        viewer.AddChild(frame);

        var preview = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
        };

        frame.AddChild(preview);
        Label hint = EditorTheme.Text(frame, "Capture the current view to add the first page.");
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.AddThemeColorOverride("font_color", EditorTheme.Muted);

        var timer = new Timer
        {
            OneShot = true
        };

        sheet.Content.AddChild(timer);
        int selected = -1;

        var bar = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        sheet.Actions.AddChild(bar);
        sheet.Actions.MoveChild(bar, 0);
        Button previous = EditorToolbar.ToolbarAction(bar, "Previous page", "previous");
        Button play = EditorToolbar.ToolbarAction(bar, "Play", "play");
        Button next = EditorToolbar.ToolbarAction(bar, "Next page", "next");

        var repeat = new CheckBox
        {
            Text = "Repeat"
        };

        bar.AddChild(repeat);
        bar.AddChild(new VSeparator());
        SpinBox delay = Field(bar, "Delay (s)", PoserPage.MaximumDelay, .1);
        delay.Value = 3;

        var timing = new Button
        {
            Text = "Set delay"
        };

        bar.AddChild(timing);
        Button load = EditorDialogs.DialogAction(sheet, "Load still…");

        capture.Pressed += Capture;
        delete.Pressed += Delete;
        previous.Pressed += Previous;
        play.Pressed += Toggle;
        next.Pressed += Next;
        timing.Pressed += SetDelay;
        load.Pressed += Load;
        timer.Timeout += Advance;
        list.ItemSelected += Pick;

        foreach (PoserPage page in _album)
            AddPage(page);

        RefreshPages(0);

        static SpinBox Field(HBoxContainer row, string label, int maximum, double step)
        {
            EditorTheme.Text(row, label).VerticalAlignment = VerticalAlignment.Center;

            var field = new SpinBox
            {
                AccessibilityName = label,
                Step = step,
                MinValue = step,
                MaxValue = maximum,
                Value = 1
            };

            field.GetLineEdit().AddThemeConstantOverride("minimum_character_width", step == 1 ? 4 : 6);
            row.AddChild(field);

            return field;
        }

        int AddPage(PoserPage page) => list.AddItem($"Ch. {page.Chapter}  ·  Page {page.Number}");

        void Pick(long index)
        {
            Pause();
            Display((int)index, fromList: true);
        }

        void RefreshPages(int index, Image? captured = null)
        {
            bool empty = _album.Count == 0;
            list.Visible = !empty;
            hint.Visible = empty;
            load.Disabled = empty;
            delete.Disabled = timing.Disabled = empty;
            repeat.Disabled = play.Disabled = _album.Count < 2;
            Display(Math.Min(index, _album.Count - 1), captured);
        }

        void Display(int index, Image? captured = null, bool fromList = false)
        {
            selected = index;
            previous.Disabled = index <= 0;
            next.Disabled = index + 1 >= _album.Count;

            if (index < 0)
            {
                preview.Texture = null;

                return;
            }

            if (!fromList)
                list.Select(index);

            PoserPage page = _album[index];
            list.EnsureCurrentIsVisible();
            chapter.Value = page.Chapter;
            number.Value = page.Number;
            delay.Value = page.Delay;

            if (captured is not null)
            {
                ShowPreview(captured);

                return;
            }

            byte[] thumbnail = page.Still.Preview;
            using Image image = new();

            if (RosterCard.IsBoundedPng(thumbnail, AlbumImageSize) && image.LoadPngFromBuffer(thumbnail) == Error.Ok)
                ShowPreview(image);
            else
                preview.Texture = null;
        }

        void ShowPreview(Image image)
        {
            using var texture = ImageTexture.CreateFromImage(image);
            preview.Texture = texture;
        }

        async void Capture()
        {
            if (_capturing)
                return;

            Pause();
            var section = (int)chapter.Value;
            var seconds = (float)delay.Value;

            if (PoserPage.FindSpace(_album, section, (int)number.Value) is not { } space)
            {
                sheet.ShowError("Choose another chapter or a free page number.");

                return;
            }

            sheet.Error.Hide();
            capture.Disabled = true;

            try
            {
                PoserScene still = AlbumStill();
                Vector2I size = _stage.Size;
                float scale = Math.Min(1, (float)AlbumImageSize / Math.Max(size.X, size.Y));
                using Image image = await CaptureImage(null, ((Vector2I)((Vector2)size * scale)).Max(new Vector2I(2, 2)));

                if (_albumSheet != sheet)
                    return;

                var captured = new PoserPage(section, space.Number, seconds, still with
                {
                    Preview = image.SavePngToBuffer()
                });

                ChangePage(new PageEdit(space.Index, null, captured));
                int appended = AddPage(captured);

                if (appended != space.Index)
                    list.MoveItem(appended, space.Index);

                RefreshPages(space.Index, image);
            }
            catch (Exception error) when (IsFileError(error))
            {
                if (_albumSheet == sheet)
                    sheet.ShowError(error.Message);
            }
            finally
            {
                if (_albumSheet == sheet)
                    capture.Disabled = false;
            }
        }

        void Previous()
        {
            Pause();
            Display(selected - 1);
        }

        void Next()
        {
            Pause();
            Display(selected + 1);
        }

        void Pause()
        {
            timer.Stop();
            play.Icon = EditorIcons.Get("play");
            play.TooltipText = play.AccessibilityName = "Play";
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

            play.Icon = EditorIcons.Get("pause");
            play.TooltipText = play.AccessibilityName = "Pause";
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
            Pause();
            PoserPage page = _album[selected];
            var seconds = (float)delay.Value;

            if (page.Delay != seconds)
                ChangePage(new PageEdit(selected, page, page with
                {
                    Delay = seconds
                }));
        }

        void Delete()
        {
            if (_capturing)
                return;

            Pause();
            ChangePage(new PageEdit(selected, _album[selected], null));
            list.RemoveItem(selected);
            RefreshPages(selected);
        }

        void Load()
        {
            Pause();
            PoserPage page = _album[selected];
            sheet.Close();

            CardSheet warning = EditorDialogs.OpenSheet(this, new EditorDialogs.SheetOptions("Load still", new Vector2I(400, 0)), () => _albumSheet = null);
            _albumSheet = warning;
            EditorTheme.Text(warning.Content, "Replace the working stage, animation and undo history with this still? The album will stay available.").AutowrapMode = TextServer.AutowrapMode.WordSmart;
            EditorDialogs.DialogAction(warning, "Load still").Pressed += Confirm;

            void Confirm()
            {
                warning.Close();
                LoadPage(page);
            }
        }
    }

    private sealed record PageEdit(int Index, PoserPage? BeforePage, PoserPage? AfterPage) : SceneEdit(Index, null, null);
}