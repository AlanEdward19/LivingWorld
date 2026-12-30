// #1361: a tela de quem corre muito: a borda corre para trás (o meio, onde se age, fica nítido) e as linhas de traço de quadrinho fogem do ponto para onde o corpo vai.
shader_type canvas_item;
uniform sampler2D screen : hint_screen_texture, repeat_disable, filter_linear;
uniform float strength = 0.0; // linhas
uniform float smear = 0.0; // borrão da borda
uniform float fringe = 0.06; // a cor que escapa na borda; 0 no conforto
uniform float phase = 0.0;
uniform float aspect = 1.78;
uniform vec2 head = vec2(0.5, 0.45);
uniform vec4 tint : source_color = vec4(0.93, 0.96, 1.0, 1.0);

float hash(float n) { return fract(sin(n * 12.9898) * 43758.5453); }

void fragment() {
	vec2 from = UV - head;
	vec2 p = from * vec2(aspect, 1.0);
	float r = length(p);
	float edge = smoothstep(0.22, 0.95, r);
	vec2 pull = from * edge * smear * 0.085;
	float grain = hash(dot(floor(FRAGCOORD.xy), vec2(1.0, 57.0))) - 0.5;
	vec3 here = texture(screen, SCREEN_UV).rgb;
	vec3 seen = vec3(0.0);
	for (int i = 0; i < 5; i++) {
		float k = (float(i) + grain) * 0.25;
		seen += min(texture(screen, SCREEN_UV - pull * k).rgb, here + 0.10); // a gota clara não se espalha em grãos pelo fundo escuro
	}
	seen *= 0.2;
	seen.r = mix(seen.r, texture(screen, SCREEN_UV - pull * 1.15).r, fringe);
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
	vec3 col = mix(seen, seen * 0.25, clamp(ink, 0.0, 1.0) * strength * 0.16);
	col = mix(col, mix(vec3(1.0), tint.rgb, 0.45), clamp(white, 0.0, 1.0) * strength * 0.38);
	COLOR = vec4(col, 1.0);
}
