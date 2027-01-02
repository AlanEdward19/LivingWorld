shader_type spatial;
// #1369: a fachada do prédio alto numa caixa só: a grade de janelas sai da posição no mundo (uma célula por vão, um andar por fileira).
render_mode diffuse_burley, specular_schlick_ggx;

uniform vec3 wall : source_color = vec3(0.6, 0.58, 0.55);
uniform vec3 glass : source_color = vec3(0.16, 0.24, 0.32);
uniform float story = 1.8; // altura do andar, na unidade do mundo
uniform float lift = 0.0; // #214: o térreo mais alto: os três andares acima dele cedem um terço disto cada
uniform float curtain = 0.0; // 0 = janela recortada na parede; 1 = fachada de vidro com montante fino
uniform float ribs = 0.0; // pilares que sobem a fachada inteira
uniform float bay = 1.0; // largura do vão de janela, em células
uniform float brick = 0.0; // 1 = tijolo à vista
uniform float grime = 0.0; // #1504: a fuligem que escorre das janelas e sobe do chão, 0 a 1
uniform float glow = 0.0; // a noite: 0 de dia, 1,3 à noite (a mesma conta das casas)
uniform float awake = 0.2; // parte das janelas com luz de corredor e de vigia

varying vec3 at;
varying flat float side; // #214: a face inteira olha para um lado só: 1 = leste ou oeste, e isto não se refaz ponto a ponto
varying flat float roof;

float hash(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.x + p.y) * p.z);
}

void vertex() {
	at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 facing = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	side = step(0.5, abs(facing.x));
	roof = step(0.5, abs(facing.y));
}

void fragment() {
	float along = (side > 0.5 ? at.z : at.x) / bay;
	float foot = story + lift;
	float level = at.y < foot ? at.y / foot : (at.y < story * 4.0 ? 1.0 + 3.0 * (at.y - foot) / (story * 4.0 - foot) : at.y / story);
	vec2 cell = vec2(floor(along), floor(level));
	vec2 uv = vec2(fract(along), fract(level));
	vec2 soft = max(vec2(fwidth(along), fwidth(at.y) / story), vec2(0.0001));
	vec2 low = mix(vec2(0.17, 0.26), vec2(0.035, 0.13), curtain);
	low.y = cell.y == 1.0 ? 0.26 : low.y; // #214: o peitoril do primeiro andar fica acima do letreiro (`urban_front.SILL`), também no prédio de vidro
	vec2 high = mix(vec2(0.83, 0.82), vec2(0.965, 0.97), curtain);
	float far = clamp(max(soft.x, soft.y) * 1.6 - 0.5, 0.0, 1.0); // de longe a grade vira a média dela, sem cintilar
	float pane = (high.x - low.x) * (high.y - low.y);
	if (roof > 0.5) {
		pane = 0.0;
	} else if (far < 1.0) { // só onde a grade ainda se vê
		vec2 open = smoothstep(low - soft, low + soft, uv) * (1.0 - smoothstep(high - soft, high + soft, uv));
		float edge = fract(along / 3.0) * 3.0;
		float rib = ribs * (1.0 - smoothstep(0.16, 0.16 + soft.x, min(edge, 3.0 - edge)));
		pane = mix(open.x * open.y, pane, far) * (1.0 - clamp(rib, 0.0, 1.0) * (1.0 - far));
	}
	float mark = hash(vec3(cell, side > 0.5 ? 7.0 : 3.0));
	vec3 stone = wall * (0.93 + 0.07 * hash(vec3(cell.y, floor(along * 0.34), 1.0)));
	if (brick > 0.5) { // as fiadas, desencontradas
		float row = at.y * 14.0;
		vec2 course = vec2(along * bay * 5.0 + 0.5 * mod(floor(row), 2.0), row);
		float thin = clamp(max(fwidth(course.x), fwidth(course.y)) * 1.5, 0.0, 1.0);
		if (thin < 1.0 && pane < 1.0) { // mais miúdas que o ponto da tela, ou atrás do vidro, não se veem
			vec2 joint = min(fract(course), 1.0 - fract(course));
			stone *= mix(0.86 + 0.24 * hash(vec3(floor(course), 5.0)), 1.0, thin);
			stone = mix(stone, wall * 1.25, (1.0 - smoothstep(0.03, 0.09, min(joint.x * 2.8, joint.y))) * 0.35 * (1.0 - thin));
		}
	}
	stone *= 1.0 - 0.18 * (1.0 - smoothstep(0.0, 0.08, uv.y)) * (1.0 - far); // a laje marca o andar
	if (grime > 0.0) {
		float run = hash(vec3(floor(along * bay * 6.0), cell.y, 9.0)) * (1.0 - far) + 0.5 * far; // riscos abaixo de cada peitoril
		float low_wall = 1.0 - smoothstep(0.0, story * 2.5, at.y);
		stone *= 1.0 - grime * (0.34 * run * (1.0 - 0.6 * uv.y) + 0.3 * low_wall + 0.12);
	}
	vec3 sky = mix(glass, glass * 1.7 + vec3(0.05, 0.08, 0.10), clamp(uv.y * 0.6 + mark * 0.4, 0.0, 1.0));
	ALBEDO = mix(stone, sky, pane);
	ROUGHNESS = mix(0.85, 0.12, pane);
	METALLIC = mix(0.0, 0.35, pane);
	SPECULAR = mix(0.3, 0.7, pane);
	float lit = mix(step(1.0 - awake, mark), awake, far);
	EMISSION = vec3(1.0, 0.80, 0.48) * pane * lit * glow * (0.7 + 0.5 * fract(mark * 17.0));
}
