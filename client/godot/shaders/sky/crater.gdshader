// #904: a cova onde algo caiu. O chão do jogo é um plano, e a cova desce abaixo dele: dentro da borda cada pixel segue o próprio raio até o
// fundo de uma tigela (funda, com paralaxe e com a luz do sol na parede certa), sem furar a malha. A borda é terra erguida de verdade; em volta,
// a terra jogada, mais para o lado a que ele ia. UV.x = distância do centro em raios.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, specular_disabled;
uniform sampler2D noise_tex : repeat_enable, filter_linear_mipmap;
uniform float radius = 1.0; // u
uniform float deep = 0.4; // fundo, em raios
uniform vec2 onward = vec2(0.0); // para onde ia, no chão
uniform vec2 slope = vec2(0.0); // quanto o chão sobe por unidade em x e em z: a tigela fica na encosta, não na horizontal
uniform float worn = 0.0; // 0 = agora, 1 = já quase terra lisa
uniform float heat = 0.0;
uniform float snow = 0.0;
uniform vec3 soil : source_color = vec3(0.46, 0.35, 0.24);
varying vec3 v_world;
varying vec3 v_center;

void vertex() {
	v_center = MODEL_MATRIX[3].xyz;
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	const float LIP = 0.90;
	vec2 p = (v_world.xz - v_center.xz) / radius;
	float r = length(p);
	vec2 q = p;
	vec3 normal = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
	float depth = 0.0;
	if (r < LIP) {
		bool flat_view = PROJECTION_MATRIX[3][3] > 0.5;
		vec3 v = flat_view ? -INV_VIEW_MATRIX[2].xyz : normalize(v_world - INV_VIEW_MATRIX[3].xyz);
		v.y -= dot(slope, v.xz); // o raio, visto do chão inclinado
		float h = deep * (1.0 - 0.75 * worn);
		float c = h / (LIP * LIP);
		float a = max(c * dot(v.xz, v.xz), 1e-5);
		float b = 2.0 * c * dot(p, v.xz) - v.y;
		float t = (-b + sqrt(max(b * b - 4.0 * a * (c * r * r - h), 0.0))) / (2.0 * a);
		q = p + v.xz * t;
		float inside = min(length(q) / LIP, 1.0);
		depth = 1.0 - inside * inside;
		normal = normalize(vec3(-2.0 * c * q.x - slope.x, 1.0, -2.0 * c * q.y - slope.y));
	}
	vec4 n = texture(noise_tex, q * 0.33 + v_center.xz * 0.07);
	vec4 f = texture(noise_tex, q * 1.15 + v_center.zx * 0.11);
	normal = normalize(normal + (vec3(n.r, 0.5, f.r) - 0.5) * vec3(1.5, 0.0, 1.5) + (vec3(f.g, 0.5, f.a) - 0.5) * vec3(0.7, 0.0, 0.7));
	float ray = textureLod(noise_tex, vec2(atan(p.y, p.x) / 6.28318 * 3.0, 0.31), 1.0).a;
	float along = dot(normalize(p + vec2(1e-4)), onward);
	float reach = max(1.55 + 1.5 * (ray - 0.3) + 0.9 * max(along, 0.0) - 0.35 * max(-along, 0.0), 1.12);
	float thrown = smoothstep(reach, 1.02, r + (f.r - 0.5) * 0.7) * (0.65 + 0.5 * f.a);
	vec3 col = soil * (0.62 + 0.75 * n.r) * mix(1.0, 0.50, depth);
	col = mix(col, soil * 0.30, (1.0 - worn) * smoothstep(1.25, 0.1, length(q) + (n.g - 0.5) * 0.6) * 0.7); // a terra queimada
	col = mix(col, vec3(0.86, 0.89, 0.95), snow * smoothstep(0.2, 0.8, n.r + 0.35 * worn) * worn);
	float crack = smoothstep(0.16, 0.02, f.b) * smoothstep(0.95, 0.15, length(q));
	ALBEDO = col;
	ROUGHNESS = 1.0;
	EMISSION = vec3(1.0, 0.30, 0.07) * (crack * 2.2 + depth * depth * 0.5) * heat;
	NORMAL = normalize((VIEW_MATRIX * vec4(normal, 0.0)).xyz);
	AO = mix(1.0, 0.45, depth);
	ALPHA = clamp(r < LIP + 0.2 ? 1.0 - 0.55 * worn * smoothstep(0.4, 1.0, r) : thrown * (1.0 - 0.75 * worn), 0.0, 1.0) * smoothstep(3.1, 2.4, r);
}
