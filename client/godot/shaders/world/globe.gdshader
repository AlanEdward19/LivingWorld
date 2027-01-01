shader_type spatial;
// #1369: o globo que gira no alto do jornal: mares, terras e a grade de meridianos, aceso por dentro à noite.
render_mode diffuse_burley, specular_schlick_ggx;

uniform float glow = 0.0;
varying vec3 local;

float hash(vec3 p) {
	p = fract(p * 0.1031);
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

float noise(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(hash(i), hash(i + vec3(1, 0, 0)), f.x), mix(hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)), f.x), f.y),
		mix(mix(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), f.x), mix(hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}

void vertex() {
	local = normalize(VERTEX);
}

void fragment() {
	float turn = TIME * 0.18;
	vec3 p = vec3(local.x * cos(turn) - local.z * sin(turn), local.y, local.x * sin(turn) + local.z * cos(turn));
	float land = noise(p * 2.1 + 7.0) * 0.65 + noise(p * 5.0) * 0.35;
	float soft = max(fwidth(land), 0.004);
	land = smoothstep(0.52 - soft, 0.52 + soft, land);
	vec2 grid = vec2(atan(p.z, p.x) * 12.0 / 6.2832, asin(clamp(p.y, -1.0, 1.0)) * 12.0 / 6.2832);
	vec2 cut = min(fract(grid), 1.0 - fract(grid));
	vec2 wide = max(fwidth(grid), vec2(0.001));
	wide = min(wide, vec2(0.05)); // a volta do ângulo não vira risco grosso
	float line = max(1.0 - smoothstep(0.02, 0.02 + wide.x, cut.x), 1.0 - smoothstep(0.02, 0.02 + wide.y, cut.y)) * step(abs(p.y), 0.985);
	vec3 paint = mix(vec3(0.05, 0.20, 0.36), vec3(0.72, 0.55, 0.22), land);
	paint = mix(paint, vec3(0.86, 0.74, 0.42), line);
	ALBEDO = paint;
	METALLIC = mix(0.2, 0.75, max(land, line));
	ROUGHNESS = 0.32;
	EMISSION = paint * (0.08 + glow * 0.9);
}
