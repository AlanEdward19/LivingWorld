shader_type spatial;
render_mode unshaded, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: o chão do planeta por baixo do mapa do jogo. A vista do cosmos já está pronta em cores de tela; aqui ela entra na cena 3D do mapa
// pela conta inversa da revelação do mapa (exposição, ACES, contraste e saturação), e sai na tela como entrou.
// Um quadro no fundo da cena (`skirt` = 0) e uma faixa rente ao chão (`skirt` = 1) que desfaz o corte reto da borda do mapa.
uniform sampler2D view_tex : repeat_disable, filter_linear;
uniform float skirt = 0.0;
uniform float show = 1.0; // 0..1: quanto da faixa já apareceu
uniform vec2 map_size = vec2(20.0); // unidades (células)
uniform float exposure = 1.0;
uniform float white = 1.0;
uniform float contrast = 1.0;
uniform float saturation = 1.0;
varying vec2 v_place;
varying flat mat3 v_from_rrt;
varying flat mat3 v_from_odt;

const mat3 TO_RRT = mat3(vec3(0.59719, 0.07600, 0.02840), vec3(0.35458, 0.90834, 0.13383), vec3(0.04823, 0.01566, 0.83777));
const mat3 TO_RGB = mat3(vec3(1.60475, -0.10208, -0.00327), vec3(-0.53108, 1.10813, -0.07276), vec3(-0.07367, -0.00605, 1.07602));

vec3 curve(vec3 v) {
	return (v * (v + 0.0245786) - 0.000090537) / (v * (0.983729 * v + 0.4329510) + 0.238081);
}

vec3 uncurve(vec3 y) {
	vec3 a = 1.0 - 0.983729 * y;
	vec3 b = 0.0245786 - 0.4329510 * y;
	vec3 c = -0.000090537 - 0.238081 * y;
	return (-b + sqrt(max(b * b - 4.0 * a * c, vec3(0.0)))) / (2.0 * a);
}

void vertex() {
	v_from_rrt = inverse(TO_RRT);
	v_from_odt = inverse(TO_RGB);
	v_place = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
	if (skirt < 0.5)
		POSITION = vec4(VERTEX.xy, 0.0000001, 1.0);
}

float hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float bumps(vec2 p) {
	vec2 i = floor(p);
	vec2 f = p - i;
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

void fragment() {
	vec3 seen = textureLod(view_tex, SCREEN_UV, 0.0).rgb;
	float mean = dot(seen, vec3(0.33333));
	seen = clamp((mean + (seen - mean) / max(saturation, 0.05) - 0.5) / max(contrast, 0.05) + 0.5, vec3(0.0), vec3(0.985));
	vec3 light = mix(pow((seen + 0.055) / 1.055, vec3(2.4)), seen / 12.92, lessThan(seen, vec3(0.04045)));
	vec3 full = TO_RGB * curve(TO_RRT * vec3(white * 1.8));
	ALBEDO = max(v_from_rrt * uncurve(max(v_from_odt * (light * full), vec3(0.0))), vec3(0.0)) / (1.8 * exposure);
	if (skirt > 0.5) {
		vec2 in_side = min(v_place, map_size - v_place);
		float edge = min(in_side.x, in_side.y);
		float wide = min(map_size.x, map_size.y) * 0.09;
		float torn = (bumps(v_place * 0.55) - 0.35) * wide * 1.3 + (bumps(v_place * 2.3) - 0.5) * wide * 0.5;
		ALPHA = (1.0 - smoothstep(0.0, wide * 0.55, edge - max(torn, 0.0))) * show;
	}
}
