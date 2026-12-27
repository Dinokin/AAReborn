using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Poser;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Materials;
using Godot;
using OrderedCharacterMesh = AAReborn.Rendering.Characters.Shared.Materials.OrderedCharacterMesh;

namespace AAReborn.Rendering.Poser.Actors;

internal sealed partial class PoserCharacter
{
    private static readonly StringName ActorAmbient = "poser_actor_ambient";
    private static readonly StringName ActorShadow = "poser_actor_shadow";
    private static readonly StringName ActorRim = "poser_actor_rim";
    private readonly List<Node3D> _eyelids = [];
    private readonly List<Node3D> _irises = [];
    private readonly HashSet<ShaderMaterial> _stageMaterials = [];
    private CharacterSkinLiquidState _skinLiquid = null!;
    private ClothingPreviewState Clothing { get; set; }
    internal WardrobeOutfit Outfit { get; private set; } = null!;
    internal Dictionary<string, GarmentMesh> OutfitMeshes { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, List<MeshInstance3D>> Emotes { get; } = new(StringComparer.Ordinal);

    private void BindMeshes(Node3D model, OutfitEdits edits, Dictionary<string, string> emotes)
    {
        foreach (MeshInstance3D mesh in CharacterModel.Meshes(model))
        {
            if (mesh.GetParent() is CharacterModel.EditorOutfitMeshes)
            {
                string source = mesh is OrderedCharacterMesh { SourceFrame.Length: > 0 } garment ? garment.SourceFrame : mesh.Name.ToString();
                string name = source;
                var occurrence = 1;

                while (OutfitMeshes.ContainsKey(name))
                    name = $"{source} ({++occurrence})";

                OutfitMeshes[name] = new GarmentMesh(mesh, mesh.Visible);

                if (edits.Meshes.TryGetValue(name, out bool visible))
                    mesh.Visible = visible;
            }

            // Ordered color draws have their own instances. Keep the source out of the shared light lists from the start.
            if (mesh is OrderedCharacterMesh ordered)
            {
                mesh.Layers = 0;
                BindFacePart(ordered, emotes);
            }

            // Keep the original unshaded mouth and tongue highlights under stage lights.
            if (CharacterModel.IsMouthLiquid(mesh))
                continue;

            for (int index = 0, count = mesh.Mesh.GetSurfaceCount(); index < count; index++)
            {
                Material surface = mesh.GetActiveMaterial(index);

                if (surface is ShaderMaterial material && _stageMaterials.Add(material))
                    CharacterMaterialPasses.EnableStageLighting(material);

                if (OrderedCharacterMesh.Outline(surface) is { } outline && _stageMaterials.Add(outline))
                    CharacterMaterialPasses.EnableStageLighting(outline);
            }
        }
    }

    private void BindFacePart(OrderedCharacterMesh mesh, Dictionary<string, string> emotes)
    {
        string frame = mesh.SourceFrame;

        if (emotes.TryGetValue(frame, out string? group))
        {
            if (!Emotes.TryGetValue(group, out List<MeshInstance3D>? parts))
                Emotes.Add(group, parts = []);

            parts.Add(mesh);

            return;
        }

        if (frame.AsSpan() is not [_, _, _, '_', 'O', '_', .. var part] || CharacterModel.NumberedFaceLayer(part) is not { } layer)
            return;

        switch (layer.Field)
        {
            case "irisShape":
                if (part.StartsWith("mehi"))
                {
                    // Motion adjusts highlight visibility directly. Keep the independent mask above it in draw order.
                    Node parent = mesh.GetParent();
                    var mask = new Node3D();
                    parent.AddChild(mask);
                    parent.MoveChild(mask, mesh.GetIndex());
                    mesh.Reparent(mask, false);
                    mesh.Skeleton = new NodePath($"../{mesh.Skeleton}");
                    _irises.Add(mask);
                }
                else
                {
                    _irises.Add(mesh);
                }

                break;
            case "eyelid":
            case "upperLash":
            case "lowerLash":
                _eyelids.Add(mesh);

                break;
            default:
                throw new InvalidDataException("Unknown face layer.");
        }
    }

    internal void ApplyFaceVisibility(PoserFaceOptions options, PoserFaceOptions? previous = null)
    {
        if (previous?.HideIrises != options.HideIrises)
            foreach (Node3D iris in _irises)
                iris.Visible = !options.HideIrises;

        if (previous?.HideEyelids != options.HideEyelids)
            foreach (Node3D eyelid in _eyelids)
                eyelid.Visible = !options.HideEyelids;

        if (previous?.Emotes == options.Emotes)
            return;

        foreach ((string name, List<MeshInstance3D> meshes) in Emotes)
        {
            bool visible = options.Emotes.Contains(name);

            if (previous?.Emotes.Contains(name) == visible)
                continue;

            foreach (MeshInstance3D mesh in meshes)
                mesh.Visible = visible;
        }
    }

    internal void ApplyLighting(ActorLighting? lighting, ActorLighting? previous = null)
    {
        if (previous?.Ambient != lighting?.Ambient)
            SetLight(ActorAmbient, lighting is not null ? Uniform(lighting.Ambient) : new Vector4(0, 0, 0, -1));

        if (previous?.Shadow != lighting?.Shadow)
            SetLight(ActorShadow, lighting is not null ? Uniform(lighting.Shadow) : default);

        if (previous?.Rim != lighting?.Rim)
            SetLight(ActorRim, lighting is not null ? Uniform(lighting.Rim) : default);

        static Vector4 Uniform(ActorLight light)
        {
            Color linear = light.Tint.SrgbToLinear();

            return new Vector4(linear.R, linear.G, linear.B, light.Strength);
        }

        void SetLight(StringName parameter, Variant uniform)
        {
            foreach (ShaderMaterial surface in _stageMaterials)
                surface.SetShaderParameter(parameter, uniform);
        }
    }

    internal void ApplyMeshVisibility(OutfitEdits previous, OutfitEdits edits)
    {
        foreach (string removed in previous.Meshes.Keys)
        {
            if (!edits.Meshes.ContainsKey(removed) && OutfitMeshes.TryGetValue(removed, out GarmentMesh mesh))
                mesh.Node.Visible = mesh.InitiallyVisible;
        }

        foreach ((string name, bool visible) in edits.Meshes)
        {
            if ((!previous.Meshes.TryGetValue(name, out bool wasVisible) || wasVisible != visible) && OutfitMeshes.TryGetValue(name, out GarmentMesh mesh))
                mesh.Node.Visible = visible;
        }
    }

    internal void ApplyEffects(PoserBodyEffects previous, PoserBodyEffects effects)
    {
        if (Document.Gender != 1)
            return;

        if (!effects.Mixed && (previous.Mixed || previous.Coverage != effects.Coverage))
        {
            _skinLiquid.SetBodyTier((byte)effects.Coverage);
        }
        else if (effects.Mixed)
        {
            _skinLiquid.SetTier(CharacterLiquidRegion.UpperFront, (byte)effects.Coverage);
            _skinLiquid.SetTier(CharacterLiquidRegion.UpperBack, (byte)effects.UpperBack);
            _skinLiquid.SetTier(CharacterLiquidRegion.LowerFront, (byte)effects.LowerFront);
            _skinLiquid.SetTier(CharacterLiquidRegion.LowerBack, (byte)effects.LowerBack);
        }

        if (previous.Head != effects.Head)
            _skinLiquid.SetTier(CharacterLiquidRegion.Head, (byte)effects.Head);

        bool bloodChanged = previous.Blood != effects.Blood;
        bool mouthChanged = previous.MouthLiquid != effects.MouthLiquid;

        if (!bloodChanged && !mouthChanged)
            return;

        Node3D model = GetChild<Node3D>(0);

        if (bloodChanged)
            CharacterBodyVisibility.SetBloodVisible(model, effects.Blood);

        if (mouthChanged)
            CharacterModel.SetMouthLiquidVisible(model, effects.MouthLiquid);
    }

    internal PoserItem ResolveAppearance(PoserItem item)
    {
        if (item.StyleIndex == Document.StyleIndex && item.Clothing == Clothing)
            return item;

        return item with
        {
            StyleIndex = Document.StyleIndex,
            Clothing = Clothing
        };
    }

    private static ClothingPreviewState ResolveClothing(CreatorDocument document, WardrobeOutfit outfit, ClothingPreviewState clothing)
    {
        if (clothing is ClothingPreviewState.Dressed or ClothingPreviewState.Naked)
            return clothing;

        foreach (CreatorCatalog.Choice choice in CreatorCatalog.ClothingStates(document, outfit))
        {
            if (choice.Id == (int)clothing)
                return clothing;
        }

        return ClothingPreviewState.Dressed;
    }

    internal readonly record struct GarmentMesh(MeshInstance3D Node, bool InitiallyVisible);
}