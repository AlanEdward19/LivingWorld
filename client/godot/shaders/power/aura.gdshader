// #692: a aura: labaredas que sobem em volta do corpo, com várias pontas, raiz quente, o corpo à vista no meio e raios soltos.
// Um cartão em pé virado para a câmera. p0 = meia largura, altura, camada (0 atrás, 1 na frente), carga 0..1.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
#include "common.gdshaderinc"

void vertex() {
	vec3 base = MODEL_MATRIX[3].xyz;
	vec3 view = to_camera(INV_VIEW_MATRIX, PROJECTION_MATRIX, base + vec3(0.0, p0.y * 0.4, 0.0));
	vec3 right = normalize(cross(vec3(0.0, 1.0, 0.0), view) + vec3(0.0001, 0.0, 0.0));
	vec3 up = normalize(mix(vec3(0.0, 1.0, 0.0), cross(view, right), 0.45)); // inclina meio caminho: de cima não vira uma lâmina
	vec3 flat_view = normalize(vec3(view.x, 0.0, view.z) + vec3(0.0001));
	vec3 world = base + right * (UV.x * 2.0 - 1.0) * p0.x + up * ((1.0 - UV.y) * 1.12 - 0.06) * p0.y;
	world += flat_view * (p0.z > 0.5 ? 0.22 : -0.24) * misc.w;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

float arc(vec2 p, float k, float t) { // um raio curto que pula de lugar
	float beat = floor(t * (7.0 + k * 2.3) + k * 3.7);
	float s = hash1(beat + k * 17.0 + misc.z * 31.0);
	if (s < 0.42) { return 0.0; }
	float y0 = hash1(beat * 1.7 + k) * 0.75;
	float len = 0.16 + 0.24 * hash1(beat * 2.3 + k);
	float along = (p.y - y0) / len;
	float side = hash1(beat * 3.1 + k) > 0.5 ? 1.0 : -1.0;
	float path = side * (0.34 + 0.22 * hash1(beat * 5.1 + k)) * (1.0 - p.y * 0.45);
	float f = p.y * 13.0 + s * 40.0; // quebra em cotovelos retos, como raio de verdade
	float i0 = floor(f);
	path += (mix(hash1(i0 + s * 91.0), hash1(i0 + 1.0 + s * 91.0), fract(f)) - 0.5) * 0.24;
	f *= 2.7;
	i0 = floor(f);
	path += (mix(hash1(i0 + s * 37.0), hash1(i0 + 1.0 + s * 37.0), fract(f)) - 0.5) * 0.07;
	float d = abs(p.x - path);
	float window = smoothstep(0.0, 0.12, along) * smoothstep(1.0, 0.7, along);
	return window * (0.0040 / (d + 0.004) + 0.012 / (d + 0.05)) * 0.55 * smoothstep(0.35, 0.05, d);
}

void fragment() {
	float t = fx.x;
	float y = (1.0 - UV.y) * 1.12 - 0.06;
	vec2 p = vec2(UV.x * 2.0 - 1.0, y);
	float s = misc.z * 9.0 + p0.z * 3.3;
	float rough = 0.35 + 0.65 * misc.y;
	// línguas: a altura da chama muda ao longo da largura (várias pontas, nunca uma só) e sobe com o tempo; a camada fina rasga a borda
	float sway = (textureLod(noise_tex, vec2(p.x * 0.20 + s * 1.3, p.y * 0.34 - t * 0.55), 4.0).r - 0.5) * 1.1 * y; // a língua se curva ao subir
	vec2 q = vec2(p.x + sway, p.y);
	float big = clamp((textureLod(noise_tex, vec2(q.x * 0.30 + s, q.y * 0.16 - t * 0.52), 3.5).r - 0.5) * 1.5 + 0.5, 0.0, 1.0);
	float small = textureLod(noise_tex, vec2(q.x * 0.62 + s * 1.7, q.y * 0.42 - t * 1.10), 2.5).r;
	float spike = textureLod(noise_tex, vec2(q.x * 0.42 + s, q.y * 0.10 - t * 0.70), 3.0).g;
	float side = abs(p.x) / (0.74 + 0.06 * p0.w + (small - 0.5) * 0.30 * rough);
	float dome = pow(max(1.0 - pow(side, 2.6), 0.0), 0.60);
	float top = dome * (0.66 + 0.06 * sin(t * 6.0 + s) + ((big - 0.5) * 1.05 + (spike - 0.45) * 0.55 + (small - 0.5) * 0.45) * rough);
	float e = top - y; // >0 dentro da chama
	float inside = smoothstep(0.0, 0.16, e);
	float rim = smoothstep(0.0, 0.05, e) * smoothstep(0.34, 0.06, e);
	float streak = smoothstep(0.42, 0.90, textureLod(noise_tex, vec2(q.x * 0.9 + s * 2.0, q.y * 0.22 - t * 1.3), 1.5).g);
	float foot = smoothstep(-0.05, 0.24, y + (small - 0.5) * 0.30); // nasce rasgada do chão, sem barra reta
	float root = smoothstep(0.62, 0.0, y); // mais quente embaixo
	float open = p0.z > 0.5 ? smoothstep(0.10, 0.60, abs(p.x)) : 1.0; // na frente do corpo a chama fica só dos lados: ele aparece
	float body = inside * (0.34 + 0.50 * streak + 0.22 * root);
	float h = clamp(rim * 0.42 + body * 0.72, 0.0, 1.0);
	float halo = exp(-max(-e, 0.0) * 9.0) * 0.16 * dome;
	float light = (max(rim * 0.55, body) + rim * 0.25 + halo) * foot * open;
	float edge = smoothstep(1.0, 0.86, abs(p.x)) * smoothstep(1.06, 0.92, y);
	vec3 col = heat(h) * light * 1.25;
	float cover = clamp((inside * (0.52 + 0.30 * streak) + rim * 0.22 + halo * 0.5) * foot * open, 0.0, 0.92); // cobre o céu claro: de dia a cor não lava
	float bolts = 0.0;
	if (misc.y > 0.3) {
		for (int i = 0; i < 4; i++) { bolts += arc(p, float(i), t); }
		bolts *= smoothstep(0.3, 0.8, misc.y) * foot;
	}
	col += mix(c2.rgb, vec3(1.0), 0.35) * bolts * 1.6;
	float layer = p0.z > 0.5 ? 0.55 : 1.0;
	float on = fx.z * edge * layer;
	ALBEDO = col * fx.w * on;
	ALPHA = clamp((cover + bolts * 0.5) * on, 0.0, 0.92);
}
