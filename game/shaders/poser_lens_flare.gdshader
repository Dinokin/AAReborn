shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, depth_test_disabled, cull_disabled, fog_disabled, shadows_disabled;

uniform vec3 source_direction;
uniform vec4 flare_tint : source_color;
uniform float source_radius;
uniform float strength;
uniform sampler2D scene_depth : hint_depth_texture, repeat_disable, filter_nearest;
varying flat vec4 source_projection;

void vertex() {
    vec3 direction = mat3(VIEW_MATRIX) * source_direction;
    vec4 clip = PROJECTION_MATRIX * vec4(direction, 0.0);
    source_projection = vec4(clip.xy / max(clip.w, 0.0001) * 0.5 + 0.5, clip.w, source_radius * abs(PROJECTION_MATRIX[1][1]) / max(clip.w, 0.0001) * 0.5);
    POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

float unblocked(vec2 uv) {
    return step(textureLod(scene_depth, uv, 0.0).r, 0.000001);
}

void fragment() {
    vec2 source = source_projection.xy;
    float border = min(min(source.x, 1.0 - source.x), min(source.y, 1.0 - source.y));
    if (source_projection.z <= 0.0 || border <= 0.0) {
        discard;
    }
    float aspect = VIEWPORT_SIZE.x / VIEWPORT_SIZE.y;
    vec2 axes = vec2(aspect, 1.0);
    vec2 offset = min(source_projection.w, 0.12) * 0.52 / axes;
    float visibility = (unblocked(source) * 2.0 + unblocked(source + vec2(offset.x, 0.0)) + unblocked(source - vec2(offset.x, 0.0)) + unblocked(source + vec2(0.0, offset.y)) + unblocked(source - vec2(0.0, offset.y))) / 6.0;
    vec2 center_line = vec2(0.5) - source;
    float halo = exp(-length((SCREEN_UV - source) * axes) * 24.0);
    float amber = 1.0 - smoothstep(0.018, 0.028, length((SCREEN_UV - source - center_line * 1.28) * axes));
    float green = 1.0 - smoothstep(0.028, 0.052, length((SCREEN_UV - source - center_line * 1.58) * axes));
    float ring = length((SCREEN_UV - source - center_line * 1.92) * axes);
    float ghosts = smoothstep(0.005, 0.12, length(center_line * axes));
    vec3 reflections = vec3(0.23, 0.12, 0.065) * amber + vec3(0.055, 0.13, 0.095) * green + vec3(0.095, 0.12, 0.15) * exp(-abs(ring - 0.065) * 200.0);
    ALBEDO = flare_tint.rgb * (halo * 0.30 + reflections * ghosts);
    ALPHA = strength * visibility * smoothstep(0.0, 0.07, border);
}
