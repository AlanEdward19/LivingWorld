// #689: o que todo corpo desenhado por raio tem em comum. O corpo é um quadrado (ou a tela inteira, de perto) e a esfera é resolvida
// por pixel: borda perfeita em qualquer tamanho, um desenho por corpo. Unidade = raio do corpo; a câmera chega como direção + altura
// (`cam_alt`, calculada em precisão dupla), porque 1 + 0,00003 perderia a altura em 32 bits.
#include "noise.gdshaderinc"

uniform vec3 cam_dir = vec3(0.0, 0.0, 1.0); // do centro do corpo à câmera (referencial do corpo, unitário)
uniform float cam_alt = 3.0; // altura da câmera sobre a superfície (raios)
uniform mat3 view_to_body = mat3(1.0);
uniform vec3 sun_dir = vec3(1.0, 0.0, 0.0); // referencial do corpo
uniform vec3 sun_color = vec3(1.0);
uniform float r_units = 1.0; // raio em unidades da cena
uniform float extent = 1.1; // até onde o corpo desenha (raios): ar, anéis, cauda
uniform bool full = false; // câmera colada: a tela inteira
uniform float pixel = 0.001; // rad por pixel
uniform float presence = 1.0; // 0..1: a escala entra e sai
uniform float clock = 0.0; // relógio de animação (s)
uniform float body_seed = 0.0;

uniform vec3 ring_inner_outer = vec3(0.0); // x dentro, y fora (raios), z opacidade
uniform vec3 ring_color = vec3(0.8, 0.72, 0.6);

uniform vec4 occluder_a = vec4(0.0); // xyz = centro de quem faz sombra (raios do corpo), w = raio dele
uniform vec4 occluder_b = vec4(0.0);
uniform float sun_size = 0.00465; // raio aparente do sol (rad)

varying vec3 v_ray;

void body_vertex(vec2 corner, mat4 view, mat4 proj, mat4 inv_proj, vec3 origin, out vec4 clip, out vec3 ray) {
	if (full) {
		clip = vec4(corner, 0.5, 1.0);
		vec4 p = inv_proj * vec4(corner, 1.0, 1.0);
		ray = p.xyz / p.w;
	} else {
		vec3 c = (view * vec4(origin, 1.0)).xyz;
		float d = max(length(c), 0.0001);
		vec3 f = c / d;
		vec3 right = normalize(cross(f, vec3(0.0, 1.0, 0.0)));
		vec3 up = cross(right, f);
		float e = min(extent * r_units / d, 0.98);
		float s = d * e / sqrt(1.0 - e * e);
		ray = c + (right * corner.x + up * corner.y) * s;
		clip = proj * vec4(ray, 1.0);
	}
}

// Interseção com a esfera de raio 1+shell: x = entrada, y = saída (raios do corpo); y < 0 = não tocou. `miss` = distância do raio ao centro.
vec2 hit_shell(vec3 rd, float shell, out float miss) {
	float r = 1.0 + cam_alt;
	float b = dot(cam_dir, rd) * r;
	vec3 side = cross(cam_dir, rd) * r;
	miss = b > 0.0 ? r : length(side); // olhando para fora, o ponto mais perto do centro é a própria câmera
	float disc = cam_alt < 1.0 ? b * b - (cam_alt - shell) * (2.0 + cam_alt + shell) : (1.0 + shell) * (1.0 + shell) - dot(side, side);
	if (disc <= 0.0)
		return vec2(-1.0);
	float s = sqrt(disc);
	float t1 = -b + s;
	float c = (cam_alt - shell) * (2.0 + cam_alt + shell);
	float t0 = -b > 0.0 ? c / (-b + s) : -b - s;
	return vec2(t0, t1);
}

// quanto do sol sobra em `p` com a esfera `o` na frente (penumbra pelo tamanho aparente do sol)
float occlusion(vec3 p, vec4 o) {
	if (o.w <= 0.0)
		return 1.0;
	vec3 to = o.xyz - p;
	float d = length(to);
	if (dot(to, sun_dir) <= 0.0)
		return 1.0;
	float apart = asin(clamp(length(cross(to / d, sun_dir)), 0.0, 1.0));
	float size = asin(clamp(o.w / d, 0.0, 1.0));
	float cover = min(1.0, (size * size) / (sun_size * sun_size));
	return 1.0 - cover * (1.0 - smoothstep(abs(size - sun_size), size + sun_size, apart));
}

