// #1361: o que a corrida deixa no ar e no chão, num desenho só: as fitas de luz presas às alturas do corpo, as descargas que saltam delas e o clarão no chão.
// VERTEX = (altura 0..1, lado em u, largura), UV = (ao longo, de través), UV2 = (tipo: 0 fita, 1 descarga, 2 chão, 3 risco da freada; semente).
// `points`: xyz e o instante em que o corpo passou; `marks`: força, freada, distância andada, 0. Do mais velho ao mais novo.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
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
uniform float beat = 14.0; // vezes por segundo que a descarga muda de caminho
uniform float power = 1.0;
uniform float bright = 1.0;
uniform float day = 0.0; // de dia o traço tem borda escura e cor cheia: luz somada não se vê no claro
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

void vertex() {
	kind = UV2.x;
	seed = UV2.y;
	along = UV.x;
	float top = float(count - 1);
	float k = UV.x * top;
	float beat_now = floor(now * beat + seed * 7.0);
	if (kind == 1.0) {
		float back = hash(seed * 311.0 + beat_now);
		k = top - back * back * top * 0.75; // a maioria sai de perto do corpo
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
	float w = VERTEX.z * width;
	vec3 side = vec3(0.0);
	if (kind == 0.0) {
		float s = seed * 97.0;
		vec2 off;
		if (form == 0) {
			off = vec2(zig(far * 2.6, s + beat_now), zig(far * 2.6, s + 31.0 + beat_now)) * 0.20 + vec2(zig(far * 0.7, s), zig(far * 0.7, s + 11.0)) * 0.16;
		} else if (form == 1) {
			off = vec2(sin(far * 1.1 - now * 5.0 + s), cos(far * 0.8 - now * 4.0 + s * 1.7)) * 0.16;
			w *= 2.6 + 2.0 * age;
		} else {
			off = vec2(zig(far * 0.9, s), zig(far * 0.9, s + 7.0)) * 0.10;
			off.y -= age * age * 0.5;
		}
		off *= jag * 2.0 * smoothstep(0.0, 0.10, 1.0 - UV.x + age * 0.6);
		world += vec3(0.0, max(0.03, VERTEX.x * tall + off.y), 0.0) + across * (VERTEX.y + off.x);
		w *= (1.0 - 0.6 * age) * step(seed * 8.0, bands - 0.5);
	} else if (kind == 1.0) {
		float s = seed * 311.0 + beat_now * 3.7;
		vec3 from = world + vec3(0.0, tall * mix(0.12, 0.95, hash(s + 1.0)), 0.0) + across * 0.14 * (hash(s + 2.0) * 2.0 - 1.0);
		vec3 way = across * (hash(s + 3.0) * 2.0 - 1.0) * 1.3 - axis * hash(s + 4.0) * 0.9 + vec3(0.0, hash(s + 5.0) * 1.2 - 0.85, 0.0);
		vec3 to = from + way * (0.55 + 0.75 * force);
		to.y = max(to.y, world.y + 0.02);
		vec3 line = to - from;
		float bend = sin(UV.x * PI) * 0.17;
		world = from + line * UV.x + (across * zig(UV.x * 7.0, s) + vec3(0.0, 1.0, 0.0) * zig(UV.x * 7.0, s + 13.0)) * bend;
		world.y = max(world.y, p.y + 0.02);
		axis = normalize(line);
		w *= (1.0 - 0.75 * UV.x) * step(1.0 - density * force, hash(s + 6.0)) * step(0.001, 1.0 - age);
	} else {
		world.y += kind == 2.0 ? 0.035 : 0.025;
		world += across * VERTEX.y;
		side = across;
		w = VERTEX.z;
		if (kind == 3.0) {
			age = clamp((now - p.w) / skid_last, 0.0, 1.0);
			force = m.y;
		}
	}
	if (kind < 2.0) {
		if (PROJECTION_MATRIX[3][3] < 0.5) { // colada à câmera a fita viraria uma barra branca: afina, não tapa quem corre
			w *= smoothstep(0.2, 3.2, length(INV_VIEW_MATRIX[3].xyz - world));
		}
		vec3 view = PROJECTION_MATRIX[3][3] > 0.5 ? normalize(INV_VIEW_MATRIX[2].xyz) : normalize(INV_VIEW_MATRIX[3].xyz - world);
		side = cross(axis, view);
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
	float left = (1.0 - age) * (1.0 - age);
	if (kind == 3.0) {
		float grain = 0.55 + 0.45 * hash(floor(far * 9.0) + floor(UV.y * 5.0) * 7.0);
		ALBEDO = vec3(0.0);
		ALPHA = clamp(force * (1.0 - age) * (1.0 - c * c) * grain * 0.7, 0.0, 0.7);
	} else if (kind == 2.0) {
		float pool = exp(-c * c * 5.0) * left * force * power;
		ALBEDO = main_color.rgb * pool * 0.55 * bright * (1.0 - 0.72 * day);
		ALPHA = 0.0;
	} else {
		float core = smoothstep(0.30, 0.06, c);
		float halo = exp(-c * c * 5.5);
		float on = kind == 1.0 ? 1.0 : left;
		if (form == 1 && kind == 0.0) {
			core *= 0.25;
			halo = (1.0 - c * c) * (0.45 + 0.55 * hash(floor(UV.y * 9.0) + seed * 50.0));
			on *= 0.55;
		} else if (form == 2 && kind == 0.0) {
			on *= step(0.35 + 0.45 * age, hash(floor(far * 3.1 + seed * 13.0) + seed * 71.0));
		}
		on *= force * power;
		vec3 col = mix(edge_color.rgb, main_color.rgb, halo) * halo * 0.9 + core_color.rgb * core * 2.4;
		float body = smoothstep(0.62, 0.40, c); // de dia: miolo claro, corpo na cor do poder, borda de tinta
		float ink = smoothstep(1.0, 0.72, c);
		float veil = form == 1 && kind == 0.0 ? 0.55 : 1.0;
		vec3 drawn = mix(edge_color.rgb * 0.10, main_color.rgb * 1.05, body);
		drawn = mix(drawn, core_color.rgb * 1.5, core);
		ALBEDO = mix(col * bright, drawn * ink * veil, day) * on;
		ALPHA = clamp(mix(halo * 0.35 + core * 0.65, ink * veil, day) * on, 0.0, 0.97);
	}
}
