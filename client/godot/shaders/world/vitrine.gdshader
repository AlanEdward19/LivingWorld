shader_type spatial;
// #1369: a vitrine da loja: o vidro com o salão atrás. O fundo, a prateleira e o produto são achados pela linha de visada (sem peça nenhuma lá dentro).
render_mode diffuse_burley, specular_schlick_ggx;

uniform float glow = 0.0; // a noite, como a das janelas

varying vec3 at;
varying vec3 out_normal;

float hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

void vertex() {
	at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	out_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	vec3 look = normalize(at - CAMERA_POSITION_WORLD);
	vec3 n = normalize(out_normal);
	bool side = abs(n.x) > 0.5;
	float into = max(-dot(look, n), 0.08);
	vec3 deep = at + look * (1.1 / into); // o fundo do salão, 1,1 para dentro
	vec3 near = at + look * (0.28 / into); // o que fica exposto junto do vidro
	float shop = floor((side ? at.z : at.x) / 4.0) + floor((side ? at.x : at.z) / 9.0) * 17.0;
	float u = side ? deep.z : deep.x;
	float v = deep.y;
	vec3 back = mix(vec3(0.42, 0.34, 0.25), vec3(0.38, 0.41, 0.42), hash(vec2(shop, 2.0)));
	float shelf = fract(v / 0.34);
	vec2 item = vec2(floor(u / 0.17), floor(v / 0.34));
	float tall = 0.35 + 0.5 * hash(item + shop);
	float thing = step(0.1, shelf) * step(shelf, 0.1 + tall * 0.8) * step(0.12, fract(u / 0.17)) * step(0.15, hash(item * 1.7 + shop));
	vec3 tint = mix(vec3(0.55, 0.47, 0.38), 0.5 + 0.4 * cos(6.283 * (hash(item + 3.0) + vec3(0.0, 0.33, 0.62))), 0.5);
	vec3 room = mix(back * (shelf < 0.1 ? 0.45 : 0.9), tint * 0.6, thing * step(0.18, v) * step(v, 1.4));
	room = mix(vec3(0.20, 0.17, 0.14), room, step(0.02, v)); // o piso
	float nu = side ? near.z : near.x;
	vec2 slot = vec2(floor(nu / 0.8), shop);
	float body = abs(fract(nu / 0.8) - 0.5) * 0.8;
	float doll = step(0.45, hash(slot)) * step(body, near.y < 0.42 ? 0.2 : (near.y < 0.8 ? 0.1 : 0.055)) * step(near.y, 0.95) * step(0.05, near.y); // o balcão e o que está em cima dele
	vec3 cloth = 0.42 + 0.18 * cos(6.283 * (hash(slot + 9.0) + vec3(0.1, 0.4, 0.75)));
	room = mix(room, near.y < 0.42 ? vec3(0.5, 0.46, 0.4) : cloth, doll);
	float soft = fwidth(side ? at.z : at.x);
	float bar = fract((side ? at.z : at.x) / 1.0);
	float frame = 1.0 - smoothstep(0.03, 0.03 + soft, min(bar, 1.0 - bar));
	float sheen = pow(1.0 - clamp(dot(-look, n), 0.0, 1.0), 3.0);
	ALBEDO = mix(room * 0.75, vec3(0.13, 0.14, 0.15), frame);
	EMISSION = mix(room * (0.16 + glow * 0.75), vec3(0.0), frame);
	ROUGHNESS = mix(0.06, 0.5, frame);
	METALLIC = 0.0;
	SPECULAR = mix(0.5 + 0.4 * sheen, 0.3, frame);
}
