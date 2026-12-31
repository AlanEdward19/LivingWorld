// #692: o céu que responde: nuvens em espiral com o olho aceso e relâmpagos por dentro, deitadas sobre a cena. Vista de cima (isométrica) fica
// rala, para não tampar a cidade. p0.y = raio (u); p0.z = relâmpago agora 0..1.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
#include "common.gdshaderinc"
varying float above;

void vertex() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	vec3 world = MODEL_MATRIX[3].xyz + vec3(p.x, 0.0, p.y) * p0.y;
	world.y += (0.16 - 0.30 * r * r) * p0.y * 0.6 + exp(-r * r * 30.0) * p0.y * 0.10; // funil raso: a borda desce, o olho sobe
	vec3 view = to_camera(INV_VIEW_MATRIX, PROJECTION_MATRIX, MODEL_MATRIX[3].xyz);
	above = smoothstep(-0.02, 0.12, view.y);
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	float a = atan(p.y, p.x);
	float t = fx.x * 0.35;
	float twist = a + 2.1 * log(r + 0.10) - t * (0.35 + 0.10 / (r + 0.25));
	vec2 q = vec2(cos(twist), sin(twist)) * (r * 1.1 + 0.25);
	float n1 = noise4(q * 0.55 + misc.z).r;
	float n2 = noise4(p * 1.3 + q * 0.5 + misc.z * 2.0 + t * 0.05).r; // tufos que não giram junto: nuvem, não risco
	float arm = 0.5 + 0.5 * cos(twist * 3.0);
	float dens = smoothstep(0.30, 0.78, n1 * 0.62 + n2 * 0.38 + arm * 0.16);
	float ring = smoothstep(0.04, 0.20, r) * smoothstep(1.0, 0.62, r);
	float light = clamp((n2 - n1) * 1.6 + 0.5, 0.0, 1.0);
	float eye = exp(-r * r * 34.0);
	float flash = p0.z * smoothstep(0.45, 0.9, noise4(q * 0.5 + floor(fx.x * 5.0) * 0.17).r);
	float vein = smoothstep(0.86, 0.98, noise4(q * 0.8 + floor(fx.x * 9.0) * 0.31).g) * p0.z;
	vec3 cloud = mix(c1.rgb * 0.06, c1.rgb * 0.42 + 0.03, light);
	cloud += c0.rgb * (exp(-r * 5.0) * 0.9 + arm * dens * 0.14) * fx.w;
	cloud += mix(c0.rgb, vec3(1.0), 0.5) * (flash * 0.9 + vein * 3.0) * fx.w;
	float cover = dens * ring * 0.94;
	float on = fx.z * mix(1.0, 0.16, above);
	ALBEDO = (cloud * cover + mix(c0.rgb, vec3(1.0), 0.30) * eye * (0.55 + 0.75 * n2) * fx.w) * on;
	ALPHA = clamp((cover + eye * 0.6) * on, 0.0, 1.0);
}