// `w` = largura de um pixel ali (raios): o que é mais fino que ele vira média em vez de serrilha
float ring_density(float r, float w) {
	if (ring_inner_outer.z <= 0.0 || r < ring_inner_outer.x || r > ring_inner_outer.y)
		return 0.0;
	float x = (r - ring_inner_outer.x) / (ring_inner_outer.y - ring_inner_outer.x);
	float f = w / (ring_inner_outer.y - ring_inner_outer.x);
	vec3 keep = 1.0 - smoothstep(vec3(0.25), vec3(0.75), f * vec3(17.0, 63.0, 190.0));
	float d = 0.55 + 0.45 * keep.x * noise1(vec3(x * 17.0, body_seed, 0.5)) + 0.35 * keep.y * noise1(vec3(x * 63.0, body_seed + 3.0, 1.5)) + 0.18 * keep.z * noise1(vec3(x * 190.0, body_seed, 6.5));
	d *= smoothstep(0.0, max(0.05, f), x) * smoothstep(1.0, 1.0 - max(0.035, f), x);
	d *= 1.0 - 0.93 * min(1.0, 0.0185 / max(f, 1e-5)) * smoothstep(0.0185 + max(0.0065, f * 0.5), 0.0185 - 0.0065, abs(x - 0.66)); // a divisão larga
	d *= mix(0.30, 1.0, smoothstep(0.16, 0.30, x)); // o anel de dentro é ralo
	return clamp(d, 0.0, 1.0) * ring_inner_outer.z;
}

// luz do sol que passa pelos anéis até o ponto p da superfície
float ring_shadow(vec3 p) {
	if (ring_inner_outer.z <= 0.0 || abs(sun_dir.y) < 0.0005)
		return 1.0;
	float t = -p.y / sun_dir.y;
	if (t <= 0.0)
		return 1.0;
	return 1.0 - 0.8 * ring_density(length((p + sun_dir * t).xz), pixel * cam_alt * 2.0);
}

// anel visto pela câmera: rgb já multiplicado, a = opacidade; `t` = distância
vec4 shade_ring(vec3 rd, float limit, out float t) {
	t = -1.0;
	if (ring_inner_outer.z <= 0.0 || abs(rd.y) < 0.00001)
		return vec4(0.0);
	vec3 ro = cam_dir * (1.0 + cam_alt);
	t = -ro.y / rd.y;
	if (t <= 0.0 || t > limit)
		return vec4(0.0);
	vec3 p = ro + rd * t;
	float r = length(p.xz);
	float d = ring_density(r, t * pixel * mix(1.0, 1.0 / max(abs(rd.y), 0.02), abs(dot(p.xz, rd.xz)) / max(r * length(rd.xz), 1e-5)));
	if (d <= 0.0)
		return vec4(0.0);
	// sombra do planeta no anel
	float along = dot(p, sun_dir);
	float shade = along < 0.0 ? smoothstep(0.985, 1.02, length(p - sun_dir * along)) : 1.0;
	bool lit_side = sign(ro.y) == sign(sun_dir.y);
	float through = lit_side ? 1.0 : 0.38;
	float forward = pow(max(dot(rd, sun_dir), 0.0), 12.0) * 1.6; // poeira do anel brilha contra a luz
	float x = (r - ring_inner_outer.x) / (ring_inner_outer.y - ring_inner_outer.x);
	vec3 tint = ring_color * (0.82 + 0.25 * noise1(vec3(x * 9.0, body_seed + 7.0, 2.0)));
	float a = d * clamp(0.35 + 0.65 * (abs(rd.y) + 0.25), 0.0, 1.0);
	return vec4(tint * sun_color * (0.03 + shade * (1.45 * through + forward)) * a, a);
}

float chapman_up(float x, float mu) {
	float c = sqrt(1.5707963 * x);
	return c / ((c - 1.0) * mu + 1.0);
}

// massa de ar até o espaço, em alturas de escala; x = raio / altura de escala
float air_mass(float x, float mu) {
	if (mu >= 0.0)
		return chapman_up(x, mu);
	float s = sqrt(max(1.0 - mu * mu, 0.0));
	return min(2.0 * chapman_up(x * s, 0.0) * exp(min(x - x * s, 40.0)) - chapman_up(x, -mu), 60000.0);
}

float clip_depth(vec3 rd_view, float t, mat4 proj) {
	vec4 c = proj * vec4(rd_view * t * r_units, 1.0);
	return clamp(c.z / c.w, 0.0, 1.0);
}
