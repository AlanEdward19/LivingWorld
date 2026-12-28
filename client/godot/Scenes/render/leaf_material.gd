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
varying flat float root_at;
void vertex() {
	vec3 root = MODEL_MATRIX[3].xyz;
	vec3 at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	wnormal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	float high = clamp(UV.y, 0.0, 1.0);
	wpos = at;
	root_at = root.x + root.z;
	at.xz += vec2(sin(TIME * 0.9 + root.x * 1.7), cos(TIME * 0.7 + root.z * 1.3)) * 0.018 * (1.0 - high);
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
		vec2 uv = vec2(dot(wpos, side), wpos.y);
		vec4 big = texture(detail, vec3(uv * 1.1, CLUMP));
		float ragged = texture(detail, vec3(uv * 0.8, TUFT)).b - 0.5;
		float wide = texture(detail, vec3(uv * 0.21 + root_at * 0.31, CLUMP)).b - 0.5; // o galho comprido e o curto: nenhum andar dá a volta reto
		float floors = wpos.y * 1.9 + wide * 9.0 + ragged * 5.0 + (big.b - 0.5) * 3.0 + root_at * 0.37;
		float near = 1.0 - smoothstep(0.02, 0.10, fwidth(wpos.y) * 1.9); // de longe os andares somem antes de virar listra
		float tier = fract(floors); // os andares da folhagem: ponta clara em cima, sombra embaixo
		vec4 d = texture(detail, vec3(uv * 2.7, CLUMP));
		vec2 slope = (big.rg + d.rg - 1.0) * 2.2;
		n = normalize(n + side * slope.x - rise * slope.y);
		NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
		thin = clamp(1.0 + (big.b + d.b - 1.0) * 3.0 + ragged, 0.35, 1.6);
		float shade = mix(0.72, smoothstep(0.0, 0.55, tier) * (1.0 - 0.6 * smoothstep(0.86, 1.0, tier)), 0.7 * near);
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
