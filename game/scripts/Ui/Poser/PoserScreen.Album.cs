using System.Buffers.Binary;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using AAReborn.Ui.Creator;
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

                    item = item with
                    {
                        Pose = CapturePose(entry, player)
                    };

                    if (player.AnimatedGaze)
                        item = item with
                        {
                            FaceOptions = item.FaceOptions with
                            {
                                Gaze = PoserGazeMode.Manual
                            }
                        };
                }
                else if (!item.Pose.PhysicsPaused)
                {
                    item = item with
                    {
                        Pose = actor.PausePhysics(item.Pose)
                    };
                }
            }
            else if (entry.Player is not null && entry.Parts is { } parts)
            {
                item = parts.Capture(item);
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
        PoserScene stage = page.Still with
        {
            Outfits = _outfits.ToArray(),
            Album = _album.ToArray()
        };

        AdoptScene(new LoadedPoserScene(stage, _sceneAssets), _scenePath);
        _savedStep = -1;
    }

    private void OpenAlbum()
    {
        EndInteraction();
        CardSheet sheet = CharacterCardBrowser.OpenSheet(this, new CharacterCardBrowser.SheetOptions("Picture album", new Vector2I(800, 490), "Close"), () => _albumSheet = null);
        _albumSheet = sheet;
        sheet.Content.SizeFlagsVertical = SizeFlags.ExpandFill;

        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", CreatorScreen.PanelHorizontalMargin);
        sheet.Content.AddChild(top);
        SpinBox chapter = Field(top, "Chapter", 9999, 1);
        SpinBox number = Field(top, "Page", 9999, 1);

        var capture = new Button
        {
            Text = "Capture",
            Icon = CreatorIcons.Get("photo"),
            TooltipText = "Capture the current view. If this page is taken, use the next free page."
        };

        capture.AddThemeConstantOverride("icon_max_width", CreatorScreen.ToolbarIconSize);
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
        Label hint = CreatorScreen.Text(frame, "Capture the current view to add the first page.");
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.AddThemeColorOverride("font_color", CreatorScreen.Muted);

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
        Button previous = CreatorScreen.ToolbarAction(bar, "Previous page", "previous");
        Button play = CreatorScreen.ToolbarAction(bar, "Play", "play");
        Button next = CreatorScreen.ToolbarAction(bar, "Next page", "next");

        var repeat = new CheckBox
        {
            Text = "Repeat"
        };

        bar.AddChild(repeat);
        bar.AddChild(new VSeparator());
        SpinBox delay = Field(bar, "Delay (s)", 3600, .1);
        delay.Value = 3;

        var timing = new Button
        {
            Text = "Set delay"
        };

        bar.AddChild(timing);
        Button load = CreatorScreen.DialogAction(sheet, "Load still…");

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
            CreatorScreen.Text(row, label).VerticalAlignment = VerticalAlignment.Center;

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

            if (BinaryPrimitives.ReadUInt32BigEndian(thumbnail.AsSpan(16)) <= AlbumImageSize && BinaryPrimitives.ReadUInt32BigEndian(thumbnail.AsSpan(20)) <= AlbumImageSize && image.LoadPngFromBuffer(thumbnail) == Error.Ok)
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
            var page = (int)number.Value;
            var seconds = (float)delay.Value;
            var index = 0;
            int end = _album.Count;

            while (index < end)
            {
                int middle = (index + end) / 2;
                PoserPage candidate = _album[middle];

                if (candidate.Chapter < section || (candidate.Chapter == section && candidate.Number < page))
                    index = middle + 1;
                else
                    end = middle;
            }

            while (index < _album.Count && _album[index].Chapter == section && _album[index].Number == page)
            {
                page++;
                index++;
            }

            if (page > number.MaxValue)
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

                var captured = new PoserPage(section, page, seconds, still with
                {
                    Preview = image.SavePngToBuffer()
                });

                ChangePage(new PageEdit(index, null, captured));
                int appended = AddPage(captured);

                if (appended != index)
                    list.MoveItem(appended, index);

                RefreshPages(index, image);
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
            play.Icon = CreatorIcons.Get("play");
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

            play.Icon = CreatorIcons.Get("pause");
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

            CardSheet warning = CharacterCardBrowser.OpenSheet(this, new CharacterCardBrowser.SheetOptions("Load still", new Vector2I(400, 0)), () => _albumSheet = null);
            _albumSheet = warning;
            CreatorScreen.Text(warning.Content, "Replace the working stage, animation and undo history with this still? The album will stay available.").AutowrapMode = TextServer.AutowrapMode.WordSmart;
            CreatorScreen.DialogAction(warning, "Load still").Pressed += Confirm;

            void Confirm()
            {
                warning.Close();
                LoadPage(page);
            }
        }
    }

    private sealed record PageEdit(int Index, PoserPage? BeforePage, PoserPage? AfterPage) : SceneEdit(Index, null, null);
}