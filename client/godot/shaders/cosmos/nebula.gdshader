shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: nebulosas: nuvem de gás com frentes de ionização claras, miolo oco e pilares escuros. INSTANCE_CUSTOM: x = semente, y = tamanho.
#include "noise.gdshaderinc"
uniform vec3 origin_at = vec3(0.0);
uniform float unit = 1.0;
uniform float presence = 1.0;
uniform float clock = 0.0;
varying vec2 v_at;
varying vec3 v_seed;
varying vec3 v_tint;

void vertex() {
	vec3 at = origin_at + MODEL_MATRIX[3].xyz * unit;
	vec4 c = VIEW_MATRIX * vec4(at, 1.0);
	c.xy += VERTEX.xy * INSTANCE_CUSTOM.y * unit;
	POSITION = PROJECTION_MATRIX * c;
	v_at = VERTEX.xy;
	float near = smoothstep(0.6, 1.6, -c.z / max(INSTANCE_CUSTOM.y * unit, 1e-9)); // atravessar a nuvem não vira parede
	v_seed = vec3(INSTANCE_CUSTOM.x, near, INSTANCE_CUSTOM.z);
	v_tint = COLOR.rgb;
}

void fragment() {
	float r = length(v_at);
	if (r >= 1.0 || v_seed.y <= 0.0)
		discard;
	float turn = v_seed.x * 41.0;
	vec2 o = vec2(v_at.x * cos(turn) - v_at.y * sin(turn), v_at.x * sin(turn) + v_at.y * cos(turn));
	vec3 p = vec3(o * 1.7 + vec2(v_seed.x * 13.7, fract(v_seed.x * 37.0) * 9.0), v_seed.x * 7.0);
	// o gás é torcido duas vezes por um ruído lido em outra direção: filamentos soltos, sem curvas de nível paralelas
	vec3 w = vec3(fbm3(p * 0.9), fbm3(TURN * p * 0.9 + 4.7), fbm3(TURN * TURN * p * 0.9 + 9.1));
	vec3 q = p + w * 0.75 + vec3(0.0, 0.0, clock * 0.003);
	vec3 w2 = vec3(noise1(q * 2.1 + 2.3), noise1(TURN * q * 2.1 + 6.1), noise1(TURN * TURN * q * 2.1 + 1.9)) * 0.6;
	q += w2 * 0.16;
	// contorno rasgado: a nuvem acaba onde o gás acaba, nunca num círculo
	float shape = 0.62 - r * 1.15 + w.x * 1.1 + w2.y * 0.55;
	float body = smoothstep(0.0, 0.85, shape) * smoothstep(1.0, 0.62, r);
	if (body <= 0.002)
		discard;
	float dens = 0.0;
	float glow = 0.0;
	float dark = 0.0;
	mat3 turned = mat3(1.0);
	for (int i = 0; i < 3; i++) { // três folhas de profundidade, cada uma lida em outra direção
		vec3 s = turned * q * (1.0 + float(i) * 0.35) + float(i) * 5.3;
		float d = max(fbm5(s * 1.5) + 0.26, 0.0) * body;
		float thread = 1.0 - min(abs(fbm3(s * 1.9 + 3.3)) * 3.0, 1.0);
		glow += d * d * 2.4 + d * thread * thread * thread * 0.40 + body * body * 0.10;
		dens += d;
		dark += smoothstep(0.10, 0.42, fbm3(s * 1.2 + 7.7)) * body;
		turned = TURN * turned;
	}
	// miolo quente e claro, bordas na cor do gás, um véu frio só onde ele rareia
	vec3 cold = mix(v_tint, vec3(0.16, 0.34, 0.80), 0.55);
	vec3 gas = mix(cold, v_tint, smoothstep(0.05, 0.60, shape + w2.x * 0.5));
	gas = mix(gas, vec3(1.0, 0.86, 0.76), smoothstep(0.65, 1.40, shape + glow * 0.35) * 0.5);
	vec3 col = gas * glow * 0.42 * exp(-dark * 0.85);
	float a = clamp(dens * 0.10 + dark * 0.15 * body, 0.0, 0.7);
	float k = presence * v_seed.y;
	ALBEDO = max(col, vec3(0.0)) * k;
	ALPHA = a * k;
}
