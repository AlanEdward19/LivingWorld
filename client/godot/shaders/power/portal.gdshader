// #692: o portal: anel em brasa de borda viva e, por dentro, um túnel em espiral com estrelas ao fundo. p0.x = meio tamanho (u); p0.y = abertura 0..1.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
#include "common.gdshaderinc"
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
varying vec2 lean;

void vertex() {
	vec3 center = MODEL_MATRIX[3].xyz;
	vec3 right = normalize(MODEL_MATRIX[0].xyz);
	vec3 up = normalize(MODEL_MATRIX[1].xyz);
	vec3 world = center + (right * (UV.x * 2.0 - 1.0) + up * (1.0 - UV.y * 2.0)) * p0.x;
	vec3 view = to_camera(INV_VIEW_MATRIX, PROJECTION_MATRIX, world);
	vec3 n = normalize(cross(right, up));
	float d = dot(view, n);
	lean = vec2(dot(view, right), -dot(view, up)) / (abs(d) + 0.35); // o fundo se desloca com o olhar: parece fundo de verdade
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	float a = atan(p.y, p.x) / 6.28318;
	float t = fx.x;
	float s = misc.z * 5.0;
	float open = 0.70 * p0.y;
	float lick = noise4(vec2(a * 3.0 + s + t * 0.25, r * 0.4 - t * 0.7)).r;
	float fine = noise4(vec2(a * 8.0 - t * 0.9 + s, r * 0.6)).a;
	float d = r - open + (lick - 0.5) * 0.16 * (0.4 + misc.y);
	float rim = exp(-pow(abs(d) * 17.0, 1.3));
	float flame = smoothstep(0.30, 0.0, d) * step(0.0, d) * smoothstep(0.35, 0.75, lick) * 0.9 + exp(-max(d, 0.0) * 9.0) * step(0.0, d) * 0.3;
	float inside = smoothstep(0.02, -0.03, d);
	vec3 deep = vec3(0.0);
	for (int i = 0; i < 3; i++) { // três camadas de túnel, cada vez mais fundas
		float z = 1.0 + float(i) * 0.7;
		vec2 q = (p - lean * -0.10 * z) / max(open, 0.05);
		float rr = length(q) + 0.02;
		float tw = atan(q.y, q.x) + (1.6 / (rr + 0.25)) * 0.8 - t * (0.9 - float(i) * 0.2);
		float swirl = noise4(vec2(cos(tw), sin(tw)) * rr * 0.32 * z + s + float(i) * 0.37).r;
		float arms = smoothstep(0.42, 0.80, swirl + 0.18 * cos(tw * 3.0));
		deep += mix(c1.rgb, c0.rgb, arms) * arms * (0.40 / z) * smoothstep(0.0, 0.5, rr);
	}
	vec2 sq = (p - lean * -0.35) * 9.0;
	float star = step(0.93, hash1(dot(floor(sq), vec2(7.1, 113.7)))) * smoothstep(0.22, 0.0, length(fract(sq) - 0.5));
	deep += vec3(1.0) * star * 0.9 + c1.rgb * 0.03 + mix(c0.rgb, vec3(1.0), 0.25) * exp(-dot(p, p) / max(open * open * 0.022, 0.0004)) * 0.55; // a saída, longe
	float h = clamp(rim * 0.85 + fine * 0.3 * rim, 0.0, 1.0);
	vec3 col = deep * inside * fx.w + heat(h) * rim * (1.05 + fine * 0.8) * fx.w + mix(c1.rgb, c0.rgb, lick) * flame * 1.1 * fx.w;
	float edge = smoothstep(1.0, 0.9, r);
	edge *= soft_touch(texture(depth_tex, SCREEN_UV).r, SCREEN_UV, INV_PROJECTION_MATRIX, VERTEX.z, p0.x * 0.22);
	ALBEDO = col * fx.z * edge;
	ALPHA = clamp((inside * 0.96 + rim + flame * 0.4) * fx.z * edge, 0.0, 1.0);
}
