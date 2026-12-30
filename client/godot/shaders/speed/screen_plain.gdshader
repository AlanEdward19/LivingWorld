// #1361: as linhas de traço de quadrinho de `screen.gdshader`, sem o borrão da borda: não relê a tela, por isso custa bem menos na placa.
shader_type canvas_item;
render_mode blend_premul_alpha;
uniform float strength = 0.0; // linhas
uniform float phase = 0.0;
uniform float aspect = 1.78;
uniform vec2 head = vec2(0.5, 0.45);
uniform vec4 tint : source_color = vec4(0.93, 0.96, 1.0, 1.0);

float hash(float n) { return fract(sin(n * 12.9898) * 43758.5453); }

void fragment() {
	vec2 from = UV - head;
	vec2 p = from * vec2(aspect, 1.0);
	float r = length(p);
	float turn = atan(p.y, p.x) / TAU + 0.5;
	float white = 0.0;
	float ink = 0.0;
	for (int i = 0; i < 3; i++) {
		float many = i == 0 ? 70.0 : (i == 1 ? 130.0 : 210.0);
		float id = floor(turn * many) + float(i) * 311.0;
		float h = hash(id + floor(phase * 2.2 + hash(id)) * 17.0);
		float across = abs(fract(turn * many) - 0.5) * 2.0;
		float start = 0.42 + 0.45 * hash(id * 3.1);
		float line = step(0.80, h) * (1.0 - smoothstep(0.0, 0.75 * smoothstep(start - 0.1, start + 0.7, r), across)) * smoothstep(start, start + 0.12, r);
		if (i == 1) {
			ink += line;
		} else {
			white += line;
		}
	}
	float dark = clamp(ink, 0.0, 1.0) * strength * 0.12;
	float bright = clamp(white, 0.0, 1.0) * strength * 0.38;
	COLOR = vec4(mix(vec3(1.0), tint.rgb, 0.45) * bright, 1.0 - (1.0 - dark) * (1.0 - bright));
}
