shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_always, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: corpo rochoso ou de gelo sem superfície do servidor: crateras, mares escuros, calotas; com ar fino, um véu na borda.
#include "body.gdshaderinc"

uniform vec3 color_a = vec3(0.32, 0.29, 0.26);
uniform vec3 color_b = vec3(0.16, 0.145, 0.135);
uniform vec3 air_color = vec3(0.3, 0.5, 1.0);
uniform float air = 0.0;
uniform float craters = 1.0;
uniform float caps = 0.0; // calota de gelo: 0..1
uniform float cracks = 0.0; // gelo rachado
uniform float lumpy = 0.0; // asteroide: a silhueta deixa de ser esfera
uniform float veil = 0.0; // nuvem inteira (mundo-estufa)

const float AIR_TOP = 0.05;
const float SCALE_H = 0.0085;

// camadas de crateras em grade 3D: x = altura, yzw = inclinação
vec4 crater_layer(vec3 p, float seed) {
	vec3 cell = floor(p);
	vec3 f = p - cell;
	vec4 sum = vec4(0.0);
	for (int x = -1; x <= 1; x++)
	for (int y = -1; y <= 1; y++)
	for (int z = -1; z <= 1; z++) {
		vec3 g = vec3(float(x), float(y), float(z));
		vec3 h = hash33(cell + g + seed);
		vec3 d = f - g - h;
		float size = 0.16 + 0.50 * h.x * h.x * h.y;
		float r = length(d) / size;
		if (r > 1.6)
			continue;
		r *= 1.0 + 0.16 * noise1(d / max(length(d), 1e-4) * 1.7 + h * 9.0); // borda que não é de compasso
		float age = mix(0.22, 1.0, pow(fract(h.x * 7.3 + h.y * 3.1), 1.6)); // as velhas quase sumiram
		// fundo chato, parede íngreme, crista e um manto que desce devagar por fora
		float wall = smoothstep(0.42, 0.80, r);
		float out_side = smoothstep(0.93, 1.07, r);
		float bowl = -(1.0 - smoothstep(0.45, 1.0, r)) * 0.8 * age;
		float rim = exp(-abs(r - 1.0) * 4.0) * 0.26 * age;
		float slope = mix(2.1 * wall, -1.15 * exp(-(r - 1.0) * 3.6), out_side) * age;
		float keep = smoothstep(1.6, 1.25, r);
		sum.x += (bowl + rim) * size * keep;
		sum.yzw += d / max(length(d), 1e-4) * slope * keep;
	}
	return sum;
}

vec3 rough(vec3 s, float freq, mat3 turn) { // inclinação de uma oitava, lida girada e devolvida aos eixos do corpo
	return noise4(turn * s * freq + body_seed).yzw * turn;
}

float lump(vec3 n) {
	return lumpy * (noise1(n * 1.25 + body_seed) * 0.42 + noise1(n * 3.1 + body_seed) * 0.14);
}

void vertex() {
	vec4 clip;
	vec3 ray;
	body_vertex(VERTEX.xy, VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX, NODE_POSITION_WORLD, clip, ray);
	POSITION = clip;
	v_ray = ray;
}

