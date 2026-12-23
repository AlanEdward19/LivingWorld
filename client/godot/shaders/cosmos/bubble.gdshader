shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: um universo por fora: membrana fina com cores de interferência, a galáxia dele girando dentro e, se instável, a pele rasgando.
// INSTANCE_CUSTOM: x = semente, y = estabilidade, z = 1 o de casa / 2 sob o cursor, +4 o de casa, w = força da incursão.
#include "noise.gdshaderinc"
uniform sampler2D disk_tex : repeat_disable, filter_linear;
uniform vec3 centre_at = vec3(0.0);
uniform float unit = 1.0; // unidades da cena por raio de bolha
uniform float presence = 1.0;
uniform float clock = 0.0;
uniform mat3 view_axes = mat3(1.0); // câmera -> cena
uniform mat3 home_axes = mat3(1.0); // o plano da galáxia em foco (cena): a mesma que se via em volume
uniform float home_disk = 0.74; // raio do disco dela (raios da bolha)
uniform float home_inner = 1.0; // quanto dela já é desenhada aqui
uniform float settled = 1.0; // 1 = cada bolha com o próprio giro
const float INNER_DISK = 0.74;
varying vec2 v_at;
varying vec4 v_info;
varying vec3 v_tint;
varying vec3 v_look; // do centro da bolha para a câmera (cena)

void vertex() {
	vec3 at = centre_at + MODEL_MATRIX[3].xyz * unit;
	vec4 c = VIEW_MATRIX * vec4(at, 1.0);
	float d = length(c.xyz);
	vec3 f = c.xyz / max(d, 1e-9);
	vec3 right = normalize(cross(f, vec3(0.0, 1.0, 0.0)));
	vec3 up = cross(right, f);
	c.xyz += (right * VERTEX.x + up * VERTEX.y) * unit * 1.35;
	POSITION = PROJECTION_MATRIX * c;
	v_at = VERTEX.xy * 1.35;
	v_info = INSTANCE_CUSTOM;
	v_tint = COLOR.rgb;
	v_look = -(mat3(INV_VIEW_MATRIX) * f);
}

