shader_type canvas_item;
render_mode unshaded;

#include "menu_room.gdshaderinc"

uniform sampler2D classroom : source_color, filter_linear, repeat_disable;

uniform vec2 canvas;
uniform vec2 board_size;
uniform vec2 strip;

void fragment() {
    vec2 p = (UV - .5) * canvas + vec2(0., strip.x);
    // The corkboard spans the middle 90% of the original roster texture.
    if (abs(p.x) < board_size.x * .45 && abs(p.y) < strip.y) {
        COLOR = texture(TEXTURE, p / board_size + .5);
    } else {
        COLOR = vec4(mix(menu_room(classroom, UV, canvas), vec3(.08,.32,.58), .22), 1.);
    }
}
