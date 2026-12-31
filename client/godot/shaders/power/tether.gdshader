// #692: a teia. p0.w = estilo: 0 o fio (corda de fios trançados que voa até o alvo, treme e pende), 1 a teia aberta onde prendeu, 2 a que abraça uma pessoa
// (#1124; malha "ball", p1.xyz = meia largura, altura e fundura; sobe dos joelhos aos ombros com fx.y).
// Fio: p0.xyz = até o alvo (u); p1.x = quanto já chegou 0..1; p1.y = folga (u). Teia: p1.y = meio tamanho (u); a base do nó dá o plano;
// p0.xyz e p1.z = quanto de superfície há à esquerda, à direita, acima e abaixo do ponto (u): a teia se estica só até a beira dela.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, skip_vertex_transform;
#include "common.gdshaderinc"
varying float along;
varying float len;
varying vec3 round_at;

void vertex() {
	vec3 base = MODEL_MATRIX[3].xyz;
	vec3 world;
	if (p0.w < 0.5) {
		len = max(length(p0.xyz), 0.01);
		vec3 axis = p0.xyz / len;
		float k = UV.x * p1.x;
		along = k * len;
		vec3 view = to_camera(INV_VIEW_MATRIX, PROJECTION_MATRIX, base + p0.xyz * 0.5);
		vec3 side = ribbon_side(axis, view);
		world = base + p0.xyz * k;
		world.y -= 4.0 * p1.y * k * (1.0 - k);
		float shiver = exp(-fx.x * 3.2) * 0.35 + (1.0 - step(0.999, p1.x)) * 0.25; // chicoteia ao sair e assenta
		world += side * sin(k * len * 2.6 - fx.x * 34.0) * shiver * misc.x * 5.0 * k * (1.0 - k) * 4.0;
		world += side * (UV.y * 2.0 - 1.0) * misc.x * (1.0 + 0.8 * smoothstep(0.88, 1.0, k) + 0.5 * smoothstep(0.08, 0.0, k));
	} else if (p0.w > 1.5) {
		along = 0.0;
		len = 1.0;
		round_at = normalize(VERTEX);
		world = base + mat3(MODEL_MATRIX) * (round_at * p1.xyz);
	} else {
		along = 0.0;
		len = 1.0;
		world = base + (normalize(MODEL_MATRIX[0].xyz) * (UV.x * 2.0 - 1.0) + normalize(MODEL_MATRIX[1].xyz) * (1.0 - UV.y * 2.0)) * p1.y;
	}
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

void fragment() {
	float shade;
	float cover;
	float shine = 0.0;
	float dark = 0.0;
	if (p0.w < 0.5) {
		float y = UV.y * 2.0 - 1.0;
		float a = along * 9.0 / max(misc.x * 8.0, 0.3);
		shade = 0.0;
		cover = 0.0;
		for (int i = 0; i < 3; i++) { // três fios trançados, cada um com luz de lado
			float ph = a + float(i) * 2.0944;
			float c = sin(ph) * 0.52;
			float d = (y - c) / 0.36;
			float in_ = smoothstep(1.0, 0.7, abs(d));
			float front = 0.62 + 0.38 * cos(ph);
			shade = mix(shade, front * (0.70 + 0.30 * -d), in_ * step(0.0, front - shade * 0.5));
			cover = max(cover, in_);
		}
		shine = exp(-pow(fract(along * 0.12 - fx.x * 1.2) - 0.5, 2.0) * 90.0) * cover * 0.5;
	} else if (p0.w > 1.5) {
		float turn = atan(round_at.x, round_at.z) / 6.28318;
		float h = asin(clamp(round_at.y, -1.0, 1.0)) / 3.14159 + 0.5; // 0 embaixo, 1 em cima
		float wob = 0.035 * sin(turn * 25.13 + misc.z * 6.0);
		float near = 1.0;
		for (int i = 0; i < 2; i++) { // duas voltas cruzadas e, por cima, as faixas que apertam
			float s = i == 0 ? 1.0 : -1.0;
			near = min(near, abs(fract(turn * 3.0 * s + h * 4.0 + wob) - 0.5) * 0.25);
		}
		near = min(near, abs(fract(h * 7.0 + wob * 2.0 + turn) - 0.5) / 7.0);
		float px = fwidth(h) * 0.8;
		cover = smoothstep(0.013 + px, 0.004, near);
		dark = smoothstep(0.034, 0.013, near) * (1.0 - cover) * 0.40;
		float up = smoothstep(fx.y * 1.05 + 0.02, fx.y * 1.05 - 0.04, h) * smoothstep(0.04, 0.12, h) * smoothstep(0.98, 0.90, h); // sobe enrolando
		cover *= up;
		dark *= up;
		shade = 0.75 + 0.2 * round_at.y;
	} else {
		vec2 p = UV * 2.0 - 1.0;
		vec2 way = p / max(length(p), 0.0001);
		float wall = min((way.x < 0.0 ? p0.x : p0.y) / max(abs(way.x), 0.001), (way.y < 0.0 ? p0.z : p1.z) / max(abs(way.y), 0.001));
		float r = length(p) / max(fx.y, 0.05) / clamp(wall / p1.y, 0.10, 1.0);
		float ang = atan(p.y, p.x);
		float arms = 9.0;
		float sector = fract(ang / 6.28318 * arms + misc.z) - 0.5;
		float px = fwidth(length(p)) * 1.2;
		float reach = 0.72 + 0.28 * hash1(floor(ang / 6.28318 * arms + misc.z) + 3.0);
		float spoke = smoothstep(0.024 + px, 0.0, abs(sector) * r * 6.28318 / arms) * step(r, reach);
		float sag = r + 0.16 * r * (0.25 - sector * sector) * 1.6; // os aros cedem entre os raios
		float ring = 0.0;
		for (int i = 1; i <= 5; i++) { ring = max(ring, smoothstep(0.018 + px, 0.0, abs(sag - float(i) * 0.165))); }
		ring *= step(r, reach * 0.95);
		float blob = smoothstep(0.13, 0.08, r);
		cover = clamp(max(max(spoke, ring * 0.85), blob), 0.0, 1.0);
		shade = 0.92;
		// sombra fina em volta dos fios: a teia clara se lê também na parede clara
		float near = min(abs(sector) * r * 6.28318 / arms, 1.0);
		for (int i = 1; i <= 5; i++) { near = min(near, abs(sag - float(i) * 0.165)); }
		dark = smoothstep(0.065, 0.015, near) * step(r, reach) * (1.0 - cover) * 0.42;
	}
	vec3 col = mix(c1.rgb, c0.rgb, shade) * (0.55 + 0.45 * shade) + c2.rgb * shine;
	float on = fx.z;
	ALBEDO = col * cover * on * min(fx.w, 1.4);
	ALPHA = max(cover, dark) * on;
}
