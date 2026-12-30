shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://game/shaders/ui/sgsr1.gdshaderinc"

void fragment() {
    COLOR = gsr_upscale(TEXTURE, UV);
}
