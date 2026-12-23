// #692: brilhos de frente para a câmera. p0.x = estilo: 0 orbe (projétil, carga na mão), 1 clarão com raios (explosão, transformação),
// 2 boca do feixe e impacto, 3 olhos. p0.y = meio tamanho (u); p0.z = avanço para a câmera (u), sem mudar o tamanho
// aparente: o cartão sai da frente do chão e do corpo em vez de ser cortado por eles.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
#include "common.gdshaderinc"
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;

void vertex() {
	vec3 center = MODEL_MATRIX[3].xyz;
	vec3 view = to_camera(INV_VIEW_MATRIX, PROJECTION_MATRIX, center);
	vec3 right = normalize(INV_VIEW_MATRIX[0].xyz);
	vec3 up = normalize(INV_VIEW_MATRIX[1].xyz);
	float dist = PROJECTION_MATRIX[3][3] > 0.5 ? 1e6 : length(INV_VIEW_MATRIX[3].xyz - center);
	float ahead = min(p0.z, dist * 0.55);
	vec3 world = center + (right * (UV.x * 2.0 - 1.0) + up * (1.0 - UV.y * 2.0)) * p0.y * (1.0 - ahead / dist) + view * ahead;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	float a = atan(p.y, p.x) / 6.28318;
	float t = fx.x;
	float s = misc.z * 7.0;
	vec3 col = vec3(0.0);
	float cover = 0.0;
	if (p0.x < 0.5) { // orbe: esfera de plasma com veias que giram, coroa em chamas
		float q = r / 0.42;
		float z = sqrt(max(1.0 - q * q, 0.0));
		vec2 sph = vec2(p.x, p.y) / (0.42 * (1.0 + z * 0.9));
		float cell = noise4(sph * 0.42 + vec2(t * 0.55, s)).r;
		float vein = noise4(sph * 0.8 + vec2(-t * 0.8, s + t * 0.3)).g;
		float ball = smoothstep(1.0, 0.90, q);
		float core = smoothstep(0.85, 0.0, q);
		float lick = noise4(vec2(a * 2.0 + s, r * 0.5 - t * 1.1)).r;
		float corona = smoothstep(1.0, 0.36, r + (lick - 0.45) * 0.75 * (0.4 + misc.y)) * (1.0 - ball * 0.6);
		float rimlight = pow(clamp(q, 0.0, 1.0), 4.0) * ball;
		float h = clamp(core * 0.85 + cell * 0.45 * ball + smoothstep(0.55, 0.9, vein) * 0.5 * ball, 0.0, 1.0);
		col = heat(h) * ball * (0.9 + core * 2.4 + rimlight) + mix(c1.rgb, c0.rgb, corona) * corona * 0.95 + c1.rgb * exp(-r * 3.4) * 0.5;
		cover = max(ball * 0.95, corona * 0.45);
	} else if (p0.x < 1.5) { // clarão: disco branco que abre, raios desiguais e anel fino
		float k = fx.y;
		float ray = noise4(vec2(a * 1.0 + s, 0.13 + s)).a * 0.6 + noise4(vec2(a * 3.0 - s, 0.57)).a * 0.6;
		ray = smoothstep(0.52, 0.95, ray);
		float rays = ray * exp(-r * 2.4) * smoothstep(1.0, 0.55, r) * 2.2;
		float disc = exp(-pow(r / (0.16 + 0.32 * k), 2.0) * 1.6);
		float glow = exp(-r * 4.2) * 0.8;
		col = mix(c0.rgb, vec3(1.0), 0.75) * disc * 3.2 + mix(c0.rgb, c2.rgb, 0.4) * rays * 1.6 + c1.rgb * glow * 1.2;
		cover = clamp(disc + rays * 0.35, 0.0, 0.9);
	} else if (p0.x < 2.5) { // boca e impacto: estrela de quatro pontas viva, com labareda em volta
		float lick = noise4(vec2(a * 3.0 + s + t * 0.4, r * 0.4 - t * 2.2)).r;
		float flame = smoothstep(0.80, 0.10, r + (lick - 0.5) * 0.9);
		vec2 q = abs(p);
		float star = 0.018 / (q.y + 0.02) * exp(-q.x * 3.6) + 0.018 / (q.x + 0.02) * exp(-q.y * 4.6);
		float core = exp(-r * r * 26.0);
		col = heat(clamp(flame * 0.62 + core, 0.0, 1.0)) * (flame * 0.95 + core * 2.4) + mix(c0.rgb, vec3(1.0), 0.6) * star * 0.8;
		cover = clamp(flame * 0.55 + core, 0.0, 1.0);
	} else { // olhos: ponto quente com risco horizontal e uma ponta de chama que sobe
		float core = exp(-dot(p * vec2(3.4, 6.5), p * vec2(3.4, 6.5)) * 1.6);
		float streak = exp(-abs(p.y) * 26.0) * exp(-abs(p.x) * 2.6);
		float up = max(-p.y, 0.0);
		float wisp = noise4(vec2(p.x * 0.7 + s, p.y * 0.35 + t * 1.1)).r;
		wisp = smoothstep(0.42, 0.8, wisp) * exp(-abs(p.x) * 5.0) * smoothstep(0.0, 0.12, up) * smoothstep(0.95, 0.2, up);
		col = mix(c0.rgb, vec3(1.0), 0.65) * core * 3.0 + c0.rgb * streak * 1.3 + mix(c1.rgb, c0.rgb, 0.5) * wisp * 1.2 + c1.rgb * exp(-r * 5.0) * 0.5;
		cover = clamp(core + streak * 0.3 + wisp * 0.4, 0.0, 1.0);
	}
	float on = fx.z * smoothstep(1.0, 0.8, r);
	if (p0.x > 0.5 && p0.x < 2.5) { // o clarão grande encosta macio no chão e na parede, sem linha de corte
		vec4 back = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, texture(depth_tex, SCREEN_UV).r, 1.0);
		on *= smoothstep(0.0, p0.y * 0.45, VERTEX.z - back.z / back.w);
	}
	ALBEDO = col * fx.w * on;
	ALPHA = clamp(cover * on, 0.0, 1.0);
}
