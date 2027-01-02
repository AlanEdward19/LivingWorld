shader_type spatial;
// #1600: a rua acesa vista de longe: uma poça de luz por poste, somada ao chão. Nenhuma luz de verdade.
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled;

uniform float glow = 0.0;
varying float reach; // de perto a poça se recolhe, como as dos postes do modelo completo: a cidade não apaga de repente ao chegar

void vertex() {
	bool from_above = PROJECTION_MATRIX[3][3] > 0.5;
	reach = from_above ? mix(0.3, 1.0, smoothstep(80.0, 600.0, 2.0 / abs(PROJECTION_MATRIX[1][1]))) : 0.4;
}

void fragment() {
	float far = length(UV * 2.0 - 1.0);
	float pool = max(0.0, 1.0 - far);
	ALBEDO = vec3(1.0, 0.62, 0.3) * (pool * pool * 0.45 + smoothstep(0.1, 0.0, far) * 0.8) * glow * reach;
}
