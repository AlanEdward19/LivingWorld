// #1369: gelo e queimadura que um poder deixou no chão. INSTANCE_CUSTOM: x = semente, y = 0 gelo / 1 queimadura, z = meio lado (u).
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, shadows_disabled;
varying flat vec3 mark;

float h(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float n(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(h(i), h(i + vec2(1, 0)), f.x), mix(h(i + vec2(0, 1)), h(i + vec2(1, 1)), f.x), f.y);
}
float vein(vec2 p) { // rachas: a borda entre células
	vec2 c = floor(p), f = fract(p);
	float a = 8.0, b = 8.0;
	for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
		vec2 g = vec2(float(x), float(y));
		float d = length(g + vec2(h(c + g), h(c + g + 7.7)) - f);
		if (d < a) { b = a; a = d; } else if (d < b) b = d;
	}
	return b - a;
}

void vertex() { mark = INSTANCE_CUSTOM.xyz; }

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	vec2 at = p * mark.z + mark.x * 97.0;
	float rough = n(at * 1.6) * 0.6 + n(at * 4.1) * 0.4;
	float body = 1.0 - smoothstep(0.55, 0.96, length(p) + (rough - 0.5) * 0.55);
	if (body < 0.01) discard;
	float fine = n(at * 13.0);
	vec2 bent = at + (vec2(n(at * 2.3), n(at * 2.3 + 31.0)) - 0.5) * 0.7; // a racha serpenteia, não faz ladrilho
	float crack = smoothstep(0.045, 0.0, vein(bent * 1.1)) * smoothstep(0.35, 0.7, n(at * 0.9 + 5.0));
	float hair = smoothstep(0.05, 0.0, vein(bent * 3.7)) * smoothstep(0.45, 0.75, n(at * 1.7 + 17.0));
	if (mark.y < 0.5) {
		ALBEDO = mix(vec3(0.50, 0.68, 0.78), vec3(0.93, 0.97, 1.0), clamp(rough * rough * 1.3 + crack * 0.35 + hair * 0.2, 0.0, 1.0));
		ROUGHNESS = mix(0.06, 0.55, fine * rough);
		SPECULAR = 0.7;
		NORMAL = normalize(NORMAL + (VIEW_MATRIX * vec4(n(at * 6.0) - 0.5, 0.0, n(at * 6.0 + 9.0) - 0.5, 0.0)).xyz * 0.35);
		ALPHA = body * mix(0.42, 0.88, smoothstep(0.3, 0.75, rough + crack * 0.2 + fine * 0.12));
	} else {
		ALBEDO = mix(vec3(0.016, 0.013, 0.011), vec3(0.16, 0.14, 0.125), smoothstep(0.55, 0.9, fine) * rough);
		ROUGHNESS = 0.97;
		SPECULAR = 0.1;
		ALPHA = body * (0.72 + 0.2 * crack);
	}
}