void fragment() {
	vec3 rv = normalize(v_ray);
	vec3 rd = view_to_body * rv;
	float miss;
	vec2 g = hit_shell(rd, 0.0, miss);
	bool on = g.x > 0.0;
	float t = g.x;
	float edge = pixel * (1.0 + cam_alt);
	float cover = clamp((1.0 - miss) / max(edge, 1e-6) + 0.5, 0.0, 1.0);
	vec3 ro = cam_dir * (1.0 + cam_alt);
	if (lumpy > 0.0) { // marcha até a superfície deformada
		vec2 outer = hit_shell(rd, 0.45, miss);
		on = false;
		cover = 0.0;
		if (outer.y > 0.0) {
			t = max(outer.x, 0.0);
			for (int i = 0; i < 40; i++) {
				vec3 p = ro + rd * t;
				float r = length(p);
				float d = r - 0.86 - lump(p / r);
				if (d < 0.0015) {
					on = true;
					cover = 1.0;
					break;
				}
				t += d * 0.62;
				if (t > outer.y)
					break;
			}
		}
	}
	vec3 color = vec3(0.0);
	float alpha = 0.0;
	if (on) {
		vec3 p = ro + rd * t;
		vec3 n = normalize(p);
		vec3 base_n = n;
		if (lumpy > 0.0) {
			float e = 0.02;
			float l0 = lump(n);
			vec3 a = normalize(cross(n, vec3(0.31, 0.9, 0.2)));
			vec3 b = cross(n, a);
			base_n = normalize(n - a * (lump(normalize(n + a * e)) - l0) / e - b * (lump(normalize(n + b * e)) - l0) / e);
		}
		float foot = t * pixel / max(dot(base_n, -rd), 0.12);
		vec3 s = n * 1.0;
		float big = fbm3(s * 1.7 + body_seed);
		float mare = smoothstep(-0.05, 0.22, big + noise1(s * 6.0 + body_seed) * 0.10);
		vec3 albedo = mix(color_a, color_b, mare * 0.85);
		albedo *= 1.0 + 0.45 * fbm3(s * 9.0 + body_seed) + 0.25 * noise1(s * 60.0) * smoothstep(0.02, 0.003, foot);
		// cada oitava é lida em outra direção e a força varia de lugar em lugar: colinas e planícies, sem trama
		float rugged = smoothstep(-0.25, 0.30, noise1(s * 2.3 + body_seed + 4.0));
		vec3 bump = rough(s, 4.3, TURN) * 0.026;
		bump += (rough(s, 9.7, TURN * TURN) * 0.018 * smoothstep(0.06, 0.012, foot) + rough(s, 21.0, TURN) * 0.018 * smoothstep(0.03, 0.006, foot)
			+ rough(s, 47.0, TURN * TURN) * 0.020 * smoothstep(0.014, 0.003, foot) + rough(s, 103.0, TURN) * 0.026 * smoothstep(0.006, 0.0015, foot)
			+ rough(s, 410.0, TURN * TURN) * 0.045 * smoothstep(0.002, 0.0005, foot)) * mix(0.25, 1.15, rugged);
		if (craters > 0.0) {
			float freq = 2.6;
			for (int i = 0; i < 4; i++) {
				float w = smoothstep(0.55 / freq * 0.12, 0.55 / freq * 0.04, foot) * craters;
				if (w > 0.0) {
					vec4 c = crater_layer(n * freq, body_seed + float(i) * 7.0);
					bump += c.yzw * w * (0.34 - 0.04 * float(i)) * (1.0 - mare * 0.55);
					albedo *= 1.0 + c.x * 0.55 * w;
				}
				freq *= 2.35;
			}
		}
		if (cracks > 0.0) {
			float line = abs(noise1(s * 4.0 + body_seed)) + abs(noise1(s * 9.0 - body_seed)) * 0.4;
			albedo = mix(albedo, color_b * 0.8, cracks * smoothstep(0.10, 0.015, line) * 0.8);
		}
		float lat = abs(n.y) + noise1(s * 7.0) * 0.05;
		albedo = mix(albedo, vec3(0.82, 0.85, 0.90), caps * smoothstep(0.86, 0.91, lat));
		vec3 nn = normalize(base_n - (bump - base_n * dot(bump, base_n)));
		float mu = dot(base_n, sun_dir);
		if (veil > 0.0) { // manto de nuvens: faixas em V
			vec3 w = vec3(n.x, n.y * 2.6 + 0.6 * abs(n.y), n.z) * 2.1;
			float streak = fbm3(w + noise4(w * 0.7 + clock * 0.002).yzw * 0.5);
			albedo = mix(albedo, mix(color_a, color_b, 0.5 + streak * 1.4), veil);
			nn = normalize(mix(nn, base_n, veil));
		}
		float sun_vis = occlusion(n, occluder_a) * occlusion(n, occluder_b) * ring_shadow(n);
		float lit = max(dot(nn, sun_dir), 0.0) * smoothstep(-0.02, 0.05, mu);
		// regolito devolve luz para a fonte: a lua cheia é chapada
		float back = 0.75 + 0.35 * pow(max(dot(-rd, sun_dir), 0.0), 6.0);
		vec3 light = sun_color * lit * back * sun_vis * 1.9 + vec3(0.30, 0.42, 0.80) * 0.010;
		light += air_color * air * 0.05 * smoothstep(-0.2, 0.4, mu);
		color = albedo * light * cover;
		alpha = cover;
	}
	if (air > 0.0) {
		float m2;
		vec2 shell = hit_shell(rd, AIR_TOP, m2);
		if (shell.y > 0.0) {
			float a = max(shell.x, 0.0);
			float b = on ? t : shell.y;
			vec3 mid = ro + rd * mix(a, b, 0.5);
			float r = on ? 1.0 : m2;
			float h = max(r - 1.0, 0.0);
			float depth = on ? min(1.0 / max(dot(normalize(ro + rd * t), -rd), 0.06), 14.0) : 28.0 * exp(-h / SCALE_H);
			float mu = dot(normalize(on ? ro + rd * t : mid), sun_dir);
			vec3 tau = (air_color * 0.075 + 0.012) * air * depth;
			vec3 glow = (1.0 - exp(-tau)) * smoothstep(-0.18, 0.35, mu) * sun_color * 0.75;
			color = color * exp(-tau * 0.6) + glow;
			alpha += (1.0 - alpha) * clamp(dot(glow, vec3(0.6)), 0.0, 1.0);
		}
	}
	float t_ring;
	vec4 ring = shade_ring(rd, on ? t : 1e9, t_ring);
	color = color * (1.0 - ring.a) + ring.rgb;
	alpha = alpha + (1.0 - alpha) * ring.a;
	ALBEDO = max(color + dither(FRAGCOORD.xy) * 0.002 * alpha, vec3(0.0)) * presence;
	ALPHA = clamp(alpha, 0.0, 1.0) * presence;
	DEPTH = on && cover > 0.5 ? clip_depth(rv, t, PROJECTION_MATRIX) : 0.0;
}
