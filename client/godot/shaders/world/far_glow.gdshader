shader_type spatial;
// #1600: a rua acesa vista de longe: uma poça de luz por poste, somada ao chão. Nenhuma luz de verdade.
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled;

uniform float glow = 0.0;

void fragment() {
	float far = length(UV * 2.0 - 1.0);
	float pool = max(0.0, 1.0 - far);
	ALBEDO = vec3(1.0, 0.72, 0.42) * (pool * pool * 0.55 + smoothstep(0.1, 0.0, far) * 0.8) * glow;
}
