// #1361: a passagem de um corredor que ficou sem rastro inteiro (há muitos ao mesmo tempo, ou a silhueta dele ainda não ficou pronta): um risco com a altura do corpo.
// UV.x: 0 no corpo, 1 na ponta de trás; COLOR: a cor do poder dele. Um desenho só para todos.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
float hash(float n) { return fract(sin(n * 78.233) * 43758.5453); }
void fragment() {
	float c = abs(UV.y * 2.0 - 1.0);
	float grain = mix(0.55, 1.0, hash(floor(UV.y * 11.0)));
	ALBEDO = COLOR.rgb;
	ALPHA = COLOR.a * pow(1.0 - UV.x, 1.6) * (1.0 - c * c) * grain;
}
