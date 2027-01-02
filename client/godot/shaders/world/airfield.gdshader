shader_type spatial;
// #1505: a pista que não é rua: de pouso (`runway`), de manobra (`taxiway`) e de atletismo (`track`). UV = (células do meio para a direita, células ao longo),
// UV2 = (meia largura, comprimento inteiro).
render_mode diffuse_burley, specular_schlick_ggx, cull_disabled;

uniform int kind = 0; // 0 pouso, 1 manobra, 2 atletismo
uniform float wet = 0.0;
uniform float snow = 0.0;

varying vec2 spot;

float hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
}

float band(float v, float a, float b, float soft) {
	return smoothstep(a - soft, a + soft, v) * (1.0 - smoothstep(b - soft, b + soft, v));
}

void vertex() {
	spot = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
}

void fragment() {
	float u = abs(UV.x);
	float h = UV2.x;
	float soft = max(max(fwidth(UV.x), fwidth(UV.y)) * 0.7, 0.0005);
	float far = clamp(soft * 6.0, 0.0, 1.0);
	float end = min(UV.y, UV2.y - UV.y); // células até a cabeceira mais perto
	float grain = mix(noise(spot * 38.0), 0.5, far);
	float worn = 0.72 + 0.28 * noise(spot * 7.0);
	float rough = 0.9;
	vec3 color;
	if (u > h) {
		if (noise(spot * 3.1) * 0.7 + 0.25 < (u - h) / 1.4) { discard; }
		color = vec3(0.26, 0.24, 0.18) * (0.7 + 0.6 * grain);
		rough = 1.0;
	} else if (kind == 2) { // a borracha vermelha, com as oito raias
		color = mix(vec3(0.36, 0.085, 0.05), vec3(0.43, 0.115, 0.07), noise(spot * 0.9)) * (0.84 + 0.32 * grain);
		float wide = h * 2.0 - 0.5;
		float lane = wide / 8.0;
		float from = UV.x + h - 0.25;
		float line = abs(fract(from / lane + 0.5) - 0.5) * lane;
		color *= 1.0 - 0.14 * band(line, lane * 0.3, lane * 0.5, 0.08) * (1.0 - far);
		float white = (1.0 - smoothstep(0.03, 0.035 + soft, line)) * step(-0.1, from) * step(from, wide + 0.1);
		white = max(white, band(UV.y, 1.0, 1.09, soft));
		white = max(white, band(fract(UV.y / (UV2.y / 4.0)) * UV2.y / 4.0, 1.0, 1.05, soft) * step(0.4, fract(from / lane)) * 0.8);
		color = mix(color, vec3(0.82, 0.81, 0.77), clamp(white, 0.0, 1.0) * worn);
	} else {
		vec2 slab = fract(vec2(UV.x / 2.5, UV.y / 3.33));
		vec2 seam = min(slab, 1.0 - slab) * vec2(2.5, 3.33);
		float tone = hash(floor(vec2(UV.x / 2.5, UV.y / 3.33)));
		color = (kind == 0 ? vec3(0.088, 0.09, 0.094) : vec3(0.20, 0.2, 0.19)) * (0.84 + 0.32 * grain) * (0.9 + 0.14 * tone);
		color *= 1.0 - 0.4 * (1.0 - smoothstep(0.015, 0.02 + soft, min(seam.x, seam.y))) * (1.0 - far);
		float white = 0.0;
		float yellow = 0.0;
		if (kind == 0) {
			float black = band(end, 14.0, 62.0, 9.0) * (1.0 - smoothstep(0.6, 3.2, u)) * (0.5 + 0.5 * noise(vec2(UV.x * 5.0, UV.y * 0.15)));
			color *= 1.0 - 0.62 * black; // a borracha dos pneus na zona de toque
			white = band(u, h - 0.5, h - 0.28, soft);
			white = max(white, band(u, -1.0, 0.16, soft) * step(20.0, end) * band(fract((UV.y - UV2.y * 0.5) / 20.0), 0.2, 0.8, soft / 20.0)); // o eixo
			white = max(white, band(end, 2.0, 9.0, soft) * band(fract(u / 0.84), 0.24, 0.78, soft) * step(0.35, u) * step(u, h - 0.7)); // as teclas da cabeceira
			white = max(white, band(end, 42.0, 50.0, soft) * band(u, 1.3, 2.4, soft)); // a marca de toque
			white = max(white, band(end, 28.0, 34.0, soft) * (band(u, 1.2, 1.5, soft) + band(u, 1.8, 2.1, soft)));
		} else {
			yellow = max(band(u, -1.0, 0.08, soft), max(band(u, h - 0.5, h - 0.42, soft), band(u, h - 0.3, h - 0.22, soft)));
		}
		color = mix(color, vec3(0.76, 0.76, 0.73), clamp(white, 0.0, 1.0) * worn);
		color = mix(color, vec3(0.78, 0.55, 0.05), clamp(yellow, 0.0, 1.0) * worn);
	}
	color *= 1.0 - 0.35 * wet;
	rough = mix(rough, 0.3, wet * (0.5 + 0.5 * noise(spot * 0.8)) * step(u, h));
	ALBEDO = mix(color, vec3(0.82, 0.85, 0.9), snow);
	ROUGHNESS = rough;
	SPECULAR = 0.35;
}
