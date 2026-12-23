// #692: fagulhas e ciscos riscados no sentido em que voam. Um desenho só, movido pela placa. COLOR = quatro sorteios; UV2.x = ordem 0..1.
// p0 = velocidade (u de alcance), subida (u), gravidade (u), comprimento do risco (u). p1.x = estilo: 0 estouro (nasce junto, cai), 1 sobe em
// volta sem parar (aura, transformação), 2 é sugada para o centro (carga), 3 gira na borda de um anel em pé (portal). p1.y = raio (u); p1.z,w = eixo do anel.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
#include "common.gdshaderinc"
varying float life;
varying float tone;

vec3 place(vec4 rnd, float k) {
	float yaw = (rnd.r + misc.z) * 6.28318;
	vec3 flat_dir = vec3(cos(yaw), 0.0, sin(yaw));
	if (p1.x < 0.5) {
		float pitch = asin(rnd.g * 0.95);
		vec3 dir = flat_dir * cos(pitch) + vec3(0.0, sin(pitch), 0.0);
		float e = 1.0 - pow(1.0 - k, 2.4);
		return dir * p0.x * (0.35 + 0.65 * rnd.b) * e + vec3(0.0, p0.y * k - p0.z * k * k, 0.0);
	} else if (p1.x < 1.5) {
		float turn = yaw + k * 1.4 * (rnd.g - 0.5) * 4.0;
		float rad = p1.y * (0.65 + 0.5 * rnd.g) * (1.0 - k * 0.25);
		return vec3(cos(turn) * rad, p0.y * k * (0.4 + 0.8 * rnd.b), sin(turn) * rad);
	} else if (p1.x < 2.5) {
		float pitch = (rnd.g - 0.5) * 2.6;
		vec3 dir = flat_dir * cos(pitch) + vec3(0.0, sin(pitch), 0.0);
		return dir * p1.y * (1.0 - k * k) * (0.6 + 0.6 * rnd.b);
	}
	float a = yaw + k * (2.2 + rnd.g * 1.6);
	vec3 axis = vec3(p1.z, 0.0, p1.w); // normal do anel
	vec3 side = vec3(-axis.z, 0.0, axis.x);
	float rad = p1.y * (1.0 + k * (0.15 + 0.5 * rnd.b));
	return side * cos(a) * rad + vec3(0.0, sin(a) * rad - p0.z * k * k, 0.0) + axis * (rnd.a - 0.5) * k * 0.5;
}

void vertex() {
	float k = p1.x < 0.5 ? clamp(fx.y * (1.0 + 0.8 * COLOR.a), 0.0, 1.0) : fract(fx.x * (0.55 + 0.7 * COLOR.a) + COLOR.b * 7.0);
	life = k;
	tone = COLOR.g;
	vec3 base = MODEL_MATRIX[3].xyz;
	vec3 at = base + place(COLOR, k);
	vec3 before = base + place(COLOR, max(k - 0.03, 0.0));
	vec3 move = at - before;
	vec3 axis = length(move) < 0.0005 ? vec3(0.0, 1.0, 0.0) : normalize(move);
	vec3 view = to_camera(INV_VIEW_MATRIX, PROJECTION_MATRIX, at);
	float len = p0.w * (0.5 + COLOR.b) * (p1.x < 0.5 ? (1.0 - k * 0.7) : 1.0);
	float wide = misc.x * (0.6 + 0.8 * COLOR.a);
	at += axis * (UV.x * 2.0 - 1.0) * max(len, wide) + ribbon_side(axis, view) * (UV.y * 2.0 - 1.0) * wide;
	at.y = max(at.y, base.y - 40.0);
	VERTEX = (VIEW_MATRIX * vec4(at, 1.0)).xyz;
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float line = exp(-p.y * p.y * 7.0) * smoothstep(1.0, 0.2, abs(p.x)) * smoothstep(-1.0, 0.6, p.x);
	float hot = exp(-p.y * p.y * 40.0) * line;
	float on = (p1.x < 0.5 ? smoothstep(1.0, 0.45, life) : smoothstep(0.0, 0.12, life) * smoothstep(1.0, 0.6, life)) * fx.z;
	vec3 col = mix(c0.rgb, c2.rgb, step(0.6, tone)) * line * 1.5 + vec3(1.0) * hot * 1.6;
	ALBEDO = col * fx.w * on;
	ALPHA = clamp(line * 0.7 * on, 0.0, 1.0);
}
