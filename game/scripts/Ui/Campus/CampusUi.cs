using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

[Flags]
internal enum CampusControlLock
{
    None = 0,
    Event = 1,
    Modal = 2,
    PlayerAction = 4
}

internal readonly record struct CampusControlAvailability(bool RoomReady, bool ManualPlayer, CampusControlLock Locks)
{
    internal bool CanAdvance => RoomReady && (Locks & (CampusControlLock.Event | CampusControlLock.Modal)) == CampusControlLock.None;
    internal bool CanNavigate => RoomReady && ManualPlayer && (Locks & CampusControlLock.Event) == CampusControlLock.None;
    internal bool CanUseNavigationButtons => CanNavigate && (Locks & CampusControlLock.Modal) == CampusControlLock.None;
    internal bool CanUseRoomControls => CanUseNavigationButtons && (Locks & CampusControlLock.PlayerAction) == CampusControlLock.None;
}

internal sealed class CampusUi
{
    private bool? _hideRestoredMapFocus;

    internal void MapClosed(bool hideFocus)
    {
        _hideRestoredMapFocus = hideFocus;
    }

    internal void Refresh(CampusHud hud, CampusControlAvailability controls, CampusPeriod period, bool forcedTravel)
    {
        hud.Refresh(period, controls.CanUseNavigationButtons, controls.CanAdvance, forcedTravel);

        if (_hideRestoredMapFocus is bool hideFocus && controls.CanUseNavigationButtons)
        {
            _hideRestoredMapFocus = null;
            hud.RestoreMapFocus(hideFocus);
        }
    }
}