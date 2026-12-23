// #689: ruído do cosmos. Uma textura 3D periódica (R = valor, GBA = gradiente) gerada uma vez; cada leitura dá valor e inclinação,
// então o relevo não precisa de mais leituras para ter normal. Amostras em "células" (a textura tem 8 por lado).
uniform sampler3D noise_tex : repeat_enable, filter_linear;

vec4 noise4(vec3 p) { // x = valor -1..1, yzw = gradiente por célula
	vec4 s = textureLod(noise_tex, p * 0.125, 0.0) * 2.0 - 1.0;
	return vec4(s.x, s.yzw * 3.0);
}

float noise1(vec3 p) {
	return textureLod(noise_tex, p * 0.125, 0.0).r * 2.0 - 1.0;
}

const mat3 TURN = mat3(vec3(0.00, 0.80, 0.60), vec3(-0.80, 0.36, -0.48), vec3(-0.60, -0.48, 0.64));

float fbm3(vec3 p) {
	float a = noise1(p) * 0.5;
	p = TURN * p * 2.03 + 3.1;
	a += noise1(p) * 0.27;
	p = TURN * p * 2.01 + 1.7;
	a += noise1(p) * 0.15;
	return a;
}

float fbm5(vec3 p) {
	float a = fbm3(p);
	p = TURN * TURN * TURN * p * 8.2 + 5.3;
	a += noise1(p) * 0.08;
	p = TURN * p * 2.02 + 2.2;
	a += noise1(p) * 0.045;
	return a;
}

float hash11(float p) {
	p = fract(p * 0.1031);
	p *= p + 33.33;
	return fract(p * (p + p));
}

float hash12(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

vec3 hash33(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.xxy + p.yxx) * p.zyx);
}

// sorteio inteiro para MultiMesh: a mesma pedra ou estrela sempre, sem dado na memória
uint pcg(uint v) {
	uint s = v * 747796405u + 2891336453u;
	uint w = ((s >> ((s >> 28u) + 4u)) ^ s) * 277803737u;
	return (w >> 22u) ^ w;
}

float rand01(inout uint state) {
	state = pcg(state);
	return float(state >> 8u) / 16777216.0;
}

// ruído de um valor por pixel, para quebrar as faixas de cor do céu escuro
float dither(vec2 frag) {
	return fract(52.9829189 * fract(dot(frag, vec2(0.06711056, 0.00583715)))) - 0.5;
}

// a direção `d` numa face de cubo repartida em n × n células: (coluna, linha, face) e o ponto dentro da célula
vec3 cube_cell(vec3 d, float n, out vec2 in_cell) {
	vec3 a = abs(d);
	float face;
	vec2 uv;
	if (a.x >= a.y && a.x >= a.z) {
		face = d.x > 0.0 ? 0.0 : 1.0;
		uv = d.yz / a.x;
	} else if (a.y >= a.z) {
		face = d.y > 0.0 ? 2.0 : 3.0;
		uv = d.zx / a.y;
	} else {
		face = d.z > 0.0 ? 4.0 : 5.0;
		uv = d.xy / a.z;
	}
	vec2 p = (uv * 0.5 + 0.5) * n;
	vec2 cell = min(floor(p), n - 1.0);
	in_cell = p - cell;
	return vec3(cell, face * 211.0);
}

// o contrário: a direção do ponto `at` (0..1) da célula
vec3 cube_dir(vec3 cell, float n, vec2 at) {
	vec2 uv = (cell.xy + at) / n * 2.0 - 1.0;
	float face = floor(cell.z / 211.0 + 0.5);
	float side = mod(face, 2.0) < 0.5 ? 1.0 : -1.0;
	vec3 v = face < 1.5 ? vec3(side, uv) : (face < 3.5 ? vec3(uv.y, side, uv.x) : vec3(uv, side));
	return normalize(v);
}
