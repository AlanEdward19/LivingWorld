// #692: no chão. p0.x = estilo: 0 marca (chão queimado com rachaduras em brasa que esfriam), 1 anel da onda que corre, 2 clarão sob a aura
// com anéis de vento, 4 geada que cresce do meio para fora em cristais (#1369), 3 círculo traçado (transformação, portal). p0.y = meio lado do quadro (u); p0.z = quanto ainda está quente 0..1.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, skip_vertex_transform;
#include "common.gdshaderinc"

void vertex() {
	vec3 world = MODEL_MATRIX[3].xyz + (MODEL_MATRIX[0].xyz * (UV.x * 2.0 - 1.0) + MODEL_MATRIX[2].xyz * (UV.y * 2.0 - 1.0)) * p0.y;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	float a = atan(p.y, p.x) / 6.28318;
	float t = fx.x;
	float s = misc.z * 5.0;
	vec3 col = vec3(0.0);
	float cover = 0.0;
	if (p0.x < 0.5) {
		float n = noise4(p * 0.30 + s).r;
		float fine = noise4(p * 0.9 + s).a;
		float ray = noise4(vec2(a * 2.0 + s, 0.31)).a;
		float shape = r + (n - 0.5) * 0.45 - (ray - 0.5) * 0.55 * smoothstep(0.2, 0.9, r);
		float burn = smoothstep(0.86, 0.30, shape);
		float crack = noise4(p * 0.55 + s * 1.3 + (n - 0.5) * 0.10).b; // borda das células
		float line = smoothstep(0.17, 0.02, crack) * smoothstep(0.78, 0.25, shape);
		float glow = line * p0.z * (0.65 + 0.35 * sin(t * 3.0 + n * 20.0));
		float pool = exp(-r * r * 9.0) * p0.z * p0.z;
		col = vec3(0.012, 0.010, 0.009) * burn * (0.6 + fine) + heat(glow) * glow * 2.2 * fx.w + heat(pool) * pool * 1.3 * fx.w;
		cover = burn * (0.62 + 0.3 * fine) + glow * 0.3;
	} else if (p0.x < 1.5) {
		float at = fx.y * 0.9;
		float n = noise4(vec2(a * 3.0 + s, r * 0.4 - t * 0.2)).r;
		float d = r - at + (n - 0.5) * 0.10;
		float front = smoothstep(0.05, 0.0, d) * smoothstep(-0.32, 0.0, d);
		float line = exp(-pow(d * 26.0, 2.0));
		float out_ = 1.0 - fx.y;
		col = (mix(c0.rgb, vec3(1.0), 0.55) * line * 1.7 + c0.rgb * front * 0.55 * (0.4 + n)) * out_ * fx.w;
		cover = clamp((line * 0.45 + front * 0.22) * out_, 0.0, 1.0);
	} else if (p0.x < 2.5) {
		float ring = 0.0;
		for (int i = 0; i < 2; i++) {
			float k = fract(t * 0.75 + float(i) * 0.5 + misc.z);
			float n = noise4(vec2(a * 4.0 + s + float(i) * 0.4, k * 0.3)).r;
			ring += exp(-pow((r - 0.22 - k * 0.72 + (n - 0.5) * 0.12) * 16.0, 2.0)) * (1.0 - k) * smoothstep(0.35, 0.65, n) * smoothstep(0.0, 0.15, k);
		}
		float pool = exp(-r * r * 6.5);
		float lick = noise4(vec2(a * 3.0 + s, r * 0.35 - t * 0.55)).r;
		float flame = smoothstep(0.62, 0.20, r + (lick - 0.5) * 0.55) * smoothstep(0.05, 0.30, r);
		col = (c0.rgb * pool * 0.55 + heat(flame * 0.6) * flame * 0.45 + mix(c0.rgb, vec3(1.0), 0.4) * ring * 0.8) * fx.w;
		cover = clamp(pool * 0.15 + flame * 0.2 + ring * 0.25, 0.0, 1.0);
	} else if (p0.x > 3.5) {
		float n = noise4(p * 0.35 + s).r;
		float crack = noise4(p * 0.8 + s).b;
		float fern = noise4(p * 1.3 - s).g;
		float shape = r + (n - 0.5) * 0.55 - (fern - 0.5) * 0.25;
		float film = smoothstep(fx.y * 0.95, fx.y * 0.95 - 0.35, shape);
		float crystal = smoothstep(0.16, 0.02, crack) + smoothstep(0.62, 0.9, fern) * 0.7;
		float glint = step(0.93, noise4(p * 3.1 + s).a) * (0.5 + 0.5 * sin(t * 5.0 + n * 40.0));
		col = (mix(c0.rgb, vec3(1.0), 0.45) * (0.45 + 0.35 * n) + vec3(0.55) * crystal + vec3(1.2) * glint) * film;
		cover = film * (0.5 + 0.35 * crystal);
	} else {
		float px = fwidth(r) * 1.5;
		float turn = a + t * 0.05;
		float outer = smoothstep(0.012 + px, 0.0, abs(r - 0.90)) + smoothstep(0.006 + px, 0.0, abs(r - 0.84));
		float inner = smoothstep(0.010 + px, 0.0, abs(r - 0.56));
		float ticks = smoothstep(0.42, 0.58, abs(fract(turn * 48.0) * 2.0 - 1.0)) * step(0.86, r) * step(r, 0.885);
		float spoke = 0.0;
		for (int i = 0; i < 3; i++) { // dois triângulos com o mesmo giro: a estrela de seis pontas fica inteira
			float k = float(i) / 3.0;
			for (int up = 0; up < 2; up++) {
				float w = (k + float(up) * 0.16667 - t * 0.05) * 6.28318;
				float away = dot(p, vec2(cos(w), sin(w))) - 0.415; // distância à reta do lado, na medida do chão: o traço tem a mesma grossura inteiro
				spoke += smoothstep(0.010 + fwidth(away) * 1.5, 0.0, abs(away)) * step(r, 0.83);
			}
		}
		float seen = smoothstep(0.0, 0.08, fx.y * 1.25 - fract(a + 0.5)) ; // o traço se desenha em volta
		float line = clamp(outer + inner + ticks + spoke, 0.0, 1.0) * seen;
		float pool = exp(-r * r * 3.0) * 0.28;
		col = (mix(c0.rgb, vec3(1.0), 0.22) * line * 1.35 + c1.rgb * pool) * fx.w;
		cover = clamp(line * 0.7 + pool * 0.2, 0.0, 1.0);
	}
	float on = fx.z * smoothstep(1.0, 0.93, r);
	ALBEDO = col * on;
	ALPHA = clamp(cover * on, 0.0, 0.96);
}
