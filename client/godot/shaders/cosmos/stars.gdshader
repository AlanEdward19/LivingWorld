shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: as estrelas vizinhas, cada uma no lugar que o servidor diz. INSTANCE_CUSTOM: x = brilho (magnitude), y = tipo, z = destaque.
#include "noise.gdshaderinc"
uniform vec3 origin_at = vec3(0.0); // a casa, em unidades da cena, da câmera
uniform float unit = 1.0; // unidades da cena por ano-luz
uniform float unit_px = 0.001;
uniform float presence = 1.0;
uniform float clock = 0.0;
uniform float burst_of = -1.0; // supernova: a instância que explodiu
uniform float burst = 0.0;
varying vec2 v_at;
varying vec3 v_tint;
varying vec3 v_info;

void vertex() {
	vec3 at = origin_at + MODEL_MATRIX[3].xyz * unit;
	float far = length(at);
	float mag = INSTANCE_CUSTOM.x;
	float nova = abs(float(INSTANCE_ID) - burst_of) < 0.5 ? burst : 0.0;
	float px = 4.8 + 17.0 * mag + (nova > 0.0 ? 22.0 + nova * 90.0 : 0.0) + (INSTANCE_CUSTOM.y > 0.5 ? 7.0 : 0.0);
	vec4 c = VIEW_MATRIX * vec4(at, 1.0);
	c.xy += VERTEX.xy * px * unit_px * far;
	POSITION = PROJECTION_MATRIX * c;
	v_at = VERTEX.xy;
	v_tint = nova > 0.0 ? vec3(0.80, 0.86, 1.0) : COLOR.rgb;
	float close = smoothstep(0.01, 0.10, far / max(unit, 1e-9)); // a própria estrela em foco já é um corpo
	v_info = vec3(mag * close, INSTANCE_CUSTOM.y, nova);
}

void fragment() {
	float r = length(v_at);
	float core = exp(-r * r * mix(19.0, 34.0, smoothstep(0.0, 0.3, v_info.x))) * (0.8 + v_info.x * 3.0);
	float halo = exp(-r * 4.6) * (0.10 + v_info.x * 0.30);
	vec2 a = abs(v_at);
	float cross = (exp(-a.x * 60.0) * exp(-a.y * 4.5) + exp(-a.y * 60.0) * exp(-a.x * 4.5)) * smoothstep(0.30, 0.75, v_info.x) * 0.55;
	vec3 c = mix(v_tint, vec3(1.0), clamp(core * 0.35, 0.0, 0.75)) * core + v_tint * (halo + cross);
	if (v_info.y > 0.5 && v_info.y < 1.5) { // buraco negro: um anel quente com o centro vazio
		float ring = exp(-pow((r - 0.42) / 0.085, 2.0));
		c = vec3(1.0, 0.60, 0.28) * ring * (1.2 + 0.7 * v_at.x) + vec3(1.0, 0.66, 0.36) * exp(-pow(v_at.y / 0.045, 2.0)) * exp(-a.x * 2.1) * smoothstep(0.30, 0.5, a.x) * 1.3;
	} else if (v_info.y > 1.5) { // nêutrons: feixe que pisca
		float beat = pow(0.5 + 0.5 * sin(clock * 9.0), 6.0);
		vec2 q = vec2(v_at.x * 0.94 - v_at.y * 0.34, v_at.x * 0.34 + v_at.y * 0.94);
		c += vec3(0.50, 0.70, 1.0) * exp(-pow(q.x / 0.05, 2.0)) * exp(-abs(q.y) * 2.4) * (0.35 + beat);
	}
	if (v_info.z > 0.0) {
		vec3 dir = vec3(v_at / max(r, 1e-3), 0.0); // casca rasgada: grumos e fiapos, não um anel de compasso
		float lump = noise1(dir * 1.3 + 1.7) * 0.8 + noise1(dir * 3.1 + vec3(0.0, 0.0, r * 3.0)) * 0.5;
		float shell = exp(-pow((r - 0.52 - lump * 0.03) / (0.05 + 0.05 * max(lump, 0.0)), 2.0)) * 0.55 * smoothstep(-0.55, 0.7, lump);
		c += (vec3(1.0, 0.92, 0.80) * exp(-r * 13.0) * 5.0 + vec3(0.75, 0.45, 1.0) * shell + v_tint * exp(-r * 4.0) * 0.6 + (exp(-a.x * 90.0) * exp(-a.y * 3.0) + exp(-a.y * 90.0) * exp(-a.x * 3.0)) * 1.4) * v_info.z;
	}
	ALBEDO = c * presence * smoothstep(1.0, 0.7, r);
}
