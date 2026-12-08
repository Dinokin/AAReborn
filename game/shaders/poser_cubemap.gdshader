shader_type sky;

uniform samplerCube skybox : source_color, filter_linear, repeat_disable;

void sky() {
	COLOR = texture(skybox, EYEDIR).rgb;
}
