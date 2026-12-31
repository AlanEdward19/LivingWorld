// #1361: o estouro de ar do arranque e de cada degrau: um anel que corre pelo chão e um cone que abre para trás do corpo.
// UV.x = em volta, UV.y = de dentro para fora; UV2.x = 0 anel, 1 cone. O nó aponta +Z para onde o corpo vai.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
#include "res://shaders/speed/keep.gdshaderinc"
uniform float t = 0.0; // 0..1
uniform float size = 2.6;
uniform float power = 1.0;
uniform vec4 main_color : source_color = vec4(1.0);
varying flat float cone;
varying float clear; // colado à câmera de quem corre, o anel taparia o chão

float hash(float n) { return fract(sin(n * 12.9898) * 43758.5453); }

void vertex() {
	cone = UV2.x;
	float turn = UV.x * TAU;
	float open = 1.0 - pow(1.0 - t, 3.0);
	if (cone < 0.5) {
		float r = size * open * mix(0.62, 1.0, UV.y);
		VERTEX = vec3(cos(turn) * r, 0.03 + 0.05 * UV.y, sin(turn) * r);
	} else {
		float r = mix(0.12, 0.95, UV.y) * size * 0.42 * (0.35 + 0.65 * open);
		VERTEX = vec3(cos(turn) * r, 0.62 + sin(turn) * r, 0.35 - UV.y * size * 0.55 * open);
	}
	clear = PROJECTION_MATRIX[3][3] > 0.5 ? 1.0 : mix(0.12, 1.0, smoothstep(3.0, 9.0, length((MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz)));
}

void fragment() {
	float ray = hash(floor(UV.x * 90.0));
	float edge = cone < 0.5 ? smoothstep(0.0, 0.85, UV.y) * smoothstep(1.0, 0.92, UV.y) : smoothstep(0.0, 0.3, UV.y) * smoothstep(1.0, 0.5, UV.y);
	float a = clear_of(VERTEX, (VIEW_MATRIX * vec4(keep.xyz, 1.0)).xyz) * edge * (0.35 + 0.65 * ray) * (1.0 - t) * (1.0 - t) * power * clear * (cone < 0.5 ? 0.75 : 0.30);
	vec3 col = mix(vec3(0.95, 0.97, 1.0), main_color.rgb, 0.45);
	ALBEDO = col * a * 1.3;
	ALPHA = clamp(a * 0.6, 0.0, 0.8);
}
