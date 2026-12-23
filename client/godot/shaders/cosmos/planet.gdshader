shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_always, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: o planeta com superfície do servidor: relevo, biomas, mar, neve, nuvens do tempo real, tempestades, ar, luzes e aurora.
#include "body.gdshaderinc"

uniform sampler2D land_tex : repeat_enable, filter_linear_mipmap; // rgb = raiz da cor do bioma (linear), a = chuva 0..1
uniform sampler2D relief_tex : repeat_enable, filter_linear_mipmap; // r = altura sobre o mar (km), g = temperatura (°C), b/a = inclinação leste/norte
uniform vec2 surface_size = vec2(256.0, 128.0);
uniform sampler2D weather_tex : repeat_enable, filter_linear; // r = nuvem, g/b = vento leste/norte (0,5 = parado)
uniform bool has_weather = false;
uniform vec3 cam_from_anchor = vec3(0.0); // da âncora no chão à câmera (raios), em precisão dupla até aqui
uniform vec3 anchor_dir = vec3(1.0, 0.0, 0.0);
uniform vec3 anchor_east = vec3(0.0, 0.0, -1.0);
uniform vec3 anchor_south = vec3(0.0, -1.0, 0.0);
uniform float close_up = 0.0; // 1 = no chão do mapa: luz do mapa e sem ar na frente; 0 = espaço
uniform vec3 map_light = vec3(1.0); // a luz que o chão do mapa recebe agora (linear)
uniform sampler2D map_tex : repeat_disable, filter_linear_mipmap; // sem conversão, como o terreno do jogo usa a paleta
uniform vec4 map_rect = vec4(0.0); // xy = canto (raios, leste/sul a partir da âncora), zw = tamanho; 0 = sem mapa
uniform vec3 map_ground = vec3(0.2, 0.25, 0.1); // cor média do mapa: o campo em volta dele
uniform float map_blend = 0.0;
uniform vec4 map_haze = vec4(0.0); // rgb = a névoa que cerca o mapa do jogo (linear), a = quanto dela resta nesta altura
uniform float haze_reach = 1.0; // raios além da borda em que ela toma ~63% do chão
uniform float map_fade = 0.0; // 0 = a cor exata do mapa; 1 = assentada na do terreno em volta (subindo, o mapa não brilha no meio do campo)

uniform vec3 air_color = vec3(0.10, 0.33, 1.0);
uniform float air = 1.0; // 0 = sem ar; 1 = Terra
uniform float cloud_amount = 1.0;
uniform vec3 cloud_tint = vec3(1.0);
uniform float aurora = 0.35;
uniform float aurora_at = 0.925; // seno da latitude (magnética) do anel: a tempestade solar o empurra para longe do polo
uniform vec3 aurora_color = vec3(0.12, 1.0, 0.45);
uniform vec4 storm_pos[8]; // xyz = centro, w = raio (raios do corpo)
uniform vec4 storm_info[8]; // x = intensidade, y = giro, z = tipo (0 ciclone, 1 depressão, 2 tempestade tropical, 3 furacão), w = semente
uniform int storm_count = 0;
uniform vec4 impact_pos = vec4(0.0); // xyz = lugar, w = segundos desde o choque (<0 = nenhum)
uniform float impact_size = 0.0;
uniform float impact_crater = 1.0; // 1 = abriu cratera; 0 = explodiu no ar
uniform float meteors = 0.0; // chuva de meteoros 0..1
uniform vec3 meteor_from = vec3(0.0); // de onde vêm (referencial do corpo); 0 = não dito
uniform int octaves = 8; // detalhe: relevo, passos da luz no ar e finura da sombra das nuvens
uniform int air_steps = 9;
uniform float soft_foot = 0.0012;

const float SCALE_H = 0.0085; // altura de escala do ar, exagerada ~6x para se ver do espaço
const float AIR_TOP = 0.062;
const float CLOUD_H = 0.0055;

vec4 cubic(float v) {
	vec4 n = vec4(1.0, 2.0, 3.0, 4.0) - v;
	vec4 s = n * n * n;
	float x = s.x;
	float y = s.y - 4.0 * s.x;
	float z = s.z - 4.0 * s.y + 6.0 * s.x;
	return vec4(x, y, z, 6.0 - x - y - z) / 6.0;
}

