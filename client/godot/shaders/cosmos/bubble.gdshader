shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: um universo por fora: membrana fina com cores de interferência, a galáxia dele girando dentro e, se instável, a pele rasgando.
// INSTANCE_CUSTOM: x = semente, y = estabilidade, z = 1 o de casa / 2 em foco, w = força da incursão.
#include "noise.gdshaderinc"
uniform sampler2D disk_tex : repeat_disable, filter_linear;
uniform vec3 centre_at = vec3(0.0);
uniform float unit = 1.0; // unidades da cena por raio de bolha
uniform float presence = 1.0;
uniform float clock = 0.0;
uniform mat3 view_axes = mat3(1.0); // câmera -> cena
varying vec2 v_at;
varying vec4 v_info;
varying vec3 v_tint;
varying vec3 v_look; // do centro da bolha para a câmera (cena)

void vertex() {
	vec3 at = centre_at + MODEL_MATRIX[3].xyz * unit;
	vec4 c = VIEW_MATRIX * vec4(at, 1.0);
	float d = length(c.xyz);
	vec3 f = c.xyz / max(d, 1e-9);
	vec3 right = normalize(cross(f, vec3(0.0, 1.0, 0.0)));
	vec3 up = cross(right, f);
	c.xyz += (right * VERTEX.x + up * VERTEX.y) * unit * 1.35;
	POSITION = PROJECTION_MATRIX * c;
	v_at = VERTEX.xy * 1.35;
	v_info = INSTANCE_CUSTOM;
	v_tint = COLOR.rgb;
	v_look = -(mat3(INV_VIEW_MATRIX) * f);
}

void fragment() {
	float r = length(v_at);
	vec3 look = normalize(v_look);
	vec3 right = normalize(view_axes * vec3(1.0, 0.0, 0.0));
	vec3 up = normalize(view_axes * vec3(0.0, 1.0, 0.0));
	right = normalize(right - look * dot(right, look));
	up = cross(look, right);
	float seed = v_info.x;
	float weak = 1.0 - v_info.y;
	vec3 col = vec3(0.0);
	float alpha = 0.0;
	float wobble = noise1(vec3(v_at * 1.6, clock * 0.10 + seed * 9.0)) * (0.010 + 0.045 * weak);
	float rr = r + wobble;
	if (rr < 1.0) {
		float z = sqrt(1.0 - rr * rr);
		vec3 n = right * v_at.x + up * v_at.y + look * z;
		float rim = 1.0 - z;
		// a galáxia de dentro: o plano dela cortado pelo raio
		vec3 axis = normalize(vec3(sin(seed * 17.0) * 0.8, 1.0, cos(seed * 23.0) * 0.8));
		vec3 ro = n;
		vec3 rd = -look;
		vec3 e = normalize(cross(axis, vec3(0.0, 0.0, 1.0)));
		vec3 g = cross(axis, e);
		float den = dot(rd, axis);
		float t = -dot(ro, axis) / (abs(den) < 0.05 ? 0.05 * sign(den + 1e-6) : den);
		vec3 hit = ro + rd * t;
		vec2 q = vec2(dot(hit, e), dot(hit, g)) / 0.74;
		float a = clock * 0.025 + seed * 6.0;
		q = vec2(q.x * cos(a) - q.y * sin(a), q.x * sin(a) + q.y * cos(a));
		if (fract(seed * 7.0) > 0.5)
			q.x = -q.x;
		vec3 inner = vec3(0.0);
		if (t > 0.0 && length(q) < 1.0) {
			vec4 disk = textureLod(disk_tex, q * 0.5 + 0.5, 0.0);
			inner = disk.rgb * disk.rgb * (1.0 - disk.a * 0.6);
			inner = mix(inner, vec3(dot(inner, vec3(0.4))) * v_tint * 2.1, 0.55) * 1.5;
		}
		float core = exp(-dot(cross(ro, rd), cross(ro, rd)) * 30.0);
		inner += mix(vec3(1.0, 0.86, 0.70), v_tint, 0.35) * core * 0.75;
		// membrana
		float film = noise1(n * 1.7 + vec3(seed * 5.0, clock * 0.03, 0.0)) + 0.5 * noise1(n * 4.1 + vec3(0.0, clock * 0.05, seed));
		vec3 bands = 0.5 + 0.5 * cos(6.2831853 * (film * 0.55 + rim * 1.6 + vec3(0.0, 0.33, 0.67)));
		float shell = pow(rim, 2.2) * 0.95 + pow(rim, 9.0) * 0.8;
		col = inner + mix(v_tint, bands, 0.30) * shell * 0.95 + v_tint * 0.022;
		float shine = pow(max(dot(n, normalize(right * -0.45 + up * 0.62 + look * 0.64)), 0.0), 70.0);
		col += vec3(1.0) * shine * 0.45;
		// rasgos: quanto menos estável, mais a pele abre
		float crack = 1.0 - min(abs(noise1(n * 3.1 + seed * 3.0 + noise4(n * 2.0 + clock * 0.05).yzw * 0.10)) * (9.0 - weak * 4.0), 1.0);
		float open = smoothstep(0.35, 0.85, weak);
		col += mix(vec3(1.0, 0.35, 0.15), vec3(1.0, 0.8, 0.5), crack) * pow(max(crack, 0.0), 3.0) * open * (0.6 + 0.4 * sin(clock * 3.0 + seed * 9.0)) * 1.3;
		alpha = clamp(0.30 + shell * 0.55 + core * 0.3, 0.0, 0.9) * smoothstep(1.0, 0.985, rr);
		col *= smoothstep(1.0, 0.985, rr);
	}
	float out_r = max(rr - 1.0, 0.0);
	vec3 halo = v_tint * exp(-out_r * 13.0) * 0.20 * step(1.0, rr);
	if (v_info.z > 0.5) // o universo de casa (e o em foco) tem um anel fino em volta
		halo += mix(v_tint, vec3(1.0), 0.6) * exp(-pow((rr - 1.13) / 0.009, 2.0)) * (v_info.z > 1.5 ? 1.2 : 0.55);
	if (v_info.w > 0.0)
		halo += vec3(1.0, 0.18, 0.52) * (exp(-out_r * 7.0) * 0.55 + exp(-pow((rr - 1.0 - fract(clock * 0.28) * 0.32) / 0.02, 2.0)) * (1.0 - fract(clock * 0.28))) * v_info.w * step(0.97, rr);
	halo *= smoothstep(1.35, 1.12, r);
	ALBEDO = (col + halo) * presence;
	ALPHA = alpha * presence;
}
