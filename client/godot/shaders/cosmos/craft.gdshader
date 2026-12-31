shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
// #1181: a nave de longe: um ponto e a chama do motor, que aponta para o destino quando freia e para trás quando acelera. Parada, sem chama.
uniform vec3 aim = vec3(0.0, 1.0, 0.0); // para onde a chama sai (unidades da cena)
uniform float engine = 1.0; // 0 = motor parado
uniform float span = 1.0; // comprimento da chama (unidades da cena)
uniform float bright = 1.0;
uniform float ring = 0.0; // 0..1: algo acaba de acontecer com ela; 1 = agora
uniform float clock = 0.0;
uniform vec3 tint = vec3(0.55, 0.78, 1.0);
uniform float presence = 1.0;
varying vec2 v_uv;

void vertex() {
	vec3 origin = NODE_POSITION_WORLD;
	vec3 to_eye = normalize(CAMERA_POSITION_WORLD - origin);
	vec3 along = normalize(aim - to_eye * dot(aim, to_eye) + 1e-5);
	vec3 side = normalize(cross(along, to_eye));
	v_uv = VERTEX.xy;
	POSITION = PROJECTION_MATRIX * VIEW_MATRIX * vec4(origin + (along * VERTEX.y + side * VERTEX.x) * span, 1.0);
}

void fragment() {
	float r = length(v_uv);
	float core = 0.0035 / (r * r + 0.0016) * smoothstep(1.0, 0.3, r);
	float t = max(v_uv.y, 0.0);
	float w = 0.025 + 0.10 * t;
	float flame = exp(-v_uv.x * v_uv.x / (w * w)) * exp(-t * 3.6) * smoothstep(0.0, 0.03, v_uv.y) * smoothstep(1.0, 0.8, t) * (0.92 + 0.08 * sin(clock * 9.0 + t * 30.0));
	float far = 0.9 - 0.65 * ring;
	float wave = ring * exp(-pow((r - far) * 22.0, 2.0));
	ALBEDO = (mix(tint, vec3(1.0), 0.6) * core * mix(0.30, 1.0, engine) + tint * flame * engine * 1.6) * bright * presence + vec3(1.0, 0.62, 0.30) * wave * presence;
}