vec4 smooth_tex(sampler2D tex, vec2 uv, vec2 size, float lod) { // B-spline em 4 leituras: a grade grossa não aparece como losango
	if (lod > 0.5)
		return textureLod(tex, uv, lod);
	vec2 p = uv * size - 0.5;
	vec2 f = fract(p);
	p -= f;
	vec4 xc = cubic(f.x);
	vec4 yc = cubic(f.y);
	vec4 c = p.xxyy + vec2(-0.5, 1.5).xyxy;
	vec4 s = vec4(xc.xz + xc.yw, yc.xz + yc.yw);
	vec4 o = (c + vec4(xc.yw, yc.yw) / s) / size.xxyy;
	float sx = s.x / (s.x + s.y);
	float sy = s.z / (s.z + s.w);
	return mix(mix(textureLod(tex, o.yw, 0.0), textureLod(tex, o.xw, 0.0), sx), mix(textureLod(tex, o.yz, 0.0), textureLod(tex, o.xz, 0.0), sx), sy);
}

vec2 globe_uv(vec3 n) {
	return vec2(atan(-n.z, n.x) / 6.2831853 + 0.5, 0.5 - asin(clamp(n.y, -1.0, 1.0)) / 3.1415927);
}

// Relevo sem fim: soma só as oitavas que a tela enxerga (da resolução da grade à do pixel), então há detalhe em toda altura.
vec4 terrain_detail(vec3 q, float foot) {
	float finest = -log2(max(foot * 5.0, 1e-9));
	float coarse = max(3.4, finest - 6.0);
	finest -= float(8 - octaves); // menos detalhe tira o grão fino; a forma da terra é a mesma
	vec4 sum = vec4(0.0);
	for (int i = 0; i < octaves; i++) {
		float k = floor(coarse) + float(i);
		float w = smoothstep(finest + 0.6, finest - 0.9, k) * (coarse > 3.41 ? smoothstep(coarse - 0.2, coarse + 1.0, k) : 1.0);
		if (w <= 0.0)
			continue;
		float amp = pow(0.52, k - 3.4) * w;
		vec4 n = noise4(q * exp2(k) + vec3(k * 1.37 + body_seed, k * 2.11, k * 0.73));
		sum += vec4(n.x * amp, n.yzw * w * pow(0.94, k - 3.4));
	}
	return sum;
}

