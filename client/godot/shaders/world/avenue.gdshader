shader_type spatial;
// #1369: a rua asfaltada numa malha só. `cells` tem um ponto por célula: R = o que é (1 pista, 2 calçada, 3 cimento da quadra; +8 = a rua vai de norte a sul),
// G = posição na largura e largura, B = a quantas células está o cruzamento de um lado e do outro (`avenue_layer.gd`).
render_mode diffuse_burley, specular_schlick_ggx;

uniform sampler2D cells : filter_nearest, repeat_disable;
uniform vec2 origin;
uniform float cell_size = 1.0;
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

int kind_at(ivec2 at) {
	return int(texelFetch(cells, clamp(at, ivec2(0), textureSize(cells, 0) - 1), 0).r * 255.0 + 0.5) & 7;
}

// 1 dentro de [a, b], com a borda suave de um ponto da tela
float band(float v, float a, float b, float soft) {
	return smoothstep(a - soft, a + soft, v) * (1.0 - smoothstep(b - soft, b + soft, v));
}

void vertex() {
	spot = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz / cell_size;
}

void fragment() {
	vec2 local = spot - origin;
	ivec2 at = ivec2(floor(local));
	vec4 raw = texelFetch(cells, clamp(at, ivec2(0), textureSize(cells, 0) - 1), 0) * 255.0 + 0.5;
	int code = int(raw.r);
	int kind = code & 7;
	bool down = code >= 8;
	vec2 uv = fract(local);
	float soft = max(max(fwidth(local.x), fwidth(local.y)) * 0.7, 0.0005);
	float far = clamp(soft * 6.0, 0.0, 1.0);
	vec3 color;
	float rough = 0.92;
	if (kind == 1) {
		float grain = mix(noise(spot * 38.0), 0.5, far);
		color = vec3(0.066, 0.068, 0.073) * (0.8 + 0.4 * grain) * (0.86 + 0.28 * noise(spot * 0.35));
		float patchy = smoothstep(0.74, 0.76, noise(spot * vec2(0.42, 0.31) + 11.0)); // remendo do asfalto
		color *= 1.0 - 0.22 * patchy;
		int g = int(raw.g);
		int b = int(raw.b);
		float wide = float(g & 15);
		float ahead = float(b >> 4);
		float behind = float(b & 15);
		if (wide > 0.5) {
			float across = float(g >> 4) + (down ? uv.x : uv.y); // de 0 a `wide`
			float on = down ? local.y : local.x;
			float step_in = down ? uv.y : uv.x;
			float to_ahead = ahead - step_in; // células até a beira do cruzamento
			float to_behind = behind - 1.0 + step_in;
			float gate = min(to_ahead, to_behind);
			float worn = 0.62 + 0.38 * noise(spot * 9.0);
			float white = 0.0;
			float yellow = 0.0;
			float middle = across - wide * 0.5;
			float bay = wide > 6.5 && wide < 9.5 ? 1.7 : 0.0; // #214: na avenida, a fila de vagas junto do meio-fio (2,5 m)
			if (wide > 2.5) {
				float side = min(across, wide - across);
				white += band(side, bay + 0.13, bay + 0.19, soft) * step(1.25, gate);
				float stall = abs(fract(on / 4.0) - 0.5) * 4.0; // uma vaga a cada 6 m
				white += bay > 0.0 ? band(stall, -1.0, 0.035, soft) * band(side, 0.1, bay + 0.13, soft) * step(3.0, gate) : 0.0;
				float dashes = gate < 5.0 ? 1.0 : band(fract(on / 3.0), 0.0, 0.55, soft / 3.0);
				yellow += band(abs(middle), 0.035, 0.085, soft) * step(1.55, gate) * (gate < 5.0 ? 1.0 : 0.0);
				yellow += band(abs(middle), -1.0, 0.045, soft) * dashes * step(5.0, gate);
				white += band(gate, 0.18, 1.0, soft) * band(fract(across * 1.6 + 0.2), 0.0, 0.5, soft * 1.6) * band(across, 0.12, wide - 0.12, soft); // a faixa de pedestre
				// mão direita: quem vai para baixo (ou para a direita) anda do lado de cá do meio
				bool forward = down ? middle < 0.0 : middle > 0.0;
				float to_line = forward ? to_ahead : to_behind;
				white += band(to_line, 1.25, 1.5, soft) * step(0.1, abs(middle)); // a linha de parada
				float lane = abs(abs(middle) - (wide * 0.5 - bay) * 0.5);
				float far_line = to_line - 2.4; // a seta
				float head = band(far_line, 0.0, 0.5, soft) * (1.0 - smoothstep(far_line * 0.55 - soft, far_line * 0.55 + soft, lane));
				float shaft = band(far_line, 0.5, 1.5, soft) * (1.0 - smoothstep(0.06 - soft, 0.06 + soft, lane));
				white += head + shaft;
			}
			color = mix(color, vec3(0.72, 0.72, 0.69), clamp(white, 0.0, 1.0) * worn);
			color = mix(color, vec3(0.74, 0.47, 0.06), clamp(yellow, 0.0, 1.0) * worn);
			float hole = length(vec2(middle - 0.9, fract(on / 13.0) * 13.0 - 6.5));
			color = mix(color, vec3(0.05), (1.0 - smoothstep(0.2 - soft, 0.2 + soft, hole)) * (1.0 - far) * step(3.0, wide)); // a tampa do bueiro
		}
		rough = 0.88 - 0.05 * grain;
	} else if (kind == 0) {
		discard;
	} else {
		vec2 slab = fract(local * 1.3333);
		vec2 seam = min(slab, 1.0 - slab);
		float tone = hash(floor(local * 1.3333));
		color = vec3(0.40, 0.39, 0.365) * (0.88 + 0.16 * tone) * (0.9 + 0.2 * noise(spot * 1.7));
		color *= 1.0 - 0.35 * (1.0 - smoothstep(0.012, 0.02 + soft, min(seam.x, seam.y))) * (1.0 - far);
		float curb = 1.0;
		if (kind_at(at + ivec2(1, 0)) == 1) { curb = min(curb, 1.0 - uv.x); }
		if (kind_at(at - ivec2(1, 0)) == 1) { curb = min(curb, uv.x); }
		if (kind_at(at + ivec2(0, 1)) == 1) { curb = min(curb, 1.0 - uv.y); }
		if (kind_at(at - ivec2(0, 1)) == 1) { curb = min(curb, uv.y); }
		color = mix(vec3(0.55, 0.54, 0.51), color, smoothstep(0.1 - soft, 0.1 + soft, curb)); // a guia
		color *= mix(0.45, 1.0, smoothstep(0.0, 0.03 + soft, curb));
	}
	color *= 1.0 - 0.4 * wet;
	rough = mix(rough, 0.28, wet * (0.5 + 0.5 * noise(spot * 0.8)));
	color = mix(color, vec3(0.82, 0.85, 0.9), snow);
	ALBEDO = color;
	ROUGHNESS = rough;
	SPECULAR = 0.35;
}
