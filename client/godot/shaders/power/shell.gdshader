// #692: cascas esféricas. p0.x = estilo: 0 onda de choque (só o contorno, que dobra a luz e some; p0.z = 1: cúpula que corre rente ao chão), 1 escudo (favos, borda acesa, ondulação
// do golpe e linha onde encosta na cena). p0.y = raio (u). p1 = de onde veio o golpe (direção) e há quanto tempo (s).
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
#include "common.gdshaderinc"
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
varying vec3 dir;
varying float facing;

void vertex() {
	dir = normalize(VERTEX);
	vec3 world = MODEL_MATRIX[3].xyz + dir * p0.y;
	vec3 view = to_camera(INV_VIEW_MATRIX, PROJECTION_MATRIX, world);
	facing = dot(dir, view);
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

vec2 hex(vec2 p) { // distância à borda do favo e um número por favo
	const vec2 r = vec2(1.0, 1.7320508);
	vec2 a = mod(p, r) - r * 0.5;
	vec2 b = mod(p - r * 0.5, r) - r * 0.5;
	vec2 g = dot(a, a) < dot(b, b) ? a : b;
	vec2 id = p - g;
	vec2 q = abs(g);
	return vec2(0.5 - max(dot(q, normalize(r)), q.x), hash1(dot(id, vec2(3.7, 11.3))));
}

void fragment() {
	float t = fx.x;
	float fres = 1.0 - abs(facing);
	vec3 col;
	float cover;
	if (p0.x < 0.5) {
		float n = noise4(dir.xz * 0.5 + vec2(misc.z, dir.y * 0.4)).r;
		float torn = smoothstep(0.34, 0.66, n + 0.30 * (1.0 - fx.y));
		float line = pow(fres, 11.0) * torn;
		float skin = pow(fres, 3.0) * 0.20 * torn;
		col = mix(c0.rgb, vec3(1.0), 0.6) * line * 2.0 + c0.rgb * skin;
		cover = line * 0.5 + skin * 0.4;
		// no chão a onda é uma cúpula: viva embaixo, rala no alto, e some macia onde encosta em casa ou gente em vez de cortá-las
		float seen = mix(1.0, smoothstep(0.78, 0.06, dir.y), p0.z) * soft_touch(texture(depth_tex, SCREEN_UV).r, SCREEN_UV, INV_PROJECTION_MATRIX, VERTEX.z, p0.y * 0.30);
		col *= seen;
		cover *= seen;
	} else {
		// favos nas seis faces do cubo, sem o aperto dos polos
		vec3 q = abs(dir);
		vec2 face = q.y > q.x && q.y > q.z ? dir.xz / q.y : (q.x > q.z ? dir.zy / q.x : dir.xy / q.z);
		vec2 h = hex(face * (3.4 + p0.y));
		float line = smoothstep(0.055, 0.0, h.x);
		float lit = smoothstep(0.62, 1.0, noise4(dir.xy * 0.25 + vec2(t * 0.10, dir.z * 0.25 + h.y * 0.08)).r + 0.25 * sin(t * 1.7 + h.y * 6.28));
		float rim = pow(fres, 2.4);
		float sweep = exp(-pow((dir.y - (fract(t * 0.33 + misc.z) * 3.0 - 1.5)) * 7.0, 2.0));
		float ripple = 0.0;
		if (p1.w >= 0.0 && p1.w < 0.9) {
			float ang = acos(clamp(dot(dir, normalize(p1.xyz + vec3(0.0001))), -1.0, 1.0));
			ripple = exp(-pow((ang - p1.w * 3.4) * 5.0, 2.0)) * (1.0 - p1.w / 0.9) + exp(-ang * 4.0) * exp(-p1.w * 6.0) * 1.6;
		}
		float raw = texture(depth_tex, SCREEN_UV).r;
		vec4 back = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, raw, 1.0);
		float gap = VERTEX.z - back.z / back.w;
		float touch = gap > 0.0 ? smoothstep(0.16, 0.0, gap) : 0.0;
		float grid = line * (0.10 + rim * 0.55 + lit * 0.35 + sweep * 0.55 + ripple * 1.6);
		float fill = rim * 0.55 + lit * 0.05 + ripple * 0.35 + 0.025;
		float open = smoothstep(fx.y - 0.12, fx.y, dir.y * 0.5 + 0.5); // abre de baixo para cima
		float edge = exp(-pow((dir.y * 0.5 + 0.5 - fx.y) * 34.0, 2.0)) * step(fx.y, 0.999);
		float back_side = FRONT_FACING ? 1.0 : 0.45;
		col = (heat(clamp(rim * 0.6 + ripple * 0.8, 0.0, 1.0)) * fill + mix(c0.rgb, c2.rgb, 0.35) * grid * 1.5 + mix(c0.rgb, vec3(1.0), 0.4) * touch * 1.5);
		col = col * (1.0 - open) * back_side + mix(c0.rgb, vec3(1.0), 0.6) * edge * 1.5;
		cover = clamp((fill * 0.5 + grid * 0.5 + touch * 0.6) * (1.0 - open) * back_side + edge * 0.6, 0.0, 0.8);
	}
	ALBEDO = col * fx.w * fx.z;
	ALPHA = clamp(cover * fx.z, 0.0, 1.0);
}
