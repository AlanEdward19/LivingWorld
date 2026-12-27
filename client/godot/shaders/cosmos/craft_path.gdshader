shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #1181: o trajeto de uma nave, da partida ao mundo, numa fita de largura de tela. O vértice traz só a fração do caminho (em escala
// logarítmica, para o fim não virar um segmento só); a compressão do sistema é a mesma do modelo (`off_home`). Cheio = já percorrido;
// tracejado = o que falta; os pontos fortes são onde algo aconteceu.
uniform vec3 star_at = vec3(0.0); // unidades da cena, da câmera
uniform vec3 home_at = vec3(0.0); // o mundo, idem
uniform vec3 home_real = vec3(1.0, 0.0, 0.0); // o mundo sem compressão, em `reference`
uniform vec3 way = vec3(0.0, 1.0, 0.0); // do mundo à origem da nave
uniform float reference = 1.0; // a_ref em unidades da cena
uniform float squeeze = 1.0; // expoente
uniform float first = 1e-6; // o primeiro ponto e o último, em a_ref
uniform float whole = 1e6;
uniform float here = 0.5; // onde a nave está, em fração do caminho
uniform float marks[6]; // idem, os acontecimentos; negativo = nenhum
uniform vec2 screen = vec2(1600.0, 900.0);
uniform vec3 tint = vec3(0.5, 0.8, 1.0);
uniform float presence = 1.0;
uniform vec3 ship = vec3(0.0); // a nave, em unidades da cena
uniform float trail = 4.0; // até que distância dela, em alturas da vista, a fita aparece
varying float v_side;
varying float v_t;
varying float v_far;
varying vec4 v_at;
varying vec4 v_ship;

vec3 place(float t) {
	float gone = t <= 0.0 ? 0.0 : first * pow(whole / first, t);
	if (squeeze > 0.9999) {
		return home_at + way * gone * reference;
	}
	vec3 p = home_real + way * gone;
	float r = max(length(p), 1e-9);
	return star_at + p * (pow(r, squeeze) / r) * reference;
}

void vertex() {
	vec4 a = PROJECTION_MATRIX * VIEW_MATRIX * vec4(place(VERTEX.x), 1.0);
	vec4 b = PROJECTION_MATRIX * VIEW_MATRIX * vec4(place(CUSTOM0.x), 1.0);
	vec2 dir = (b.xy / max(b.w, 1e-6) - a.xy / max(a.w, 1e-6)) * screen;
	dir = normalize(dir + vec2(1e-6, 0.0));
	a.xy += vec2(-dir.y, dir.x) / screen * 7.0 * UV.x * a.w;
	POSITION = a;
	v_at = a;
	v_ship = PROJECTION_MATRIX * VIEW_MATRIX * vec4(ship, 1.0);
	v_side = UV.x;
	v_t = VERTEX.x;
	v_far = min(a.w, b.w);
}

void fragment() {
	float line = exp(-v_side * v_side * 26.0);
	float past = step(here, v_t);
	float dash = smoothstep(0.35, 0.5, abs(fract(v_t * 90.0) - 0.5) * 2.0);
	float glow = line * mix(0.75 * dash, 0.42, past);
	for (int i = 0; i < 6; i++) {
		if (marks[i] >= 0.0) {
			float d = (v_t - marks[i]) * 260.0;
			glow += 1.6 * exp(-d * d - v_side * v_side * 5.0);
		}
	}
	vec2 off = (v_at.xy / max(v_at.w, 1e-6) - v_ship.xy / max(v_ship.w, 1e-6)) * vec2(screen.x / screen.y, 1.0) * 0.5;
	float close = trail > 3.9 ? 1.0 : smoothstep(trail, 0.0, length(off)) * step(0.0, v_ship.w);
	ALBEDO = tint * glow * presence * close * step(0.0, v_far);
}