// cobertura de nuvem 0..1 e o quanto o topo sobe, em `n`
float cloud_field(vec3 n, float foot) {
	vec2 uv = globe_uv(n);
	float cover = 0.47 + 0.10 * cos(asin(clamp(n.y, -1.0, 1.0)) * 6.0);
	vec2 wind = vec2(0.0);
	if (has_weather) {
		vec4 w = textureLod(weather_tex, uv, 0.0);
		cover = 0.13 + 0.50 * w.r; // o motor diz a fração do céu tapada, e um terço do planeta é 1: céu tapado não é parede branca, tem falhas e véus
		wind = w.gb * 2.0 - 1.0;
	}
	vec3 east = normalize(vec3(-n.z, 0.0, n.x) + 1e-5) * -1.0;
	vec3 north = cross(n, east);
	float drift = clock * 0.0016;
	float storm = 0.0;
	float eye = 1.0;
	float calm = 0.0; // em volta de uma tempestade o céu abre: é o que deixa ver a forma dela
	vec3 p = n;
	vec4 ripple = vec4(9.0); // uma leitura de ruído para todas as tempestades, e só onde há uma
	for (int i = 0; i < storm_count; i++) {
		vec3 d = n - storm_pos[i].xyz;
		float r = dot(d, d) / (storm_pos[i].w * storm_pos[i].w);
		if (r > 6.76)
			continue;
		r = sqrt(r);
		if (ripple.x > 5.0)
			ripple = noise4(n * 26.0) * vec4(1.0, 0.33, 0.33, 0.33);
		float power = storm_info[i].x;
		vec3 axis = storm_pos[i].xyz;
		float kind = storm_info[i].z;
		float fade = smoothstep(2.6, 0.7, r);
		vec3 e = normalize(cross(vec3(0.0, 1.0, 0.0), axis));
		vec3 u = cross(axis, e);
		vec2 xy = vec2(dot(d, e), dot(d, u)) / storm_pos[i].w;
		float pull = 0.5;
		calm = max(calm, smoothstep(2.6, 1.3, r) * (kind > 0.5 ? 0.34 : 0.24) * power);
		if (kind > 1.5) { // tempestade tropical e furacão: espiral; só o furacão tem olho
			float ang = atan(xy.y, xy.x) - storm_info[i].y * clock * 0.02;
			float swirl = ang * storm_info[i].y + log(max(r, 0.03)) * 3.4;
			float arms = 0.5 + 0.5 * cos(swirl * 2.0 + ripple.x * 1.3);
			float body = smoothstep(1.05, 0.25, r) + arms * smoothstep(2.3, 0.5, r) * 0.95;
			if (kind > 2.5)
				eye *= 1.0 - 0.95 * smoothstep(0.105, 0.05, r);
			else
				body *= 0.86 + 0.5 * ripple.y;
			storm = max(storm, body * power * 1.05);
			eye *= 1.0 - 0.30 * smoothstep(0.35, 1.5, r) * smoothstep(2.4, 1.2, r) * (1.0 - arms) * power;
			pull = 1.1;
		} else if (kind > 0.5) { // depressão: um aglomerado sem forma
			storm = max(storm, smoothstep(1.3, 0.2, r + ripple.z * 0.35) * power);
		} else { // ciclone: a frente, uma vírgula de nuvem com o rasgo seco atrás dela
			float ang = atan(xy.y, xy.x) + storm_info[i].w - storm_info[i].y * clock * 0.004;
			float arm = 0.5 + 0.5 * cos(ang * storm_info[i].y + log(max(r, 0.06)) * 2.1 + ripple.x * 0.8);
			arm *= arm * arm;
			float front = arm * smoothstep(2.4, 0.8, r) * smoothstep(0.05, 0.4, r) + 0.75 * smoothstep(0.62, 0.10, r);
			storm = max(storm, front * power);
			eye *= 1.0 - 0.60 * (1.0 - arm) * smoothstep(0.25, 0.65, r) * smoothstep(2.0, 1.0, r) * power;
			pull = 0.7;
		}
		// o campo em volta é arrastado pelo giro
		float a = storm_info[i].y * fade * pull;
		p = mix(p, p * cos(a) + cross(axis, p) * sin(a) + axis * dot(axis, p) * (1.0 - cos(a)), fade);
	}
	p += east * (wind.x * 0.05) + north * (wind.y * 0.04);
	vec3 s = vec3(p.x, p.y * 1.7, p.z); // sistemas mais largos que altos
	vec4 warp = noise4(s * 2.3 + vec3(drift, body_seed, 0.0));
	vec3 w1 = s * 5.2 + warp.yzw * 0.30 + vec3(0.0, drift * 2.0, body_seed);
	float big = noise1(w1) * 0.62 + noise1(TURN * w1 * 2.1 + warp.x) * 0.30;
	vec4 mid = noise4(TURN * w1 * 4.3 + warp.wyz * 0.35);
	float fine = mid.x * 0.20;
	if (foot < 0.004)
		fine += noise1(TURN * w1 * 9.7 + mid.yzw * 0.24) * 0.15 + noise1(TURN * (TURN * w1) * 23.0 + mid.zwy * 0.30) * 0.095;
	if (foot < 0.0009)
		fine += (noise1(w1 * 71.0) * 0.05 + noise1(w1 * 173.0) * 0.03);
	float d = big + fine + (cover - calm - 0.5) * 1.75 - 0.02;
	d = max(d, storm * 0.95 + fine * 0.8 - 0.1);
	float x = max((d + 0.12) / 1.05, 0.0);
	x = x < 0.6 ? x : 0.6 + 0.4 * (1.0 - exp((0.6 - x) / 0.4)); // satura macio: a nuvem grossa ainda tem relevo
	return pow(x, 1.35) * eye * cloud_amount;
}

