shader_type spatial;
// #1369: a pintura do avião, pela posição na própria malha (m): branco, faixa de cor, janelas em fila que acendem de noite e o para-brisa.
uniform vec3 paint : source_color = vec3(0.90, 0.92, 0.94);
uniform vec3 stripe : source_color = vec3(0.10, 0.36, 0.52);
uniform float night = 0.0;
varying vec3 at;
varying float hull;

void vertex() {
	at = VERTEX;
	hull = COLOR.r; // 1 = fuselagem, 0 = asa, motor e cauda
}

void fragment() {
	float up = at.y;
	vec3 tone = mix(paint * 0.82, paint, smoothstep(-1.2, 0.2, up));
	float band = smoothstep(-0.62, -0.58, up) * (1.0 - smoothstep(-0.20, -0.16, up));
	tone = mix(tone, stripe, band * hull);
	float cell = fract(at.z / 0.78);
	float pane = smoothstep(0.24, 0.30, cell) * (1.0 - smoothstep(0.70, 0.76, cell)) * smoothstep(0.18, 0.24, up) * (1.0 - smoothstep(0.62, 0.68, up));
	pane *= hull * step(-9.5, at.z) * step(at.z, 9.0);
	float nose = hull * smoothstep(11.2, 11.4, at.z) * (1.0 - smoothstep(12.7, 12.9, at.z)) * smoothstep(0.42, 0.5, up);
	float glass = max(pane, nose);
	ALBEDO = mix(tone, vec3(0.05, 0.08, 0.12), glass);
	ROUGHNESS = mix(0.38, 0.08, glass);
	METALLIC = mix(0.15, 0.0, glass);
	SPECULAR = 0.6;
	EMISSION = vec3(1.0, 0.82, 0.52) * pane * night * 1.6;
}
