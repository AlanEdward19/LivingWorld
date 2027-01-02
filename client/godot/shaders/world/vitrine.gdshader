shader_type spatial;
// #1369: a vitrine da loja: o vidro com o salão atrás. O fundo, a prateleira e o produto são achados pela linha de visada (sem peça nenhuma lá dentro).
render_mode diffuse_burley, specular_schlick_ggx;

uniform float glow = 0.0; // a noite, como a das janelas
uniform int inside = 0; // 0 loja com prateleiras; 1 teatro e cinema, com os cartazes no vidro; 2 saguão (banco, hotel, jornal, estação)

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

// O salão pela linha de visada.
vec3 inside_of(vec3 spot, vec3 look, vec3 n, bool side, float bar) {
	float into = max(-dot(look, n), 0.08);
	vec3 deep = spot + look * (1.1 / into); // o fundo do salão, 1,1 para dentro
	vec3 near = spot + look * (0.28 / into); // o que fica exposto junto do vidro
	float shop = floor((side ? spot.z : spot.x) / 4.0) + floor((side ? spot.x : spot.z) / 9.0) * 17.0;
	float u = side ? deep.z : deep.x;
	float v = deep.y;
	vec3 back = mix(vec3(0.42, 0.34, 0.25), vec3(0.38, 0.41, 0.42), hash(vec2(shop, 2.0)));
	vec3 room;
	if (inside > 0) { // a parede do saguão, com o rodapé e as pilastras
		float pillar = step(fract(u / 2.4), 0.12);
		back = inside == 1 ? vec3(0.34, 0.10, 0.11) : vec3(0.15, 0.19, 0.22);
		room = back * (v < 0.3 ? 0.5 : 0.85) * (1.0 + 0.9 * pillar);
	} else {
		float shelf = fract(v / 0.34);
		vec2 item = vec2(floor(u / 0.17), floor(v / 0.34));
		float tall = 0.35 + 0.5 * hash(item + shop);
		float thing = step(0.1, shelf) * step(shelf, 0.1 + tall * 0.8) * step(0.12, fract(u / 0.17)) * step(0.15, hash(item * 1.7 + shop));
		vec3 tint = mix(vec3(0.55, 0.47, 0.38), 0.5 + 0.4 * cos(6.283 * (hash(item + 3.0) + vec3(0.0, 0.33, 0.62))), 0.5);
		room = mix(back * (shelf < 0.1 ? 0.45 : 0.9), tint * 0.6, thing * step(0.18, v) * step(v, 1.4));
	}
	room = mix(vec3(0.20, 0.17, 0.14), room, step(0.02, v)); // o piso
	if (inside == 0) {
		float nu = side ? near.z : near.x;
		vec2 slot = vec2(floor(nu / 0.8), shop);
		float body = abs(fract(nu / 0.8) - 0.5) * 0.8;
		float doll = step(0.45, hash(slot)) * step(body, near.y < 0.42 ? 0.2 : (near.y < 0.8 ? 0.1 : 0.055)) * step(near.y, 0.95) * step(0.05, near.y); // o balcão e o que está em cima dele
		vec3 cloth = 0.42 + 0.18 * cos(6.283 * (hash(slot + 9.0) + vec3(0.1, 0.4, 0.75)));
		room = mix(room, near.y < 0.42 ? vec3(0.5, 0.46, 0.4) : cloth, doll);
	}
	vec2 sheet = vec2((bar - 0.5) / 0.3, (spot.y - 0.95) / 0.47); // o cartaz no meio do vidro, 0,9 m por 1,4 m
	if (inside == 1 && max(abs(sheet.x), abs(sheet.y)) < 1.0) {
		vec2 play = vec2(floor(side ? spot.z : spot.x), shop);
		vec3 paper = 0.42 + 0.3 * cos(6.283 * (hash(play) + vec3(0.0, 0.15, 0.4)));
		vec3 ink = vec3(0.93, 0.84, 0.62);
		vec2 face = vec2(sheet.x - 0.5 * (hash(play + 4.0) - 0.5), (sheet.y - 0.25) * 1.5);
		float figure = max(step(length(face), 0.3), step(abs(face.x), 0.42 + 0.3 * face.y) * step(-1.1, face.y) * step(face.y, -0.2)); // a figura da peça
		float title = step(abs(sheet.y + 0.78), 0.09) * step(abs(sheet.x), 0.5 + 0.3 * hash(play + 7.0)) + step(abs(sheet.y - 0.82), 0.05) * step(abs(sheet.x), 0.45);
		room = mix(mix(paper * (0.75 + 0.25 * sheet.y), paper * 0.25, figure), ink, clamp(title, 0.0, 1.0));
		room = max(abs(sheet.x) * 0.64, abs(sheet.y)) > 0.94 || abs(sheet.x) > 0.91 ? vec3(0.62, 0.46, 0.18) : room; // a moldura
	}
	return room;
}

void fragment() {
	vec3 look = normalize(at - CAMERA_POSITION_WORLD);
	vec3 n = normalize(out_normal);
	bool side = abs(n.x) > 0.5;
	float soft = fwidth(side ? at.z : at.x);
	float bar = fract((side ? at.z : at.x) / 1.0);
	float frame = 1.0 - smoothstep(0.03, 0.03 + soft, min(bar, 1.0 - bar));
	vec3 room = frame < 1.0 ? inside_of(at, look, n, side, bar) : vec3(0.0); // atrás do montante não há o que ver
	float sheen = pow(1.0 - clamp(dot(-look, n), 0.0, 1.0), 3.0);
	ALBEDO = mix(room * 0.75, vec3(0.13, 0.14, 0.15), frame);
	EMISSION = mix(room * (0.16 + glow * 0.75), vec3(0.0), frame);
	ROUGHNESS = mix(0.06, 0.5, frame);
	METALLIC = 0.0;
	SPECULAR = mix(0.5 + 0.4 * sheen, 0.3, frame);
}
