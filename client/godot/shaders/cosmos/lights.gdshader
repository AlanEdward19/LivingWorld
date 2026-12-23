shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, depth_test_disabled, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: as cidades de verdade do mundo, à noite, vistas de cima; e os pontos de contato da incursão. INSTANCE_CUSTOM: x = meia largura
// (unidades da cena), y = mínimo em pixels, z = tipo (0 cidade, 1 contato), w = força. A posição já vem trazida para perto da câmera.
#include "noise.gdshaderinc"
uniform float unit_px = 0.001;
uniform float clock = 0.0;
varying vec2 v_at;
varying vec3 v_color;
varying vec2 v_info;

void vertex() {
	vec3 at = MODEL_MATRIX[3].xyz;
	float far = length(at);
	float size = max(INSTANCE_CUSTOM.x, INSTANCE_CUSTOM.y * unit_px * far);
	vec4 c = VIEW_MATRIX * vec4(at, 1.0);
	c.xy += VERTEX.xy * size;
	c.xyz *= 0.999; // um fio à frente do chão
	POSITION = PROJECTION_MATRIX * c;
	v_at = VERTEX.xy;
	v_color = COLOR.rgb * INSTANCE_CUSTOM.w;
	v_info = vec2(INSTANCE_CUSTOM.z, size / (unit_px * far));
}

void fragment() {
	float r = length(v_at);
	vec3 c;
	if (v_info.x > 0.5) {
		float ring = fract(clock * 0.35);
		c = v_color * (exp(-r * r * 30.0) + exp(-pow((r - ring) / 0.06, 2.0)) * (1.0 - ring) * 0.8);
	} else {
		float streets = 0.55 + 0.9 * max(noise1(vec3(v_at * 9.0, 4.0)), 0.0);
		c = v_color * (exp(-r * r * 9.0) * mix(1.0, streets, smoothstep(8.0, 60.0, v_info.y)) + exp(-r * 4.0) * 0.18);
	}
	ALBEDO = c * smoothstep(1.0, 0.7, r);
}
