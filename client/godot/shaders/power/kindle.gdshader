// #692: a energia por cima do corpo na troca de forma (camada extra, só enquanto acende): contorno que queima e varre de baixo para cima.
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, shadows_disabled, fog_disabled;
uniform vec3 tint : source_color = vec3(1.0, 0.8, 0.4);
uniform float heat = 0.0; // 0..1: o contorno acende; acima de 1 o corpo inteiro fica branco (o clarão da troca)
varying float up;

void vertex() {
	up = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
	VERTEX += NORMAL * 0.004;
}

void fragment() {
	float rim = pow(1.0 - abs(dot(NORMAL, VIEW)), 2.2);
	float bands = 0.5 + 0.5 * sin(up * 26.0 - TIME * 19.0);
	float glow = clamp(heat, 0.0, 1.0);
	float white = clamp(heat - 1.0, 0.0, 1.0);
	ALBEDO = tint * (rim * 1.7 + bands * 0.22) * glow + mix(tint, vec3(1.0), 0.75) * white * 0.8;
}
