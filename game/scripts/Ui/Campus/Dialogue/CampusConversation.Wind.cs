using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Phase = AAReborn.Gameplay.Actions.Conversations.CampusDialoguePhase;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private NativePlayback.Wind _wind;

    internal CampusWind? RoomWind { get; init; }

    private bool AmbientWindActive => CampusRoomRules.IsOutdoor(RoomId) && _session.Action != (int)CampusAction.GustOfWind;

    public override void _PhysicsProcess(double delta)
    {
        if (IsQueuedForDeletion())
            return;

        bool gust = _phase == Phase.GustOpening || GameSession.Instance.Modules?.GustEnabled == true;

        if (!gust && !AmbientWindActive)
            return;

        NativeCharacter.ApplyWind(RoomWind?.State ?? _wind, gust, _preview.ConversationWindTarget, gust ? default : _interruptionPreview?.ConversationWindTarget ?? default);
    }
}