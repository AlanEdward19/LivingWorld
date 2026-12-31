shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_always, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: estrela: granulação, manchas, escurecimento da borda, coroa em jatos, proeminências e erupção (tempestade solar do motor).
#include "body.gdshaderinc"

uniform vec3 tint = vec3(1.0, 0.86, 0.66); // cor pela temperatura
uniform float boil = 1.0; // tamanho dos grânulos (gigante = poucos e grandes)
uniform float spots = 0.5;
uniform float flare = 0.0; // 0..1: erupção em curso
uniform vec3 flare_dir = vec3(1.0, 0.0, 0.0);
uniform float power = 1.0; // brilho visto de longe
uniform float pulse = 0.0; // estrela de nêutrons: feixes (voltas por segundo do desenho)
uniform float crown = 1.0; // tamanho da coroa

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
	float edge = pixel * (1.0 + cam_alt);
	float cover = clamp((1.0 - miss) / max(edge, 1e-6) + 0.5, 0.0, 1.0) * (on ? 1.0 : 0.0);
	float size_px = 1.0 / max(edge, 1e-6); // raio na tela
	vec3 color = vec3(0.0);
	vec3 ro = cam_dir * (1.0 + cam_alt);
	vec3 rich = pow(tint, vec3(1.25)); // a cor da temperatura, mais saturada: na tela o branco puro não conta nada
	vec3 hot = mix(rich, vec3(1.0, 0.95, 0.85), 0.32) * 1.35;
	vec3 deep = rich * vec3(1.0, 0.50, 0.16);
	if (on) {
		vec3 n = normalize(ro + rd * g.x);
		float facing = max(dot(n, -rd), 0.0);
		float foot = edge / max(facing, 0.15);
		float t = clock * 0.05;
		vec4 flow = noise4(n * 3.0 * boil + vec3(0.0, t * 0.4, body_seed));
		vec3 p = n * 22.0 * boil + flow.yzw * 0.07;
		float cells = abs(noise1(p + vec3(t))) * 0.9 + abs(noise1(p * 2.3 - vec3(t * 1.3))) * 0.55;
		float fine = foot < 0.012 ? abs(noise1(p * 5.7 + t * 2.0)) * 0.7 : 0.25;
		float gran = clamp(cells + fine * 0.55, 0.0, 1.6);
		float active = smoothstep(0.10, 0.48, noise1(n * vec3(2.2, 4.4, 2.2) + body_seed + 4.0)) * smoothstep(0.75, 0.35, abs(n.y));
		float spot = smoothstep(0.30, 0.52, noise1(n * 7.0 + body_seed)) * active * spots;
		float net = pow(1.0 - min(abs(noise1(p * 0.8 + flow.x)) * 3.0, 1.0), 3.0) * active; // filamentos claros em volta das manchas
		float limb = 0.30 + 0.70 * pow(facing, 0.55);
		vec3 base = mix(deep, rich, clamp(limb * 0.80 + gran * 0.25 - 0.10, 0.0, 1.0));
		base = mix(base, hot, clamp(gran - 0.55, 0.0, 1.0) * 0.7 + net * 0.6);
		base *= (0.95 + gran * 0.75) * limb * (1.0 - spot * 0.80) + net * 0.45;
		float f = max(dot(n, flare_dir), 0.0);
		base += hot * flare * (pow(f, 90.0) * 5.0 + pow(f, 14.0) * 0.7 * abs(noise1(n * 30.0 + t * 3.0)));
		float afar = smoothstep(70.0, 12.0, size_px); // pequena na tela, é luz e não bolinha pintada
		base = mix(base, hot * (1.05 + 0.55 * facing), afar * 0.75);
		color = base * cover;
	}
	// coroa: tudo no plano da tela, em função do ângulo e da distância à borda
	float h = max(miss - 1.0, 0.0);
	if (dot(cam_dir, rd) < 0.0) {
		vec3 c = normalize(ro + rd * (-dot(ro, rd)));
		float t = clock * 0.03;
		float stream = 0.55 + 0.75 * max(0.0, noise1(c * 2.6 + vec3(t * 0.4, body_seed, 0.0))) + 0.40 * noise1(c * 7.0 + vec3(0.0, t, h * 0.6)) + 0.18 * noise1(c * 19.0 + vec3(t, h, 0.0));
		stream = mix(1.0, max(stream, 0.05), smoothstep(5.0, 30.0, size_px)); // de longe a coroa é um halo liso
		float near_glow = exp(-h * 7.0) * 0.62;
		float wide = 0.17 / (1.0 + h * h * 9.0) * exp(-h * 0.55 / crown);
		float fade = smoothstep(extent - 1.0, (extent - 1.0) * 0.35, h);
		float out_side = on ? 1.0 - cover : 1.0;
		wide *= 1.0 + 2.6 * (1.0 - smoothstep(12.0, 70.0, size_px)); // de longe, o clarão é o que diz que é uma estrela
		vec3 glow = (mix(rich, hot, exp(-h * 9.0)) * near_glow + rich * wide * 1.1) * stream * out_side;
		// proeminências: arcos de plasma na borda
		float arc = 0.0;
		for (int i = 0; i < 5; i++) {
			vec3 seat = normalize(hash33(vec3(float(i) * 3.7, body_seed, 1.0)) * 2.0 - 1.0);
			vec3 off = c - normalize(seat - rd * dot(seat, rd) + 1e-4);
			float s = length(off);
			float w = 0.10 + 0.08 * hash11(float(i) + body_seed);
			float loop_h = w * 0.85 * sqrt(max(1.0 - s * s / (w * w), 0.0));
			float vis = smoothstep(0.55, 0.15, abs(dot(seat, rd)));
			float strand = noise1(vec3(s * 40.0, h * 40.0, t * 4.0 + float(i))) * 0.012;
			arc += exp(-pow((h - loop_h + strand) / 0.012, 2.0)) * step(s, w) * vis * 0.9;
			arc += exp(-pow(s / (w * 0.35), 2.0)) * exp(-h * 14.0) * vis * 0.35;
		}
		vec3 fc = normalize(flare_dir - rd * dot(flare_dir, rd) + 1e-4);
		float fs = length(c - fc);
		float bubble = 0.5 + 0.5 * noise1(vec3(c.xy * 7.0, h * 3.0 - clock * 0.25)) + 0.25 * noise1(vec3(c.yx * 19.0, h * 9.0 - clock * 0.4));
		float lobe = 0.13 + 0.34 * h / (1.0 + h * 0.5); // a bolha de massa: larga em cima, presa na mancha
		float plume = flare * (exp(-pow(fs / lobe, 2.0)) * 0.35 + exp(-pow((fs - lobe * 0.8) / (0.03 + h * 0.05), 2.0)) * 0.5) * exp(-h * 1.5) * max(bubble, 0.0);
		glow += (vec3(1.0, 0.32, 0.12) * mix(vec3(1.0), tint, 0.5) * arc * 1.5 + mix(rich, vec3(1.0, 0.30, 0.10), 0.45) * plume * 1.7) * smoothstep(8.0, 40.0, size_px) * out_side;
		color += glow * fade * power;
		if (pulse > 0.0) {
			vec3 axis = normalize(vec3(cos(clock * pulse) * 0.45, 1.0, sin(clock * pulse) * 0.45));
			vec3 ac = axis - rd * dot(axis, rd);
			float along = abs(dot(c, normalize(ac)));
			float beam = exp(-pow(acos(clamp(along, 0.0, 1.0)) / 0.055, 2.0)) * length(ac);
			color += vec3(0.55, 0.72, 1.0) * beam * exp(-h * 0.28) * fade * 1.6;
		}
	}
	color += dither(FRAGCOORD.xy) * 0.0025 * smoothstep(0.0, 0.02, color.r + color.b);
	ALBEDO = max(color, vec3(0.0)) * presence;
	ALPHA = cover * presence;
	DEPTH = on && cover > 0.5 ? clip_depth(rv, g.x, PROJECTION_MATRIX) : 0.0;
}
