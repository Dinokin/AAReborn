using AAReborn.Gameplay.Class;
using AAReborn.Ui.Campus;
using Godot;

namespace AAReborn.Ui.Menus;

internal sealed partial class ClubPicker : CampusPicker
{
    internal IReadOnlyList<Club> Clubs { get; init; } = [];
    internal int SelectedClub { get; set; }
    internal event Action? SelectionChanged;
    internal event Action<int>? Confirmed;

    public override void _Ready()
    {
        Panel panel = BuildPicker(TextFor("campus.changeClub", "Change club"), Clubs.Count, 268, 64);

        for (var index = 0; index < Clubs.Count; index++)
        {
            int slot = index;
            Club club = Clubs[index];
            Button button = AddOption(index, $"ClubRow{index}", club.Name, ClubSetupScreen.ActivityIcon(club.Category));
            button.Pressed += Choose;

            if (index == SelectedClub)
            {
                button.ButtonPressed = true;
                button.GrabFocus(true);
            }

            void Choose()
            {
                SelectedClub = slot;
                SelectionChanged?.Invoke();
            }
        }

        Button done = Command(panel, "ClubDone", TextFor("common.done", "Done"), new Rect2((panel.Size.X - 152) / 2, panel.Size.Y - 58, 152, 44));
        CampusHud.Style(done, CampusHud.ButtonTheme(Primary, 22), CampusHud.Gloss(done.Size, 22));
        WhiteText(done);
        done.Pressed += () => Confirmed?.Invoke(SelectedClub);
    }
}