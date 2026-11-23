using AAReborn.Characters.Appearance;
using AAReborn.Modules.Compatibility.AA2U;
using Godot;

namespace AAReborn.Characters.Rendering;

internal enum CharacterModuleEffect
{
    MouthDecal = 0,
    Tears = 1,
    EyeHighlight = 2,
    Glasses = 3
}

internal static partial class CharacterModel
{
    private const string ModuleGlassesMesh = "module_glasses_mesh";
    private const string ModuleSkirtMetadata = "module_skirt_state";

    internal static AauRenderedModel ReadModuleBinding(Node3D model, int outfit, Action<ClothingPreviewState>? reload, Action<int>? skirt)
    {
        ulong identity = model.GetInstanceId();

        return new(identity, outfit, new(reload, skirt, ApplyEffect, ReadEffect) { ReadSkirt = ReadSkirt });

        void ApplyEffect(CharacterModuleEffect effect, bool visible)
        {
            if (GodotObject.InstanceFromId(identity) is Node3D attached)
                SetModuleEffect(attached, effect, visible);
        }

        bool ReadEffect(CharacterModuleEffect effect)
        {
            return GodotObject.InstanceFromId(identity) is Node3D attached && ReadModuleEffect(attached, effect);
        }

        int ReadSkirt()
        {
            return GodotObject.InstanceFromId(identity) is Node3D attached ? ModuleSkirtState(attached) : -1;
        }
    }

    private static int ModuleSkirtState(Node3D model)
    {
        return model.GetMeta(ModuleSkirtMetadata, -1).AsInt32();
    }

    private static bool ReadModuleEffect(Node3D model, CharacterModuleEffect effect)
    {
        var meshes = ModuleEffectMeshes(model, effect);

        return effect == CharacterModuleEffect.EyeHighlight ? meshes.Any(mesh => mesh.Visible)
            : meshes.FirstOrDefault()?.Visible == true;
    }

    private static void SetModuleEffect(Node3D model, CharacterModuleEffect effect, bool visible)
    {
        foreach (var mesh in ModuleEffectMeshes(model, effect))
            mesh.Visible = visible;
    }

    private static IEnumerable<MeshInstance3D> ModuleEffectMeshes(Node3D model, CharacterModuleEffect effect)
    {
        string token = effect switch
        {
            CharacterModuleEffect.MouthDecal => "A00_O_kutisiru",
            CharacterModuleEffect.Tears => "00_O_namida",
            CharacterModuleEffect.EyeHighlight => "00_O_mehi",
            CharacterModuleEffect.Glasses => "megane",
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        foreach (var mesh in model.GetChildren().OfType<MeshInstance3D>())
        {
            string frame = mesh.GetMeta(CreatorSourceFrameMetadata, mesh.Name.ToString()).AsString();
            if (frame.Contains(token, StringComparison.Ordinal) || effect == CharacterModuleEffect.Glasses && mesh.HasMeta(ModuleGlassesMesh))
                yield return mesh;
        }
    }
}
