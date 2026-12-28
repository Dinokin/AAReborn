shader_type canvas_item;
render_mode unshaded;

#include "res://game/shaders/ui/artwork_edges.gdshaderinc"

void fragment() {
    COLOR = sample_artwork(TEXTURE, UV);
}
