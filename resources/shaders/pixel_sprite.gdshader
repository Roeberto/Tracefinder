// Postacie i rekwizyty: ostre piksele przy każdym powiększeniu i to samo światło co na podłożu.
shader_type canvas_item;

const int MAX_LIGHTS = 24;

uniform sampler2D mask_map : filter_linear, repeat_disable;
uniform vec2 origin = vec2(0.0);
uniform float cell = 48.0;
uniform vec2 grid_size = vec2(24.0, 16.0);
uniform float hidden_light = 0.5;
uniform vec3 ambient = vec3(1.0);
uniform int light_count = 0;
uniform vec3 lights[MAX_LIGHTS];
uniform vec3 light_tint = vec3(1.0, 0.66, 0.3);

varying vec2 place;
varying vec4 tint;

void vertex() {
	place = (VERTEX - origin) / cell;
	tint = COLOR;
}

void fragment() {
	vec2 size = 1.0 / TEXTURE_PIXEL_SIZE;
	vec2 p = UV * size;
	vec2 seam = floor(p + 0.5);
	vec2 sharp = seam + clamp((p - seam) / max(fwidth(p), vec2(0.0001)), -0.5, 0.5);
	vec4 col = texture(TEXTURE, sharp / size);
	vec3 light = ambient * 1.04;
	for (int i = 0; i < light_count; i++) {
		float f = clamp(1.0 - distance(place, lights[i].xy) / max(lights[i].z, 0.01), 0.0, 1.0);
		light += light_tint * f * f * 0.9;
	}
	col.rgb *= min(light, vec3(1.45, 1.3, 1.15)) * mix(hidden_light, 1.0, texture(mask_map, place / grid_size).g);
	COLOR = col * tint;
}
