// Ostre, równe piksele rysunku przy każdym powiększeniu.
shader_type canvas_item;

varying vec4 tint;

void vertex() {
	tint = COLOR;
}

void fragment() {
	vec2 size = 1.0 / TEXTURE_PIXEL_SIZE;
	vec2 p = UV * size;
	vec2 seam = floor(p + 0.5);
	vec2 sharp = seam + clamp((p - seam) / max(fwidth(p), vec2(0.0001)), -0.5, 0.5);
	COLOR = texture(TEXTURE, sharp / size) * tint;
}
