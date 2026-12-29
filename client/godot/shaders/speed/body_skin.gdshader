// #1361: a mesma silhueta no corpo de pele e osso (#1188): a parte vem em COLOR.r e a cor, dos tons da própria pessoa, nos mesmos nomes e lugares de person.gdshaderinc.
shader_type spatial;
render_mode blend_mix, depth_draw_always, cull_back, shadows_disabled, specular_disabled;
instance uniform vec4 skin_tone : source_color, instance_index(0) = vec4(0.85, 0.65, 0.5, 0.1);
instance uniform vec4 hair_tone : source_color, instance_index(1) = vec4(0.2, 0.13, 0.09, 0.0);
instance uniform vec4 top_tone : source_color, instance_index(2) = vec4(0.5, 0.5, 0.4, 0.1);
instance uniform vec4 pants_tone : source_color, instance_index(3) = vec4(0.3, 0.3, 0.27, 0.2);
instance uniform vec4 shoe_tone : source_color, instance_index(4) = vec4(0.25, 0.18, 0.12, 0.0);
instance uniform vec4 leather_tone : source_color, instance_index(5) = vec4(0.3, 0.2, 0.14, 0.0);
instance uniform vec4 apron_tone : source_color, instance_index(6) = vec4(0.8, 0.77, 0.67, 0.0);
instance uniform vec4 linen_tone : source_color, instance_index(7) = vec4(0.86, 0.83, 0.76, 0.0);
instance uniform vec4 eye_tone : source_color, instance_index(8) = vec4(0.29, 0.2, 0.14, 0.0);
instance uniform vec4 how : instance_index(9) = vec4(0.0);
instance uniform vec4 hat_tone : source_color, instance_index(12) = vec4(0.8, 0.75, 0.65, 0.0);
varying flat vec3 paint;

vec3 tone_of(int part) {
	if (part <= 1) return skin_tone.rgb;
	if (part == 2) return vec3(0.5);
	if (part == 3) return top_tone.rgb;
	if (part == 4) return pants_tone.rgb;
	if (part == 5) return shoe_tone.rgb;
	if (part == 6 || part == 10) return leather_tone.rgb;
	if (part == 7) return apron_tone.rgb;
	if (part == 8) return vec3(0.16, 0.045, 0.04);
	if (part == 9) return vec3(0.74, 0.70, 0.62);
	if (part == 12) return linen_tone.rgb;
	if (part == 14) return hair_tone.rgb;
	return hat_tone.rgb;
}
#define HOW how; paint = tone_of(int(COLOR.r * 16.0 + 0.5)) * mix(0.34, 1.0, COLOR.g)
#define PAINT paint
#include "body.gdshaderinc"
