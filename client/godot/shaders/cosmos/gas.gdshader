shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_always, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: gigante gasoso ou de gelo: faixas que correm em sentidos opostos, turbulência nas bordas, ovais, anéis e a sombra deles.
#include "body.gdshaderinc"

uniform vec3 color_a = vec3(0.78, 0.66, 0.50); // zonas claras
uniform vec3 color_b = vec3(0.42, 0.25, 0.14); // cinturões
uniform vec3 color_c = vec3(0.60, 0.22, 0.10); // a grande mancha
uniform float bands = 9.0;
uniform float turbulence = 1.0;
uniform float contrast = 1.0;
uniform float flat_poles = 0.0; // achatamento só na sombra das faixas

void vertex() {
	vec4 clip;
	vec3 ray;
	body_vertex(VERTEX.xy, VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX, NODE_POSITION_WORLD, clip, ray);
	POSITION = clip;
	v_ray = ray;
}

vec3 spin(vec3 n, float a) {
	float c = cos(a);
	float s = sin(a);
	return vec3(n.x * c + n.z * s, n.y, -n.x * s + n.z * c);
}

float jet(float y) { // velocidade da faixa
	return sin(y * bands * 1.55 + body_seed) * (1.0 - y * y) + 1.3 * exp(-y * y * 60.0);
}

vec3 deck(vec3 n, float foot, out float relief) {
	float y = n.y;
	// duas fases cruzadas: a corrente estica o desenho sem rasgá-lo com o tempo
	float cycle = clock * 0.012;
	vec3 best = vec3(0.0);
	relief = 0.0;
	for (int i = 0; i < 2; i++) {
		float ph = fract(cycle + float(i) * 0.5);
		float w = 1.0 - abs(ph * 2.0 - 1.0);
		vec3 q = spin(n, jet(y) * (ph - 0.5) * 0.22 + float(i) * 2.1);
		vec3 s = vec3(q.x, q.y * 3.6, q.z);
		vec4 w1 = noise4(s * 2.1 + body_seed);
		vec4 w2 = noise4(s * vec3(5.0, 7.0, 5.0) + w1.yzw * 0.55 + body_seed);
		float edge = 0.35 + 0.65 * abs(cos(y * bands * 1.55 + body_seed));
		float shift = (w1.x * 0.030 + w2.x * 0.017 * edge) * turbulence;
		float yy = y + shift;
		float fine = 0.0;
		if (foot < 0.02) {
			vec3 s3 = s * vec3(11.0, 16.0, 11.0) + w2.yzw * 0.9 * turbulence;
			fine = noise1(s3) * 0.5 * smoothstep(0.02, 0.006, foot);
			fine += noise1(s3 * 2.7 + w2.x * 1.4) * 0.32 * smoothstep(0.008, 0.002, foot);
			fine += noise1(s3 * 7.1 + w2.x) * 0.22 * smoothstep(0.003, 0.0008, foot);
		}
		float band = 0.55 + 0.26 * sin(yy * bands * 2.2 + body_seed) + 0.42 * noise1(vec3(yy * bands * 1.7, body_seed, 0.3)) + 0.20 * noise1(vec3(yy * bands * 5.0, body_seed, 4.3));
		band = clamp(mix(0.5, band + fine * 0.30 * turbulence, contrast), 0.0, 1.0);
		vec3 c = mix(color_b, color_a, smoothstep(0.05, 0.95, band));
		c *= 0.92 + 0.16 * noise1(vec3(yy * 5.0, body_seed + 2.0, 0.0)) + fine * 0.12;
		c = mix(c, mix(color_a, color_b, 0.55) * vec3(0.72, 0.80, 0.92), smoothstep(0.72, 0.97, abs(y)) * 0.75);
		best += c * w;
		relief += (band + fine * 0.4) * w;
	}
	return best;
}

vec4 oval(vec3 n, float lat, float lon, float size, vec3 tint) { // rgb, a
	vec3 c = vec3(cos(lat) * cos(lon), sin(lat), -cos(lat) * sin(lon));
	vec3 e = normalize(vec3(c.z, 0.0, -c.x));
	vec3 u = cross(c, e);
	vec2 p = vec2(dot(n, e), dot(n, u) * 1.75) / size;
	float r = length(p);
	if (r > 1.5 || dot(n, c) < 0.0)
		return vec4(0.0);
	float ang = atan(p.y, p.x) + r * 5.0 - clock * 0.05;
	float swirl = 0.5 + 0.5 * sin(ang * 2.0 + r * 9.0 + noise1(vec3(p * 3.0, clock * 0.02)) * 2.0);
	vec3 col = mix(tint, tint * 1.45 + 0.05, swirl * 0.55);
	col = mix(col, color_a * 1.12, smoothstep(0.80, 1.05, r));
	return vec4(col, smoothstep(1.35, 0.92, r) * 0.92);
}

