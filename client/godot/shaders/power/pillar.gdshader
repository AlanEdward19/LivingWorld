// #692: a coluna de energia da transformação: miolo branco, cortinas que sobem e base larga. Cartão em pé. p0 = meia largura, altura, abertura 0..1.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
#include "common.gdshaderinc"

void vertex() {
	vec3 base = MODEL_MATRIX[3].xyz;
	vec3 view = to_camera(INV_VIEW_MATRIX, PROJECTION_MATRIX, base);
	vec3 right = normalize(cross(vec3(0.0, 1.0, 0.0), view) + vec3(0.0001, 0.0, 0.0));
	vec3 world = base + right * (UV.x * 2.0 - 1.0) * p0.x + vec3(0.0, (1.0 - UV.y) * p0.y, 0.0);
	world -= normalize(vec3(view.x, 0.0, view.z) + vec3(0.0001)) * 0.3;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

void fragment() {
	float t = fx.x;
	float y = 1.0 - UV.y;
	float x = UV.x * 2.0 - 1.0;
	float s = misc.z * 6.0;
	float n = noise4(vec2(x * 0.5 + s, y * 0.25 - t * 1.3)).r;
	float veil = noise4(vec2(x * 1.1 + s * 2.0, y * 0.08 - t * 0.9)).g;
	float flare = 1.0 + 1.5 * exp(-y * 9.0) ; // base larga
	float w = p0.z * 0.42 * flare * (1.0 - y * 0.25);
	float d = abs(x) / max(w, 0.02) + (n - 0.5) * 0.7 * (0.4 + misc.y);
	float body = smoothstep(1.15, 0.2, d);
	float core = smoothstep(0.55, 0.0, d);
	float curtain = smoothstep(0.45, 0.85, veil) * exp(-d * 0.9);
	float top = smoothstep(1.0, 0.35, y);
	float h = clamp(body * 0.5 + core * 0.6 + curtain * 0.3, 0.0, 1.0);
	float edge = smoothstep(1.0, 0.75, abs(x));
	ALBEDO = heat(h) * (body * 0.7 + core * 0.95 + curtain * 0.7) * top * fx.w * fx.z * edge;
	ALPHA = clamp((body * 0.35 + core * 0.45) * top * fx.z * edge, 0.0, 0.8);
}
