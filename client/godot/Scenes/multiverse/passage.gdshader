shader_type canvas_item;
render_mode unshaded;
// #695: o mundo se desfaz em grãos que giram para dentro (ou para fora), e do mesmo jeito se refaz. Lê a tela viva: nada é copiado para a CPU.

uniform sampler2D world : hint_screen_texture, filter_linear, repeat_disable;
uniform float undone : hint_range(0.0, 1.0) = 0.0; // 0 = mundo inteiro, 1 = só o vão
uniform float turn = -1.0; // -1 volta no tempo, 1 anda para a frente
uniform float clock = 0.0; // segundos da passagem
uniform float progress = -1.0; // simulação longa: 0..1; -1 = não há
uniform float aspect = 1.7778;

float hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

// O mesmo ruído numa faixa que dá a volta em x a cada `period` casas (o ângulo não pode ter emenda).
float ring_noise(vec2 p, float period) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float left = mod(i.x, period);
	float right = mod(i.x + 1.0, period);
	return mix(mix(hash(vec2(left, i.y)), hash(vec2(right, i.y)), f.x), mix(hash(vec2(left, i.y + 1.0)), hash(vec2(right, i.y + 1.0)), f.x), f.y);
}

vec2 spin(vec2 p, float a) {
	float s = sin(a);
	float c = cos(a);
	return vec2(p.x * c - p.y * s, p.x * s + p.y * c);
}

vec3 between(vec2 p, float r) {
	float a = atan(p.y, p.x);
	vec3 color = mix(vec3(0.10, 0.12, 0.27), vec3(0.012, 0.016, 0.05), smoothstep(0.0, 0.95, r));
	// fios de luz que caem para o centro, torcidos pela distância
	float twist = a + turn * (0.7 / (r + 0.22) + clock * 0.35);
	float lane = ring_noise(vec2(twist * 32.0 / 6.2831853, log(r + 0.04) * 2.2 - turn * clock * 0.9), 32.0);
	color += vec3(0.34, 0.42, 0.85) * smoothstep(0.62, 0.95, lane) * 0.55 * smoothstep(0.06, 0.3, r);
	// anéis dos anos
	float ring = abs(fract(log(r + 0.03) * 2.6 - turn * clock * 0.42) - 0.5);
	color += vec3(1.0, 0.80, 0.46) * smoothstep(0.035, 0.0, ring) * 0.20 * smoothstep(0.08, 0.35, r);
	// poeira
	vec2 cell = spin(p, turn * clock * 0.10) * 46.0;
	float dust = hash(floor(cell));
	color += vec3(0.85, 0.9, 1.0) * step(0.965, dust) * smoothstep(0.32, 0.0, length(fract(cell) - 0.5)) * (0.55 + 0.45 * sin(clock * 2.0 + dust * 90.0));
	// o mostrador: o anel do andamento
	if (progress >= 0.0) {
		float band = smoothstep(0.006, 0.0, abs(r - 0.235) - 0.004);
		float turned = fract(a / 6.28318 + 0.25);
		color = mix(color, turned <= progress ? vec3(1.0, 0.82, 0.48) : vec3(0.25, 0.30, 0.46), band);
	}
	return color;
}

void fragment() {
	vec2 p = (SCREEN_UV - 0.5) * vec2(aspect, 1.0);
	float r = length(p);
	float grain = noise(p * 34.0) * 0.55 + hash(floor(p * 260.0)) * 0.45;
	// a borda vai primeiro; o olho do redemoinho, por último
	float hold = clamp(grain * 0.42 + (1.0 - r / 1.05) * 0.58, 0.0, 1.0);
	float front = undone * 1.16 - 0.08;
	float gone = smoothstep(hold - 0.05, hold + 0.03, front);
	float pull = smoothstep(hold - 0.45, hold + 0.05, front);
	vec2 bent = spin(p, turn * pull * pull * 1.1) * (1.0 + pull * 0.16);
	vec3 kept = texture(world, clamp(bent / vec2(aspect, 1.0) + 0.5, vec2(0.002), vec2(0.998))).rgb;
	float gray = dot(kept, vec3(0.3, 0.59, 0.11));
	kept = mix(kept, vec3(gray) * vec3(1.05, 0.92, 0.74), pull * 0.7); // perde a cor como foto antiga
	vec3 color = gone < 0.999 ? kept : vec3(0.0);
	if (gone > 0.001) {
		color = mix(color, between(p, r), gone);
	}
	color += vec3(1.0, 0.72, 0.34) * gone * (1.0 - gone) * 2.6;
	COLOR = vec4(color, 1.0);
}
