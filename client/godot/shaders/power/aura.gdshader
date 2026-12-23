// #692: a aura: labaredas que sobem em volta do corpo, com fio quente na borda, miolo quase vazio (o corpo aparece) e raios soltos.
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
	// línguas: ruído esticado na vertical que sobe; uma segunda camada mais fina e rápida quebra a borda
	float big = noise4(vec2(p.x * 0.42 + s, p.y * 0.30 - t * 0.62)).r;
	float small = noise4(vec2(p.x * 1.15 + s * 1.7, p.y * 0.62 - t * 1.25)).r;
	float spike = noise4(vec2(p.x * 1.9 + s, p.y * 0.22 - t * 0.85)).g;
	float turb = (big - 0.5) * 0.75 + (small - 0.5) * 0.45 + (spike - 0.45) * 0.35;
	float yy = clamp(y - turb * rough * (0.25 + y * 0.85), 0.0, 1.0);
	float w = 0.60 * pow(1.0 - yy, 0.62) * smoothstep(-0.12, 0.10, y) + 0.02;
	w *= 1.0 + 0.05 * sin(t * 9.0 + s) + 0.12 * p0.w;
	float d = (abs(p.x) - w) / max(w, 0.12); // <0 dentro
	d += (small - 0.5) * 0.5 * rough;
	float inside = smoothstep(0.10, -0.18, d);
	float rim = exp(-pow(max(abs(d + 0.13), 0.0) * 5.5, 1.35));
	float streak = smoothstep(0.50, 0.92, noise4(vec2(p.x * 2.6 + s * 2.0, p.y * 0.20 - t * 1.5)).g);
	float fade_top = smoothstep(1.04, 0.55, y);
	float foot = smoothstep(-0.04, 0.17, y + (small - 0.5) * 0.22); // nasce rasgada do chão, sem barra reta
	float body = inside * (0.16 + 0.42 * streak) * (0.55 + 0.45 * (1.0 - y)) * smoothstep(0.02, 0.35, abs(p.x) + y * 0.3); // o miolo fica aberto: o corpo aparece
	float h = rim * 0.95 + body * 0.75;
	float halo = exp(-max(d, 0.0) * 3.2) * 0.16;
	float light = (h * fade_top + halo * fade_top) * foot;
	float edge = smoothstep(1.0, 0.82, abs(p.x)) * smoothstep(1.06, 0.92, y);
	vec3 col = heat(clamp(h * 0.80, 0.0, 1.0)) * light * 1.45;
	float bolts = 0.0;
	if (misc.y > 0.3) {
		for (int i = 0; i < 4; i++) { bolts += arc(p, float(i), t); }
		bolts *= smoothstep(0.3, 0.8, misc.y) * foot;
	}
	col += mix(c2.rgb, vec3(1.0), 0.35) * bolts * 1.6;
	float layer = p0.z > 0.5 ? 0.32 : 1.0;
	float on = fx.z * edge * layer;
	ALBEDO = col * fx.w * on;
	ALPHA = clamp((light * 0.75 + bolts * 0.5) * on, 0.0, 0.85);
}
