shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_always, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: buraco negro: o raio de luz é curvado passo a passo (Schwarzschild), então o disco de trás aparece por cima do horizonte e o
// céu se dobra em arcos. Unidade = raio do horizonte.
#include "body.gdshaderinc"
#include "sky.gdshaderinc"

uniform mat3 body_to_sky = mat3(1.0);
uniform float disk_in = 3.0;
uniform float disk_out = 11.0;
uniform float disk = 1.0;
uniform vec3 disk_tint = vec3(1.0, 0.62, 0.30);
uniform float sky_gain = 1.0;
uniform float star_gain = 1.0;
uniform int steps = 96;

void vertex() {
	vec4 clip;
	vec3 ray;
	body_vertex(VERTEX.xy, VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX, NODE_POSITION_WORLD, clip, ray);
	POSITION = clip;
	v_ray = ray;
}

vec4 disk_at(vec3 p, vec3 dir) {
	float r = length(p.xz);
	if (r < disk_in || r > disk_out)
		return vec4(0.0);
	float x = (r - disk_in) / (disk_out - disk_in);
	float ang = atan(p.z, p.x);
	float omega = 1.9 * pow(r, -1.5);
	// duas fases para o cisalhamento não enrolar o desenho até virar linha
	float dens = 0.0;
	for (int i = 0; i < 2; i++) {
		float ph = fract(clock * 0.03 + float(i) * 0.5);
		float w = 1.0 - abs(ph * 2.0 - 1.0);
		float a = ang + omega * (ph - 0.5) * 34.0 + omega * clock * 0.0;
		vec3 q = vec3(cos(a) * 2.2, sin(a) * 2.2, r * 0.9);
		float n = noise1(q + float(i) * 7.0) * 0.5 + noise1(q * vec3(2.1, 2.1, 4.0) + 3.0) * 0.35 + noise1(q * vec3(4.3, 4.3, 11.0)) * 0.28;
		dens += (0.62 + n * 0.95) * w;
	}
	dens = max(dens, 0.0) * smoothstep(0.0, 0.05, x) * pow(1.0 - x, 1.35);
	vec3 v = normalize(vec3(-p.z, 0.0, p.x)) * min(sqrt(0.5 / r) * 1.25, 0.58);
	float beta = dot(v, -dir);
	float doppler = sqrt(1.0 - dot(v, v)) / (1.0 - beta) * sqrt(max(1.0 - 1.0 / r, 0.02));
	float heat = pow(disk_in / r, 0.75) * doppler;
	vec3 col = mix(disk_tint * vec3(0.95, 0.42, 0.18), disk_tint, smoothstep(0.25, 0.65, heat));
	col = mix(col, vec3(1.0, 0.93, 0.84), smoothstep(0.60, 1.05, heat));
	col = mix(col, vec3(0.80, 0.90, 1.15), smoothstep(1.05, 1.6, heat));
	float boost = pow(doppler, 2.2);
	return vec4(col * dens * boost * (0.35 + 2.0 * pow(disk_in / r, 1.6)), clamp(dens * 1.15, 0.0, 0.96)) * disk;
}

void fragment() {
	vec3 rd = view_to_body * normalize(v_ray);
	vec3 ro = cam_dir * (1.0 + cam_alt);
	float along = -dot(ro, rd);
	vec3 closest = ro + rd * along;
	float impact = length(closest);
	if (along < 0.0 || impact > extent)
		discard;
	// começa na borda da caixa: longe disso a luz é reta
	float reach = sqrt(max(extent * extent * 1.02 - impact * impact, 0.0));
	vec3 p = ro + rd * max(along - reach, 0.0);
	vec3 v = rd;
	vec3 color = vec3(0.0);
	float left = 1.0;
	vec3 hv = cross(p, v);
	float h2 = dot(hv, hv);
	bool swallowed = false;
	float glow = 0.0;
	float stride = 96.0 / float(steps);
	for (int i = 0; i < steps; i++) {
		float r2 = dot(p, p);
		float r = sqrt(r2);
		if (r < 1.0) {
			swallowed = true;
			break;
		}
		if (r > extent * 1.03 && dot(p, v) > 0.0)
			break;
		float dt = clamp((r - 0.92) * 0.16 * stride, 0.022 * stride, 1.1 * stride);
		vec3 acc = -1.5 * h2 * p / (r2 * r2 * r);
		v += acc * dt;
		vec3 next = p + v * dt;
		if (p.y * next.y < 0.0) {
			float k = p.y / (p.y - next.y);
			vec4 d = disk_at(mix(p, next, k), normalize(v));
			color += d.rgb * left;
			left *= 1.0 - d.a;
			if (left < 0.02)
				break;
		}
		glow += exp(-abs(p.y) * 2.6) * smoothstep(disk_out, disk_in, length(p.xz)) * dt * 0.012;
		p = next;
	}
	float edge = smoothstep(extent, extent * 0.62, impact);
	vec3 bent = normalize(v);
	if (!swallowed) {
		vec3 d = body_to_sky * bent;
		float squash = length(fwidth(d)); // junto à sombra o céu inteiro cabe em poucos pixels: ali vira luz lisa, não pontos picados
		color += (sky_color(d, 0.0) * sky_gain + sky_stars(d, 1.0, clamp(squash * 0.7, pixel, 0.006)) * star_gain * (1.0 - smoothstep(0.008, 0.028, squash)) * smoothstep(0.80, 0.99, left)) * left * edge; // o disco esconde os pontos do céu atrás dele
	}
	color += disk_tint * glow * disk * left;
	// anel de fótons: a luz que deu a volta
	float ring = exp(-pow((impact - 2.63) / 0.055, 2.0)) * (swallowed ? 0.35 : 1.0);
	color += mix(disk_tint, vec3(1.0), 0.6) * ring * 0.85 * left * smoothstep(0.6, 1.0, left) * (0.35 + 0.65 * disk);
	float a = swallowed ? 1.0 : max(1.0 - left, edge);
	ALBEDO = max(color, vec3(0.0)) * presence;
	ALPHA = a * presence;
	DEPTH = impact < 2.6 ? clip_depth(normalize(v_ray), max(along, 0.0), PROJECTION_MATRIX) : 0.0;
}
