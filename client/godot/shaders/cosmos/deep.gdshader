shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, depth_test_disabled, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: o fundo além da galáxia: galáxias distantes; e, no multiverso, a espuma entre os universos.
#include "noise.gdshaderinc"
uniform mat3 view_to_sky = mat3(1.0);
uniform float presence = 1.0;
uniform float foam = 0.0;
uniform float clock = 0.0;
varying vec3 v_ray;

void vertex() {
	POSITION = vec4(VERTEX.xy, 0.00001, 1.0);
	vec4 p = INV_PROJECTION_MATRIX * vec4(VERTEX.xy, 1.0, 1.0);
	v_ray = p.xyz / p.w;
}

vec3 far_galaxies(vec3 d) {
	vec3 sum = vec3(0.0);
	for (int l = 0; l < 2; l++) {
		float f = l == 0 ? 11.0 : 27.0;
		float n = f * 1.7;
		vec2 in_cell;
		vec3 cell = cube_cell(d, n, in_cell); // inteiras na célula: nenhuma sai cortada
		vec3 h = hash33(cell + float(l) * 31.0);
		vec3 k = hash33(cell.yzx + 11.0 + float(l) * 7.0);
		if (k.x > 0.55)
			continue;
		vec3 at = cube_dir(cell, n, 0.32 + 0.36 * h.yz);
		vec3 e = normalize(cross(at, vec3(k.y - 0.5, 1.0, k.z - 0.5)));
		vec3 u = cross(at, e);
		vec2 q = vec2(dot(d, e), dot(d, u)) * f / (0.035 + 0.10 * h.x * h.x);
		q.y *= 1.4 + 3.0 * k.y;
		float r = length(q);
		float a = atan(q.y, q.x);
		float swirl = 0.7 + 0.5 * cos(a * 2.0 + log(r + 0.1) * 4.0);
		vec3 tint = mix(vec3(1.0, 0.70, 0.45), vec3(0.55, 0.70, 1.0), k.z);
		sum += tint * (exp(-r * 1.9) * swirl * 0.35 + exp(-r * r * 7.0) * 0.5) * (0.12 + 0.6 * h.y * h.y);
	}
	return sum;
}

// universos longe demais para ter nome: bolhas de sabão fora de foco, em três distâncias
vec3 far_bubbles(vec3 d) {
	vec3 sum = vec3(0.0);
	for (int l = 0; l < 3; l++) {
		float f = 2.6 + float(l) * 2.9;
		vec3 p = TURN * d * f + float(l) * 7.3 + vec3(clock * 0.0012, 0.0, clock * 0.0009);
		vec3 cell = floor(p);
		for (int k = 0; k < 8; k++) { // as bolhas passam da célula em que nascem
			vec3 c = cell + step(0.5, fract(p)) - vec3(float(k & 1), float((k >> 1) & 1), float((k >> 2) & 1));
			vec3 h = hash33(c + float(l) * 53.0);
			if (h.x > 0.40)
				continue;
			vec3 off = p - (c + 0.5 + (h.yzx - 0.5) * 0.3);
			float size = 0.16 + 0.24 * h.z;
			float across = length(off) / size;
			if (across > 1.3)
				continue;
			float blur = 0.05 + 0.05 * float(l);
			float body = smoothstep(1.0 + blur, 1.0 - blur, across);
			float rim = pow(min(across, 1.0), 7.0);
			vec3 tint = 0.5 + 0.5 * cos(6.2831853 * (h.y + across * 0.35 + vec3(0.0, 0.33, 0.67)));
			tint = mix(tint, vec3(0.35, 0.50, 1.0), 0.55);
			sum += tint * body * (0.006 + 0.060 * rim + 0.055 * exp(-across * across * 26.0)) * (1.0 - 0.25 * float(l));
		}
	}
	return sum;
}

void fragment() {
	vec3 d = view_to_sky * normalize(v_ray);
	vec3 c = far_galaxies(d) * (1.0 - foam * 0.85);
	c += vec3(0.0020, 0.0022, 0.0055) * (1.0 + fbm3(d * 2.0));
	if (foam > 0.0) {
		vec3 p = d * 1.6 + vec3(0.0, clock * 0.0025, 0.0);
		vec4 w = noise4(p);
		vec3 q = p * 2.1 + w.yzw * 0.32;
		float web = 0.0;
		float amp = 0.62;
		for (int i = 0; i < 4; i++) {
			web += pow(1.0 - min(abs(noise1(q)) * 2.1, 1.0), 3.0) * amp;
			q = TURN * q * 2.07 + 1.9;
			amp *= 0.55;
		}
		float mass = clamp(0.5 + w.x * 1.6, 0.0, 1.0);
		vec3 tint = mix(vec3(0.10, 0.16, 0.62), vec3(0.52, 0.12, 0.58), clamp(0.5 + noise1(p * 1.3 + 9.0) * 1.5, 0.0, 1.0));
		c += foam * (tint * (0.020 + 0.115 * web * web * mass) + vec3(0.05, 0.45, 0.55) * pow(web, 5.0) * mass * 0.05);
		c += far_bubbles(d) * foam;
		vec3 h = hash33(floor(d * 90.0));
		c += foam * vec3(0.7, 0.75, 1.0) * step(0.9965, h.x) * smoothstep(0.3, 0.0, length(fract(d * 90.0) - 0.5)) * 0.35;
	}
	c += dither(FRAGCOORD.xy) * 0.0025;
	ALBEDO = max(c, vec3(0.0)) * presence;
}
