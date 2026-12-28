uniform sampler2D room_image : hint_default_transparent, filter_linear, repeat_disable;
uniform vec2 room_scale;
uniform vec4 dim = vec4(0.0);

vec4 compose_room(vec3 background, vec2 uv) {
    vec4 room = texture(room_image, (uv - 0.5) / room_scale + 0.5);
    // The transparent 3D viewport already contains premultiplied color.
    vec3 scene = room.rgb + (1.0 - room.a) * background;
    return vec4(mix(scene, dim.rgb, dim.a), 1.0);
}
