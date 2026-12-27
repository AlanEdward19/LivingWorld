shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_always, cull_back, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: cinturão de asteroides. Nenhum dado por pedra: raio, altura, fase e tamanho saem do número da instância e da semente do cinturão.
#include "noise.gdshaderinc"
uniform vec3 star_at = vec3(0.0);
uniform float reference = 1.0;
uniform float squeeze = 1.0;
uniform vec2 span = vec2(2.2, 3.2); // dentro e fora, em a_ref
uniform float thickness = 0.1;
uniform float turn = 0.0; // voltas do meio do cinturão
uniform int seed = 1;
uniform float unit_px = 0.001; // unidades por pixel à distância 1
uniform float presence = 1.0;
uniform vec3 color_a = vec3(0.3);
uniform vec3 color_b = vec3(0.1);
uniform vec3 sun_color = vec3(1.0);
uniform float least = 0.9; // tamanho mínimo (pixels)
varying vec3 v_normal;
varying vec3 v_light;
varying vec3 v_tint;
varying float v_solid;

void vertex() {
	uint s = pcg(uint(INSTANCE_ID) * 1973u + uint(seed) * 9277u);
	float x = rand01(s);
	float middle = 0.5 * (span.x + span.y);
	float r = mix(span.x, span.y, 0.5 + (x - 0.5) * (0.6 + 0.4 * rand01(s)));
	r += (rand01(s) - 0.5) * (span.y - span.x) * 0.12;
	float angle = 6.2831853 * (rand01(s) + turn * pow(middle / r, 1.5));
	float up = (rand01(s) + rand01(s) - 1.0) * thickness * r;
	vec3 p = vec3(cos(angle) * r, up, -sin(angle) * r);
	float d = length(p);
	vec3 at = star_at + p * (pow(d, squeeze) / d) * reference;
	float roll = rand01(s);
	float far = length(at - CAMERA_POSITION_WORLD);
	float size = far * unit_px * (least + 2.4 * pow(roll, 9.0));
	float spin = clamp(rand01(s), 0.0, 1.0) * 6.28 + turn * 900.0 * (rand01(s) - 0.5);
	vec3 axis = normalize(vec3(rand01(s), rand01(s), rand01(s)) - 0.5 + 1e-3);
	vec3 v = VERTEX;
	v += normalize(v) * (noise1(v * 2.3 + float(INSTANCE_ID % 97)) * 0.45);
	v = v * cos(spin) + cross(axis, v) * sin(spin) + axis * dot(axis, v) * (1.0 - cos(spin));
	vec3 n = NORMAL * cos(spin) + cross(axis, NORMAL) * sin(spin) + axis * dot(axis, NORMAL) * (1.0 - cos(spin));
	POSITION = PROJECTION_MATRIX * VIEW_MATRIX * vec4(at + v * size, 1.0);
	v_normal = n;
	v_light = normalize(star_at - at);
	float bright = 0.70 + 0.75 * rand01(s);
	v_tint = mix(color_b, color_a, rand01(s)) * bright;
	v_solid = presence * mix(0.62, 1.0, smoothstep(0.45, 0.90, roll));
}

void fragment() {
	float light = max(dot(normalize(v_normal), v_light), 0.0) * 1.7 + 0.10;
	ALBEDO = v_tint * sun_color * light * v_solid;
	ALPHA = v_solid;
}
