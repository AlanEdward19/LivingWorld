// #692: nuvens (fogo que vira fumaça, poeira que rola). Um desenho só: cada quadro da malha é um tufo que a placa move e vira para a câmera.
// COLOR = quatro sorteios do tufo; UV2.x = ordem 0..1. p0 = alcance (u), subida (u), achatado 0..1 (anel no chão), tamanho do tufo (u).
// p1.w = 1: sopro: os tufos correm sem parar pelo eixo Z da peça, de p0.x de comprimento, abrindo até p1.z na ponta (#1369).
// p1.x = fogo 0..1 (0 = só poeira); p1.y = quanto cobre; p1.z = nasce num anel deste raio (u).
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, skip_vertex_transform;
#include "common.gdshaderinc"
uniform float day = 1.0; // claridade do céu: a fumaça e a poeira não acendem sozinhas à noite
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
varying vec4 seed;
varying float k;
varying float under;

void vertex() {
	seed = COLOR;
	float late = UV2.x * 0.22;
	k = clamp((fx.y - late) / (1.0 - late), 0.0, 1.0);
	float ease = 1.0 - pow(1.0 - k, 3.0);
	float yaw = COLOR.r * 6.28318 + misc.z * 6.28318;
	float pitch = mix(asin(COLOR.g * 0.98), COLOR.g * 0.16, p0.z);
	vec3 dir = vec3(cos(yaw) * cos(pitch), sin(pitch), sin(yaw) * cos(pitch));
	float far_ = p0.x * (0.45 + 0.55 * COLOR.b);
	vec3 world = MODEL_MATRIX[3].xyz + dir * (far_ * ease + p1.z);
	world.y += p0.y * (k * k * 0.6 + k * 0.4) * (0.5 + 0.8 * COLOR.a);
	float grow = p0.w * (0.55 + 0.7 * COLOR.a) * (0.45 + 1.15 * ease);
	grow *= step(0.0001, fx.y - late);
	if (p1.w > 0.5) {
		float turn = fx.x * (1.5 + 0.9 * COLOR.a) - UV2.x;
		k = fract(turn);
		float gone = pow(k, 0.72);
		float wide = p1.z * (0.04 + 0.96 * gone) * sqrt(COLOR.g);
		world = MODEL_MATRIX[3].xyz + normalize(MODEL_MATRIX[2].xyz) * p0.x * gone
			+ (normalize(MODEL_MATRIX[0].xyz) * cos(yaw) + normalize(MODEL_MATRIX[1].xyz) * sin(yaw)) * wide + vec3(0.0, p0.y * k * k, 0.0);
		grow = p0.w * (0.16 + 1.25 * gone) * (0.7 + 0.6 * COLOR.a) * step(0.0, turn);
	}
	world.y = max(world.y, MODEL_MATRIX[3].y + grow * 0.35 * p0.z);
	vec3 right = INV_VIEW_MATRIX[0].xyz;
	vec3 up = INV_VIEW_MATRIX[1].xyz;
	float spin = COLOR.b * 6.28 + k * (COLOR.g - 0.5) * 2.4;
	vec2 c = (UV * 2.0 - 1.0) * mat2(vec2(cos(spin), sin(spin)), vec2(-sin(spin), cos(spin)));
	under = c.y;
	world += (right * c.x - up * c.y) * grow;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	float n = noise4(p * 0.17 + seed.xy * 3.0 + vec2(0.0, k * 0.12)).r;
	float fine = noise4(p * 0.55 + seed.zw * 5.0 - vec2(0.0, k * 0.2)).r;
	float shape = 1.0 - r + (n - 0.5) * 1.1 + (fine - 0.5) * 0.55;
	float gone = smoothstep(0.25, 1.0, k);
	float mask = smoothstep(0.18 + gone * 0.55, 0.52 + gone * 0.55, shape) * smoothstep(1.0, 0.82, r);
	float raw = texture(depth_tex, SCREEN_UV).r;
	#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	raw = raw * 2.0 - 1.0; // no OpenGL a profundidade da tela vai de -1 a 1: sem isto a nuvem sumia
	#endif
	vec4 back = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, raw, 1.0);
	mask *= smoothstep(0.0, 0.28, VERTEX.z - back.z / back.w);
	float temp = clamp((1.0 - k * 2.1) + (shape - 0.45) * 0.80 + (fine - 0.5) * 0.35, 0.0, 1.0) * p1.x;
	float lit = 0.62 + 0.38 * clamp(-under * 0.8 + (n - 0.5) * 1.2, -1.0, 1.0); // luz de cima
	vec3 smoke = mix(c2.rgb * 0.20, c2.rgb * 0.60, lit) * mix(0.28, 1.0, day);
	smoke = mix(smoke, mix(c0.rgb, c2.rgb, lit) * mix(0.45, 1.05, day), p1.w); // o hálito é claro: geada, não fuligem
	vec3 fire = mix(c1.rgb * 0.9, c0.rgb * 1.7, smoothstep(0.15, 0.55, temp));
	fire = mix(fire, vec3(1.0, 0.96, 0.88) * 3.0, smoothstep(0.62, 1.0, temp));
	float burn = smoothstep(0.05, 0.35, temp);
	float cover = mask * mix(p1.y * (1.0 - gone * 0.8), 0.92, burn);
	ALBEDO = mix(smoke, fire * fx.w, burn) * cover * fx.z;
	ALPHA = cover * fx.z;
}
