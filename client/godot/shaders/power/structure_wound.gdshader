shader_type spatial;
// #692: a parede e o telhado feridos: trincas que se ramificam, fuligem e buracos, pelo quanto da estrutura o motor diz destruído (UV2.x).
// Uma camada fina por cima do prédio, sem textura; UV em células ao longo da face, para a trinca seguir de uma célula à outra.
render_mode cull_back, depth_draw_never, specular_disabled, shadows_disabled;

varying float hurt;

float hash(vec2 p) {
	p = fract(p * vec2(123.34, 345.45));
	p += dot(p, p + 34.345);
	return fract(p.x * p.y);
}

vec2 hash2(vec2 p) {
	return vec2(hash(p), hash(p + 17.31));
}

float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

float cloud(vec2 p) {
	return noise(p) * 0.55 + noise(p * 2.13 + 4.7) * 0.29 + noise(p * 4.37 + 9.1) * 0.16;
}

// Distância à junta entre os dois cacos mais perto, medida de um lado ao outro dela: trinca reta, de quina viva, e de grossura igual.
float seam(vec2 p) {
	vec2 cell = floor(p);
	vec2 f = fract(p);
	vec2 best = vec2(0.0);
	vec2 home = vec2(0.0);
	float near = 8.0;
	for (int y = -1; y <= 1; y++) {
		for (int x = -1; x <= 1; x++) {
			vec2 o = vec2(float(x), float(y));
			vec2 r = o + hash2(cell + o) - f;
			float d = dot(r, r);
			if (d < near) {
				near = d;
				best = r;
				home = o;
			}
		}
	}
	float edge = 8.0;
	for (int y = -2; y <= 2; y++) { // em volta do caco achado, não do ponto: senão a trinca salta de uma célula para a outra
		for (int x = -2; x <= 2; x++) {
			vec2 o = home + vec2(float(x), float(y));
			vec2 r = o + hash2(cell + o) - f;
			vec2 across = r - best;
			if (dot(across, across) > 0.0001) {
				edge = min(edge, dot(0.5 * (r + best), normalize(across)));
			}
		}
	}
	return edge;
}

// O tijolo (ou a telha) em que o ponto cai: a parede rompe por peças inteiras, não em mancha redonda.
vec2 brick(vec2 p) {
	vec2 g = p / vec2(0.17, 0.085);
	g.x += 0.5 * mod(floor(g.y), 2.0);
	return floor(g);
}

// O tijolo em `p` caiu?
float gone_at(vec2 p, float amount) {
	vec2 at = brick(p);
	vec2 mid = (at + 0.5) * vec2(0.17, 0.085);
	mid.x -= 0.085 * mod(at.y, 2.0);
	return step(mix(1.02, 0.625, smoothstep(0.3, 1.0, amount)), cloud(mid * 0.95) + (hash(at) - 0.5) * 0.07);
}

// Pelo rombo se vê a espessura da parede (o corte dos tijolos) e, atrás, a parede de dentro na sombra, com os esteios: o olhar desloca o fundo.
vec3 room(vec3 wall, vec2 p, float amount, vec3 n, vec3 view, vec3 px, vec3 py, vec2 ux, vec2 uy) {
	float det = ux.x * uy.y - ux.y * uy.x;
	vec3 along = (px * uy.y - py * ux.y) / (abs(det) < 1e-9 ? 1e-9 : det); // quanto o mundo anda por unidade de UV
	vec3 rise = (py * ux.x - px * uy.x) / (abs(det) < 1e-9 ? 1e-9 : det);
	vec2 lean = -vec2(dot(view, along), dot(view, rise)) / max(dot(view, n), 0.25);
	for (int i = 1; i <= 3; i++) { // a espessura: o raio bate no corte de um tijolo que ficou
		float deep = 0.035 * float(i);
		if (gone_at(p + lean * deep, amount) < 0.5) { return wall * mix(0.30, 0.17, float(i) / 3.0); }
	}
	vec2 q = p + lean * 0.42;
	float stud = smoothstep(0.055, 0.045, abs(fract(q.x / 0.62) - 0.5) * 0.62) + smoothstep(0.035, 0.025, abs(fract(q.y / 0.95) - 0.5) * 0.95);
	float light = 0.55 * gone_at(q + vec2(0.05, 0.16), amount) + 0.45 * gone_at(q + vec2(-0.04, 0.30), amount); // a luz entra pelo próprio rombo e cai
	vec3 back = wall * mix(0.13, 0.34, light) * (0.80 + 0.35 * noise(q * 9.0));
	return mix(back, back * vec3(0.62, 0.48, 0.36), clamp(stud, 0.0, 1.0) * 0.85);
}

