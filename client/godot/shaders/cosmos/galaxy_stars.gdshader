shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: as estrelas soltas da galáxia: dezenas de milhares num desenho, com o lugar de cada uma tirado do número dela.
#include "noise.gdshaderinc"
#include "galaxy.gdshaderinc"
uniform vec3 centre_at = vec3(0.0);
uniform mat3 galaxy_axes = mat3(1.0);
uniform float unit = 1.0; // unidades da cena por raio da galáxia
uniform float unit_px = 0.001;
uniform float presence = 1.0;
varying vec2 v_at;
varying vec3 v_color;

void vertex() {
	uint s = pcg(uint(INSTANCE_ID) * 2654435u + 77u);
	float kind = rand01(s);
	float r = 0.05 + 0.93 * pow(rand01(s), 0.80);
	float n = max(arms, 1.0);
	float g = (rand01(s) + rand01(s) + rand01(s)) / 1.5 - 1.0; // quase normal
	float theta = floor(rand01(s) * n) / n * 6.2831853 - arm_turn(r) + g * (0.50 / n) * (kind < 0.72 ? 1.0 : 5.0);
	float up = ((rand01(s) + rand01(s)) - 1.0) * (0.012 + 0.018 * r) * (kind < 0.72 ? 1.0 : 2.0);
	if (kind > 0.985) { // aglomerados do halo
		float z = rand01(s) * 2.0 - 1.0;
		r = 0.15 + rand01(s) * 0.9;
		up = z * r;
		r *= sqrt(1.0 - z * z);
	}
	vec3 at = centre_at + galaxy_axes * vec3(cos(theta) * r, up, sin(theta) * r) * unit;
	float far = length(at);
	float mag = pow(rand01(s), 14.0);
	float px = 2.5 + mag * 5.0; // redonda: o ponto de menos de um pixel vira quadradinho
	vec4 c = VIEW_MATRIX * vec4(at, 1.0);
	c.xy += VERTEX.xy * px * unit_px * far;
	POSITION = PROJECTION_MATRIX * c;
	v_at = VERTEX.xy;
	float hue = rand01(s);
	vec3 young = mix(vec3(0.55, 0.72, 1.0), vec3(0.95, 0.96, 1.0), hue);
	vec3 old = mix(vec3(1.0, 0.62, 0.34), vec3(1.0, 0.86, 0.66), hue);
	v_color = mix(old, young, step(kind, 0.72) * smoothstep(0.12, 0.4, r)) * (0.075 + 1.5 * mag) * exp(-r * 0.7);
}

void fragment() {
	float r = length(v_at);
	ALBEDO = v_color * exp(-r * r * 5.0) * presence;
}
