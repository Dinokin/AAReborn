shader_type canvas_item;
render_mode unshaded;

void fragment() {
    COLOR.rgb = vec3(dot(COLOR.rgb, vec3(0.2126, 0.7152, 0.0722)));
}
