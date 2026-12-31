shader_type canvas_item;
render_mode unshaded, blend_disabled;
// #689: assa uma vez as nebulosas, 16 numa textura: nuvem de gás com frentes de ionização claras, miolo oco e pilares escuros. São ~45
// leituras de ruído por pixel, e nas estrelas vizinhas elas se empilham na tela inteira. rgb = raiz de meia luz, a = quanto tapa.
#include "noise.gdshaderinc"
uniform vec4 clouds[16]; // rgb = cor do gás, w = semente

void fragment() {
	vec2 cell = floor(UV * 4.0);
	vec4 mine = clouds[int(cell.x + cell.y * 4.0 + 0.5)];
	vec2 at = (fract(UV * 4.0) - 0.5) * 2.0;
	COLOR = vec4(0.0);
	float r = length(at);
	if (r < 1.0) {
		vec3 tint = mine.rgb;
		float seed = mine.w;
		float turn = seed * 41.0;
		vec2 o = vec2(at.x * cos(turn) - at.y * sin(turn), at.x * sin(turn) + at.y * cos(turn));
		vec3 p = vec3(o * 1.7 + vec2(seed * 13.7, fract(seed * 37.0) * 9.0), seed * 7.0);
		// o gás é torcido duas vezes por um ruído lido em outra direção: filamentos soltos, sem curvas de nível paralelas
		vec3 w = vec3(fbm3(p * 0.9), fbm3(TURN * p * 0.9 + 4.7), fbm3(TURN * TURN * p * 0.9 + 9.1));
		vec3 q = p + w * 0.75;
		vec3 w2 = vec3(noise1(q * 2.1 + 2.3), noise1(TURN * q * 2.1 + 6.1), noise1(TURN * TURN * q * 2.1 + 1.9)) * 0.6;
		q += w2 * 0.16;
		// contorno rasgado: a nuvem acaba onde o gás acaba, nunca num círculo
		float shape = 0.62 - r * 1.15 + w.x * 1.1 + w2.y * 0.55;
		float body = smoothstep(0.0, 0.85, shape) * smoothstep(1.0, 0.62, r);
		float dens = 0.0;
		float glow = 0.0;
		float dark = 0.0;
		mat3 turned = mat3(1.0);
		for (int i = 0; i < 3; i++) { // três folhas de profundidade, cada uma lida em outra direção
			vec3 s = turned * q * (1.0 + float(i) * 0.35) + float(i) * 5.3;
			float d = max(fbm5(s * 1.5) + 0.26, 0.0) * body;
			float thread = 1.0 - min(abs(fbm3(s * 1.9 + 3.3)) * 3.0, 1.0);
			glow += d * d * 2.4 + d * thread * thread * thread * 0.40 + body * body * 0.10;
			dens += d;
			dark += smoothstep(0.10, 0.42, fbm3(s * 1.2 + 7.7)) * body;
			turned = TURN * turned;
		}
		// miolo quente e claro, bordas na cor do gás, um véu frio só onde ele rareia
		vec3 cold = mix(tint, vec3(0.16, 0.34, 0.80), 0.55);
		vec3 gas = mix(cold, tint, smoothstep(0.05, 0.60, shape + w2.x * 0.5));
		gas = mix(gas, vec3(1.0, 0.86, 0.76), smoothstep(0.65, 1.40, shape + glow * 0.35) * 0.5);
		vec3 col = gas * glow * 0.42 * exp(-dark * 0.85);
		float a = clamp(dens * 0.10 + dark * 0.15 * body, 0.0, 0.7);
		COLOR = vec4(sqrt(max(col, vec3(0.0)) * 0.5) + dither(FRAGCOORD.xy) / 255.0 * step(0.002, body), a);
	}
}
