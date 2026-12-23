shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: todas as órbitas do sistema num desenho só. O vértice traz o ponto real (em `a_ref`); a compressão da escala é feita aqui, com o
// mesmo expoente do modelo, e a fita tem largura de tela. A linha brilha atrás do corpo e se apaga à frente dele.
uniform vec3 star_at = vec3(0.0); // unidades da cena, da câmera
uniform float reference = 1.0; // a_ref em unidades da cena
uniform float squeeze = 1.0; // expoente
uniform vec2 screen = vec2(1600.0, 900.0);
uniform float presence = 1.0;
uniform float phase[64]; // fração da órbita em que cada corpo está
uniform float chosen = -1.0;
varying float v_trail;
varying float v_side;
varying vec3 v_color;
varying float v_far;

vec3 place(vec3 p) {
	float r = max(length(p), 1e-9);
	return star_at + p * (pow(r, squeeze) / r) * reference;
}

void vertex() {
	int body = int(UV2.x + 0.5);
	vec4 a = PROJECTION_MATRIX * VIEW_MATRIX * vec4(place(VERTEX), 1.0);
	vec4 b = PROJECTION_MATRIX * VIEW_MATRIX * vec4(place(CUSTOM0.xyz), 1.0);
	vec2 dir = (b.xy / max(b.w, 1e-6) - a.xy / max(a.w, 1e-6)) * screen;
	dir = normalize(dir + vec2(1e-6, 0.0));
	float lit = abs(chosen - UV2.x) < 0.5 ? 1.0 : 0.0;
	float wide = 2.6 + lit * 1.2;
	a.xy += vec2(-dir.y, dir.x) / screen * wide * 2.0 * UV.x * a.w;
	POSITION = a;
	v_side = UV.x;
	v_trail = fract(phase[body] - UV.y);
	v_color = COLOR.rgb * (1.0 + lit * 1.4);
	v_far = a.w;
}

void fragment() {
	float across = exp(-v_side * v_side * 5.0);
	float tail = 0.14 + 0.86 * pow(1.0 - v_trail, 2.6);
	ALBEDO = v_color * across * tail * presence * step(0.0, v_far);
}
