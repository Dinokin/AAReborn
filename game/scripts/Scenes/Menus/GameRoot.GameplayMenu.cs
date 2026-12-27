using AAReborn.Ui;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private GameplayMenu? _gameplayMenu;

    private void OpenGameplayMenu()
    {
        Button origin = _campus?.MenuButton ?? _bedroom!.MenuButton;

        if (!origin.CanProcess() || !origin.IsVisibleInTree() || origin.Disabled || _fade.Visible)
            return;

        if (_gameplayMenu is null)
        {
            _gameplayMenu = new GameplayMenu
            {
                Name = "GameplayMenu"
            };

            _gameplayMenu.Selected += SelectGameplayAction;
            _gameplayMenu.Dismissed += DismissGameplayMenu;
            AddChild(_gameplayMenu);
        }
        else
        {
            MoveChild(_gameplayMenu, -1);
        }

        bool canQuicksave = CanQuicksave();
        SetMenuActive(false);
        _gameplayMenu.Open(origin, canQuicksave, _mouseNavigation);
        PlayClick(_listSound);
    }

    private void DismissGameplayMenu()
    {
        CloseGameplayMenu();
        PlayClick(_cancelSound);
    }

    private Button CloseGameplayMenu()
    {
        _gameplayMenu!.Hide();
        SetMenuActive(true);
        Button origin = _campus?.MenuButton ?? _bedroom!.MenuButton;
        origin.GrabFocus(_mouseNavigation);

        return origin;
    }

    private void SelectGameplayAction(MenuAction action)
    {
        OnSubmenuAction(action, CloseGameplayMenu());
    }

    private void OnSubmenuAction(MenuAction action, Control button)
    {
        if (action == MenuAction.Clothes && _roster is { } roster)
        {
            FadeTo(roster.OpenWardrobe, _confirmSound);

            return;
        }

        _submenuButton = button;
        bool fromBedroom = _bedroom?.IsAncestorOf(button) == true;

        switch (action)
        {
            case MenuAction.Load:
                LoadFromSubmenu(fromBedroom);

                break;
            case MenuAction.Save:
                if (!fromBedroom)
                    PlayClick(_confirmSound);

                RequestQuicksave(fromBedroom ? SaveTrigger.BedroomButton : SaveTrigger.Quicksave);

                break;
            case MenuAction.Sleep:
                Sleep();

                break;
            case MenuAction.Depart:
                DepartForCampus();

                break;
            case MenuAction.Roster:
                FadeTo(OpenRoster, _confirmSound, timing: MenuFade);

                break;
            case MenuAction.Config:
                BeginSettings(_selectSound);

                break;
            case MenuAction.Quit:
            case MenuAction.Title:
            case MenuAction.Clothes:
            default:
                OpenSubmenuPrompt(action, fromBedroom);

                break;
        }
    }

    private void LoadFromSubmenu(bool fromBedroom)
    {
        if (!fromBedroom)
            PlayClick(_selectSound);

        OpenClassScreen(false);
    }

    private void OpenSubmenuPrompt(MenuAction action, bool fromBedroom)
    {
        if (!fromBedroom)
            PlayClick(_selectSound);

        if (action != MenuAction.Title)
        {
            OpenPrompt(PromptAction.Quit);

            return;
        }

        OpenPrompt(PromptAction.Title);
    }
}