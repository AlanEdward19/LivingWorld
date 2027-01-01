instance uniform vec4 skin_tone : source_color, instance_index(0) = vec4(0.85, 0.65, 0.5, 0.1);
instance uniform vec4 hair_tone : source_color, instance_index(1) = vec4(0.2, 0.13, 0.09, 0.0);
instance uniform vec4 top_tone : source_color, instance_index(2) = vec4(0.5, 0.5, 0.4, 0.1);
instance uniform vec4 pants_tone : source_color, instance_index(3) = vec4(0.3, 0.3, 0.27, 0.2);
instance uniform vec4 shoe_tone : source_color, instance_index(4) = vec4(0.25, 0.18, 0.12, 0.0);
instance uniform vec4 leather_tone : source_color, instance_index(5) = vec4(0.3, 0.2, 0.14, 0.0);
instance uniform vec4 apron_tone : source_color, instance_index(6) = vec4(0.8, 0.77, 0.67, 0.0);
instance uniform vec4 linen_tone : source_color, instance_index(7) = vec4(0.86, 0.83, 0.76, 0.0);
instance uniform vec4 eye_tone : source_color, instance_index(8) = vec4(0.29, 0.2, 0.14, 0.0);
instance uniform vec4 marks : instance_index(9) = vec4(0.0, 0.0, 0.4, 0.0); // idade, sardas, corado, barba
instance uniform vec4 marks2 : instance_index(10) = vec4(0.6, 0.5, 0.0, 0.0); // sobrancelha, lábio, calvície, doença
instance uniform vec4 scar : instance_index(11) = vec4(0.0); // no desenho do rosto: x, y, tamanho (sinal = lado), giro
instance uniform vec4 hat_tone : source_color, instance_index(12) = vec4(0.8, 0.75, 0.65, 0.0);
instance uniform vec4 aura : instance_index(13) = vec4(0.0); // a luz da roupa e da pele (linear) e a do cabelo, na cor dele
// #1534: os 16 lugares por pessoa estão cheios: o desenho da roupa vai no alfa livre de quatro cores e a gravata, a faixa e o avental de hoje na cor do avental.
#define PRINT shoe_tone.a // a estampa; negativa: só na saia
#define BARE leather_tone.a // a perna é pele abaixo desta altura
#define FRONT eye_tone.a // o que se desenha no peito
#define SKIRT hat_tone.a // abaixo desta altura é a saia, na cor da calça
#define TRIM apron_tone.rgb
uniform sampler2D face_paint : repeat_disable, filter_linear_mipmap_anisotropic;
uniform sampler2D face_age : repeat_disable, filter_linear_mipmap_anisotropic;
uniform sampler2D face_bump : repeat_disable, filter_linear_mipmap_anisotropic;
uniform sampler2D cloth_folds : repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D cloth_weave : repeat_enable, filter_linear_mipmap_anisotropic;
uniform float skin_glow = 0.35;
global uniform vec3 lw_ambient; // #1398: a luz do céu de agora (linear, já com a energia; `skin_light.gd`)

const float SKY_FLOOR = 0.06;
// #1398: quanto da luz do céu a pele muito escura devolve a mais, em partes da cor dela. Multiplica a cor (olho, boca e sobrancelha mantêm o contraste) e
// se apaga aos poucos nos tons seguintes, que assim seguem mais claros; `skin_light.gd` faz a mesma conta para o teste.
float sky_floor(float l) { return SKY_FLOOR * (1.0 - smoothstep(0.0, 0.28, l)) / max(l, 0.01); }
#include "res://shaders/speed/gust.gdshaderinc"
varying float side;
varying flat int part;
varying vec2 rest; // #1534: o lugar no corpo parado (x, altura): a roupa se desenha nele
varying float behind; // e se é nas costas (`PersonMesh.BACK`)

