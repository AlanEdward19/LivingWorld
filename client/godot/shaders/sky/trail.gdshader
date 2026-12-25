// #904: o rastro no céu, do lugar em que o ar acendeu quem cai até ele: brasa atrás da cabeça, depois a fumaça que o vento entorta e desfaz. Um
// desenho só: a fita de número 0 é a principal, as outras são os pedaços que se soltam. UV.x = 0 na cabeça, 1 no alto; UV2.x = número da fita.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, ambient_light_disabled, skip_vertex_transform;
#include "far.gdshaderinc"
uniform sampler2D noise_tex : repeat_enable, filter_linear_mipmap;
uniform vec3 ground = vec3(0.0); // onde toca
uniform vec3 dir = vec3(0.0, 1.0, 0.0); // do chão para de onde vem
uniform float head = 0.0; // distância do chão (u)
uniform float top = 40000.0;
uniform float wide = 1.2; // u
uniform float least = 0.0035; // rad
uniform float hot = 1.0; // 0..1: ainda há brasa
uniform float hot_long = 900.0; // u de brasa atrás da cabeça
uniform float age = 0.0; // s desde o toque
uniform vec3 wind = vec3(0.35, 0.0, 0.0);
uniform vec3 smoke : source_color = vec3(0.8);
uniform vec3 tint = vec3(1.0, 0.62, 0.30);
uniform float presence = 1.0;
varying float v_u;
varying float v_side;
varying float v_behind;
varying float v_strand;
varying float v_far;

vec3 place(float u, vec4 luck, float strand) {
	float from = head;
	float to = top;
	vec3 off = vec3(0.0);
	if (strand > 0.5) {
		to = top * mix(0.02, 0.30, luck.r * luck.r);
		from = min(head * (1.03 + 0.10 * luck.g) + 0.6 * step(0.5, head), to);
	}
	float d = mix(from, to, pow(u, 3.0));
	if (strand > 0.5) {
		vec3 a = normalize(cross(dir, vec3(0.31, 0.2, 0.93)));
		vec3 b = cross(dir, a);
		float turn = luck.b * 6.28318;
		off = (a * cos(turn) + b * sin(turn)) * d * (1.0 - d / to) * mix(0.012, 0.060, luck.a); // abrem-se vistos de quem está no lugar, e caem com ela
	}
	vec3 p = ground + dir * d + off;
	float loose = (1.0 - exp(-age * 0.06)) * (0.4 + 1.6 * u);
	vec4 n = textureLod(noise_tex, vec2(log(d + 20.0) * 0.21 + luck.g, strand * 0.13), 0.0);
	p += (vec3(n.r, n.g, n.b) - 0.5) * loose * (6.0 + 0.05 * d) + wind * age * (1.0 + 4.0 * u);
	return p;
}

void vertex() {
	bool flat_view = PROJECTION_MATRIX[3][3] > 0.5;
	vec3 eye = INV_VIEW_MATRIX[3].xyz;
	float strand = UV2.x;
	float k;
	float k2;
	vec3 real = place(UV.x, COLOR, strand);
	vec3 world = pull(real, flat_view, eye, k);
	vec3 next = pull(place(min(UV.x + 0.012, 1.012), COLOR, strand), flat_view, eye, k2);
	vec3 view = flat_view ? INV_VIEW_MATRIX[2].xyz : normalize(eye - world);
	vec3 side = cross(next - world, view);
	side = length(side) < 1e-5 ? INV_VIEW_MATRIX[0].xyz : normalize(side);
	v_behind = length(real - ground) - head;
	float grow = (strand > 0.5 ? 0.35 : 1.0) * (1.0 + min(v_behind * 0.012, 14.0) + min(age, 40.0) * 0.22);
	float half_wide = flat_view ? wide * grow : max(wide * grow * k, least * (strand > 0.5 ? 0.35 : 0.6 + 0.8 * UV.x) * length(eye - world));
	v_side = UV.y * 2.0 - 1.0;
	v_u = UV.x;
	v_strand = strand;
	v_far = real.y;
	world += side * v_side * half_wide;
	VERTEX = kept((VIEW_MATRIX * vec4(world, 1.0)).xyz);
}

void fragment() {
	float n = texture(noise_tex, vec2(log(v_behind + 30.0) * 1.1 + v_strand * 0.37, v_side * 0.21 + age * 0.01)).r;
	float fine = texture(noise_tex, vec2(log(v_behind + 30.0) * 3.7, v_side * 0.55 + v_strand)).g;
	float body = smoothstep(1.0, 0.30, abs(v_side) + (n - 0.5) * 1.0);
	float ember = exp(-max(v_behind, 0.0) / hot_long) * hot;
	float line = exp(-v_side * v_side * mix(26.0, 5.0, ember));
	vec3 glow = mix(tint * vec3(1.0, 0.55, 0.35), vec3(1.0, 0.93, 0.80), smoothstep(0.25, 0.95, ember)) * line * ember * (0.7 + 0.8 * fine);
	float thin = smoothstep(1.0, 0.75, v_u) * (v_strand > 0.5 ? smoothstep(0.0, 0.5, ember) : 1.0);
	float cover = body * (0.35 + 0.65 * n) * 0.62 * thin * presence * smoothstep(0.0, 40.0, v_behind + 30.0 * step(0.01, age));
	ALBEDO = smoke * cover * (0.75 + 0.5 * n) + glow * 3.4 * thin + tint * ember * cover * 0.8;
	ALPHA = clamp(cover + line * ember * 0.5 * thin, 0.0, 1.0);
}
