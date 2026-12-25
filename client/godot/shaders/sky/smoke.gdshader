// #904: a fumaça que sobe do lugar da queda enquanto ele esfria: tufos em volta sem parar, num desenho só. COLOR = quatro sorteios do tufo.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, skip_vertex_transform;
uniform sampler2D noise_tex : repeat_enable, filter_linear_mipmap;
uniform float clock = 0.0;
uniform float tall = 14.0; // u
uniform float wide = 0.7;
uniform vec3 wind = vec3(0.2, 0.0, 0.0);
uniform vec3 smoke : source_color = vec3(0.6);
uniform float heat = 0.0;
uniform float presence = 1.0;
varying vec4 luck;
varying float k;

void vertex() {
	luck = COLOR;
	k = fract(clock * 0.045 * (0.8 + 0.4 * COLOR.g) + COLOR.r);
	float turn = COLOR.b * 6.28318;
	vec3 at = MODEL_MATRIX[3].xyz + vec3(cos(turn), 0.0, sin(turn)) * wide * 0.5 * COLOR.a;
	at += vec3(0.0, tall * k, 0.0) + wind * tall * k * k * 1.6;
	at.x += sin(clock * 0.3 + k * 5.0 + turn) * wide * k;
	float size = wide * (0.45 + 2.6 * k) * (0.7 + 0.6 * COLOR.g);
	float spin = turn + clock * 0.12 * (COLOR.a - 0.5);
	vec2 c = (UV * 2.0 - 1.0) * mat2(vec2(cos(spin), sin(spin)), vec2(-sin(spin), cos(spin)));
	at += (INV_VIEW_MATRIX[0].xyz * c.x + INV_VIEW_MATRIX[1].xyz * c.y) * size;
	VERTEX = (VIEW_MATRIX * vec4(at, 1.0)).xyz;
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	float n = texture(noise_tex, p * 0.2 + luck.xy * 3.0 + vec2(0.0, clock * 0.01)).r;
	float body = smoothstep(0.15, 0.75, 1.0 - r + (n - 0.5) * 0.9) * smoothstep(1.0, 0.8, r);
	float cover = body * 0.34 * smoothstep(0.0, 0.08, k) * pow(1.0 - k, 1.5) * presence;
	ALBEDO = (smoke * (0.7 + 0.5 * n) + vec3(1.0, 0.32, 0.08) * heat * exp(-k * 14.0) * 2.0) * cover;
	ALPHA = cover;
}
