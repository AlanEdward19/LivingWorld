// #904: a bola de fogo de quem entra no ar: núcleo branco, arco de choque na frente e plasma que escorre para trás. O nó está no lugar de
// verdade; a placa o traz para perto pela linha de visão.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, ambient_light_disabled, skip_vertex_transform;
#include "far.gdshaderinc"
uniform sampler2D noise_tex : repeat_enable, filter_linear_mipmap;
uniform vec3 back = vec3(0.0, 1.0, 0.0); // de onde vem: o plasma escorre para lá
uniform float size = 2.0; // u
uniform float least = 0.012; // a menor abertura na tela (rad)
uniform float blaze = 1.0;
uniform float clock = 0.0;
uniform vec3 tint = vec3(1.0, 0.62, 0.30);
varying vec2 at;

void vertex() {
	bool flat_view = PROJECTION_MATRIX[3][3] > 0.5;
	vec3 eye = INV_VIEW_MATRIX[3].xyz;
	float k;
	vec3 world = pull(MODEL_MATRIX[3].xyz, flat_view, eye, k);
	vec3 view = flat_view ? INV_VIEW_MATRIX[2].xyz : normalize(eye - world);
	float half_size = flat_view ? size : max(size * k, least * length(eye - world));
	vec3 along = back - view * dot(back, view);
	float seen = length(along); // de frente para quem olha, a cauda some atrás dela
	along = seen < 0.01 ? normalize(INV_VIEW_MATRIX[1].xyz) : along / seen;
	vec3 side = cross(along, view);
	at = UV * 2.0 - 1.0;
	world += (side * at.x + along * (at.y + 0.45 * seen)) * half_size * 5.0 + view * min(half_size, 2.0);
	at.y = (at.y + 0.45 * seen) / mix(1.0, 1.45, seen);
	VERTEX = kept((VIEW_MATRIX * vec4(world, 1.0)).xyz);
}

void fragment() {
	float r = length(at);
	float n = texture(noise_tex, vec2(at.x * 0.55, at.y * 0.22 - clock * 0.9)).r;
	float fine = texture(noise_tex, vec2(at.x * 1.3, at.y * 0.5 - clock * 1.7)).g;
	float t = max(at.y, 0.0);
	float wide = 0.10 + 0.13 * t;
	float tail = exp(-pow(at.x + (n - 0.5) * 0.22 * t, 2.0) / (wide * wide)) * exp(-t * 2.6) * smoothstep(-0.05, 0.05, at.y) * (0.55 + 0.9 * fine);
	float core = exp(-r * r * 150.0);
	float halo = 0.014 / (r * r + 0.012) * smoothstep(1.0, 0.15, r);
	float bow = exp(-pow((length(vec2(at.x, min(at.y, 0.0) * 1.15)) - 0.115) * 42.0, 2.0)) * smoothstep(0.03, -0.06, at.y);
	float pulse = 0.88 + 0.12 * sin(clock * 31.0 + n * 9.0);
	vec3 hot = mix(tint, vec3(1.0, 0.95, 0.86), 0.7);
	vec3 col = vec3(1.0, 0.98, 0.94) * core * 9.0 + hot * tail * 2.6 + mix(tint, vec3(0.55, 0.85, 1.0), 0.55) * bow * 1.5 + tint * halo * 0.9;
	float edge = smoothstep(1.0, 0.8, max(abs(at.x), at.y));
	ALBEDO = col * blaze * pulse * edge;
	ALPHA = clamp((core * 2.0 + tail * 0.6) * blaze, 0.0, 1.0) * edge;
}
