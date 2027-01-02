// #1361: o que a corrida deixa no ar e no chão, num desenho só: as fitas de luz presas às alturas do corpo, as descargas que saltam delas e o clarão no chão.
// VERTEX = (altura 0..1, lado em u, largura), UV = (ao longo, de través), UV2 = (tipo: 0 fita, 1 descarga, 2 chão, 3 risco da freada; semente).
// `points`: xyz e o instante em que o corpo passou; `marks`: força, freada, distância andada, altura do chão. Do mais velho ao mais novo.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
#include "res://shaders/speed/keep.gdshaderinc"
uniform vec4 points[48];
uniform vec4 marks[48];
uniform int count = 0;
uniform float now = 0.0;
uniform float last = 0.8; // s de mundo que a fita dura
uniform float skid_last = 4.0;
uniform float tall = 1.1;
uniform float width = 0.05;
uniform float jag = 0.5; // o quanto a fita quebra
uniform float density = 0.6; // descargas
uniform float beats = 0.0; // quantas vezes as fitas e a descarga já mudaram de caminho
uniform float apart = 7.0; // cada uma na sua hora; 0 = todas juntas (menos mudanças por segundo)
uniform float power = 1.0;
uniform float bright = 1.0;
uniform float day = 0.0; // de dia o brilho também tapa um pouco o fundo: só luz somada não se vê no claro
uniform float bands = 5.0; // quantas das 8 fitas
uniform int form = 0; // 0 arco quebrado, 1 véu que ondula, 2 cacos
uniform vec4 main_color : source_color = vec4(1.0);
uniform vec4 edge_color : source_color = vec4(1.0);
uniform vec4 core_color : source_color = vec4(1.0);
varying flat float kind;
varying flat float seed;
varying float age;
varying float force;
varying float far;
varying float along;
varying float shown;

float hash(float n) { return fract(sin(n * 78.233) * 43758.5453); }
float zig(float d, float s) { float i = floor(d); return mix(hash(i + s), hash(i + 1.0 + s), fract(d)) * 2.0 - 1.0; }

vec4 point_at(float k) {
	int i = clamp(int(floor(k)), 0, max(count - 2, 0));
	return mix(points[i], points[i + 1], clamp(k - float(i), 0.0, 1.0));
}

vec4 mark_at(float k) {
	int i = clamp(int(floor(k)), 0, max(count - 2, 0));
	return mix(marks[i], marks[i + 1], clamp(k - float(i), 0.0, 1.0));
}

// O desvio de uma fita quebrada em volta da altura dela: a descarga sai do mesmo ponto.
vec2 broken(float d, float s, float b) {
	return vec2(zig(d * 2.6, s + b), zig(d * 2.6, s + 31.0 + b)) * 0.20 + vec2(zig(d * 0.7, s), zig(d * 0.7, s + 11.0)) * 0.16;
}

