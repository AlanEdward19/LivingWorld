shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: as linhas entre universos: do pai ao ramo corre luz; entre estrangeiros, um fio pontilhado; na incursão, um arco em briga.
#include "noise.gdshaderinc"
uniform vec3 centre_at = vec3(0.0);
uniform float unit = 1.0;
uniform vec2 screen = vec2(1600.0, 900.0);
uniform float presence = 1.0;
uniform float clock = 0.0;
varying vec2 v_uv;
varying float v_kind;
varying vec3 v_color;
varying float v_w;

void vertex() {
	vec4 a = PROJECTION_MATRIX * VIEW_MATRIX * vec4(centre_at + VERTEX * unit, 1.0);
	vec4 b = PROJECTION_MATRIX * VIEW_MATRIX * vec4(centre_at + CUSTOM0.xyz * unit, 1.0);
	vec2 dir = normalize((b.xy / max(b.w, 1e-6) - a.xy / max(a.w, 1e-6)) * screen + vec2(1e-6, 0.0));
	v_kind = UV2.x;
	float wide = v_kind > 1.5 ? 26.0 : (v_kind > 0.5 ? 5.0 : 11.0);
	a.xy += vec2(-dir.y, dir.x) / screen * wide * 2.0 * UV.x * a.w;
	POSITION = a;
	v_uv = vec2(UV.x, UV.y);
	v_color = COLOR.rgb;
	v_w = a.w;
}

void fragment() {
	float x = abs(v_uv.x);
	float ends = smoothstep(0.0, 0.06, v_uv.y) * smoothstep(1.0, 0.94, v_uv.y);
	vec3 c;
	if (v_kind > 1.5) {
		float bend = noise1(vec3(v_uv.y * 9.0, clock * 1.3, 2.0)) * 0.55 + noise1(vec3(v_uv.y * 27.0, clock * 2.4, 5.0)) * 0.25;
		float arc = exp(-pow((v_uv.x - bend) / 0.055, 2.0)) + 0.7 * exp(-pow((v_uv.x + bend * 0.8) / 0.045, 2.0));
		c = vec3(1.0, 0.30, 0.62) * arc * 1.6 + vec3(0.7, 0.10, 0.55) * exp(-x * 3.2) * 0.35;
	} else if (v_kind > 0.5) {
		c = v_color * exp(-x * x * 5.0) * step(0.55, fract(v_uv.y * 26.0 - clock * 0.12)) * 0.28;
	} else {
		float pulse = pow(0.5 + 0.5 * cos((v_uv.y * 3.0 - clock * 0.22) * 6.2831853), 14.0);
		c = v_color * (exp(-x * x * 60.0) * (0.55 + 2.2 * pulse) + exp(-x * 4.0) * (0.10 + 0.35 * pulse));
	}
	ALBEDO = c * ends * presence * step(0.0, v_w);
}
