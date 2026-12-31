// #904: o que caiu e ficou no chão: a cor do material que o motor diz, chamuscada do lado que rompeu o ar, em brasa enquanto esfria e, com os
// anos, manchada.
shader_type spatial;
uniform sampler2D noise_tex : repeat_enable, filter_linear_mipmap;
uniform vec3 color : source_color = vec3(0.6);
uniform float metal = 0.7;
uniform float heat = 0.0; // 1 = acabou de cair
uniform float worn = 0.0;
uniform float snow = 0.0;
uniform vec3 front = vec3(0.0, -1.0, 0.0); // o lado que veio na frente
varying vec3 v_at;
varying vec3 v_normal;

void vertex() {
	v_at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	vec4 n = texture(noise_tex, v_at.xz * 0.42 + v_at.y * 0.31);
	vec4 f = texture(noise_tex, vec2(v_at.x + v_at.z, v_at.y) * 1.1);
	float ahead = dot(v_normal, front) * 0.5 + 0.5;
	float burnt = smoothstep(0.38, 0.95, ahead + (n.r - 0.5) * 0.9);
	vec3 col = mix(color * (0.75 + 0.4 * f.r), vec3(0.075, 0.062, 0.055), burnt * 0.80);
	col = mix(col, vec3(0.22, 0.12, 0.06) * (0.6 + 0.8 * f.r), worn * smoothstep(0.35, 0.75, n.g) * 0.7);
	float white = snow * smoothstep(0.55, 0.85, v_normal.y + (n.r - 0.5) * 0.3);
	ALBEDO = mix(col, vec3(0.88, 0.91, 0.96), white);
	METALLIC = metal * (1.0 - 0.8 * burnt) * (1.0 - white) * (1.0 - 0.6 * worn);
	ROUGHNESS = mix(0.38, 0.92, max(burnt, max(worn, white)));
	float glow = heat * smoothstep(0.15, 1.0, ahead + (f.r - 0.5) * 0.55);
	EMISSION = mix(vec3(0.9, 0.10, 0.01), vec3(1.0, 0.62, 0.22), glow) * glow * glow * 4.5;
}
