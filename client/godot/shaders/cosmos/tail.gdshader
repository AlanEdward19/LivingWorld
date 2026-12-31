shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #689: cometa: a cabeleira e as duas caudas (a de gás, reta e azul, para longe do sol; a de poeira, curva e dourada, atrás da órbita).
#include "noise.gdshaderinc"
uniform vec3 away = vec3(1.0, 0.0, 0.0); // para longe do sol (unidades da cena)
uniform vec3 behind = vec3(0.0, 0.0, 1.0); // contrário ao movimento
uniform float span = 1.0; // comprimento (unidades da cena)
uniform float strength = 1.0; // perto do sol = 1
uniform float clock = 0.0;
uniform vec3 gas = vec3(0.35, 0.62, 1.0);
uniform vec3 dust = vec3(1.0, 0.80, 0.52);
uniform float least = 0.01; // meia largura mínima
uniform vec3 star_at = vec3(0.0); // a estrela não fica atrás da cauda
uniform float star_r = 0.0;
varying vec2 v_uv;
varying vec3 v_at;

void vertex() {
	vec3 origin = NODE_POSITION_WORLD;
	vec3 to_eye = normalize(CAMERA_POSITION_WORLD - origin);
	vec3 along = normalize(away - to_eye * dot(away, to_eye) + 1e-5);
	vec3 side = normalize(cross(along, to_eye));
	float t = VERTEX.y * 0.5 + 0.5; // 0 na cabeça
	vec3 p = origin + away * (t * 1.40 - 0.40) * span + side * VERTEX.x * max(span * 0.46, least * 6.0);
	v_uv = vec2(VERTEX.x, t * 1.40 - 0.40);
	// a poeira curva: a folha inteira acompanha
	v_at = p;
	POSITION = PROJECTION_MATRIX * VIEW_MATRIX * vec4(p, 1.0);
}

void fragment() {
	float t = max(v_uv.y, 0.0);
	float bend = 0.55 * t * t;
	float gas_w = 0.018 + 0.075 * t;
	float streak = 0.65 + 0.55 * noise1(vec3(v_uv.x * 26.0, t * 3.0 - clock * 0.22, 3.0)) + 0.25 * noise1(vec3(v_uv.x * 70.0, t * 6.0 - clock * 0.4, 9.0));
	float ion = exp(-pow(v_uv.x / gas_w, 2.0)) * exp(-t * 2.2) * streak;
	float dw = 0.03 + 0.30 * t;
	float d = (v_uv.x - bend) / dw;
	float powder = exp(-d * d * (d < 0.0 ? 2.2 : 1.0)) * exp(-t * 3.0) * (0.75 + 0.35 * noise1(vec3(d * 3.0, t * 5.0, clock * 0.03)));
	float head = length(vec2(v_uv.x * 0.46, v_uv.y));
	float coma = 0.0011 / (head * head + 0.0004) * exp(-head * 14.0);
	float start = smoothstep(-0.03, 0.02, v_uv.y);
	vec3 c = gas * ion * 0.85 * start + dust * powder * 0.55 * start + mix(gas, vec3(1.0), 0.6) * coma;
	float rim = smoothstep(1.0, 0.75, abs(v_uv.x)) * smoothstep(1.0, 0.8, v_uv.y) * smoothstep(-0.40, -0.18, v_uv.y);
	vec3 ray = normalize(v_at);
	float by = length(star_at - ray * max(dot(star_at, ray), 0.0)) / max(star_r, 1e-9);
	ALBEDO = c * strength * rim * smoothstep(0.95, 1.9, by);
}
