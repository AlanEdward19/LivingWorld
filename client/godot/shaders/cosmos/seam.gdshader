shader_type spatial;
render_mode cull_disabled, depth_draw_never, specular_disabled, fog_disabled;
// #689: a faixa de chão em volta do mapa na subida: a cor é a do planeta por baixo (`backdrop.gdshader`), mas iluminada pela cena, para as árvores
// da faixa fazerem sombra como as do mapa. Entra na borda por um contorno irregular e some no fim da faixa, onde o fundo é igual.
uniform sampler2D view_tex : repeat_disable, filter_linear;
uniform float show = 1.0;
uniform vec2 map_size = vec2(20.0); // unidades (células)
uniform float wide = 20.0; // unidades além da borda
uniform vec3 ground_light = vec3(1.0); // a luz que o chão recebe sem sombra (linear)
varying vec2 v_place;
#include "unreveal.gdshaderinc"

float hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float bumps(vec2 p) {
	vec2 i = floor(p);
	vec2 f = p - i;
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

void vertex() {
	v_from_rrt = inverse(TO_RRT);
	v_from_odt = inverse(TO_RGB);
	v_place = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
}

void fragment() {
	ALBEDO = unreveal(textureLod(view_tex, SCREEN_UV, 0.0).rgb) / max(ground_light, vec3(0.004));
	ROUGHNESS = 1.0;
	vec2 past = max(max(-v_place, v_place - map_size), vec2(0.0));
	vec2 in_side = min(v_place, map_size - v_place);
	float off = length(past) - max(min(in_side.x, in_side.y), 0.0); // negativo = dentro do mapa
	float torn = (bumps(v_place * 0.45) - 0.3) * 3.2 + (bumps(v_place * 1.9) - 0.5) * 1.2;
	ALPHA = smoothstep(0.0, 2.5, off - torn) * smoothstep(wide, wide * 0.8, off) * show;
}
