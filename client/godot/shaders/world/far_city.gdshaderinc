// #1600: o prédio visto de longe. A cor vem no vértice e o resto (fachada, luz, quanto ainda aparece) em duas texturas com uma coluna por prédio: esconder, mostrar ou
// acender um prédio é escrever um ponto, sem refazer malha. A grade de janelas é a de `tower.gdshader`, mais simples.
uniform sampler2D looks : filter_nearest, repeat_disable; // linha 0: vidro e cortina; 1: pilares, vão, altura do chão, casa (1) ou torre (0); 2: térreo mais alto
uniform sampler2D states : filter_nearest, repeat_disable; // quanto aparece, luz na janela
uniform float story = 1.8;
uniform float glow = 0.0; // a noite, a mesma conta das casas: 0 de dia, 1,3 à noite

varying vec3 at;
varying flat float side;
varying flat float flat_top;
varying flat float shown;
varying flat float lit;
varying flat vec4 glass;
varying flat vec4 front;
varying flat float lift;

const float AWAKE = 0.2; // torre: luz de corredor e de vigia, com ou sem gente
const float AWAKE_HOME = 0.45;

float hash(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.x + p.y) * p.z);
}

void vertex() {
	int one = int(UV.x + 0.5);
	vec4 state = texelFetch(states, ivec2(one, 0), 0);
	shown = state.r;
	lit = state.g;
	glass = texelFetch(looks, ivec2(one, 0), 0);
	front = texelFetch(looks, ivec2(one, 1), 0);
	lift = texelFetch(looks, ivec2(one, 2), 0).r;
	COLOR.rgb = mix(pow((COLOR.rgb + 0.055) / 1.055, vec3(2.4)), COLOR.rgb / 12.92, lessThan(COLOR.rgb, vec3(0.04045)));
	glass.rgb = mix(pow((glass.rgb + 0.055) / 1.055, vec3(2.4)), glass.rgb / 12.92, lessThan(glass.rgb, vec3(0.04045)));
	if (shown < 0.999) {
		VERTEX += NORMAL * 0.03; // esmaecendo: um fio por fora do modelo completo, para não brigar com ele
	}
	if (shown < 0.002) {
		VERTEX = vec3(0.0); // o prédio some num ponto só: nada a desenhar
	}
	at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	at.y -= front.z;
	side = step(0.5, abs(NORMAL.x));
	flat_top = step(0.5, abs(NORMAL.y));
}

void fragment() {
#ifdef FADING
	float grain = fract(52.9829189 * fract(dot(FRAGCOORD.xy, vec2(0.06711056, 0.00583715))));
	if (grain >= shown) {
		discard;
	}
#endif
	float pane = 0.0;
	float awake = 1.0;
	vec3 wall = COLOR.rgb;
	float kind = COLOR.a;
	vec3 shine = vec3(0.0);
	if (kind > 0.4 && kind < 0.6 && flat_top < 0.5) { // a fachada
		float along = (side > 0.5 ? at.z : at.x) / front.y;
		float foot = story + lift;
		float level = at.y < foot ? at.y / foot : (at.y < story * 4.0 ? 1.0 + 3.0 * (at.y - foot) / (story * 4.0 - foot) : at.y / story);
		vec2 cell = vec2(floor(along), floor(level));
		vec2 uv = vec2(fract(along), fract(level));
		vec2 soft = max(vec2(fwidth(along), fwidth(at.y) / story), vec2(0.0001));
		float curtain = glass.a;
		vec2 low = mix(vec2(0.17, 0.26), vec2(0.035, 0.13), curtain);
		vec2 high = mix(vec2(0.83, 0.82), vec2(0.965, 0.97), curtain);
		if (front.w > 0.5) { // a casa tem janela miúda e espaçada
			low = vec2(0.34, 0.36);
			high = vec2(0.66, 0.72);
		}
		float far = clamp(max(soft.x, soft.y) * 1.6 - 0.5, 0.0, 1.0); // de longe a grade vira a média dela, sem cintilar
		pane = (high.x - low.x) * (high.y - low.y);
		if (far < 1.0) {
			vec2 open = smoothstep(low - soft, low + soft, uv) * (1.0 - smoothstep(high - soft, high + soft, uv));
			float edge = fract(along / 3.0) * 3.0;
			float rib = front.x * (1.0 - smoothstep(0.16, 0.16 + soft.x, min(edge, 3.0 - edge)));
			pane = mix(open.x * open.y, pane, far) * (1.0 - clamp(rib, 0.0, 1.0) * (1.0 - far));
			wall *= 1.0 - 0.18 * (1.0 - smoothstep(0.0, 0.08, uv.y)) * (1.0 - far); // a laje marca o andar
		}
		float mark = hash(vec3(cell, side > 0.5 ? 7.0 : 3.0));
		float share = front.w > 0.5 ? AWAKE_HOME * lit : AWAKE;
		shine = vec3(1.0, 0.80, 0.48) * pane * mix(step(1.0 - share, mark), share, far) * (0.7 + 0.5 * fract(mark * 17.0));
		wall = mix(wall, mix(glass.rgb, glass.rgb * 1.7 + vec3(0.05, 0.08, 0.10), clamp(uv.y * 0.6 + mark * 0.4, 0.0, 1.0)), pane);
	} else if (kind > 0.6 && kind < 0.9) { // a vidraça de uma peça
		pane = 1.0;
		shine = vec3(1.0, 0.80, 0.48) * max(lit, AWAKE);
	} else if (kind < 0.4) { // a lâmpada, o letreiro
		shine = wall * 2.0;
	}
	ALBEDO = wall;
	ROUGHNESS = mix(0.85, 0.15, pane);
	METALLIC = 0.35 * pane;
	SPECULAR = mix(0.3, 0.7, pane);
	EMISSION = shine * glow;
}