vec3 night_glow(vec3 n, float up) { // raios dentro das tempestades tropicais; uma frente não precisa deles
	vec3 sum = vec3(0.0);
	for (int i = 0; i < storm_count; i++) {
		float r = length(n - storm_pos[i].xyz) / storm_pos[i].w;
		if (r > 1.4 || storm_info[i].z < 0.5)
			continue;
		for (int k = 0; k < 3; k++) {
			float rate = 0.7 + float(k) * 0.43;
			float beat = floor(clock * rate + storm_info[i].w + float(k) * 3.7);
			float phase = fract(clock * rate + storm_info[i].w + float(k) * 3.7);
			vec3 at = hash33(vec3(beat, storm_info[i].w, float(k))) * 2.0 - 1.0;
			vec3 c = normalize(storm_pos[i].xyz + at * storm_pos[i].w * 0.8);
			float on = step(0.45, hash11(beat * 1.7 + float(k) + storm_info[i].w));
			float flash = exp(-phase * 16.0) + 0.6 * exp(-abs(phase - 0.13) * 40.0);
			float d = length(n - c) / (storm_pos[i].w * 0.42);
			sum += vec3(0.62, 0.74, 1.0) * on * flash * exp(-d * d * 3.0) * (0.5 + up) * storm_info[i].x;
		}
	}
	return sum * 1.6;
}

vec3 aurora_light(vec3 rd, float t_ground) {
	if (aurora <= 0.0 || air <= 0.0)
		return vec3(0.0);
	vec3 sum = vec3(0.0);
	vec3 pole = normalize(vec3(0.16, 1.0, 0.10));
	for (int i = 0; i < 4; i++) {
		float h = 0.017 + float(i) * 0.0075;
		float miss;
		vec2 t = hit_shell(rd, h, miss);
		for (int side = 0; side < 2; side++) {
			float x = side == 0 ? t.x : t.y;
			if (x <= 0.0 || (t_ground > 0.0 && x > t_ground))
				continue;
			vec3 p = cam_dir * (1.0 + cam_alt) + rd * x;
			vec3 n = normalize(p);
			float dark = smoothstep(0.10, -0.22, dot(n, sun_dir));
			float m = abs(dot(n, pole)) + 0.925 - aurora_at;
			if (dark <= 0.0 || abs(m - 0.912) > 0.075) // fora do anel ou de dia não há o que somar
				continue;
			float wob = noise1(n * 5.0 + vec3(clock * 0.020, 0.0, 0.0)) * 0.018 + noise1(n * 13.0 - vec3(0.0, clock * 0.03, 0.0)) * 0.007;
			float band = exp(-pow((m - 0.925 + wob) / 0.0105, 2.0)) + 0.45 * exp(-pow((m - 0.900 + wob * 1.6) / 0.007, 2.0));
			float rays = 0.45 + 0.75 * max(0.0, noise1(vec3(n.x, 0.0, n.z) * 34.0 + vec3(0.0, clock * 0.12, 0.0)));
			vec3 tint = mix(aurora_color, vec3(0.75, 0.10, 0.55), smoothstep(0.018, 0.040, h));
			sum += tint * band * rays * dark * (1.0 - float(i) * 0.19) / max(abs(dot(rd, n)), 0.22);
		}
	}
	return sum * aurora * 0.42;
}