void vertex() {
	hurt = UV2.x;
}

void fragment() {
	vec2 p = UV + UV2.y * vec2(37.0, 61.0);
	float px = length(fwidth(p));
	float where = cloud(p * 0.95);
	float reach = smoothstep(0.0, 0.20, where - mix(0.66, 0.30, hurt)); // onde a estrutura sofreu
	// trincas: poucas e longas, com lascas finas só junto do pior; quebram em zigue-zague e afinam até sumir
	vec2 bent = p + (vec2(noise(p * 9.0), noise(p * 9.0 + 31.0)) - 0.5) * 0.10;
	float wide = mix(0.003, 0.011, hurt) * reach;
	float some = smoothstep(0.34, 0.50, noise(bent * 1.1 + 7.0)); // nem toda junta abriu
	float line = (1.0 - smoothstep(wide, wide + 0.003 + px * 1.1, seam(bent * 1.15) / 1.15)) * smoothstep(0.05, 0.45, reach);
	float chip = (1.0 - smoothstep(wide * 0.5, wide * 0.5 + 0.002 + px * 1.1, seam(bent * 3.7 + 3.0) / 3.7)) * smoothstep(0.55, 1.0, reach) * some;
	float crack = max(line, chip * 0.7) * min(1.0, 0.012 / max(px, 0.001) + 0.35);
	// reboco caído (o tijolo aparece) e, no miolo dele, o rombo escuro, os dois recortados por tijolo
	vec2 at = brick(p);
	float bare_at = mix(0.86, 0.555, smoothstep(0.15, 1.0, hurt));
	float bare = step(bare_at, where + (noise(p * 13.0) - 0.5) * 0.09);
	float hole = gone_at(p, hurt);
	vec2 g = p / vec2(0.17, 0.085);
	g.x += 0.5 * mod(floor(g.y), 2.0);
	vec2 joint = min(fract(g), 1.0 - fract(g)) * vec2(0.17, 0.085);
	float mortar = 1.0 - smoothstep(0.004, 0.006 + px, min(joint.x, joint.y));
	vec3 clay = COLOR.rgb * mix(vec3(0.34, 0.27, 0.22), vec3(0.58, 0.47, 0.38), hash(at + 3.0)) * (0.75 + 0.4 * noise(p * 23.0));
	vec3 inside = mix(clay, COLOR.rgb * 0.24, mortar);
	float soot = smoothstep(0.0, 0.40, where - mix(0.62, 0.34, hurt)) * mix(0.10, 0.42, hurt) * (0.55 + 0.45 * cloud(p * 3.0));
	vec3 tone = vec3(0.05, 0.042, 0.036);
	float cover = max(crack * 0.92, soot);
	tone = mix(tone, inside * (1.0 - soot * 0.8), bare);
	cover = mix(cover, 1.0, bare);
	tone = mix(tone, tone * 0.25, bare * crack);
	vec3 dx = dFdx(VERTEX);
	vec3 dy = dFdy(VERTEX);
	vec2 ux = dFdx(UV);
	vec2 uy = dFdy(UV);
	if (hole > 0.5) { tone = room(COLOR.rgb, p, hurt, NORMAL, VIEW, dx, dy, ux, uy); }
	ALBEDO = tone;
	ROUGHNESS = 1.0;
	ALPHA = clamp(max(cover, hole), 0.0, 1.0);
}
