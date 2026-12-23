// #692: o feixe: núcleo branco, corpo turbulento que corre, fios em hélice e borda que chicoteia; a ponta avança em bojo.
// Fita de lado para a câmera. p0.xyz = até onde vai (u); p0.w = quanto já avançou 0..1. p1.x = 1: cauda (cheia na origem, some na ponta).
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
#include "common.gdshaderinc"
varying float along;
varying float size;

void vertex() {
	vec3 from = MODEL_MATRIX[3].xyz;
	size = max(length(p0.xyz), 0.01);
	vec3 axis = p0.xyz / size;
	float reach = size * p0.w;
	along = UV.x * (reach + misc.x * 1.6) - misc.x * 0.6;
	vec3 world = from + axis * along;
	vec3 view = to_camera(INV_VIEW_MATRIX, PROJECTION_MATRIX, world);
	world += ribbon_side(axis, view) * (UV.y * 2.0 - 1.0) * misc.x * 2.2;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

void fragment() {
	float t = fx.x;
	float reach = size * p0.w;
	float x = (UV.y * 2.0 - 1.0) * 2.2; // em larguras
	float u = along / max(misc.x, 0.03); // em larguras, ao longo
	float s = misc.z * 11.0;
	float whip = misc.y;
	x += (noise4(vec2(u * 0.045 - t * 1.9, s)).r - 0.5) * 0.7 * whip * smoothstep(0.0, 5.0, u);
	float n1 = noise4(vec2(u * 0.05 - t * 2.6, x * 0.16 + s)).r;
	float n2 = noise4(vec2(u * 0.13 - t * 4.1, x * 0.30 - s)).g;
	float left = 1.0 - clamp(along / max(reach, 0.01), 0.0, 1.0);
	float head = mix(1.0 + 0.75 * exp(-pow((along - reach) / (misc.x * 1.5), 2.0)), 0.06 + 0.94 * left, p1.x); // bojo na ponta
	float born = mix(mix(0.45, 1.0, smoothstep(-0.4, 3.0, u)), 1.0, p1.x); // sai fino da mão
	float w = head * born * mix(0.35, 1.0, fx.z) * (1.0 + 0.07 * sin(t * 47.0 + u * 0.7));
	float r = abs(x) / w + (n1 - 0.5) * 0.55 * (0.3 + whip);
	float tip = (along - reach) / misc.x; // ponta redonda
	if (tip > 0.0) { r = length(vec2(r, tip * 1.25)); }
	if (along < 0.0) { r = length(vec2(r, along / (misc.x * 0.6) * 1.1)); }
	float core = smoothstep(0.34, 0.06, r);
	float body = smoothstep(1.02, 0.35, r);
	float strands = smoothstep(0.55, 0.95, n2) * body;
	float helix = 0.0;
	for (int i = 0; i < 2; i++) {
		float a = u * 0.55 - t * 16.0 + float(i) * 3.14159;
		helix += smoothstep(0.13, 0.0, abs(x - sin(a) * 1.12 * w)) * (0.25 + 0.75 * smoothstep(-0.3, 0.5, cos(a))) * (1.0 - p1.x) * smoothstep(0.5, 3.0, u);
	}
	float halo = exp(-max(r - 0.55, 0.0) * 2.3) * 0.42;
	float fade = smoothstep(2.18, 1.5, abs(UV.y * 2.0 - 1.0) * 2.2);
	float h = clamp(body * 0.55 + strands * 0.35 + core, 0.0, 1.0);
	vec3 col = heat(h) * (body * 0.95 + core * 0.95 + strands * 0.6) + c1.rgb * halo * 0.9 + c2.rgb * helix * 0.75 * (0.4 + whip);
	float on = fx.z * fade * mix(1.0, left, p1.x);
	ALBEDO = col * fx.w * on;
	ALPHA = clamp((body * 0.85 + core + helix * 0.4 + halo * 0.2) * on, 0.0, 1.0);
}