// ar entre a e b: rgb = luz espalhada, devolve a extinção em `out_t`
vec3 air_light(vec3 rd, float a, float b, float strength, out vec3 out_t) {
	vec3 beta = air_color * (0.125 / SCALE_H) * strength;
	float haze = 0.010 / SCALE_H * strength;
	float mu = dot(rd, sun_dir);
	float ray_phase = 0.75 * (1.0 + mu * mu);
	float g = 0.80;
	float mie = 0.25 * (1.0 - g * g) / pow(1.0 + g * g - 2.0 * g * mu, 1.5);
	vec3 sum = vec3(0.0);
	float depth = 0.0;
	vec3 ro = cam_dir * (1.0 + cam_alt);
	float last = a;
	for (int i = 0; i < air_steps; i++) {
		float f = (float(i) + 1.0) / float(air_steps);
		float next = mix(a, b, f);
		float dt = next - last;
		vec3 p = ro + rd * (last + dt * 0.5);
		last = next;
		float r = length(p);
		float h = max(r - 1.0, 0.0);
		float rho = exp(-h / SCALE_H);
		float mu_s = dot(p, sun_dir) / r;
		float to_sun = SCALE_H * rho * air_mass(r / SCALE_H, mu_s);
		depth += rho * dt;
		vec3 att = exp(-(beta + haze) * (min(to_sun, 5.0) + depth));
		float shade = occlusion(p, occluder_a);
		sum += rho * dt * att * (beta * ray_phase + haze * mie) * shade;
	}
	out_t = exp(-(beta + haze) * depth);
	return sum * sun_color * 1.45;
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
	vec2 ground = hit_shell(rd, 0.0, miss);
	float reach = 1.0 + cam_alt;
	float edge = pixel * max(reach, 0.01);
	bool on_ground = ground.x > 0.0;
	float cover = on_ground ? clamp((1.0 - miss) / max(edge, 1e-6) + 0.5, 0.0, 1.0) : 0.0;
	vec3 color = vec3(0.0);
	float alpha = 0.0;
	float strength = air * mix(1.0, 0.0, close_up);

	if (on_ground) {
		vec3 q = cam_from_anchor + rd * ground.x;
		vec3 n = normalize(anchor_dir + q);
		float facing = max(dot(n, -rd), 0.03);
		float foot = ground.x * pixel / sqrt(facing);
		vec2 uv = globe_uv(n);
		float lod = max(0.0, log2(foot * surface_size.x / 6.2831853));
		vec4 relief = smooth_tex(relief_tex, uv, surface_size, lod);
		vec4 det = terrain_detail(q, foot);
		vec4 land = smooth_tex(land_tex, uv + det.yz * 0.0050, surface_size, lod);
		land.rgb *= land.rgb;
		vec3 east = normalize(vec3(n.z, 0.0, -n.x) * -1.0 + vec3(1e-6, 0.0, 0.0));
		vec3 north = cross(n, east);
		float here = map_blend * smoothstep(0.012, 0.002, length(q));
		float height = relief.r + det.x * (0.62 + 0.40 * min(abs(relief.r), 3.0));
		height = mix(height, max(height, 0.30), here); // o mapa é terra firme, seja qual for a grade
		float shore = max(fwidth(height), 0.02);
		float is_land = smoothstep(-shore, shore, height);
		float dry = 1.0 - land.a;
		vec3 ground_col = max(mix(vec3(dot(land.rgb, vec3(0.3, 0.6, 0.1))), land.rgb, mix(1.28, 0.72, close_up)), vec3(0.002)) * 0.74 * (1.0 + det.x * 1.1);
		ground_col = mix(ground_col, ground_col * vec3(1.18, 1.02, 0.80), clamp(dry * 0.6 - 0.2 + det.y * 0.25, 0.0, 1.0));
		ground_col = mix(ground_col, vec3(0.235, 0.205, 0.175) * (1.0 + det.x), smoothstep(1.6, 3.6, height) * 0.85); // rocha no alto
		float beach = smoothstep(0.16, 0.0, height) * is_land * (1.0 - smoothstep(4.0, -4.0, relief.g));
		ground_col = mix(ground_col, vec3(0.42, 0.36, 0.24), beach * 0.22);
		float freeze = relief.g - (height - relief.r) * 5.5 + det.x * 9.0; // a grade já traz o frio da altitude; aqui só o detalhe
		float snow = smoothstep(-2.0, -9.0, freeze) * is_land;
		ground_col = mix(ground_col, vec3(0.66, 0.72, 0.80), snow);
		float ice = smoothstep(-6.0, -13.0, relief.g + det.x * 10.0) * (1.0 - is_land);
		// mar: fundo claro na costa
		float depth_km = max(-height, 0.0);
		vec3 sea = mix(vec3(0.010, 0.075, 0.098), vec3(0.0035, 0.018, 0.060), smoothstep(0.0, 0.9, depth_km));
		sea = mix(sea, vec3(0.0030, 0.0125, 0.045), smoothstep(1.0, 5.0, depth_km));
		sea *= 0.72 + det.x * 0.25;
		sea = mix(sea, vec3(0.62, 0.72, 0.80) * (0.9 + det.x * 0.8), ice);
		vec3 albedo = mix(sea, ground_col, is_land);
		float woods = 0.0;
		float rough_amp = is_land * mix(0.75, 0.35, close_up) * (1.0 - snow * 0.35);
		// de perto, matas e clareiras: a cor da grade é a média de quilômetros, aqui ela se abre em manchas
		float near = smoothstep(0.0018, 0.00012, foot) * is_land * (1.0 - snow);
		if (near > 0.0) {
			vec4 patch_a = noise4(q * 640.0 + det.yzw * 0.10);
			float stretch = noise1(q * 71.0) * 1.1 + noise1(q * 233.0) * 0.6; // serras cobertas e campos abertos, não manchas todas iguais
			float wood = smoothstep(-0.02, 0.38, patch_a.x * 0.8 + noise1(q * 2900.0 + patch_a.yzw * 0.3) * 0.45 + stretch + (land.a - 0.5) * 0.6);
			vec3 forest = albedo * vec3(0.36, 0.50, 0.34);
			vec3 field = albedo * mix(vec3(1.10, 1.04, 0.86), vec3(0.84, 0.98, 0.80), smoothstep(-0.25, 0.25, noise1(q * 1500.0 + 3.0)));
			woods = near * wood;
			albedo = mix(albedo, mix(field, forest, wood), near);
		}
		vec3 bump = (det.yzw - n * dot(det.yzw, n)) * 0.17 * (0.45 + smoothstep(0.1, 2.5, height) * 1.1);
		bump += (east * relief.b + north * relief.a) * 0.9;
		vec3 nn = normalize(n - bump * rough_amp);

		if (map_blend > 0.0) {
			float wide = smoothstep(0.0010, 0.00004, length(q) * (1.0 + det.x * 2.0) + 0.0002 * noise1(q * 3100.0)) * map_blend;
			vec3 around = map_ground * dot(albedo, vec3(0.3, 0.6, 0.1)) / max(dot(map_ground, vec3(0.3, 0.6, 0.1)), 0.01);
			albedo = mix(albedo, mix(map_ground, around, map_fade) * mix(vec3(1.0), vec3(0.42, 0.55, 0.42), woods) * (1.0 + det.x * 0.7), wide * 0.92);
			if (map_rect.z > 0.0) {
				vec2 m = (vec2(dot(q, anchor_east), dot(q, anchor_south)) - map_rect.xy) / map_rect.zw;
				// o mapa tem um cinturão de mata em volta e acaba nele: por fora a mata segue e rareia, e a borda é rasgada, não um losango
				vec2 past = max(abs(m - 0.5) - 0.5, vec2(0.0));
				float torn = noise1(vec3(m * 5.0, 0.7)) * 0.9 + noise1(vec3(m * 17.0, 4.1)) * 0.5;
				float belt = smoothstep(0.95, 0.10, length(past) + torn * 0.45) * smoothstep(0.0, 0.05, max(past.x, past.y) + 0.02);
				albedo = mix(albedo, map_ground * vec3(0.60, 0.67, 0.58) * (0.85 + 0.6 * noise1(vec3(m * 60.0, 2.0))), belt * 0.85 * map_blend * (1.0 - 0.6 * map_fade));
				vec2 edge = 0.5 - abs(m - 0.5);
				float inside = smoothstep(0.0, 0.05 + 0.16 * map_fade, min(edge.x, edge.y) + torn * (0.05 + 0.12 * map_fade) - 0.02 - 0.06 * map_fade);
				if (inside > 0.0)
					albedo = mix(albedo, texture(map_tex, m).rgb * mix(1.0, 0.55, map_fade) * (1.0 + det.x * 0.25), inside * map_blend);
			}
		}

		float mu = dot(n, sun_dir);
		float sun_vis = occlusion(n, occluder_a) * occlusion(n, occluder_b) * ring_shadow(n);
		vec3 through = exp(-(air_color * 0.24 + 0.03) * air * min(air_mass(1.0 / SCALE_H, mu), 40.0) * 0.85);
		float lambert = max(dot(nn, sun_dir), 0.0) * smoothstep(-0.03, 0.06, mu);
		vec3 light = sun_color * through * lambert * sun_vis * 2.0;
		vec3 sky_fill = (air_color * 0.6 + 0.12) * smoothstep(-0.18, 0.45, mu) * 0.085 * (0.35 + air * 0.65);
		vec3 night = vec3(0.35, 0.50, 1.0) * mix(0.060, 0.75, smoothstep(0.30, 0.004, cam_alt)); // de perto o olho se acostuma: luar
		light += sky_fill * sun_color * mix(sun_vis, 1.0, 0.25) ;

		// sombra das nuvens
		float cloud_far = 1.0 - close_up;
		if (cloud_amount > 0.0 && cloud_far > 0.0 && mu > -0.05) {
			vec3 lifted = normalize(n + (sun_dir - n * mu) * CLOUD_H * 1.4 / max(mu, 0.22));
			light *= 1.0 - 0.62 * cloud_field(lifted, max(foot, soft_foot)) * cloud_far;
		}
		vec3 lit = albedo * light + mix(vec3(dot(albedo, vec3(0.3, 0.6, 0.1))), albedo, 0.3) * night; // à noite o olho quase não vê cor
		// brilho do sol no mar: largo pela ondulação, com o miolo intenso
		if (is_land < 0.99 && mu > -0.02) {
			vec3 wave = noise4(q * 900.0 + vec3(clock * 0.05)).yzw * 0.018 * smoothstep(0.004, 0.0002, foot);
			vec3 wn = normalize(n + wave + bump * 0.02);
			vec3 hv = normalize(sun_dir - rd);
			float nh = max(dot(wn, hv), 0.0);
			float fres = 0.025 + 0.975 * pow(1.0 - max(dot(-rd, hv), 0.0), 5.0);
			float glint = (pow(nh, 420.0) * 26.0 + pow(nh, 60.0) * 1.9 + pow(nh, 16.0) * 0.10) * fres * 4.0;
			lit += (1.0 - is_land) * (1.0 - ice) * glint * through * sun_color * sun_vis * smoothstep(-0.02, 0.12, mu) * (0.75 + 0.5 * det.x) * (1.0 - close_up);
			lit += (1.0 - is_land) * (1.0 - ice) * air_color * pow(1.0 - facing, 4.0) * 0.10 * smoothstep(-0.05, 0.4, mu);
		}
		// no chão do mapa vale a luz do mapa (o céu do jogo), não a física: a passagem não muda de cor de repente
		vec3 flat_light = albedo * map_light * (0.9 + 0.35 * dot(nn - n, sun_dir));
		lit = mix(lit, flat_light, close_up);
		if (map_haze.a > 0.0) { // a vista nasce da mesma névoa em que o mapa termina e a deixa para trás subindo
			vec2 off = max(abs(vec2(dot(q, anchor_east), dot(q, anchor_south)) - map_rect.xy - map_rect.zw * 0.5) - map_rect.zw * 0.5, vec2(0.0));
			lit = mix(lit, map_haze.rgb, map_haze.a * (1.0 - exp(-length(off) / haze_reach)));
		}
		if (impact_pos.w >= 0.0 && impact_size > 0.0) {
			float s = impact_pos.w;
			float r = length(n - impact_pos.xyz) / impact_size;
			float front = 0.4 + s * 0.9;
			float hot = exp(-s * 0.22);
			lit *= 1.0 - 0.75 * impact_crater * smoothstep(1.3, 0.3, r + noise1(n * 60.0) * 0.3) * smoothstep(0.0, 2.0, s);
			lit += vec3(4.5, 1.5, 0.35) * hot * impact_crater * smoothstep(0.9, 0.0, r + noise1(n * 80.0) * 0.4);
			lit += vec3(5.0, 4.6, 3.8) * (1.0 - impact_crater) * exp(-s * 1.3) * exp(-r * r * 1.6); // no ar: só o clarão e a onda
			lit += vec3(1.6, 1.1, 0.7) * exp(-pow((r - front) * 3.0, 2.0)) * exp(-s * 0.35) * 0.9;
		}
		color = lit * cover;
		alpha = cover;
	}

	// nuvens: uma casca com espessura fingida
	float cloud_far = 1.0 - close_up;
	if (cloud_amount > 0.0 && cloud_far > 0.001) {
		float m2;
		vec2 c = hit_shell(rd, CLOUD_H, m2);
		float tc = c.x > 0.0 ? c.x : -1.0;
		if (tc > 0.0) {
			vec3 n = normalize(anchor_dir + cam_from_anchor + rd * tc);
			float facing = max(dot(n, -rd), 0.0);
			float foot = tc * pixel / sqrt(max(facing, 0.05));
			float d = cloud_field(n, foot);
			float mu = dot(n, sun_dir);
			vec3 slant = normalize(n + (sun_dir - n * mu) * 0.010);
			float ahead = cloud_field(slant, max(foot, soft_foot + 0.0010));
			float self_shadow = clamp(1.0 - (ahead - d * 0.72) * 1.35, 0.30, 1.25);
			float sun_vis = occlusion(n, occluder_a) * occlusion(n, occluder_b) * ring_shadow(n);
			vec3 through = exp(-(air_color * 0.24 + 0.02) * air * min(air_mass(1.0 / SCALE_H, mu + 0.035), 30.0) * 0.62);
			vec3 white = cloud_tint * sun_color * through * smoothstep(-0.07, 0.40, mu) * self_shadow * 0.98 * sun_vis;
			white += cloud_tint * (air_color * 0.5 + 0.25) * smoothstep(-0.12, 0.5, mu) * 0.13 + vec3(0.30, 0.42, 0.85) * 0.026;
			if (mu < 0.25)
				white += night_glow(n, d) * smoothstep(0.02, 0.5, d) * smoothstep(0.25, -0.05, mu);
			float a = (1.0 - exp(-d * d * 4.2 - d * 0.9)) * 1.0 * cloud_far * clamp((1.0 + CLOUD_H - m2) / max(edge, 1e-6), 0.0, 1.0);
			a *= smoothstep(0.0, 0.10, facing) * 0.6 + 0.4;
			color = mix(color, white, a);
			alpha = mix(alpha, 1.0, a);
		}
	}

	// ar
	if (strength > 0.001) {
		float m3;
		vec2 shell = hit_shell(rd, AIR_TOP, m3);
		if (shell.y > 0.0) {
			float a = max(shell.x, 0.0);
			float b = on_ground ? mix(shell.y, ground.x, cover) : shell.y;
			vec3 tr;
			vec3 glow = air_light(rd, a, b, strength, tr);
			color = color * tr + glow;
			float veil = 1.0 - dot(tr, vec3(0.3333));
			alpha = alpha + (1.0 - alpha) * clamp(max(veil, dot(glow, vec3(0.4))), 0.0, 1.0);
		}
		color += aurora_light(rd, on_ground ? ground.x : -1.0) * strength;
		if (meteors > 0.0 && on_ground) { // riscos no lado da noite
			vec3 n = normalize(anchor_dir + cam_from_anchor + rd * ground.x);
			vec3 cell = floor(n * 9.0);
			float beat = floor(clock * 0.8 + hash33(cell).x * 9.0);
			vec3 h = hash33(cell + beat);
			vec3 at = normalize((cell + 0.2 + h * 0.6) / 9.0);
			vec3 dir = dot(meteor_from, meteor_from) > 0.5 ? normalize(at * dot(meteor_from, at) - meteor_from + 1e-4) : normalize(cross(at, vec3(0.3, 1.0, 0.2)));
			float open_sky = dot(meteor_from, meteor_from) > 0.5 ? smoothstep(-0.05, 0.30, dot(n, meteor_from)) : 1.0; // só cai no lado virado para o radiante
			float s = dot(n - at, dir);
			float side = length(n - at - dir * s);
			float ph = fract(clock * 0.8 + hash33(cell).x * 9.0);
			float head = ph * 0.035;
			float foot_m = ground.x * pixel;
			float line = smoothstep(max(foot_m * 1.4, 0.0002), 0.0, side) * smoothstep(head, head - 0.002, s) * smoothstep(head - 0.016, head, s);
			color += vec3(0.8, 0.95, 1.0) * line * step(h.z, meteors * 0.35) * open_sky * (1.0 - ph) * 2.2 * smoothstep(0.02, 0.3, cam_alt) * smoothstep(0.1, -0.1, dot(n, sun_dir));
		}
	}

	float t_ring;
	vec4 ring = shade_ring(rd, on_ground ? ground.x : 1e9, t_ring);
	color = color * (1.0 - ring.a) + ring.rgb;
	alpha = alpha + (1.0 - alpha) * ring.a;

	color += dither(FRAGCOORD.xy) * 0.0025 * min(alpha * 4.0, 1.0);
	ALBEDO = max(color, vec3(0.0)) * presence;
	ALPHA = clamp(alpha, 0.0, 1.0) * presence;
	DEPTH = on_ground && cover > 0.5 ? clip_depth(rv, ground.x, PROJECTION_MATRIX) : 0.0;
}
