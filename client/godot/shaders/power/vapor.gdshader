// #1369: o cone de vapor de quem encosta na velocidade do som: névoa branca que nasce na borda do corpo, abre para trás e se rasga.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;
uniform float age = 0.0; // 0..1

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
}

void fragment() {
	float along = UV.y * 2.0; // 0 na frente, 1 na barra
	float torn = noise(vec2(UV.x * 26.0, along * 5.0 - age * 6.0)) * 0.6 + noise(vec2(UV.x * 60.0, along * 11.0)) * 0.4;
	float body = smoothstep(0.0, 0.25, along) * (1.0 - smoothstep(0.55, 1.0, along + torn * 0.35));
	ALBEDO = vec3(0.96, 0.98, 1.0);
	ALPHA = clamp(body * smoothstep(age * 0.9 - 0.1, age * 0.9 + 0.35, torn) * (1.0 - age) * 0.85, 0.0, 1.0);
}