void fragment() {
	vec3 rv = normalize(v_ray);
	vec3 rd = view_to_body * rv;
	float miss;
	vec2 g = hit_shell(rd, 0.0, miss);
	bool on = g.x > 0.0;
	float edge = pixel * (1.0 + cam_alt);
	float cover = clamp((1.0 - miss) / max(edge, 1e-6) + 0.5, 0.0, 1.0);
	vec3 color = vec3(0.0);
	float alpha = 0.0;
	if (on) {
		vec3 n = normalize(cam_dir * (1.0 + cam_alt) + rd * g.x);
		float facing = max(dot(n, -rd), 0.0);
		float foot = g.x * pixel / max(facing, 0.12);
		float relief;
		vec3 albedo = deck(n, foot, relief);
		float s1 = fract(body_seed * 0.37);
		vec4 big = oval(n, -0.38, s1 * 6.28, 0.21, color_c);
		albedo = mix(albedo, big.rgb, big.a * contrast);
		for (int i = 0; i < 5; i++) {
			float h = hash11(body_seed + float(i) * 3.1);
			vec4 o = oval(n, -0.58 - 0.05 * h, h * 6.28 + float(i) * 1.3, 0.045 + 0.02 * h, color_a * 1.1);
			albedo = mix(albedo, o.rgb, o.a * 0.8 * contrast);
		}
		float mu = dot(n, sun_dir);
		float sun_vis = occlusion(n, occluder_a) * occlusion(n, occluder_b) * ring_shadow(n);
		float lit = smoothstep(-0.05, 0.10, mu) * pow(max(mu, 0.0), 0.72);
		vec3 dusk = mix(vec3(1.25, 0.70, 0.42), vec3(1.0), smoothstep(0.0, 0.32, mu));
		float limb = mix(0.42, 1.0, pow(facing, 0.42));
		color = albedo * (sun_color * dusk * lit * limb * sun_vis * 1.75 + vec3(0.30, 0.42, 0.80) * 0.010);
		// raios no lado da noite
		vec2 in_cell;
		vec3 cell = cube_cell(n, 9.0, in_cell);
		float beat = floor(clock * 0.6 + hash33(cell).y * 5.0);
		vec3 h = hash33(cell + beat);
		float d = length(n - cube_dir(cell, 9.0, 0.35 + 0.3 * h.xy));
		d *= 1.0 + 0.5 * noise1(n * 40.0 + beat); // o clarão dentro da nuvem, não um círculo
		color += vec3(0.6, 0.7, 1.0) * step(0.90, h.z) * exp(-d * d * 2600.0) * exp(-fract(clock * 0.6 + hash33(cell).y * 5.0) * 9.0) * smoothstep(0.05, -0.1, mu) * 0.8;
		color *= cover;
		alpha = cover;
	}
	// névoa da borda
	float h = max(miss - 1.0, 0.0);
	vec3 up = normalize(cam_dir * (1.0 + cam_alt) + rd * max(-dot(cam_dir, rd) * (1.0 + cam_alt), 0.0));
	float haze = on ? 0.0 : exp(-h / 0.006) * min(1.0, 0.012 / max(edge, 1e-6)) * smoothstep(-0.2, 0.3, dot(up, sun_dir)) * step(dot(cam_dir, rd), 0.0);
	color += mix(color_a, vec3(0.6, 0.75, 1.0), 0.25) * haze * 0.30 * sun_color;
	alpha += (1.0 - alpha) * haze * 0.3;
	float t_ring;
	vec4 ring = shade_ring(rd, on ? g.x : 1e9, t_ring);
	color = color * (1.0 - ring.a) + ring.rgb;
	alpha = alpha + (1.0 - alpha) * ring.a;
	ALBEDO = max(color + dither(FRAGCOORD.xy) * 0.002 * alpha, vec3(0.0)) * presence;
	ALPHA = clamp(alpha, 0.0, 1.0) * presence;
	DEPTH = on && cover > 0.5 ? clip_depth(rv, g.x, PROJECTION_MATRIX) : 0.0;
}
