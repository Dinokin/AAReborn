using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Rendering.Rooms;

internal sealed partial class CampusRoomGeometry
{
    private const int BlendModeShift = 2;
    private const int BlendModeMask = 7;
    private const int AlphaBlendMode = 3;
    private const int DisableAlphaDepthWriteFlag = 0x80;
    private const float RoomCutoutThreshold = 0.5f;
    internal static readonly StringName DisplayRgb = "room_display_rgb";
    private static readonly StringName RoomTexture = "room_texture";
    private static readonly StringName RoomColor = "room_color";
    private static readonly StringName AlphaCutoff = "alpha_cutoff";
    internal static readonly Shader AdditiveShader = GD.Load<Shader>("res://game/shaders/room_additive.gdshader");
    private static readonly Shader OpaqueShader = GD.Load<Shader>("res://game/shaders/room_opaque.gdshader");

    private static readonly Shader TwoSidedOpaqueShader = new()
    {
        Code = OpaqueShader.Code.Replace("cull_front", "cull_disabled", StringComparison.Ordinal)
    };

    private readonly Dictionary<(int, bool, bool, bool), Material> _materials = [];

    internal Material ReadMaterial(XxFrame frame, XxSurface surface, bool omitMipmaps = false)
    {
        ref readonly XxMaterial native = ref model.Materials[surface.MaterialIndex];

        // A supplied renderer may consume additional per-surface fields (blend,
        // cutoff and shadow parameters). Do not alias those through the room cache.
        if (materialFactory is not null)
        {
            Material custom = materialFactory(frame, surface, native, ReadTexture(native.Texture, omitMipmaps).Texture);
            custom.ResourceName = native.Name;

            return custom;
        }

        bool alphaBlend = ((surface.Flags >> BlendModeShift) & BlendModeMask) == AlphaBlendMode;
        bool alphaDepthWrite = alphaBlend && (surface.Flags & DisableAlphaDepthWriteFlag) == 0;
        (int MaterialIndex, bool TwoSided, bool alphaBlend, bool alphaDepthWrite) materialCacheKey = (surface.MaterialIndex, surface.TwoSided, alphaBlend, alphaDepthWrite);

        if (_materials.TryGetValue(materialCacheKey, out Material? material))
            return material;

        (Texture2D? texture, bool hasAlpha) = ReadTexture(native.Texture);
        Color albedo = texture is null ? new Color(native.Color.R, native.Color.G, native.Color.B) : Colors.White;

        if ((additive is not null || AdditiveMaterials is not null) && texture is not null && !alphaBlend && !surface.TwoSided && !hasAlpha)
        {
            var lit = new ShaderMaterial
            {
                Shader = AdditiveShader
            };

            lit.SetShaderParameter(RoomTexture, texture);

            if (AdditiveMaterials is not null)
                AdditiveMaterials.Add(lit);
            else
                lit.SetShaderParameter("light_overlay", additive!);

            if (ArtworkWidth > OriginalCampusRooms.FrameSize.X)
                lit.SetShaderParameter("cover_aspects", new Vector2(ArtworkWidth / OriginalCampusRooms.FrameSize.Y, RoomArtwork.MaximumCoverAspect));

            lit.SetShaderParameter("overlay_center", ArtworkFrame.GetCenter());
            lit.SetShaderParameter("overlay_scale", ArtworkFrame.Size / OriginalCampusRooms.FrameSize);
            material = lit;
        }
        else if (!alphaBlend)
        {
            material = OpaqueMaterial(texture, albedo, surface.TwoSided, hasAlpha ? RoomCutoutThreshold : 0);
        }
        else
        {
            material = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = surface.TwoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Front,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = alphaDepthWrite ? BaseMaterial3D.DepthDrawModeEnum.Always : BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
                AlbedoTexture = texture,
                AlbedoColor = albedo
            };
        }

        material.ResourceName = native.Name;
        _materials.Add(materialCacheKey, material);

        return material;
    }

    internal static ShaderMaterial OpaqueMaterial(Texture2D? texture, Color color, bool twoSided, float cutoff)
    {
        var material = new ShaderMaterial
        {
            Shader = twoSided ? TwoSidedOpaqueShader : OpaqueShader
        };

        if (texture is not null)
            material.SetShaderParameter(RoomTexture, texture);

        if (color != Colors.White)
            material.SetShaderParameter(RoomColor, color);

        if (cutoff > 0)
            material.SetShaderParameter(AlphaCutoff, cutoff);

        return material;
    }
}