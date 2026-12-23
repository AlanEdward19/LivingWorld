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
	vec3 p = vec3(o * 1.25 + vec2(v_seed.x * 13.7, fract(v_seed.x * 37.0) * 9.0), v_seed.x * 7.0);
	vec4 w = noise4(p * 1.1 + vec3(0.0, 0.0, clock * 0.004));
	vec4 w2 = noise4(p * 2.6 + w.yzw * 0.12);
	// contorno rasgado: a nuvem acaba onde o gás acaba, nunca num círculo
	float shape = 0.80 - r * 1.25 + w.x * 0.75 + w2.x * 0.34;
	float body = smoothstep(0.0, 0.75, shape) * smoothstep(1.0, 0.62, r);
	if (body <= 0.002)
		discard;
	vec3 q = p + w.yzw * 0.07 + w2.yzw * 0.018;
	float dens = 0.0;
	float glow = 0.0;
	float dark = 0.0;
	for (int i = 0; i < 4; i++) { // quatro folhas de profundidade
		vec3 s = q + vec3(0.0, 0.0, float(i) * 0.23);
		float d = max(fbm5(s * 2.3) + 0.34, 0.0) * body;
		float ridge = 1.0 - min(abs(noise1(s * 3.1 + w2.yzw * 0.10)) * 2.2, 1.0);
		glow += d * d * 1.5 + d * pow(ridge, 6.0) * 0.55;
		dens += d;
		dark += smoothstep(0.30, 0.62, noise1(s * 2.7 + 5.3) + noise1(s * 6.9) * 0.4) * body;
	}
	// miolo quente e claro, bordas na cor do gás, um véu frio só onde ele rareia
	vec3 cold = mix(v_tint, vec3(0.16, 0.34, 0.80), 0.62);
	vec3 gas = mix(cold, v_tint, smoothstep(0.05, 0.65, shape + w2.x * 0.3));
	gas = mix(gas, vec3(1.0, 0.86, 0.76), smoothstep(0.70, 1.35, shape + glow * 0.2) * 0.55);
	vec3 col = gas * glow * 0.30 * exp(-dark * 0.75);
	float a = clamp(dens * 0.10 + dark * 0.15 * body, 0.0, 0.7);
	float k = presence * v_seed.y;
	ALBEDO = max(col, vec3(0.0)) * k;
	ALPHA = a * k;
}
