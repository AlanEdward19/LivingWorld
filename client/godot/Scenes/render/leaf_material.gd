extends RefCounted
## #1320: a folha: a copa ganha tufos (o relevo do capim), deixa passar a luz de trás (contra o sol ela acende em vez de virar mancha
## escura), balança de leve e segura a neve por cima. Um programa e um material para todas as copas; a cor segue na instância.

const Detail := preload("res://Scenes/render/material_detail.gd")

const SHADER := """
shader_type spatial;
DETAIL_CHUNK
uniform float through = 0.26; // quanto da luz de trás atravessa
varying vec3 wpos;
varying vec3 wnormal;
varying flat vec3 paint;
varying flat vec3 root_at;
void vertex() {
	vec3 root = MODEL_MATRIX[3].xyz;
	vec3 at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	wnormal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	wpos = at;
	root_at = root;
	at.xz += vec2(sin(TIME * 0.9 + root.x * 1.7), cos(TIME * 0.7 + root.z * 1.3)) * 0.018 * clamp(0.5 + (at.y - root.y) * 0.4, 0.0, 1.0); // pela altura: lado e fundo da copa andam juntos, sem fresta
	VERTEX = (inverse(MODEL_MATRIX) * vec4(at, 1.0)).xyz;
	paint = COLOR.rgb;
}
void fragment() {
	vec3 col = paint;
	vec3 n = normalize(wnormal);
	float snow = lw_snow * smoothstep(0.05, 0.6, n.y);
	float thin = 1.0;
	if (detail_on > 0.5) {
		vec3 side = normalize(vec3(-n.z, 0.0, n.x) + vec3(0.0001, 0.0, 0.0));
		vec3 rise = cross(n, side);
		// em volta do tronco: a volta inteira é 1, e cada leitura dá um número inteiro de voltas do ruído (sem emenda)
		float seed = fract(root_at.x * 0.37 + root_at.z * 0.61);
		float turn = atan(wpos.z - root_at.z, wpos.x - root_at.x) / 6.2831853;
		float other = fract(turn + 0.5);
		vec2 step_x = vec2(dFdx(turn), dFdx(wpos.y));
		vec2 step_y = vec2(dFdy(turn), dFdy(wpos.y));
		vec2 far_x = vec2(dFdx(other), step_x.y);
		vec2 far_y = vec2(dFdy(other), step_y.y);
		step_x = abs(step_x.x) < abs(far_x.x) ? step_x : far_x; // onde o ângulo salta de volta não há risco
		step_y = abs(step_y.x) < abs(far_y.x) ? step_y : far_y;
		vec2 uv = vec2(turn, wpos.y);
		vec2 below_x = dFdx(wpos.xz) * vec2(0.35, 1.0); // fora do desvio: dentro dele a borda da copa pontilha
		vec2 below_y = dFdy(wpos.xz) * vec2(0.35, 1.0);
		if (n.y < -0.45) { // por baixo da copa a volta do tronco vira leque: ali a folhagem se lê de cima
			uv = wpos.xz * vec2(0.35, 1.0);
			step_x = below_x;
			step_y = below_y;
		}
		vec2 m = vec2(3.0, 1.1);
		vec4 big = textureGrad(detail, vec3(uv * m + seed, CLUMP), step_x * m, step_y * m);
		m = vec2(2.0, 0.8);
		float ragged = textureGrad(detail, vec3(uv * m + seed, TUFT), step_x * m, step_y * m).b - 0.5;
		float near = 1.0 - smoothstep(0.02, 0.10, fwidth(wpos.y) * 1.6); // de longe os andares somem antes de virar listra
		float tier = 0.5; // os andares da folhagem: ponta clara em cima, sombra embaixo
		vec4 d = vec4(0.5);
		if (near > 0.0) { // de longe só os tufos largos contam: metade das leituras
		float wide = textureLod(detail, vec3(uv * vec2(1.0, 0.21) + seed, CLUMP), 3.0).b - 0.5; // o galho comprido e o curto: nenhum andar dá a volta reto
		float floors = wpos.y * 1.6 + wide * 2.2 + (big.b - 0.5) * 0.8 + seed * 7.0;
		tier = 0.5 + 0.5 * sin(floors * 6.2831853);
		m = vec2(8.0, 2.7);
		d = mix(d, textureGrad(detail, vec3(uv * m, CLUMP), step_x * m, step_y * m), smoothstep(0.0, 0.3, near));
		}
		vec2 slope = (big.rg + d.rg - 1.0) * 2.2;
		n = normalize(n + side * slope.x - rise * slope.y);
		NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
		thin = clamp(1.0 + (big.b + d.b - 1.0) * 3.0 + ragged, 0.35, 1.6);
		float clumps = smoothstep(0.30, 0.72, big.b * 0.55 + d.b * 0.45 + ragged * 0.25); // tufos claros e vãos escuros
		float shade = mix(clumps, tier, 0.28 * near);
		col *= mix(0.76, 1.08, shade) * mix(0.80, 1.16, clamp(thin - 0.4, 0.0, 1.0));
		thin *= mix(0.5, 1.2, shade);
		snow *= smoothstep(0.35, 0.65, big.b + lw_snow * 0.25);
	}
	ALBEDO = mix(col * (1.0 - 0.18 * lw_wet), vec3(0.80, 0.85, 0.90), snow * 0.9);
	BACKLIGHT = mix(col * vec3(1.15, 1.25, 0.6) * through * thin, vec3(0.22, 0.26, 0.32), snow);
	ROUGHNESS = mix(0.85, 0.45, lw_wet * 0.7);
	SPECULAR = 0.3;
}
"""
static var _shader: Shader


static func make() -> ShaderMaterial:
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER.replace("DETAIL_CHUNK", Detail.chunk()).replace("CLUMP", "%d.0" % Detail.GRASS).replace("TUFT", "%d.0" % Detail.GRAVEL)
	var out := ShaderMaterial.new()
	out.shader = _shader
	Detail.use(out)
	return out
