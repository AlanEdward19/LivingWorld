// #1361: o ar que chega depois. Cada peça pertence a um lugar por onde o corpo passou (`spots`: xyz e o instante; `ways`: rumo x/z, força, freada) e faz
// sozinha a conta de onde está: na água (freada -1), espuma que se abre deitada e respingo que sobe e cai; na terra, poeira que incha, folha e papel que o vento arrasta atrás do corpo, terra que salta na freada. Nada disso custa no processador.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;
#include "res://shaders/speed/keep.gdshaderinc"
uniform vec4 spots[48];
uniform vec4 ways[48];
uniform float now = 0.0;
uniform vec4 dust : source_color = vec4(0.66, 0.6, 0.5, 1.0);
uniform vec4 leaf : source_color = vec4(0.42, 0.45, 0.2, 1.0);
uniform vec4 foam : source_color = vec4(0.86, 0.93, 0.96, 1.0);
uniform vec4 lit : source_color = vec4(1.0);
uniform float day = 1.0;
varying flat float kind;
varying flat float tone;
varying flat float wet;
varying float left;
varying float near;

float hash(float n) { return fract(sin(n * 53.177) * 43758.5453); }

float grain(vec2 at) { // ruído de valor, para rasgar a espuma
	vec2 cell = floor(at);
	vec2 k = fract(at);
	k = k * k * (3.0 - 2.0 * k);
	vec4 h = fract(sin(vec4(0.0, 1.0, 57.0, 58.0) + dot(cell, vec2(1.0, 57.0))) * 4375.85);
	return mix(mix(h.x, h.y, k.x), mix(h.z, h.w, k.x), k.y);
}

void vertex() {
	int slot = int(INSTANCE_CUSTOM.x + 0.5);
	kind = INSTANCE_CUSTOM.y;
	float s = INSTANCE_CUSTOM.z * 91.0 + float(slot);
	tone = hash(s + 9.0);
	vec4 p = spots[slot];
	vec4 w = ways[slot];
	wet = step(w.w, -0.5);
	w.w = max(w.w, 0.0);
	vec3 way = vec3(w.x, 0.0, w.y);
	vec3 across = vec3(-w.y, 0.0, w.x);
	float out_way = hash(s) < 0.5 ? -1.0 : 1.0;
	float t = now - p.w;
	vec3 at = p.xyz;
	vec2 corner = VERTEX.xy;
	float size = 0.0;
	bool flat_on = false;
	if (wet > 0.5) {
		flat_on = kind == 0.0;
		float f = clamp(t / (flat_on ? 1.7 : 0.7 + 0.5 * hash(s + 1.0)), 0.0, 1.0);
		float open = 1.0 - 0.75 * exp(-3.0 * f); // já nasce aberta e à vista: para quem corre a toda, a travessia inteira leva centésimos de segundo do mundo
		if (flat_on) { // a esteira: duas faixas de espuma que se afastam
			at += across * out_way * (0.05 + open * (0.45 + 0.4 * hash(s + 2.0))) + way * (hash(s + 3.0) - 0.5) * 0.5 + vec3(0.0, 0.05, 0.0);
			size = 0.2 + 0.55 * open * (0.6 + 0.6 * hash(s + 4.0));
			left = (1.0 - f) * step(0.0, t) * (0.35 + 0.3 * w.z);
		} else { // a gota sai para o lado e cai
			at += across * out_way * open * (0.3 + 0.7 * hash(s + 3.0)) + way * open * 0.8 * hash(s + 4.0);
			at.y += (0.7 + 2.2 * hash(s + 2.0)) * (0.5 + w.z) * 2.0 * (f + 0.06) * (1.0 - f);
			size = 0.008 + 0.026 * hash(s + 5.0) * hash(s + 6.0) * open; // gota é miúda: maior, virava bola de neve
			corner *= vec2(0.7, 1.0 + 2.2 * abs(1.0 - 2.0 * f)); // e se estica enquanto sobe e enquanto cai
			left = 0.7 * step(0.0, t) * (1.0 - f * f);
		}
	} else if (kind == 0.0) { // poeira: incha, sobe devagar e abre para os lados
		float life = 1.0 + 0.5 * hash(s + 1.0);
		float f = clamp(t / life, 0.0, 1.0);
		float push = 1.0 - exp(-3.5 * f);
		at += across * out_way * (0.1 + push * (0.35 + 0.45 * hash(s + 2.0))) + way * push * (0.25 + w.w * 1.3) + vec3(0.0, 0.06 + push * (0.22 + 0.35 * hash(s + 3.0)), 0.0);
		size = (0.14 + 0.5 * push) * (0.6 + 0.6 * hash(s + 4.0)) * (0.55 + 0.45 * w.z + 0.5 * w.w);
		left = (1.0 - f) * (1.0 - f) * smoothstep(0.0, 0.06, f) * (0.30 * w.z + 0.35 * w.w);
	} else { // folha, papel, terra: o vento chega um instante depois do corpo, puxa atrás dele e larga
		float wait = 0.05 + 0.16 * hash(s + 1.0);
		float life = 1.5;
		float f = clamp((t - wait) / life, 0.0, 1.0);
		float push = 1.0 - exp(-4.0 * f);
		float up = 0.5 + 1.1 * hash(s + 2.0);
		at += across * out_way * (0.25 + push * (0.3 + 0.9 * hash(s + 3.0))) + way * push * (0.8 + 1.6 * hash(s + 4.0) + w.w);
		at.y += 0.03 + max(0.0, up * 2.6 * f * (1.0 - f) * (0.7 + w.z * 0.5));
		float spin = now * (5.0 + 7.0 * hash(s + 5.0)) * (1.0 - f) + s;
		corner = mat2(vec2(cos(spin), sin(spin)), vec2(-sin(spin), cos(spin))) * (corner * vec2(1.0, 0.25 + 0.75 * abs(cos(spin * 1.3))));
		size = (tone > 0.95 ? 0.055 : (tone > 0.35 ? 0.042 : 0.016)) * step(0.0, t - wait);
		left = step(f, 0.999) * smoothstep(1.0, 0.75, f) * step(hash(s + 6.0), 0.25 + 0.5 * w.z + 0.4 * w.w);
	}
	near = w.z;
	if (PROJECTION_MATRIX[3][3] < 0.5) {
		size *= smoothstep(0.9, 3.0, length(INV_VIEW_MATRIX[3].xyz - at));
	}
	vec3 right = INV_VIEW_MATRIX[0].xyz;
	vec3 upward = INV_VIEW_MATRIX[1].xyz;
	if (flat_on) {
		right = vec3(1.0, 0.0, 0.0);
		upward = vec3(0.0, 0.0, 1.0);
	}
	VERTEX = at + (right * corner.x + upward * corner.y) * size * 2.0 * step(0.001, left);
}