void vertex() {
	kind = UV2.x;
	seed = UV2.y;
	along = UV.x;
	float top = float(count - 1);
	float k = UV.x * top;
	float beat_now = floor(beats + seed * apart);
	if (kind == 1.0) {
		k = top * mix(0.15, 0.92, hash(seed * 311.0 + beat_now)); // salta de um ponto do caminho, não do corpo
	}
	vec4 p = point_at(k);
	vec4 m = mark_at(k);
	vec3 axis = point_at(min(k + 0.6, top)).xyz - point_at(max(k - 0.6, 0.0)).xyz;
	axis.y *= 0.5;
	axis = length(axis) < 0.001 ? vec3(0.0, 0.0, 1.0) : normalize(axis);
	vec3 across = normalize(cross(axis, vec3(0.0, 1.0, 0.0)));
	force = m.x;
	far = m.z;
	age = clamp((now - p.w) / last, 0.0, 1.0);
	vec3 world = p.xyz;
	float w = VERTEX.z * width * 1.7;
	vec3 side = vec3(0.0);
	float gone = max(marks[max(count - 1, 0)].z - far, 0.0); // quanto o corpo já andou desde ali
	vec3 eye = PROJECTION_MATRIX[3][3] > 0.5 ? normalize(INV_VIEW_MATRIX[2].xyz) : normalize(INV_VIEW_MATRIX[3].xyz - world);
	float behind = smoothstep(0.72, 0.97, abs(dot(axis, eye))); // visto por trás, o caminho todo cai em cima do corpo: as fitas abrem para os lados
	float open = behind * smoothstep(0.0, 0.9, gone);
	shown = smoothstep(0.02 + 0.73 * behind, 0.4 + 1.1 * behind, gone) * (1.0 - 0.2 * behind); // de lado ela nasce no corpo; por trás, só aparece já aberta: não sai da mão
	if (kind == 0.0) {
		float s = seed * 97.0;
		vec2 off;
		if (form == 0) {
			off = broken(far, s, beat_now);
			w *= (0.45 + 0.75 * hash(floor(far * 1.3) + s)) * mix(1.0, 0.55 + 0.45 * zig(far * 1.9, s + 3.0), 0.7);
		} else if (form == 1) {
			off = vec2(sin(far * 1.1 - now * 5.0 + s), cos(far * 0.8 - now * 4.0 + s * 1.7)) * 0.16;
			w *= 2.6 + 2.0 * age;
		} else {
			off = vec2(zig(far * 0.9, s), zig(far * 0.9, s + 7.0)) * 0.10;
			off.y -= age * age * 0.5;
		}
		off *= jag * 2.0 * smoothstep(0.0, 0.10, 1.0 - UV.x + age * 0.6);
		float turn = floor(seed * 8.0 + 0.5); // por trás: metade corre rente ao chão, metade pelos lados, uma de cada lado
		vec2 wide = vec2((mod(turn, 2.0) * 2.0 - 1.0) * (0.34 + 0.16 * floor(turn * 0.5)), turn < 4.0 ? 0.03 : 0.12 + 0.13 * (turn - 4.0));
		vec2 place = mix(vec2(VERTEX.y, VERTEX.x), wide, open);
		world += vec3(0.0, max(0.03, place.y * tall + off.y * (1.0 - 0.6 * open)), 0.0) + across * (place.x + off.x);
		w *= (1.0 - 0.85 * age) * smoothstep(0.0, 0.18, UV.x) * step(seed * 8.0, bands - 0.5);
	} else if (kind == 1.0) {
		float s = seed * 311.0 + beat_now * 3.7;
		vec3 from = world + vec3(0.0, tall * mix(0.12, 0.95, hash(s + 1.0)), 0.0) + across * (0.2 + 0.7 * open) * (hash(s + 2.0) * 2.0 - 1.0);
		vec3 way = across * (hash(s + 3.0) * 2.0 - 1.0) * 0.8 - axis * (0.3 + hash(s + 4.0) * 0.8) + vec3(0.0, hash(s + 5.0) * 1.1 - 0.7, 0.0);
		vec3 to = from + way * (0.35 + 0.35 * force);
		to.y = max(to.y, world.y + 0.02);
		vec3 line = to - from;
		float bend = sin(UV.x * PI) * 0.09;
		world = from + line * UV.x + (across * zig(UV.x * 7.0, s) + vec3(0.0, 1.0, 0.0) * zig(UV.x * 7.0, s + 13.0)) * bend;
		world.y = max(world.y, p.y + 0.02);
		axis = normalize(line);
		w *= 0.55 * (1.0 - UV.x) * step(1.0 - density * force, hash(s + 6.0)) * step(0.001, 1.0 - age);
	} else {
		world.y += kind == 2.0 ? 0.035 : 0.025;
		world += across * VERTEX.y;
		side = across;
		w = VERTEX.z * step(m.w, 0.12); // no ar não há chão a clarear nem a riscar
		if (kind == 3.0) {
			age = clamp((now - p.w) / skid_last, 0.0, 1.0);
			force = m.y;
		}
	}
	if (kind < 2.0) {
		if (PROJECTION_MATRIX[3][3] < 0.5) { // colada à câmera a fita viraria uma barra branca: afina, não tapa quem corre
			w *= smoothstep(0.2, 3.2, length(INV_VIEW_MATRIX[3].xyz - world));
		}
		side = cross(axis, eye);
		side = length(side) < 0.001 ? vec3(1.0, 0.0, 0.0) : normalize(side);
	}
	if (count < 2) {
		w = 0.0;
	}
	world += side * (UV.y * 2.0 - 1.0) * w;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
}

void fragment() {
	float c = abs(UV.y * 2.0 - 1.0);
	float free = clear_of(VERTEX, (VIEW_MATRIX * vec4(keep.xyz, 1.0)).xyz);
	float left = (1.0 - age) * (1.0 - age);
	if (kind == 3.0) {
		float grain = 0.55 + 0.45 * hash(floor(far * 9.0) + floor(UV.y * 5.0) * 7.0);
		ALBEDO = vec3(0.0);
		ALPHA = clamp(force * (1.0 - age) * (1.0 - c * c) * grain * 0.7, 0.0, 0.7);
	} else if (kind == 2.0) {
		float pool = exp(-c * c * 5.0) * shown * smoothstep(0.0, 0.2, along) * left * force * power * free;
		ALBEDO = main_color.rgb * pool * 0.55 * bright * (1.0 - 0.72 * day);
		ALPHA = 0.0;
	} else {
		float core = smoothstep(0.17, 0.05, c); // miolo branco fino
		float halo = pow(1.0 - c, 2.6); // brilho largo, que morre antes da borda
		float on = kind == 1.0 ? 1.0 : left;
		if (form == 1 && kind == 0.0) {
			core *= 0.25;
			halo = (1.0 - c * c) * (0.45 + 0.55 * hash(floor(UV.y * 9.0) + seed * 50.0));
			on *= 0.55;
		} else if (form == 2 && kind == 0.0) {
			on *= step(0.35 + 0.45 * age, hash(floor(far * 3.1 + seed * 13.0) + seed * 71.0));
		}
		on *= force * power * shown * free;
		vec3 aura = mix(edge_color.rgb, main_color.rgb, smoothstep(0.0, 0.5, halo)) * halo;
		vec3 col = aura * mix(1.0, 0.85, day) + mix(core_color.rgb, vec3(1.0), 0.6) * core * 2.4;
		float veil = form == 1 && kind == 0.0 ? 0.55 : 1.0;
		ALBEDO = col * bright * on;
		ALPHA = clamp((halo * mix(0.30, 0.62 * veil, day) + core * 0.65) * on, 0.0, 0.97);
	}
}
