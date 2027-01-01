shader_type spatial;
// #1369: a rodovia (`highway_layer.gd`): uma fita que acompanha a curva. UV = (células do meio para a direita, células ao longo), UV2 = (meia largura, 1 = avenida de entrada),
// COLOR = (abertura à esquerda, à direita, retorno no canteiro).
render_mode diffuse_burley, specular_schlick_ggx, cull_disabled;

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
	float along = UV.y;
	float h = UV2.x;
	bool town = UV2.y > 0.5;
	float soft = max(max(fwidth(UV.x), fwidth(UV.y)) * 0.7, 0.0005);
	float far = clamp(soft * 6.0, 0.0, 1.0);
	float open = UV.x < 0.0 ? COLOR.r : COLOR.g;
	float middle = 0.62 * clamp((h - 2.6) / 1.4, 0.0, 1.0) * (1.0 - step(0.5, COLOR.b)); // o canteiro do meio
	float walk = town ? 1.15 : 0.0;
	float edge = h - walk - (town ? 0.12 : mix(0.14, 0.95, clamp((h - 2.0) / 2.0, 0.0, 1.0))); // a linha da beira; depois dela, o acostamento
	float lanes = max(1.0, floor((edge - middle) / 1.45));
	float lane = (edge - middle) / lanes;
	float grain = mix(noise(spot * 38.0), 0.5, far);
	float rough = 0.9;
	vec3 color = vec3(0.070, 0.072, 0.077) * (0.82 + 0.36 * grain) * (0.88 + 0.24 * noise(spot * 0.3));
	float track = abs(fract((u - middle) / lane) - 0.5); // o trilho mais escuro por onde passam as rodas
	color *= 1.0 - 0.16 * band(track, 0.16, 0.3, 0.05) * step(middle, u) * step(u, edge);
	color *= 1.0 - 0.2 * smoothstep(0.74, 0.76, noise(spot * vec2(0.3, 0.42) + 5.0)); // remendo
	color *= 1.0 - 0.5 * band(fract(along / 9.0) * 9.0, 0.0, 0.035, soft) * (1.0 - far); // a junta do asfalto
	float worn = 0.66 + 0.34 * noise(spot * 9.0);
	if (u > h) { // a beira de brita, que acaba em ponta no capim
		float out_ = (u - h) / 1.4;
		if (noise(spot * 3.1) * 0.7 + 0.25 < out_) { discard; }
		color = mix(vec3(0.30, 0.27, 0.22), vec3(0.24, 0.21, 0.14), out_) * (0.7 + 0.6 * mix(noise(spot * 24.0), 0.5, far));
		rough = 1.0;
	} else if (walk > 0.0 && u > h - walk && open < 0.5) { // a calçada da avenida
		vec2 slab = fract(vec2(u, along) * 1.3333);
		vec2 seam = min(slab, 1.0 - slab);
		color = vec3(0.40, 0.39, 0.365) * (0.88 + 0.16 * hash(floor(vec2(UV.x, along) * 1.3333)));
		color *= 1.0 - 0.35 * (1.0 - smoothstep(0.012, 0.02 + soft, min(seam.x, seam.y))) * (1.0 - far);
		color = mix(vec3(0.55, 0.54, 0.51), color, smoothstep(0.1 - soft, 0.1 + soft, u - h + walk));
	} else if (u < middle) { // a grama do canteiro, com a guia
		color = mix(vec3(0.105, 0.17, 0.05), vec3(0.2, 0.22, 0.075), noise(spot * 1.7)) * (0.75 + 0.5 * mix(noise(spot * 30.0), 0.5, far));
		color = mix(color, vec3(0.5, 0.49, 0.46), smoothstep(middle - 0.12 - soft, middle - 0.12 + soft, u));
		rough = 1.0;
	} else {
		float white = band(u, edge - 0.07, edge + 0.03, soft) * (open > 0.5 ? step(fract(along / 1.6), 0.5) : 1.0);
		float yellow = 0.0;
		if (middle > 0.05) { yellow = band(u, middle + 0.08, middle + 0.16, soft); }
		else if (COLOR.b < 0.5) { yellow = band(u, 0.05, 0.11, soft); }
		float dashes = band(fract(along / 6.0), 0.0, 0.4, soft / 6.0);
		for (float i = 1.0; i < lanes; i += 1.0) {
			float line = middle + lane * i;
			white += band(u, line - 0.045, line + 0.045, soft) * dashes;
		}
		if (!town && u > edge + 0.03) { color *= 1.22; } // o acostamento, de asfalto mais claro
		color = mix(color, vec3(0.74, 0.74, 0.71), clamp(white, 0.0, 1.0) * worn);
		color = mix(color, vec3(0.76, 0.48, 0.06), clamp(yellow, 0.0, 1.0) * worn);
		float stud = length(vec2(u - edge - 0.02, (fract(along / 3.0) - 0.5) * 3.0)); // a tachinha refletiva
		color = mix(color, vec3(0.85, 0.7, 0.2), (1.0 - smoothstep(0.05, 0.05 + soft, stud)) * (town ? 0.0 : 1.0) * (1.0 - far));
	}
	color *= 1.0 - 0.4 * wet;
	rough = mix(rough, 0.28, wet * (0.5 + 0.5 * noise(spot * 0.8)) * step(middle, u) * step(u, h));
	color = mix(color, vec3(0.82, 0.85, 0.9), snow);
	ALBEDO = color;
	ROUGHNESS = rough;
	SPECULAR = 0.35;
}
