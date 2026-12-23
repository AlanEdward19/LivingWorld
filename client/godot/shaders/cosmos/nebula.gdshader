shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: nebulosas entre as estrelas vizinhas, lidas da textura assada (`nebula_bake`). INSTANCE_CUSTOM: y = tamanho (anos-luz).
#include "noise.gdshaderinc"
uniform vec3 origin_at = vec3(0.0);
uniform float unit = 1.0;
uniform float presence = 1.0;
uniform float clock = 0.0;
uniform sampler2D cloud_tex : repeat_disable, filter_linear;
varying vec2 v_at;
varying vec3 v_cell;

void vertex() {
	vec3 at = origin_at + MODEL_MATRIX[3].xyz * unit;
	vec4 c = VIEW_MATRIX * vec4(at, 1.0);
	c.xy += VERTEX.xy * INSTANCE_CUSTOM.y * unit;
	POSITION = PROJECTION_MATRIX * c;
	v_at = VERTEX.xy;
	float near = smoothstep(0.6, 1.6, -c.z / max(INSTANCE_CUSTOM.y * unit, 1e-9)); // atravessar a nuvem não vira parede
	v_cell = vec3(float(INSTANCE_ID % 4), float(INSTANCE_ID / 4), near);
}

void fragment() {
	if (v_cell.z <= 0.0 || dot(v_at, v_at) >= 0.98)
		discard;
	vec2 cell = floor(v_cell.xy + 0.5);
	vec4 s = textureLod(cloud_tex, (cell + 0.5 + v_at * 0.5) * 0.25, 0.0);
	// de perto a textura é mole: um fio de ruído devolve o grão do gás
	float grain = 1.0 + 0.30 * noise1(vec3(v_at * 21.0, cell.x + cell.y * 4.0 + clock * 0.01)) + 0.16 * noise1(vec3(v_at * 55.0, cell.x * 3.0 + cell.y));
	float k = presence * v_cell.z;
	ALBEDO = s.rgb * s.rgb * 2.0 * grain * k;
	ALPHA = s.a * k;
}
