shader_type spatial;
render_mode cull_back, diffuse_lambert, specular_disabled;
#include "moving_picture.gdshaderinc"

void fragment() {
	vec3 c = pic_color(UV, TIME);
	ALBEDO = c;
	EMISSION = c * 0.10; // a foto guarda um resto de luz: lê-se à noite
	ROUGHNESS = 1.0;
}
