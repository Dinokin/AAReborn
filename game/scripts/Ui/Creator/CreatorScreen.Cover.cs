using AAReborn.Characters.Creator.Rendering;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private VBoxContainer _coverSettings = null!;
    private Button _removeFrame = null!;

    private void BuildCoverSettings(VBoxContainer section)
    {
        CoverStyle style = Document.CoverStyle;
        AddPropertyDivider(section);
        HBoxContainer frameRow = PhotoRow(section, $"Frame ({CreatorCoverOverlay.RenderSize.X} × {CreatorCoverOverlay.RenderSize.Y})");
        Button chooseFrame = PhotoAction(frameRow, "Choose image…", ChooseCoverFrame);
        chooseFrame.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _removeFrame = PhotoAction(frameRow, "Remove", RemoveCoverFrame);
        _removeFrame.AccessibilityName = "Remove cover frame";

        var corner = new OptionButton
        {
            AccessibilityName = "Personality icon",
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        PhotoRow(section, "Personality icon").AddChild(corner);

        foreach (string label in new[]
        {
            "None", "Top left", "Top right", "Bottom left", "Bottom right"
        })
            corner.AddItem(label);

        corner.Select((int)style.Badge);

        corner.ItemSelected += index => StyleCover(Document.CoverStyle with
        {
            Badge = (CoverBadgeCorner)index
        });

        var showName = new CheckBox
        {
            Text = "Character name",
            ButtonPressed = style.CharacterName
        };

        section.AddChild(showName);

        var fields = new VBoxContainer
        {
            Visible = style.CharacterName
        };

        section.AddChild(fields);
        showName.Toggled += ToggleName;

        var fonts = new OptionButton
        {
            AccessibilityName = "Name font",
            FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        PhotoRow(fields, "Font").AddChild(fonts);
        fonts.AddItem("Default");

        if (style.Font.Length > 0)
        {
            fonts.AddItem(style.Font);
            fonts.Select(1);
        }

        fonts.GetPopup().AboutToPopup += PopulateFonts;
        fonts.ItemSelected += SelectFont;
        SpinBox size = Number("Name size", style.NameSize, 1, 100);
        PhotoRow(fields, "Size").AddChild(size);

        size.ValueChanged += pixels => StyleCover(Document.CoverStyle with
        {
            NameSize = (int)pixels
        });

        ColorControl("Name color", style.NameColor, ChangeColor, fields);
        HBoxContainer axes = PhotoRow(fields, "Position");
        SpinBox x = Number("Name position X", style.Position.X, 0, CreatorCardRenderer.CoverOutputSize.X);
        SpinBox y = Number("Name position Y", style.Position.Y, 0, CreatorCardRenderer.CoverOutputSize.Y);
        x.Format = "X %s";
        y.Format = "Y %s";
        axes.AddChild(x);
        axes.AddChild(y);
        x.ValueChanged += PositionChanged;
        y.ValueChanged += PositionChanged;
        SpinBox rotation = Number("Name rotation", style.Rotation, -180, 180);
        rotation.Format = "%s °";
        PhotoRow(fields, "Rotation").AddChild(rotation);

        rotation.ValueChanged += degrees => StyleCover(Document.CoverStyle with
        {
            Rotation = (int)degrees
        });

        static SpinBox Number(string label, int initial, int minimum, int maximum) => new()
        {
            AccessibilityName = label,
            MinValue = minimum,
            MaxValue = maximum,
            Value = initial,
            Step = 1,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        void ToggleName(bool visible)
        {
            fields.Visible = visible;

            StyleCover(Document.CoverStyle with
            {
                CharacterName = visible
            });
        }

        void ChangeColor(uint color)
        {
            StyleCover(Document.CoverStyle with
            {
                NameColor = color
            });
        }

        void PositionChanged(double coordinate)
        {
            StyleCover(Document.CoverStyle with
            {
                Position = new Vector2I((int)x.Value, (int)y.Value)
            });
        }

        void PopulateFonts()
        {
            fonts.GetPopup().AboutToPopup -= PopulateFonts;
            string[] families = OS.GetSystemFonts();
            Array.Sort(families, StringComparer.CurrentCultureIgnoreCase);
            fonts.Clear();
            fonts.AddItem("Default");

            foreach (string family in families)
            {
                fonts.AddItem(family);

                if (family == Document.CoverStyle.Font)
                    fonts.Select(fonts.ItemCount - 1);
            }

            if (Document.CoverStyle.Font.Length > 0 && fonts.Selected == 0)
            {
                fonts.AddItem(Document.CoverStyle.Font);
                fonts.Select(fonts.ItemCount - 1);
            }
        }

        void SelectFont(long index)
        {
            StyleCover(Document.CoverStyle with
            {
                Font = index == 0 ? "" : fonts.GetItemText((int)index)
            });
        }
    }

    private void ChooseCoverFrame()
    {
        PhotoFileDialog("Choose cover frame", FileDialog.FileModeEnum.OpenFile, ImageFilters, ImportCoverFrame);
    }

    private void ImportCoverFrame(string path)
    {
        using Image image = ReadPhotoImage(path);

        StyleCover(Document.CoverStyle with
        {
            Frame = CoverFrame.Import(image)
        });
    }

    private void RemoveCoverFrame()
    {
        StyleCover(Document.CoverStyle with
        {
            Frame = null
        });
    }

    private void StyleCover(CoverStyle style)
    {
        Document.CoverStyle = style;
        RefreshCoverOverlay();
        PhotoChanged();
    }

    private void RefreshCoverOverlay()
    {
        bool visible = !_photoPortrait && _coverSettings.Visible;
        _removeFrame.Disabled = Document.CoverStyle.Frame is null;
        _framedCover!.Visible = visible && Document.CoverStyle.HasOverlay;
        _thumbnailCover!.Visible = visible && _thumbnailHasBase;

        if (_framedCover.Visible)
            _framedCover.Apply(Document.CoverStyle);

        if (_thumbnailCover.Visible)
            _thumbnailCover.Apply(Document.CoverStyle);
    }
}