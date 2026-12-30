shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://game/shaders/ui/artwork_edges.gdshaderinc"
#include "res://game/shaders/ui/room_composite.gdshaderinc"

uniform sampler2D closeup : filter_linear, repeat_disable;
uniform bool artwork;
uniform vec4 header;

void fragment() {
    vec4 model = use_gsr ? gsr_upscale(closeup, UV) : texture(closeup, UV);
    vec3 scene = header.rgb;
    if (UV.y >= header.a && model.a < 1.0) {
        vec3 background = artwork ? sample_artwork(TEXTURE, UV).rgb : texture(TEXTURE, UV).rgb;
        scene = compose_room(background, UV).rgb;
    }
    // Equivalent to clamping the unpremultiplied close-up and blending it over the SDR canvas.
    COLOR = vec4(min(model.rgb, vec3(model.a)) + (1.0 - model.a) * clamp(scene, 0.0, 1.0), 1.0);
}
