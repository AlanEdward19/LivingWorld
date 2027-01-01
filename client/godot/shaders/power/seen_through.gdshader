// #1369: quem está atrás da parede, para quem vê através dela: só o contorno do corpo, por cima de tudo.
shader_type spatial;
render_mode unshaded, depth_test_disabled, depth_draw_never, shadows_disabled, cull_back, fog_disabled;
uniform vec4 tint : source_color = vec4(0.62, 0.86, 1.0, 1.0);
uniform float strength = 0.0;

void fragment() {
	float rim = pow(1.0 - abs(dot(normalize(NORMAL), normalize(VIEW))), 1.6);
	ALBEDO = tint.rgb;
	ALPHA = clamp(0.10 + 0.75 * rim, 0.0, 1.0) * strength * COLOR.a;
}