void vertex() {
	part = int(COLOR.r * 16.0 + 0.5); // sem misturar uma peça com a outra
	side = VERTEX.x;
	rest = UV2;
	behind = COLOR.r * 16.0 - float(part);
	if (gust_on()) {
		VERTEX += inverse(mat3(MODEL_MATRIX)) * gust_person(part, (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz, mat3(MODEL_MATRIX) * VERTEX);
	}
}

vec3 bent(vec3 n, vec3 v, vec2 uv, vec2 slope) {
	// relevo sem tangente guardada: a base sai de como o uv anda na tela
	vec3 dx = dFdx(v), dy = dFdy(v);
	vec2 ux = dFdx(uv), uy = dFdy(uv);
	vec3 a = cross(dy, n), b = cross(n, dx);
	vec3 t = a * ux.x + b * uy.x, w = a * ux.y + b * uy.y;
	float k = inversesqrt(max(max(dot(t, t), dot(w, w)), 1e-20));
	return normalize(n - (t * slope.x + w * slope.y) * k);
}

// #1534: a estampa do pano: 1 listra, 2 xadrez, 3 bolinha, 4 flor
vec3 printed(vec3 c, float kind, vec2 at) {
	if (kind < 1.5) return c * mix(0.55, 1.0, smoothstep(0.46, 0.54, abs(fract(at.y * 15.0) - 0.5) * 2.0));
	if (kind < 2.5) return c * mix(0.62, 1.0, step(0.34, fract(at.y * 13.0))) * mix(0.68, 1.0, step(0.34, fract(at.x * 13.0)));
	vec2 cell = at * (kind < 3.5 ? 24.0 : 15.0);
	cell.x += 0.5 * mod(floor(cell.y), 2.0);
	vec2 d = fract(cell) - 0.5;
	float edge = kind < 3.5 ? 0.24 : 0.25 + 0.11 * cos(5.0 * atan(d.y, d.x));
	vec3 ink = dot(c, vec3(0.33)) > 0.45 ? c * vec3(0.55, 0.38, 0.42) : mix(c, vec3(0.93, 0.89, 0.80), 0.8);
	c = mix(c, ink, 1.0 - smoothstep(edge - 0.04, edge + 0.04, length(d)));
	return kind < 3.5 ? c : mix(c, vec3(0.86, 0.66, 0.20), 1.0 - smoothstep(0.06, 0.11, length(d)));
}

// #1534: o que se desenha no peito: 1 botões, 2 zíper, 3 paletó e gravata, 4 distintivo e bolsos, 5 faixas refletivas, 6 bolso do moletom, 7 marca do peito, 8 avental, 9 gola
vec3 fronted(vec3 c, float kind, vec2 at, bool ahead) {
	float x = abs(at.x), y = at.y;
	if (kind > 4.5 && kind < 5.5) { // dos dois lados do corpo
		float band = max(step(abs(y - 1.02), 0.022), max(step(abs(y - 1.16), 0.022), step(abs(x - 0.10), 0.018) * step(1.16, y)));
		return mix(c, TRIM * 1.1, band);
	}
	if (!ahead) return c;
	if (kind < 1.5) {
		c *= mix(0.80, 1.0, smoothstep(0.0, 0.006, abs(x - 0.016)));
		return mix(c, vec3(0.86, 0.84, 0.78), 1.0 - smoothstep(0.005, 0.008, length(vec2(x, (fract(y * 11.0) - 0.5) / 11.0))));
	}
	if (kind < 2.5) return mix(c, vec3(0.62, 0.64, 0.66), 1.0 - smoothstep(0.004, 0.007, x));
	if (kind < 3.5) {
		float open = (y - 1.10) * 0.26;
		if (x < open) return x < 0.016 + 0.05 * (1.40 - y) * 0.4 ? TRIM : vec3(0.88, 0.88, 0.86);
		c *= mix(0.55, 1.0, smoothstep(0.0, 0.006, abs(x - max(open, 0.0)))) * mix(0.80, 1.0, smoothstep(0.0, 0.005, abs(x - open - 0.035 * step(1.18, y))));
		return mix(c, c * 0.35, 1.0 - smoothstep(0.007, 0.010, length(vec2(x - 0.012, min(abs(y - 1.07), abs(y - 1.00))))));
	}
	if (kind < 4.5) {
		c *= mix(0.72, 1.0, step(0.004, abs(max(abs(x - 0.085) - 0.038, abs(y - 1.24) - 0.040))));
		c *= mix(0.80, 1.0, smoothstep(0.0, 0.005, abs(x - 0.014)));
		return at.x > 0.0 ? mix(c, vec3(0.86, 0.70, 0.28), 1.0 - smoothstep(0.017, 0.021, length(vec2(x - 0.085, (y - 1.315) * 0.85)))) : c;
	}
	if (kind < 6.5) {
		float pocket = max(abs(y - 0.995) - 0.055, x - 0.115 + 0.5 * max(y - 0.99, 0.0));
		c *= mix(0.68, 1.0, smoothstep(0.0, 0.006, abs(pocket)));
		return mix(c, vec3(0.90, 0.88, 0.84), (1.0 - smoothstep(0.003, 0.005, abs(x - 0.032))) * step(1.27, y) * step(y, 1.385));
	}
	if (kind < 7.5) {
		vec2 d = vec2(at.x, y - 1.235);
		float ring = 1.0 - smoothstep(0.006, 0.010, abs(length(d) - 0.046));
		float wave = (1.0 - smoothstep(0.006, 0.010, abs(d.y - 0.014 * sin(d.x * 90.0)))) * step(length(d), 0.046);
		return mix(c, dot(c, vec3(0.33)) > 0.45 ? vec3(0.16, 0.20, 0.27) : vec3(0.90, 0.87, 0.78), max(ring, wave));
	}
	if (kind < 8.5) {
		float bib = max(x - (y > 1.05 ? 0.085 : 0.145), max(y - 1.30, 0.55 - y));
		return bib < 0.0 ? TRIM * mix(0.75, 1.0, smoothstep(0.0, 0.006, -bib)) : (abs(x - 0.075) < 0.010 && y >= 1.30 ? TRIM : c);
	}
	return x < 0.014 && y > 1.24 ? c * 0.72 : c;
}

float noise_at(vec2 uv) { return texture(cloth_weave, uv).a; }

void fragment() {
	float gap = COLOR.g;
	vec3 c = skin_tone.rgb;
	float rough = 0.52, spec = 0.38;
	vec3 n = NORMAL;
	float light = dot(skin_tone.rgb, vec3(0.3, 0.59, 0.11));
	vec3 flush = skin_tone.rgb * vec3(1.02, 0.66, 0.60);
	vec3 shade = skin_tone.rgb * vec3(0.62, 0.42, 0.36);
	float glow = 0.0, deep = 0.0;
	if (part <= 1) {
		glow = 1.0;
		deep = 1.0 - smoothstep(0.03, 0.15, light); // pele escura: o vão e a sombra pintados não podem apagar os traços
		c *= 1.0 + 0.22 * deep;
		c = mix(c, c * vec3(1.03, 0.90, 0.86), clamp(1.0 - gap, 0.0, 1.0) * 1.2); // a sombra na pele é quente
		if (part == 1) {
			vec4 a = texture(face_paint, UV);
			vec4 b = texture(face_age, UV);
			vec4 h = (texture(face_bump, UV) - 0.5) * 2.0;
			float old = marks.x;
			c *= 1.0 + 0.05 * (noise_at(UV * 1.7) - 0.5);
			c = mix(c, flush, b.b * marks.z * 0.62 * smoothstep(0.04, 0.40, light)); // em pele escura o corado quase não aparece
			c = mix(c, shade, b.g * marks.y * 0.55);
			c = mix(c, shade, b.r * old * 0.30);
			c = mix(c, mix(skin_tone.rgb * vec3(0.86, 0.50, 0.48), vec3(0.62, 0.26, 0.24), 0.30 * light), a.r * (0.55 + 0.45 * marks2.y));
			rough = mix(rough, 0.40, a.r);
			// cabelo que nasce: couro, barba e sobrancelha
			float line = 0.5 + marks2.z * 0.34;
			float scalp = smoothstep(line - 0.14, line + 0.20, a.a) * (1.0 - smoothstep(0.6, 0.9, marks2.z));
			c = mix(c, hair_tone.rgb * 0.72, scalp * 0.93);
			float stub = smoothstep(1.02 - marks.w * 0.95, 1.30 - marks.w * 0.70, a.b + 0.18 * marks.w);
			c = mix(c, mix(skin_tone.rgb * 0.55, hair_tone.rgb * mix(vec3(1.0), vec3(0.95, 0.82, 0.68), hair_tone.a), 0.75), stub * min(marks.w * 2.6, 0.92));
			float br = smoothstep(0.90 - marks2.x * 0.72, 1.28 - marks2.x * 0.55, a.g);
			c = mix(c, hair_tone.rgb * mix(vec3(0.85), vec3(0.80, 0.70, 0.60), hair_tone.a) * (0.62 + 0.38 * smoothstep(0.0, 0.30, light)) * mix(vec3(1.0), vec3(0.62, 0.49, 0.42), smoothstep(0.25, 0.65, hair_tone.g) * (1.0 - hair_tone.a)), br * 0.90); // a branca é quente: fria, parecia azul na pele
			rough = mix(rough, 0.72, max(scalp, max(stub, br)));
			c = mix(c, vec3(0.065, 0.040, 0.034), b.a * 0.90);
			if (scar.z != 0.0 && side * scar.z > 0.0) {
				vec2 d = (UV - scar.xy) * vec2(1.0, 1.55);
				d = mat2(vec2(cos(scar.w), -sin(scar.w)), vec2(sin(scar.w), cos(scar.w))) * d;
				float bend = 0.010 * sin(d.y / abs(scar.z) * 2.6);
				float along = smoothstep(abs(scar.z), abs(scar.z) * 0.55, abs(d.y));
				float cut = exp(-pow((d.x - bend) / 0.0075, 2.0)) * along;
				float rim = exp(-pow((d.x - bend) / 0.019, 2.0)) * along;
				c = mix(c, flush * 0.80, rim * 0.62);
				c = mix(c, mix(skin_tone.rgb, vec3(0.95, 0.78, 0.74), 0.62), cut * 0.90);
				h.x += 0.9 * (d.x - bend) / 0.0055 * cut * 0.35;
				rough = mix(rough, 0.36, cut);
			}
			n = bent(n, VERTEX, UV, h.xy * old * 0.85 + h.zw * 0.10);
		} else {
			c = mix(c, c * vec3(1.05, 0.86, 0.80), 0.35);
			c = mix(c, mix(c, vec3(0.95, 0.80, 0.74), 0.35), COLOR.b * 0.35); // a ponta do dedo
			rough = 0.55;
		}
		c = mix(c, c * vec3(0.92, 0.98, 0.84), marks2.w * 0.5);
	} else if (part == 2) {
		vec2 e = (UV - 0.5) * 2.0;
		float r = length(e);
		vec3 white = vec3(0.52, 0.48, 0.445) * (1.0 - 0.42 * smoothstep(0.50, 1.0, abs(e.x)));
		float iris = smoothstep(0.575, 0.535, r);
		float a = atan(e.y, e.x);
		vec3 ir = eye_tone.rgb * (0.75 + 0.55 * smoothstep(0.15, 0.42, r) + 0.22 * sin(a * 23.0 + 3.0 * sin(a * 7.0)) * smoothstep(0.2, 0.3, r));
		ir *= 1.0 + 0.7 * smoothstep(0.1, -0.35, e.y);
		ir = mix(ir, eye_tone.rgb * 0.22, smoothstep(0.43, 0.56, r));
		c = mix(white, ir, iris);
		c = mix(c, vec3(0.012), smoothstep(0.215, 0.185, r));
		vec2 g = e - vec2(-0.13, 0.17);
		c = mix(c, vec3(1.25), smoothstep(0.095, 0.045, length(g)) * 0.92);
		c = mix(c, vec3(0.6), smoothstep(0.07, 0.02, length(e - vec2(0.16, -0.16))) * 0.25);
		c *= mix(1.0, 0.42, smoothstep(0.10, 0.62, e.y)); // a sombra da pálpebra
		rough = 0.12; spec = 0.5;
	} else if (part == 8) {
		c = vec3(0.16, 0.045, 0.040);
	} else if (part == 9) {
		c = vec3(0.74, 0.70, 0.62); rough = 0.3;
	} else if (part == 14) { // cabelo e barba esculpidos: o fio corre ao longo de UV.y; COLOR.b = quanto é crespo
		n = FRONT_FACING ? n : -n;
		vec2 s = UV + vec2(COLOR.b * (0.012 * sin(UV.y * 95.0 + 6.0 * COLOR.a) + 0.010 * sin(UV.y * 57.0 + UV.x * 30.0)), 0.0);
		vec2 a = vec2(s.x * 2.6, s.y * mix(0.10, 0.9, COLOR.b)), b = vec2(s.x * 7.3 + 0.31, s.y * mix(0.22, 2.4, COLOR.b));
		float l = noise_at(a), r = noise_at(a + vec2(0.012, 0.0)), fl = noise_at(b), fr = noise_at(b + vec2(0.012, 0.0));
		float strand = (l + fl) * 0.5;
		n = bent(n, VERTEX, UV, vec2((r - l) * 1.6 + (fr - fl) * 1.3, 0.0));
		c = hair_tone.rgb * (0.72 + 0.62 * strand) * (0.88 + 0.24 * COLOR.a);
		c = mix(c, vec3(dot(c, vec3(0.33))) * 1.3, hair_tone.a * step(0.56, fl) * 0.30); // fios brancos
		rough = 0.50 + 0.14 * (1.0 - strand); spec = 0.36;
	} else {
		float dirt = 0.0, worn = 0.0, weave = 1.0, fold = 1.0;
		bool leg = false;
		vec2 uv = UV;
		if (part == 3) {
			bool low = rest.y < SKIRT; // a saia
			c = low ? pants_tone.rgb : top_tone.rgb;
			dirt = top_tone.a;
			if (low ? PRINT < -0.5 : PRINT > 0.5) c = printed(c, abs(PRINT), rest);
			if (!low && FRONT > 0.5) c = fronted(c, FRONT, rest, behind < 0.16);
		}
		else if (part == 4 && rest.y < BARE) { c = skin_tone.rgb * vec3(1.03, 0.95, 0.92); leg = true; fold = 0.0; weave = 0.0; } // a perna de fora
		else if (part == 4) { c = pants_tone.rgb; worn = pants_tone.a; dirt = 0.15; }
		else if (part == 5) { c = shoe_tone.rgb; weave = 0.0; fold = 0.5; }
		else if (part == 6) { c = leather_tone.rgb; weave = 0.0; fold = 0.3; }
		else if (part == 7) { c = apron_tone.rgb; dirt = 0.35; }
		else if (part == 10) { c = leather_tone.rgb; weave = 0.0; fold = 0.0; }
		else if (part == 12) { c = linen_tone.rgb; fold = 0.0; dirt = 0.12; }
		else { c = hat_tone.rgb; dirt = 0.10; }
		vec4 f = (texture(cloth_folds, uv * vec2(2.0, 1.1)) - 0.5) * 2.0;
		vec4 g = (texture(cloth_folds, uv * vec2(3.1, 3.1) + 0.37) - 0.5) * 2.0;
		vec4 w = texture(cloth_weave, uv * 13.0);
		vec2 slope = (f.xy * COLOR.b * 0.85 + g.zw * COLOR.a * 0.34) * fold;
		n = bent(n, VERTEX, uv, slope + (w.xy - 0.5) * 0.45 * weave);
		float big = noise_at(uv * 0.9), fine = noise_at(uv * 4.0 + 0.3);
		if (!leg) c *= 0.93 + 0.14 * big;
		if (leg) {
			rough = 0.55; spec = 0.38;
		} else if (weave > 0.5) {
			c *= 0.90 + 0.17 * w.z;
			rough = 0.93; spec = 0.18;
			c = mix(c, vec3(dot(c, vec3(0.33))) * 1.12, worn * 0.30 * smoothstep(0.35, 0.75, fine));
		} else {
			rough = 0.62 + 0.2 * (fine - 0.5); spec = 0.32;
			c *= 0.86 + 0.30 * fine;
		}
		c = mix(c, vec3(0.20, 0.15, 0.10), dirt * 0.55 * smoothstep(0.42, 0.72, big * 0.6 + fine * 0.5));
		if (part == 12) { // a faixa enrolada
			float s = fract((uv.y + uv.x * 0.10) * 38.0);
			c *= 0.80 + 0.22 * smoothstep(0.0, 0.18, s);
			n = bent(n, VERTEX, uv, vec2(0.0, smoothstep(0.75, 1.0, s) * 0.7 - 0.12));
		}
	}
	if (!FRONT_FACING) { gap *= part == 14 ? 0.62 : mix(0.30, 0.75, smoothstep(0.6, 0.9, gap)); } // o avesso do pano, pela boca da barra e do punho
	gap = mix(gap, 1.0, deep * 0.55);
	spec += 0.14 * deep; // o contorno aparece no brilho do céu
	ALBEDO = c * mix(0.34, 1.0, gap); // o vão escurece mesmo com a luz de frente
	AO = mix(1.0, gap, 0.8);
	AO_LIGHT_AFFECT = 0.15;
	NORMAL = n;
	ROUGHNESS = rough;
	SPECULAR = spec;
	vec3 low = vec3(0.0);
	if (part <= 1) {
		float up = (INV_VIEW_MATRIX * vec4(n, 0.0)).y; // o céu vem de cima: testa, nariz e maçã pegam mais que o vão do olho
		low = lw_ambient * ALBEDO * sky_floor(light) * mix(0.35, 1.65, up * 0.5 + 0.5);
	}
	EMISSION = low + (part == 14 ? hair_tone.rgb * aura.a : aura.rgb * (part <= 1 ? 0.7 : part == 2 ? 0.0 : 1.0));
#ifdef SKIN_GLOW
	SSS_STRENGTH = glow * skin_glow;
#endif
}
