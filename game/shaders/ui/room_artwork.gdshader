shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://game/shaders/ui/artwork_edges.gdshaderinc"
#include "res://game/shaders/ui/room_composite.gdshaderinc"

void fragment() {
    COLOR = compose_room(sample_artwork(TEXTURE, UV).rgb, UV);
}
