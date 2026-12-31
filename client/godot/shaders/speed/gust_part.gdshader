// #1361: uma peça do corpo enquanto a rajada dura: a mesma cor e o mesmo contorno de luz do material dela (`npc_actor.gd`, `_rim_material`), com o pano solto.
shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
#include "gust.gdshaderinc"
uniform vec4 tone : source_color = vec4(1.0);
uniform vec4 glow : source_color = vec4(0.0);
uniform float glow_energy = 1.0;
uniform float rough = 0.85;
uniform float metal = 0.0;
uniform float edge = 0.0;
uniform float edge_tint = 0.5;
uniform float painted = 0.0;
instance uniform vec4 hold : instance_index(0) = vec4(0.0); // na peça: a altura onde prende, a da ponta, até onde a ponta vai

void vertex() {
	if (gust_on()) {
		float loose = hold.z > 0.0 ? clamp((VERTEX.y - hold.x) / (hold.y - hold.x), 0.0, 1.0) : 0.0;
		mat3 turn = mat3(MODEL_MATRIX);
		vec3 side = turn * vec3(VERTEX.x, 0.0, VERTEX.z);
		side.y = 0.0;
		vec3 shift = gust_shift((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz, side.xz / max(length(side), 0.02), loose * loose * (3.0 - 2.0 * loose), hold.z);
		VERTEX += inverse(turn) * shift;
	}
}

void fragment() {
	ALBEDO = tone.rgb * mix(vec3(1.0), COLOR.rgb, painted);
	ROUGHNESS = rough;
	METALLIC = metal;
	RIM = edge;
	RIM_TINT = edge_tint;
	EMISSION = glow.rgb * glow_energy;
}
