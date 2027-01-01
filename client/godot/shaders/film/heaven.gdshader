shader_type sky;
// #1369: o céu de um filme: duas cores, estrelas, uma faixa de galáxia e até um sol, pelo dado.
uniform vec3 top : source_color = vec3(0.01, 0.015, 0.05);
uniform vec3 low : source_color = vec3(0.03, 0.03, 0.08);
uniform float stars = 1.0;
uniform vec3 band : source_color = vec3(0.35, 0.28, 0.55);
uniform vec3 sun_at = vec3(0.0, 0.3, -1.0);
uniform vec3 sun : source_color = vec3(1.0, 0.8, 0.5);
uniform float sun_size = 0.0; // raio em graus; 0 = sem sol

float hash(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.x + p.y) * p.z);
}

float noise(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(hash(i), hash(i + vec3(1, 0, 0)), f.x), mix(hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)), f.x), f.y),
		mix(mix(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), f.x), mix(hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}

void sky() {
	vec3 d = EYEDIR;
	vec3 color = mix(low, top, pow(clamp(d.y * 1.15 + 0.08, 0.0, 1.0), 0.55));
	if (stars > 0.0) {
		vec3 grid = d * 95.0;
		vec3 cell = floor(grid);
		float seed = hash(cell);
		float spot = 1.0 - smoothstep(0.02, 0.26, length(fract(grid) - 0.5 - 0.25 * (vec3(hash(cell + 3.0), hash(cell + 5.0), hash(cell + 9.0)) - 0.5)));
		color += mix(vec3(0.7, 0.82, 1.0), vec3(1.0, 0.86, 0.68), hash(cell + 1.0)) * spot * step(0.93, seed) * stars * (0.4 + 2.2 * pow(fract(seed * 91.0), 3.0));
		float way = exp(-pow(dot(d, normalize(vec3(0.35, 0.85, 0.4))) * 3.2, 2.0));
		color += band * way * (0.10 + 0.34 * noise(d * 5.0) * noise(d * 13.0)) * stars;
	}
	if (sun_size > 0.0) {
		float apart = degrees(acos(clamp(dot(d, normalize(sun_at)), -1.0, 1.0)));
		color += sun * (smoothstep(sun_size * 1.05, sun_size * 0.92, apart) * 3.0 + 0.55 * exp(-apart / (sun_size * 2.6)));
	}
	COLOR = color;
}
