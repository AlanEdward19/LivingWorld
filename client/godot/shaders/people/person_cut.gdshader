shader_type spatial;
// #1420: a pessoa de poucas faces. As mesmas cores e marcas por instância do material de sempre (person.gdshaderinc), com a luz e a textura pintadas em
// vez de pele e pano realistas. COLOR: parte/16, vão, saliência (0 fundo, 0,5 plano, 1 aresta), livre. Sem relevo: mais leve que o outro.
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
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
instance uniform vec4 scar : instance_index(11) = vec4(0.0);
instance uniform vec4 hat_tone : source_color, instance_index(12) = vec4(0.8, 0.75, 0.65, 0.0);
instance uniform vec4 aura : instance_index(13) = vec4(0.0);
uniform sampler2D face_paint : repeat_disable, filter_linear_mipmap_anisotropic;
uniform sampler2D face_age : repeat_disable, filter_linear_mipmap_anisotropic;
uniform sampler2D cloth_weave : repeat_enable, filter_linear_mipmap_anisotropic;
uniform float facet = 1.0; // 1 = cada face com a sua luz; 0 = a luz corre de uma face à outra
uniform float wash = 0.6; // a luz pintada: o que olha para cima mais claro e quente, o de baixo mais frio
uniform float edge = 0.3; // a aresta clara e o fundo escuro
uniform float strokes = 0.0; // a pincelada larga no pano, no couro e no cabelo
global uniform vec3 lw_ambient;
const float SKY_FLOOR = 0.06; // #1398: como no material de sempre
#include "res://shaders/speed/gust.gdshaderinc"
varying float side;
varying flat int part;

