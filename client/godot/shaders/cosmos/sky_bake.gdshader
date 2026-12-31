shader_type canvas_item;
render_mode unshaded, blend_disabled;
// #689: assa uma vez a faixa da galáxia vista de dentro (equiretangular): brilho, faixas de poeira, nuvens de estrelas e nebulosas.
// Guarda a raiz da cor: 8 bits bastam no escuro.
#include "noise.gdshaderinc"
uniform float seed = 0.0;
uniform vec3 core_dir = vec3(1.0, 0.0, 0.0);
uniform vec3 pole = vec3(0.0, 1.0, 0.0);

float ridged(vec3 p) {
	float a = 0.0;
	float w = 0.5;
	for (int i = 0; i < 6; i++) {
		a += (1.0 - abs(noise1(p)) * 1.7) * w;
		p = TURN * p * 2.05 + 1.3;
		w *= 0.52;
	}
	return a;
}

void fragment() {
	float lon = (UV.x - 0.5) * 6.2831853;
	float lat = (0.5 - UV.y) * 3.1415927;
	vec3 d = vec3(cos(lat) * cos(lon), sin(lat), -cos(lat) * sin(lon));
	float b = dot(d, pole);
	float core = dot(normalize(d - pole * b), core_dir);
	vec3 s = d * 2.0 + seed;
	vec4 w = noise4(s * 0.9);
	float height = b + w.x * 0.045 + noise1(s * 2.7) * 0.02;
	float thick = mix(0.085, 0.20, smoothstep(0.55, 1.0, core));
	float band = exp(-pow(height / thick, 2.0)) + 0.22 * exp(-abs(height) / (thick * 2.6));
	float clumps = fbm5(s * 3.1 + w.yzw * 0.35);
	float clouds = clamp(0.72 + clumps * 1.5, 0.0, 2.0);
	float bulge = exp(-pow((1.0 - core) * 3.2, 1.2)) * exp(-pow(b / 0.21, 2.0));
	vec3 warm = vec3(1.0, 0.80, 0.58);
	vec3 cool = vec3(0.66, 0.78, 1.0);
	vec3 col = mix(cool, warm, smoothstep(-0.4, 0.9, core)) * band * clouds * (0.050 + 0.060 * smoothstep(-0.3, 1.0, core));
	col += vec3(1.0, 0.76, 0.50) * bulge * 0.22;
	// estrelas sem resolver: grão fino
	float grain = noise1(d * 95.0) * 0.5 + noise1(d * 210.0) * 0.5;
	col *= 1.0 + 0.55 * grain;
	// poeira: rasgos escuros que seguem o plano
	vec3 q = d - pole * b * 0.35;
	float rift = ridged(q * 2.4 + w.yzw * 0.30 + seed);
	float lanes = smoothstep(0.62, 0.92, rift + 0.16 * noise1(q * 9.0)) * exp(-pow((height + 0.012) / (thick * 0.62), 2.0));
	float wisps = smoothstep(0.55, 0.95, ridged(q * 6.0 + 4.0 + w.wyz * 0.4)) * exp(-pow(height / (thick * 1.1), 2.0));
	col *= mix(vec3(1.0), vec3(0.16, 0.10, 0.07), clamp(lanes * 1.05 + wisps * 0.42, 0.0, 0.96));
	// regiões de hidrogênio e reflexos azuis
	float hii = pow(max(noise1(s * 5.5 + 9.0) * 1.6, 0.0), 3.0) * band;
	col += vec3(0.90, 0.40, 0.46) * hii * 0.055 * clamp(0.35 + 1.5 * clumps + 0.8 * ridged(s * 7.0) - 0.55, 0.0, 1.6);
	float blue = pow(max(noise1(s * 3.7 + 21.0) * 1.5, 0.0), 3.0) * exp(-pow(height / 0.30, 2.0));
	col += vec3(0.20, 0.38, 0.95) * blue * 0.022 * clouds;
	// fundo: nunca preto chapado
	col += vec3(0.0022, 0.0030, 0.0058) * (1.0 + 0.9 * fbm3(d * 2.3 + seed + 30.0));
	COLOR = vec4(sqrt(max(col, vec3(0.0))) + dither(FRAGCOORD.xy) / 255.0, 1.0);
}
