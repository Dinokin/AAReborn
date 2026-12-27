using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal static class CampusInteractionRules
{
    private const string PlayerInterruptionPreference = "disable_npc_to_pc_interruption";

    internal static bool PlayerInterruptionDisabled => CampusSocialRules.AdditionalFlag(PlayerInterruptionPreference);

    // 595BC0 mode0=contact,1=interruption,2=both. AutoPC owner replaces the
    // NPC-owned settings branch; PC target settings are checked independently.
    internal static bool InteractionEnabled(int interactionMode, bool targetIsPlayer, bool actorIsAutoPlayer, Func<string, bool> readSettingFlag)
    {
        interactionMode = Math.Clamp(interactionMode, (int)InteractionMode.Contact, (int)InteractionMode.Both);
        bool contact = (InteractionMode)interactionMode != InteractionMode.Interruption;
        bool interruption = (InteractionMode)interactionMode != InteractionMode.Contact;

        if (targetIsPlayer && ((contact && readSettingFlag("disable_npc_to_pc_action")) || (interruption && readSettingFlag(PlayerInterruptionPreference))))
            return false;

        if (actorIsAutoPlayer)
            return !((contact && readSettingFlag("disable_auto_pc_action")) || (interruption && readSettingFlag("disable_auto_pc_interruption")));

        return targetIsPlayer || !((contact && readSettingFlag("disable_npc_to_npc_action")) || (interruption && readSettingFlag("disable_npc_to_npc_interruption")));
    }

    private enum InteractionMode
    {
        Contact = 0,
        Interruption = 1,
        Both = 2
    }
}