void vertex() {
	part = int(COLOR.r * 16.0 + 0.5);
	side = VERTEX.x;
	if (gust_on()) {
		VERTEX += inverse(mat3(MODEL_MATRIX)) * gust_person(part, (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz, mat3(MODEL_MATRIX) * VERTEX);
	}
}

float noise_at(vec2 uv) { return texture(cloth_weave, uv).a; }

void fragment() {
	vec3 plane = normalize(cross(dFdx(VERTEX), dFdy(VERTEX)));
	plane *= dot(plane, VIEW) < 0.0 ? -1.0 : 1.0;
	vec3 soft = dot(NORMAL, plane) < 0.0 ? -NORMAL : NORMAL;
	vec3 n = normalize(mix(soft, plane, part == 2 ? 0.0 : part == 1 ? facet * 0.8 : facet)); // no rosto a aresta é mais macia: ele tem planos pequenos
	float gap = COLOR.g, form = COLOR.b - 0.5;
	float light = dot(skin_tone.rgb, vec3(0.3, 0.59, 0.11));
	vec3 c = skin_tone.rgb;
	float rough = 0.78, spec = 0.20, brush = 0.0;
	vec3 shade = skin_tone.rgb * vec3(0.60, 0.42, 0.38);
	if (part <= 1) {
		c = mix(c, c * vec3(1.03, 0.90, 0.86), clamp(1.0 - gap, 0.0, 1.0));
		if (part == 1) {
			vec4 a = texture(face_paint, UV);
			vec4 b = texture(face_age, UV);
			c = mix(c, skin_tone.rgb * vec3(1.02, 0.66, 0.60), b.b * marks.z * 0.75 * smoothstep(0.04, 0.40, light));
			c = mix(c, shade, b.g * marks.y * 0.55);
			c = mix(c, shade, smoothstep(0.25, 0.75, b.r) * marks.x * 0.55); // sem relevo, a ruga é traço pintado
			c = mix(c, mix(skin_tone.rgb * vec3(0.80, 0.46, 0.44), vec3(0.60, 0.25, 0.23), 0.30 * light), smoothstep(0.25, 0.60, a.r) * (0.50 + 0.45 * marks2.y));
			float line = 0.5 + marks2.z * 0.34;
			float scalp = smoothstep(line - 0.06, line + 0.08, a.a) * (1.0 - smoothstep(0.6, 0.9, marks2.z));
			c = mix(c, hair_tone.rgb * 0.75, scalp * 0.95);
			float stub = smoothstep(1.02 - marks.w * 0.95, 1.16 - marks.w * 0.80, a.b + 0.18 * marks.w);
			c = mix(c, mix(skin_tone.rgb * 0.55, hair_tone.rgb, 0.70), stub * min(marks.w * 2.2, 0.85));
			float br = smoothstep(1.02 - marks2.x * 0.72, 1.14 - marks2.x * 0.64, a.g);
			c = mix(c, hair_tone.rgb * (0.55 + 0.30 * smoothstep(0.0, 0.30, light)), br * 0.95);
			c = mix(c, vec3(0.055, 0.036, 0.032), smoothstep(0.25, 0.65, b.a) * 0.92);
			if (scar.z != 0.0 && side * scar.z > 0.0) {
				vec2 d = (UV - scar.xy) * vec2(1.0, 1.55);
				d = mat2(vec2(cos(scar.w), -sin(scar.w)), vec2(sin(scar.w), cos(scar.w))) * d;
				float cut = smoothstep(0.014, 0.009, abs(d.x)) * smoothstep(abs(scar.z), abs(scar.z) * 0.8, abs(d.y));
				c = mix(c, mix(skin_tone.rgb, vec3(0.86, 0.52, 0.48), 0.60), cut * 0.90);
			}
		}
		c = mix(c, c * vec3(0.92, 0.98, 0.84), marks2.w * 0.5);
	} else if (part == 2) {
		vec2 e = (UV - 0.5) * 2.0;
		float r = length(e);
		c = vec3(0.60, 0.565, 0.53) * (1.0 - 0.30 * smoothstep(0.50, 1.0, abs(e.x)));
		c = mix(c, eye_tone.rgb * mix(1.25, 0.75, smoothstep(-0.3, 0.4, e.y)), smoothstep(0.64, 0.60, r));
		c = mix(c, vec3(0.012), max(smoothstep(0.30, 0.26, r), smoothstep(0.54, 0.60, r) * smoothstep(0.67, 0.63, r) * 0.7));
		c = mix(c, vec3(1.2), smoothstep(0.13, 0.09, length(e - vec2(-0.15, 0.20))) * 0.9);
		c *= mix(1.0, 0.50, smoothstep(0.15, 0.50, e.y));
		rough = 0.25; spec = 0.4;
	} else if (part == 8) {
		c = vec3(0.16, 0.045, 0.040);
	} else if (part == 9) {
		c = vec3(0.74, 0.70, 0.62);
	} else if (part == 14) {
		c = hair_tone.rgb * 1.08;
		brush = (noise_at(vec2(UV.x * 2.6, UV.y * 0.20)) + noise_at(vec2(UV.x * 6.1 + 0.3, UV.y * 0.35))) * 0.5 - 0.5;
		c *= 1.0 + 1.1 * brush * strokes;
		c = mix(c, vec3(dot(c, vec3(0.33))) * 1.3, hair_tone.a * 0.12);
		rough = 0.66; spec = 0.26;
	} else {
		float dirt = 0.10, worn = 0.0;
		if (part == 3) { c = top_tone.rgb; dirt = top_tone.a; }
		else if (part == 4) { c = pants_tone.rgb; worn = pants_tone.a; }
		else if (part == 5) { c = shoe_tone.rgb; rough = 0.62; spec = 0.28; }
		else if (part == 6 || part == 10) { c = leather_tone.rgb; rough = 0.62; spec = 0.28; }
		else if (part == 7) { c = apron_tone.rgb; dirt = 0.25; }
		else if (part == 11) { c = vec3(0.42, 0.34, 0.20); rough = 0.40; spec = 0.5; }
		else if (part == 12) { c = linen_tone.rgb * (0.82 + 0.20 * smoothstep(0.0, 0.25, fract((UV.y + UV.x * 0.10) * 30.0))); }
		else { c = hat_tone.rgb; }
		float big = noise_at(UV * vec2(2.6, 0.35)), wide = noise_at(UV * vec2(6.5, 0.55) + 0.37);
		brush = (big + wide) * 0.5 - 0.5;
		c *= 1.0 + 0.65 * brush * strokes;
		c = mix(c, vec3(dot(c, vec3(0.33))) * 1.12, worn * 0.25);
		c = mix(c, vec3(0.20, 0.15, 0.10), dirt * 0.45 * smoothstep(0.45, 0.60, big * 0.7 + wide * 0.4));
	}
	float up = (INV_VIEW_MATRIX * vec4(n, 0.0)).y * 0.5 + 0.5;
	if (part != 2) {
		c *= mix(vec3(1.0), mix(vec3(0.72, 0.72, 0.82), vec3(1.16, 1.12, 1.04), up), wash);
		c *= 1.0 + edge * clamp(form, -0.5, 0.5) * 1.1;
	}
	float deep = part <= 1 ? 1.0 - smoothstep(0.03, 0.15, light) : 0.0;
	if (!FRONT_FACING) gap *= 0.45;
	gap = mix(gap, 1.0, deep * 0.55);
	ALBEDO = c * mix(0.34, 1.0, gap);
	AO = mix(1.0, gap, 0.8);
	AO_LIGHT_AFFECT = 0.15;
	NORMAL = n;
	ROUGHNESS = rough;
	SPECULAR = spec + 0.14 * deep;
	vec3 low = vec3(0.0);
	if (part <= 1) {
		low = lw_ambient * ALBEDO * SKY_FLOOR * (1.0 - smoothstep(0.0, 0.28, light)) / max(light, 0.01) * mix(0.35, 1.65, up);
	}
	EMISSION = low + (part == 14 ? hair_tone.rgb * aura.a : aura.rgb * (part <= 1 ? 0.7 : part == 2 ? 0.0 : 1.0));
}
