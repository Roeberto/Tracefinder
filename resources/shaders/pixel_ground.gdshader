// Malowane podłoże: ostre piksele przy każdym powiększeniu, światła, falowanie wody, siatka i pola poza wzrokiem.
shader_type canvas_item;

const int MAX_LIGHTS = 24;

uniform sampler2D ground : filter_linear, repeat_disable;
// Czerwony: ściana, zielony: widzialność, niebieski: woda
uniform sampler2D mask_map : filter_linear, repeat_disable;
uniform vec2 grid_size = vec2(24.0, 16.0);
uniform float grid_alpha = 0.16;
uniform float hidden_light = 0.5;
uniform vec3 ambient = vec3(1.0);
uniform int light_count = 0;
uniform vec3 lights[MAX_LIGHTS];
uniform vec3 light_tint = vec3(1.0, 0.66, 0.3);

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float vnoise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

void fragment() {
	vec2 size = vec2(textureSize(ground, 0));
	vec2 p = UV * size;
	vec2 seam = floor(p + 0.5);
	vec2 sharp = seam + clamp((p - seam) / max(fwidth(p), vec2(0.0001)), -0.5, 0.5);
	vec3 col = texture(ground, sharp / size).rgb;
	vec3 mask = texture(mask_map, UV).rgb;

	if (mask.b > 0.4 && col.b > col.r * 1.15) {
		vec2 art = floor(p);
		float wave = vnoise(vec2(art.x * 0.09 + TIME * 0.35, art.y * 0.42 - TIME * 0.12));
		col *= 0.95 + 0.1 * step(0.5, wave);
		col += vec3(0.16, 0.2, 0.22) * step(0.83, wave);
	}

	vec2 cell = UV * grid_size;
	vec3 light = ambient;
	for (int i = 0; i < light_count; i++) {
		float f = clamp(1.0 - distance(cell, lights[i].xy) / max(lights[i].z, 0.01), 0.0, 1.0);
		light += light_tint * f * f * (0.95 + 0.05 * sin(TIME * 6.0 + float(i) * 2.1)) * 1.1;
	}
	col *= light;
	col *= mix(hidden_light, 1.0, mask.g);

	vec2 lines = min(fract(cell), 1.0 - fract(cell)) * size / grid_size;
	col *= 1.0 - grid_alpha * (1.0 - step(0.5, min(lines.x, lines.y))) * (1.0 - mask.r);
	COLOR = vec4(col, 1.0);
}