void fragment() {
	float r = length(v_at);
	vec3 look = normalize(v_look);
	vec3 right = normalize(view_axes * vec3(1.0, 0.0, 0.0));
	vec3 up = normalize(view_axes * vec3(0.0, 1.0, 0.0));
	right = normalize(right - look * dot(right, look));
	up = cross(look, right);
	float seed = v_info.x;
	float weak = 1.0 - v_info.y;
	vec3 col = vec3(0.0);
	float alpha = 0.0;
	float wobble = noise1(vec3(v_at * 1.6, clock * 0.10 + seed * 9.0)) * (0.010 + 0.045 * weak);
	float rr = r + wobble;
	if (rr < 1.03) {
		float z = sqrt(max(1.0 - rr * rr, 0.0));
		vec3 n = right * v_at.x + up * v_at.y + look * z;
		float rim = 1.0 - z;
		// a galáxia de dentro: o plano dela cortado pelo raio. A do universo em foco parte de onde a de volume estava
		float here = v_info.z > 3.5 ? 1.0 : 0.0;
		float same = here;
		float side = fract(seed * 7.0) > 0.5 ? -1.0 : 1.0; // metade se vê por baixo: gira ao contrário
		vec3 axis = normalize(mix(normalize(vec3(sin(seed * 17.0) * 0.8, 1.0, cos(seed * 23.0) * 0.8)) * side, home_axes[1], same));
		vec3 ro = n;
		vec3 rd = -look;
		vec3 e = normalize(mix(normalize(cross(vec3(0.0, 0.0, 1.0), axis)), home_axes[0], same));
		e = normalize(e - axis * dot(e, axis));
		vec3 g = cross(e, axis);
		float den = dot(rd, axis);
		float t = -dot(ro, axis) / (abs(den) < 0.05 ? 0.05 * sign(den + 1e-6) : den);
		vec3 hit = ro + rd * t;
		vec2 q = vec2(dot(hit, e), dot(hit, g)) / mix(INNER_DISK, home_disk, here);
		float a = (mod(clock * 0.025 + seed * 6.0, 6.2831853) - 3.1415927) * (1.0 - same);
		q = vec2(q.x * cos(a) - q.y * sin(a), q.x * sin(a) + q.y * cos(a));
		vec3 inner = vec3(0.0);
		float own = 1.0 - here * (1.0 - settled); // a cor da bolha tinge a galáxia só depois que ela vira a da bolha
		if (t > 0.0 && length(q) < 1.0) {
			vec4 disk = textureLod(disk_tex, q * 0.5 + 0.5, 0.0);
			inner = disk.rgb * disk.rgb * (1.0 - disk.a * 0.6);
			inner = mix(inner, vec3(dot(inner, vec3(0.4))) * v_tint * 2.1, 0.55 * own) * 1.5;
		}
		float wide = mix(INNER_DISK, home_disk, here) / INNER_DISK;
		float core = exp(-dot(cross(ro, rd), cross(ro, rd)) * 110.0 / (wide * wide));
		inner += mix(vec3(1.0, 0.86, 0.70), v_tint, 0.35 * own) * core * 0.42;
		inner *= mix(1.0, home_inner, here);
		core *= mix(1.0, home_inner, here);
		// membrana
		float film = noise1(n * 1.7 + vec3(seed * 5.0, clock * 0.03, 0.0)) + 0.5 * noise1(n * 4.1 + vec3(0.0, clock * 0.05, seed));
		vec3 bands = 0.5 + 0.5 * cos(6.2831853 * (film * 0.55 + rim * 1.6 + vec3(0.0, 0.33, 0.67)));
		float shell = pow(rim, 2.2) * 0.95 + pow(rim, 9.0) * 0.8;
		col = inner + mix(v_tint, bands, 0.30) * shell * 0.95 + v_tint * 0.022;
		// reflexo: um arco fino junto à borda, como numa bolha de sabão
		vec2 lit = vec2(rr - 0.90, atan(v_at.y, v_at.x) - 2.15);
		col += vec3(0.85, 0.93, 1.0) * exp(-lit.x * lit.x * 1400.0 - lit.y * lit.y * 9.0) * 0.40;
		// rasgos: quanto menos estável, mais a pele abre
		float crack = 1.0 - min(abs(noise1(n * 3.1 + seed * 3.0 + noise4(n * 2.0 + clock * 0.05).yzw * 0.10)) * (9.0 - weak * 4.0), 1.0);
		float open = smoothstep(0.35, 0.85, weak);
		col += mix(vec3(1.0, 0.35, 0.15), vec3(1.0, 0.8, 0.5), crack) * pow(max(crack, 0.0), 3.0) * open * (0.6 + 0.4 * sin(clock * 3.0 + seed * 9.0)) * 1.3;
		alpha = clamp(0.30 + shell * 0.55 + core * 0.3, 0.0, 0.9);
	}
	// a borda cobre o pixel aos poucos: por dentro a membrana, por fora o halo, sem fio preto nem serrilha entre os dois
	float inside = clamp((1.0 - rr) / max(fwidth(rr), 1e-4) + 0.5, 0.0, 1.0);
	col *= inside;
	alpha *= inside;
	float out_r = max(rr - 1.0, 0.0);
	vec3 halo = v_tint * (exp(-out_r * 13.0) * 0.20 + exp(-out_r * 60.0) * 0.35) * (1.0 - inside);
	float mark = mod(v_info.z, 4.0);
	if (mark > 0.5) // o universo de casa (e o em foco) tem um anel fino em volta
		halo += mix(v_tint, vec3(1.0), 0.6) * exp(-pow((r - 1.13) / 0.006, 2.0)) * (mark > 1.5 ? 0.75 : 0.22);
	if (v_info.w > 0.0)
		halo += vec3(1.0, 0.18, 0.52) * (exp(-out_r * 7.0) * 0.55 + exp(-pow((rr - 1.0 - fract(clock * 0.28) * 0.32) / 0.02, 2.0)) * (1.0 - fract(clock * 0.28))) * v_info.w * step(0.97, rr);
	halo *= smoothstep(1.35, 1.12, r);
	ALBEDO = (col + halo) * presence;
	ALPHA = alpha * presence;
}
