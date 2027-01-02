// #1371: a foto que se mexe. Uma folha de quadros (a própria pessoa, filmada uma vez) repetida de ida e volta; sem folha, uma vista desenhada: colinas, torres e nuvens.
uniform sampler2D sheet : source_color, filter_linear, repeat_disable;
uniform float ready = 0.0;
uniform float phase = 0.0;
uniform float sepia : hint_range(0.0, 1.0) = 0.85;
uniform float storm : hint_range(0.0, 1.0) = 0.0; // a fumaça em volta de quem não mostra o rosto

const float SIDE = 4.0;
const float FRAMES = 16.0;
const float FPS = 7.0;

float pic_hash(vec2 p) {
	return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

float pic_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = smoothstep(0.0, 1.0, fract(p));
	return mix(mix(pic_hash(i), pic_hash(i + vec2(1.0, 0.0)), f.x), mix(pic_hash(i + vec2(0.0, 1.0)), pic_hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

vec3 pic_frame(vec2 uv, float n) {
	vec2 cell = vec2(mod(n, SIDE), floor(n / SIDE));
	return texture(sheet, (cell + clamp(uv, 0.006, 0.994)) / SIDE).rgb;
}

float pic_tower(vec2 uv, float x, float wide, float high) {
	float body = step(abs(uv.x - x), wide) * step(uv.y, high);
	float roof = step(abs(uv.x - x), (high + wide * 3.2 - uv.y) * 0.42) * step(high, uv.y);
	return max(body, roof);
}

vec3 pic_view(vec2 uv, float t) {
	vec2 p = vec2(uv.x, 1.0 - uv.y);
	float cloud = pic_noise(vec2(p.x * 3.0 + t * 0.22, p.y * 5.0)) * 0.6 + pic_noise(vec2(p.x * 7.0 + t * 0.4, p.y * 11.0)) * 0.4;
	vec3 c = mix(vec3(0.78), vec3(0.46), smoothstep(0.35, 0.95, p.y)) + (cloud - 0.5) * 0.35;
	float town = max(max(pic_tower(p, 0.30, 0.045, 0.52), pic_tower(p, 0.46, 0.065, 0.62)), max(pic_tower(p, 0.63, 0.04, 0.46), step(p.y, 0.36) * step(abs(p.x - 0.47), 0.22)));
	c = mix(c, vec3(0.20), town);
	vec2 pane = fract(p * vec2(26.0, 22.0));
	float lit = town * step(0.35, pane.x) * step(pane.x, 0.62) * step(0.3, pane.y) * step(pane.y, 0.7) * step(0.72, pic_hash(floor(p * vec2(26.0, 22.0)) + floor(t * 0.35 + pic_hash(floor(p * 24.0)) * 9.0)));
	c = mix(c, vec3(0.95), lit);
	float hill = 0.24 + 0.07 * sin(p.x * 7.0) + 0.02 * sin(p.x * 19.0);
	c = mix(c, vec3(0.13), step(p.y, hill));
	for (int i = 0; i < 3; i++) { // pássaros
		float k = float(i);
		vec2 at = vec2(fract(t * (0.05 + k * 0.012) + k * 0.37), 0.78 + 0.05 * sin(t * 0.9 + k * 2.0));
		vec2 d = p - at;
		c = mix(c, vec3(0.1), step(abs(d.y - abs(d.x) * (0.55 * sin(t * 9.0 + k))), 0.008) * step(abs(d.x), 0.028));
	}
	return c;
}

vec3 pic_color(vec2 uv, float time) {
	float t = time + phase;
	float turn = (FRAMES - 1.0) * 2.0;
	float at = mod(t * FPS, turn);
	float n = at < FRAMES - 1.0 ? at : turn - at;
	vec3 c = ready > 0.5 ? mix(pic_frame(uv, floor(n)), pic_frame(uv, min(floor(n) + 1.0, FRAMES - 1.0)), fract(n)) : pic_view(uv, t);
	if (storm > 0.0) {
		float smoke = pic_noise(uv * 4.0 + vec2(t * 0.5, -t * 0.35)) * pic_noise(uv * 9.0 - vec2(t * 0.3, t * 0.6));
		c = mix(c, vec3(0.05 + smoke * 0.5), storm * clamp(smoothstep(0.18, 0.62, distance(uv, vec2(0.5, 0.45))) + smoke * 0.5, 0.0, 1.0));
	}
	float grey = dot(c, vec3(0.3, 0.59, 0.11));
	c = mix(c, vec3(1.02, 0.90, 0.70) * smoothstep(0.02, 0.92, grey), sepia);
	c *= 1.0 - 0.45 * smoothstep(0.35, 0.78, distance(uv, vec2(0.5)));
	return c * (0.95 + 0.08 * pic_hash(floor(uv * 150.0) + floor(t * 12.0)));
}
