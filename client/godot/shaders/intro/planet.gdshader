shader_type canvas_item;
// #1374: o planeta da introdução: mar, terra, nuvem, luz do dia e cidades acesas do lado da noite. Um quadrado só, sem textura.
uniform float spin = 0.0;
uniform float show = 1.0;

float hash(vec3 p) {
	p = fract(p * 0.3183099 + 0.1);
	p *= 17.0;
	return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float noise(vec3 x) {
	vec3 i = floor(x);
	vec3 f = fract(x);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(hash(i), hash(i + vec3(1, 0, 0)), f.x), mix(hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)), f.x), f.y),
		mix(mix(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), f.x), mix(hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}

float fbm(vec3 p) {
	p += vec3(31.7, 57.3, 11.9); // o sorteio espelha em volta do zero e entre os eixos
	return noise(p) * 0.52 + noise(p * 2.1) * 0.27 + noise(p * 4.3) * 0.14 + noise(p * 8.7) * 0.07;
}

void fragment() {
	vec2 q = (UV - 0.5) * 2.5; // o disco ocupa 0,8 do quadrado; o resto é o ar em volta
	float r = length(q);
	vec3 sun = normalize(vec3(-0.62, -0.5, 0.6));
	float lit_side = dot(normalize(vec3(q, 0.35)), sun);
	float halo = exp(-max(r - 1.0, 0.0) * 14.0) * (1.0 - smoothstep(1.1, 1.25, r)) * smoothstep(-0.5, 0.7, lit_side);
	vec4 color = vec4(vec3(0.45, 0.82, 0.95), halo * 0.75);
	if (r < 1.0) {
		vec3 n = vec3(q, sqrt(1.0 - r * r));
		vec3 p = vec3(n.x * cos(spin) + n.z * sin(spin), n.y, n.z * cos(spin) - n.x * sin(spin));
		float land = fbm(p * 2.3 + 4.0);
		float shore = smoothstep(0.5, 0.53, land);
		vec3 ground = mix(vec3(0.24, 0.62, 0.42), vec3(0.93, 0.72, 0.42), smoothstep(0.55, 0.7, land));
		ground = mix(ground, vec3(0.95, 0.97, 1.0), smoothstep(0.78, 0.9, abs(p.y)));
		vec3 sea = mix(vec3(0.09, 0.42, 0.62), vec3(0.16, 0.66, 0.74), smoothstep(0.36, 0.5, land));
		vec3 surface = mix(sea, ground, shore);
		float cloud = smoothstep(0.52, 0.72, fbm(p * vec3(3.0, 5.2, 3.0) + spin * 0.5));
		surface = mix(surface, vec3(1.0), cloud * 0.8);
		float day = smoothstep(-0.12, 0.4, dot(n, sun));
		float towns = step(0.8, noise(p * 34.0 + 90.0)) * shore * smoothstep(0.5, 0.62, noise(p * 7.0 + 40.0));
		vec3 night = vec3(0.07, 0.065, 0.19) + vec3(1.0, 0.78, 0.4) * towns * (1.0 - cloud);
		vec3 body = mix(night, surface * (0.45 + 0.65 * max(dot(n, sun), 0.0)), day);
		body += vec3(0.35, 0.75, 0.95) * pow(1.0 - n.z, 3.0) * (0.15 + day * 0.7);
		float edge = 1.0 - smoothstep(1.0 - fwidth(r) * 1.5, 1.0, r);
		color = mix(color, vec4(body, 1.0), edge);
	}
	COLOR = vec4(color.rgb, color.a * show);
}
