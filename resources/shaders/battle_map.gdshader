// Malowane podłoże mapy: mapa materiałów na pola, miękkie granice, cienie przy ścianach, światła i widzialność.
shader_type canvas_item;

const int MAX_LIGHTS = 12;

uniform sampler2D mat_grass : repeat_enable, filter_linear_mipmap;
uniform sampler2D mat_dirt : repeat_enable, filter_linear_mipmap;
uniform sampler2D mat_stone : repeat_enable, filter_linear_mipmap;
uniform sampler2D mat_wood : repeat_enable, filter_linear_mipmap;
uniform sampler2D mat_mud : repeat_enable, filter_linear_mipmap;
uniform sampler2D mat_water : repeat_enable, filter_linear_mipmap;
uniform sampler2D mat_rock : repeat_enable, filter_linear_mipmap;
uniform sampler2D mat_keep : repeat_enable, filter_linear_mipmap;
uniform sampler2D mat_wall : repeat_enable, filter_linear_mipmap;
uniform sampler2D id_map : filter_nearest;
uniform sampler2D mask_map : filter_linear;

uniform vec2 grid_size = vec2(24.0, 16.0);
uniform float tex_cells = 4.0;
uniform float warp = 0.0;
uniform float grid_alpha = 0.18;
uniform float wall_shadow = 0.6;
uniform float hidden_light = 0.45;
uniform float vignette = 0.5;
uniform vec3 ambient = vec3(1.0);
uniform int light_count = 0;
uniform vec3 lights[MAX_LIGHTS];
uniform vec3 light_tint = vec3(1.0, 0.68, 0.34);

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float vnoise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

int material_at(vec2 cell) {
	vec2 clamped = clamp(cell, vec2(0.0), grid_size - vec2(0.001));
	return int(texture(id_map, clamped / grid_size).r * 16.0 + 0.5);
}

vec3 material(int id, vec2 uv, vec2 dx, vec2 dy) {
	switch (id) {
		case 0: return textureGrad(mat_grass, uv, dx, dy).rgb;
		case 1: return textureGrad(mat_dirt, uv, dx, dy).rgb;
		case 2: return textureGrad(mat_stone, uv, dx, dy).rgb;
		case 3: return textureGrad(mat_wood, uv, dx, dy).rgb;
		case 4: return textureGrad(mat_mud, uv, dx, dy).rgb;
		case 5: {
			vec3 a = textureGrad(mat_water, uv + vec2(TIME * 0.012, TIME * 0.007), dx, dy).rgb;
			vec3 b = textureGrad(mat_water, uv * 1.7 - vec2(TIME * 0.009, -TIME * 0.011), dx, dy).rgb;
			return (a + b) * 0.5;
		}
		case 6: return textureGrad(mat_rock, uv, dx, dy).rgb;
		case 7: return textureGrad(mat_keep, uv, dx, dy).rgb;
		default: return textureGrad(mat_wall, uv, dx, dy).rgb * 0.62;
	}
}

void fragment() {
	vec2 p = UV * grid_size;
	vec2 uv = p / tex_cells;
	vec2 dx = dFdx(uv);
	vec2 dy = dFdy(uv);

	// Zniekształcenie współrzędnych daje nierówne, naturalne granice terenu
	vec2 bend = vec2(vnoise(p * 1.3), vnoise(p * 1.3 + 31.7)) - 0.5;
	bend += (vec2(vnoise(p * 3.3 + 13.0), vnoise(p * 3.3 + 57.0)) - 0.5) * 0.6;
	vec2 grit = vec2(vnoise(p * 7.0 + 5.0), vnoise(p * 7.0 + 91.0)) - 0.5;
	int first = material_at(p + bend * warp + grit * warp * 0.35);
	int second = material_at(p + bend * warp - grit * warp * 0.35);
	vec3 col = mix(material(first, uv, dx, dy), material(second, uv, dx, dy), 0.5);

	// Duże plamy zużycia, żeby podłoże nie wyglądało na powtarzalne
	col *= 0.82 + 0.36 * vnoise(p * 0.45 + 7.0);

	vec2 texel = 0.55 / grid_size;
	float wall = (texture(mask_map, UV + vec2(texel.x, 0.0)).r + texture(mask_map, UV - vec2(texel.x, 0.0)).r
		+ texture(mask_map, UV + vec2(0.0, texel.y)).r + texture(mask_map, UV - vec2(0.0, texel.y)).r) * 0.25;
	if (first != 8) {
		col *= 1.0 - wall_shadow * smoothstep(0.05, 0.75, wall);
	}

	vec3 light = ambient;
	for (int i = 0; i < light_count; i++) {
		float d = distance(p, lights[i].xy) / max(lights[i].z, 0.01);
		float f = clamp(1.0 - d, 0.0, 1.0);
		float flicker = 0.93 + 0.07 * sin(TIME * 7.0 + float(i) * 2.1);
		light += light_tint * f * f * flicker * 1.25;
	}
	col *= light;

	// Pola poza wzrokiem bohatera są przygaszone
	float seen = texture(mask_map, UV).g;
	col *= mix(hidden_light, 1.0, seen);

	vec2 lines = min(fract(p), 1.0 - fract(p));
	float line = smoothstep(0.0, 0.025, min(lines.x, lines.y));
	col *= mix(1.0 - grid_alpha, 1.0, line);

	vec2 edge = abs(UV - 0.5) * 2.0;
	col *= 1.0 - vignette * pow(max(edge.x, edge.y), 5.0);

	COLOR = vec4(col, 1.0);
}
