using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering;

namespace AAReborn.Characters.Rendering.HighDetail;

internal static class EncounterProps
{
    private const string Models = "jg2p01_00_00";

    internal static Node3D? Build(string member, CharacterLightingBinding? lighting = null)
    {
        if (Assets.Instance.ReadMember(Models, member) is not { } modelBytes)
        {
            return null;
        }

        var model = Assets.Instance.ReadModel(modelBytes);
        CampusRoomGeometry geometry = null!;
        Func<XxFrame, XxSurface, XxMaterial, Texture2D?, Material>? materialFactory = lighting is null ? null :
            (
                frame,
                surface,
                native,
                texture) =>
            {
                Texture2D? secondary = native.SecondaryLayer is { } layer ? geometry.ReadTexture(layer.Name).Texture : null;

                return EncounterPropMaterial.Create(
                    frame,
                    surface,
                    native,
                    texture,
                    lighting,
                    secondary);
            };
        geometry = new CampusRoomGeometry(
            model,
            null,
            materialFactory);
        var root = geometry.Build();
        if (lighting is not null)
        {
            var binding = new CharacterLighting
            {
                Name = "CharacterLighting"
            };
            binding.Configure(lighting);
            root.AddChild(binding);
        }

        return root;
    }

    internal static Transform3D? FinishPlacement(int slot)
    {
        if (OriginalEncounterCatalog.FinishPropPlacement(slot, Assets.Instance.ReadMember) is not { } placement)
            return null;

        float rotation = Mathf.DegToRad(placement.YawDegrees);
        var basis = new Basis(Vector3.Up, rotation);

        return new(basis, placement.Position);
    }
}
