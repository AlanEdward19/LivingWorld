shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: a galáxia em volume: o raio atravessa a fatia do disco lendo o assado, com bojo em 3D e poeira que escurece o que está atrás.
#include "noise.gdshaderinc"
uniform sampler2D disk_tex : repeat_disable, filter_linear;
uniform sampler2D soft_tex : repeat_disable, filter_linear;
uniform mat3 view_to_galaxy = mat3(1.0);
uniform vec3 eye_at = vec3(0.0, 1.0, 2.0); // câmera no referencial do disco (raios da galáxia)
uniform float presence = 1.0;
uniform float gain = 1.0;
varying vec3 v_ray;
const float SLAB = 0.075;

void vertex() {
	POSITION = vec4(VERTEX.xy, 0.00002, 1.0);
	vec4 p = INV_PROJECTION_MATRIX * vec4(VERTEX.xy, 1.0, 1.0);
	v_ray = p.xyz / p.w;
}

void fragment() {
	vec3 rd = view_to_galaxy * normalize(v_ray);
	vec3 sum = vec3(0.0);
	float through = 1.0;
	// bojo: brilho esférico analítico pela menor distância ao centro
	float along = max(-dot(eye_at, rd), 0.0);
	vec3 close = eye_at + rd * along;
	float cd = length(close * vec3(1.0, 1.55, 1.0));
	float ys = abs(rd.y) < 1e-4 ? 1e-4 * (rd.y < 0.0 ? -1.0 : 1.0) : rd.y;
	float t0 = (-SLAB - eye_at.y) / ys;
	float t1 = (SLAB - eye_at.y) / ys;
	float a = max(min(t0, t1), 0.0);
	float b = max(t0, t1);
	// só dentro do cilindro de raio 1
	float qa = dot(rd.xz, rd.xz);
	float qb = dot(eye_at.xz, rd.xz);
	float qc = dot(eye_at.xz, eye_at.xz) - 1.0;
	float disc = qb * qb - qa * qc;
	if (disc > 0.0 && qa > 1e-9) {
		float s = sqrt(disc);
		a = max(a, (-qb - s) / qa);
		b = min(b, (-qb + s) / qa);
	} else if (qc > 0.0) {
		b = -1.0;
	}
	if (b > a) {
		const int N = 22;
		float dt = (b - a) / float(N);
		float jitter = dither(FRAGCOORD.xy) + 0.5;
		for (int i = 0; i < N; i++) {
			vec3 p = eye_at + rd * (a + dt * (float(i) + jitter));
			float r = length(p.xz);
			float thin = 0.010 + 0.012 * r;
			float h = abs(p.y);
			vec4 d = mix(textureLod(disk_tex, p.xz * 0.5 + 0.5, 0.0), textureLod(soft_tex, p.xz * 0.5 + 0.5, 0.0), smoothstep(0.1, 1.3, h / thin)); // longe do plano o gás é difuso: nada de riscos em pé
			float near = smoothstep(0.16, 0.02, a + dt * float(i)); // de dentro do disco: nuvens de estrelas e de gás, não um véu liso
			if (near > 0.01)
				d.rgb *= 1.0 + near * clamp(noise1(p * 52.0) * 1.5 + noise1(p * 131.0) * 0.9, -0.85, 1.6);
			float glow = exp(-h / thin) / thin + 0.10 * exp(-h / (thin * 4.0)) / thin;
			float dust = d.a * exp(-pow(h / (thin * 0.55), 2.0)) / thin;
			vec3 light = d.rgb * d.rgb * glow * 0.62;
			float eat = exp(-dust * dt * 1.35);
			sum += light * dt * through * vec3(1.0, 1.0, 1.0) * mix(1.0, eat, 0.7);
			through *= eat;
		}
	}
	float core = 0.030 / (cd * cd * 14.0 + 0.030) * exp(-cd * 4.2);
	sum += vec3(1.0, 0.80, 0.55) * core * 1.15 * mix(1.0, through, 0.65);
	sum += vec3(0.75, 0.72, 1.0) * exp(-cd * 3.4) * 0.030; // halo
	float opacity = clamp(1.0 - through, 0.0, 1.0);
	ALBEDO = (sum * gain + dither(FRAGCOORD.xy) * 0.002) * presence;
	ALPHA = opacity * presence;
}
