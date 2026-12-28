uniform vec4 image_rect;
uniform vec2 canvas;
uniform bool mirror_edges = true;

vec4 sample_artwork(sampler2D artwork, vec2 uv) {
    vec2 local = uv * canvas - image_rect.xy;
    vec2 size = image_rect.zw;
    vec2 outside = max(-local,local-size);
    float margin = max(outside.x,outside.y);
    if (margin <= 0.)
        return texture(artwork,local/size);

    const vec3 tint = vec3(.04,.11,.23);
    float fade_distance = mirror_edges ? 185. : 280.;
    if (margin >= fade_distance)
        return vec4(tint,1.);

    float fade = smoothstep(0.,fade_distance,margin);
    if (!mirror_edges) {
        // The map has room thumbnails near the edges. Only extend the empty outer pixels.
        vec3 edge = texture(artwork,clamp(local/size,vec2(0.),vec2(1.))).rgb;
        return vec4(mix(edge,tint,fade),1.);
    } else {
        // Keep interactive artwork at its authored coordinates. Only soften the surrounding edges.
        vec2 edge = clamp(local,vec2(0.),size);
        vec2 sample_uv = (edge + (edge-local) * .32) / size;
        vec2 blur = min(margin * .35,32.) / size;
        vec3 art = vec3(0.);
        for (int y = -1; y <= 1; y++) {
            for (int x = -1; x <= 1; x++) {
                art += texture(artwork,clamp(sample_uv + vec2(float(x),float(y))*blur,vec2(0.),vec2(1.))).rgb;
            }
        }
        return vec4(mix(art/9.,tint,fade),1.);
    }
}
