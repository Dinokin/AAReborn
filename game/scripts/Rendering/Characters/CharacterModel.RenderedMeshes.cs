using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using Godot;
using CharacterShadows = AAReborn.Rendering.Characters.Shared.Materials.CharacterShadows;
using OrderedCharacterMesh = AAReborn.Rendering.Characters.Shared.Materials.OrderedCharacterMesh;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private static bool SameSkinSlots(Dictionary<int, int> slots, Dictionary<int, int> previous)
    {
        if (slots.Count != previous.Count)
            return false;

        foreach ((int bone, int slot) in slots)
        {
            if (!previous.TryGetValue(bone, out int prior) || prior != slot)
                return false;
        }

        return true;
    }

    internal sealed record RenderedFrame(OrderedCharacterMesh Instance, ulong Geometry, Dictionary<int, int> Slots, int BindCount)
    {
        internal ArrayMesh? CampusGeometry { get; init; }
    }

    internal sealed record RenderedOutfit(PreparedBody Body, XxModel? Skirt, RenderedMeshes Meshes);

    internal sealed class RenderedMeshes
    {
        internal Dictionary<XxFrame, RenderedFrame> Frames { get; set; } = new(ReferenceEqualityComparer.Instance);
        internal required Node3D Model { get; init; }
        internal RenderedMeshes? Previous { get; set; }
        internal bool ShareGeometry { get; init; }

        internal CharacterShadows? Shadows { get; set; }

        internal void ReleaseCasters()
        {
            // Contact shadow casters are children of the live meshes but belong to the outgoing viewport.
            Shadows?.ReleaseCasters();
            Shadows = null;
        }

        internal Node Park()
        {
            ReleaseCasters();
            var storage = new Node();

            Model.Reparent(storage, false);

            return storage;
        }

        internal RenderedFrame? Find(XxFrame frame, Dictionary<int, int> slots, int bindCount, NodePath skeleton)
        {
            if (Previous is null || !Previous.Frames.TryGetValue(frame, out RenderedFrame? prior) || prior.BindCount != bindCount || Frames.ContainsKey(frame) || !SameSkinSlots(slots, prior.Slots))
                return null;

            // A detached preview can read the immutable mesh without touching the campus scene tree.
            if (ShareGeometry && prior.CampusGeometry is not null)
                return prior;

            OrderedCharacterMesh mesh = prior.Instance;

            if (!GodotObject.IsInstanceValid(mesh) || mesh.Mesh.GetInstanceId() != prior.Geometry || mesh.Skeleton != skeleton)
                return null;

            return prior;
        }
    }
}