using AAReborn.Characters.Rendering.Shared;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private NativePlayback.Wind _wind;

    private bool AmbientWindActive => CampusConversationSession.IsOutdoorWindRoom(RoomId) && _session.Action != (int)CampusAction.GustOfWind;

    public override void _PhysicsProcess(double delta)
    {
        if (IsQueuedForDeletion())
            return;

        bool gust = _phase == Phase.GustOpening || GameSession.Instance.Modules?.GustEnabled == true;

        if (!gust && !AmbientWindActive)
            return;

        NativeCharacter.ApplyWind(_wind, gust, _preview.ConversationWindTarget, gust ? default : _interruptionPreview?.ConversationWindTarget ?? default);
    }
}