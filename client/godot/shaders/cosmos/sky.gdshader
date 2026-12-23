shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, depth_test_disabled, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: o céu atrás de tudo: a faixa da galáxia vista de dentro e as estrelas distantes.
#include "noise.gdshaderinc"
#include "sky.gdshaderinc"
uniform mat3 view_to_sky = mat3(1.0);
uniform float presence = 1.0;
uniform float gain = 1.0;
uniform float star_gain = 1.0;
uniform vec4 nova = vec4(0.0); // supernova no céu: direção e brilho 0..1
uniform float pixel = 0.001; // rad por pixel
varying vec3 v_ray;

void vertex() {
	POSITION = vec4(VERTEX.xy, 0.00001, 1.0);
	vec4 p = INV_PROJECTION_MATRIX * vec4(VERTEX.xy, 1.0, 1.0);
	v_ray = p.xyz / p.w;
}

void fragment() {
	vec3 d = view_to_sky * normalize(v_ray);
	vec3 c = sky_color(d, 0.0) * gain + sky_stars(d, 0.85, pixel) * star_gain;
	if (nova.w > 0.0) {
		vec3 side = d - nova.xyz;
		float r = length(side) / pixel; // em pixels: um ponto com halo, que cresce com o brilho
		float core = (2.0 + 5.0 * nova.w);
		c += vec3(0.80, 0.88, 1.0) * nova.w * (6.0 * exp(-r * r / (core * core)) + 0.55 * exp(-r / (core * 4.5)) + 0.12 * exp(-r / (core * 18.0)));
	}
	c += dither(FRAGCOORD.xy) * 0.0025;
	ALBEDO = max(c, vec3(0.0)) * presence;
}
