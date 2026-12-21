instance uniform bool button_disabled = false;

vec3 button_color(vec3 rgb) {
    return button_disabled ? vec3(dot(rgb, vec3(0.2126, 0.7152, 0.0722))) : rgb;
}
