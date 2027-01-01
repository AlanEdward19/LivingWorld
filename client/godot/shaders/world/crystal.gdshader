// #1369: o cristal que emana: casca facetada na cor do corpo, miolo aceso que respira, borda clara.
shader_type spatial;
render_mode cull_disabled;
uniform vec4 core : source_color = vec4(1.0);
uniform vec4 body : source_color = vec4(0.3, 0.9, 0.3, 1.0);
uniform float glow = 1.5;

void fragment() {
	float rim = pow(1.0 - abs(dot(normalize(NORMAL), normalize(VIEW))), 2.0);
	float breath = 0.75 + 0.25 * sin(TIME * 2.1 + UV.y * 3.0);
	float inside = smoothstep(0.0, 0.9, UV.y) * (1.0 - rim);
	ALBEDO = mix(body.rgb * 0.45, body.rgb, UV.y);
	ROUGHNESS = 0.12;
	SPECULAR = 0.8;
	METALLIC = 0.0;
	EMISSION = (body.rgb * (0.35 + 0.5 * inside) + core.rgb * (0.55 * inside * inside + 0.5 * rim)) * glow * breath;
}
