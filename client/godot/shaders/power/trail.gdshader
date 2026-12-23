// #692: o rastro: fita pelos últimos lugares do corpo. Cada rastro tem o material dele (a lista de pontos não cabe por instância).
// O w de cada ponto é o quanto dele já se apagou.
// UV.x = 0 na cabeça, 1 na ponta que some. p0.x = até onde a fita está cheia 0..1; p0.y = de pé 0..1 (1 = lâmina do tamanho do corpo).
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
#include "common.gdshaderinc"
uniform vec4 points[16];
varying float u;
varying float gone;

vec3 at_point(float k) { // curva suave pelos pontos
	float f = clamp(k, 0.0, 1.0) * 15.0;
	int i = int(min(floor(f), 14.0));
	float w = f - float(i);
	vec3 a = points[max(i - 1, 0)].xyz;
	vec3 b = points[i].xyz;
	vec3 c = points[i + 1].xyz;
	vec3 d = points[min(i + 2, 15)].xyz;
	return 0.5 * ((2.0 * b) + (c - a) * w + (2.0 * a - 5.0 * b + 4.0 * c - d) * w * w + (3.0 * b - a - 3.0 * c + d) * w * w * w);
}

void vertex() {
	u = UV.x;
	float spot = u * 15.0;
	int one = int(min(floor(spot), 14.0));
	gone = mix(points[one].w, points[one + 1].w, spot - float(one));
	vec3 world = at_point(u);
	vec3 axis = at_point(u + 0.02) - at_point(u - 0.02);
	axis = length(axis) < 0.0001 ? vec3(0.0, 0.0, 1.0) : normalize(axis);
	vec3 view = to_camera(INV_VIEW_MATRIX, PROJECTION_MATRIX, world);
	vec3 side = normalize(mix(ribbon_side(axis, view), vec3(0.0, 1.0, 0.0), p0.y) + vec3(0.0, 0.0001, 0.0));
	float wave = (noise4(vec2(u * 0.6 - fx.x * 0.5, misc.z)).r - 0.5) * misc.y * u;
	world += side * ((UV.y * 2.0 - 1.0) * misc.x * (1.0 - u * 0.22) + wave * misc.x * mix(1.6, 0.35, p0.y));
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

void fragment() {
	float y = UV.y * 2.0 - 1.0;
	float t = fx.x;
	float s = misc.z * 4.0;
	float lines = noise4(vec2(u * 0.16 + t * 0.35, y * 0.55 + s)).g;
	float n = noise4(vec2(u * 0.5 + t * 0.9, y * 0.3 + s)).r;
	float tail = pow(1.0 - u, 1.4);
	float fray = smoothstep(1.0, 0.62, abs(y) + (n - 0.5) * 0.7 * (0.2 + u));
	float line = smoothstep(0.42, 0.85, lines) * fray;
	float core = exp(-y * y * 5.0) * tail;
	float h = clamp(line * 0.55 * tail + core * 0.75, 0.0, 1.0);
	vec3 col = heat(h) * (fray * 0.30 + line * 1.0 + core * 0.55);
	float on = tail * fx.z * smoothstep(0.0, 0.05, u) * (1.0 - smoothstep(0.0, 1.0, gone)); // cada trecho se apaga pela idade dele
	ALBEDO = col * fx.w * on;
	ALPHA = clamp((fray * 0.26 + line * 0.60 + core * 0.35) * on, 0.0, 0.85);
}