void fragment() {
	vec2 q = UV * 2.0 - 1.0;
	float r = length(q);
	if (wet > 0.5) {
		ALBEDO = foam.rgb * day;
		float torn = 1.0;
		if (kind == 0.0) { // renda de bolhas que se abre e rareia: um disco liso parecia uma bola branca
			vec2 at = q * 3.0 + tone * 61.0;
			float lace = abs(grain(at) - 0.5) * 2.0 + 0.45 * grain(at * 3.7);
			torn = smoothstep(0.85, 0.15, lace) * 0.9;
		}
		ALPHA = left * torn * smoothstep(1.0, kind == 0.0 ? 0.1 : 0.35, r) * (kind == 0.0 ? 1.0 : clear_of(VERTEX, (VIEW_MATRIX * vec4(keep.xyz, 1.0)).xyz)); // a deitada fica abaixo dos pés: não tapa o corpo
	} else if (kind == 0.0) {
		ALBEDO = mix(dust.rgb * day, lit.rgb, 0.12 * near);
		ALPHA = left * smoothstep(1.0, 0.1, r) * clear_of(VERTEX, (VIEW_MATRIX * vec4(keep.xyz, 1.0)).xyz);
	} else {
		ALBEDO = (tone > 0.95 ? vec3(0.86, 0.84, 0.78) : (tone > 0.35 ? mix(leaf.rgb, vec3(0.62, 0.36, 0.13), smoothstep(0.55, 0.9, tone)) * (abs(q.y) < 0.07 ? 0.75 : 1.0) : dust.rgb * 0.55)) * day;
		float shape = tone > 0.95 ? 1.0 : (tone > 0.35 ? step(abs(q.y), 0.62 * (1.0 - q.x * q.x)) : step(r, 0.55 + 0.25 * sin(atan(q.y, q.x) * 3.0 + tone * 40.0))); // papel, folha, torrão
		ALPHA = left * shape;
	}
}
