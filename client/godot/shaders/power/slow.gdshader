// #1369: câmera lenta: a borda da tela esfria e escurece, e um anel de ar abre uma vez quando o tempo cede. Só mistura por cima: não relê a tela.
shader_type canvas_item;
render_mode unshaded;
uniform float strength = 0.0; // 0..1
uniform float wave = 1.0; // 0..1: o anel abrindo; 1 = passou
uniform float aspect = 1.78;
uniform float t = 0.0;

void fragment() {
	vec2 p = (UV - 0.5) * vec2(aspect, 1.0);
	float r = length(p);
	float a = atan(p.y, p.x);
	float edge = smoothstep(0.34, 1.0, r + 0.02 * sin(a * 5.0 + t * 0.6) + 0.015 * sin(a * 11.0 - t * 0.4));
	float ring = exp(-pow((r - wave * 1.3) * 11.0, 2.0)) * (1.0 - wave) * (1.0 - wave);
	vec3 cold = mix(vec3(0.20, 0.42, 0.72), vec3(0.02, 0.05, 0.13), edge);
	float cover = strength * (0.07 + 0.58 * edge);
	COLOR = vec4(mix(cold, vec3(0.80, 0.93, 1.0), clamp(ring * 2.0, 0.0, 1.0)), clamp(cover + ring * 0.5, 0.0, 0.85));
}
