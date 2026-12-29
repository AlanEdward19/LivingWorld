extends RefCounted
## #1320: a folha: a copa ganha tufos (o relevo do capim), deixa passar a luz de trás (contra o sol ela acende em vez de virar mancha
## escura), balança de leve e segura a neve por cima. Um programa e um material para todas as copas; a cor segue na instância.

const Detail := preload("res://Scenes/render/material_detail.gd")

const SHADER := """
shader_type spatial;
FACES
DETAIL_CHUNK
uniform float shrink = 1.0; // a copa que só faz sombra é um pouco menor que a que se vê: senão escureceria a própria folhagem
uniform vec4 near_at = vec4(0.0); // x, z, alcance: dentro dele a copa de longe se recolhe (entra a de `near_trees.gd`)
uniform float through = 0.26; // quanto da luz de trás atravessa
varying vec3 wpos;
varying vec3 wnormal;
varying vec3 paint;
void vertex() {
	vec3 root = MODEL_MATRIX[3].xyz;
#ifndef CLOSE
	if (INSTANCE_CUSTOM.r > 0.5) { // a folhosa mora nos atributos da mesma malha
		VERTEX = CUSTOM0.xyz;
		NORMAL = CUSTOM1.xyz;
	}
	if (distance(root.xz, near_at.xy) < near_at.z) VERTEX = vec3(0.0);
#endif
	// cada árvore com a silhueta dela: a copa puxa para um lado e tem reentrância
	float around = atan(VERTEX.z, VERTEX.x) + root.x * 2.3 + root.z * 1.7;
	VERTEX.xz *= 0.93 + 0.08 * sin(around * 2.0 + root.x) + 0.05 * sin(around * 3.0 + root.z * 2.0);
	VERTEX *= shrink;
	vec3 at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	wnormal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	wpos = at;
	at.xz += vec2(sin(TIME * 0.9 + root.x * 1.7), cos(TIME * 0.7 + root.z * 1.3)) * 0.018 * clamp(0.5 + (at.y - root.y) * 0.4, 0.0, 1.0); // pela altura: lado e fundo da copa andam juntos, sem fresta
	VERTEX = (inverse(MODEL_MATRIX) * vec4(at, 1.0)).xyz;
	paint = COLOR.rgb;
	NORMAL = normalize(NORMAL);
}
void fragment() {
	vec3 col = paint;
	vec3 n = normalize(wnormal);
#ifndef CLOSE
	// a copa barata é um sólido de poucas faces: rente ao contorno (do olho ou da luz) ela se rasga em folhas
	vec3 lean_out = abs(n);
	vec2 rim_at = lean_out.y > max(lean_out.x, lean_out.z) ? wpos.xz : lean_out.x > lean_out.z ? wpos.zy : wpos.xy;
	float facing = abs(dot(n, RIM_VIEW));
	if (facing < 0.7 && facing < 0.7 * smoothstep(0.60, 0.36, texture(detail, vec3(rim_at * 1.1, CLUMP)).b)) discard;
#endif
	float snow = lw_snow * smoothstep(0.05, 0.6, n.y);
	float thin = 1.0;
	NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz); // o verso do ramo acende como a frente
	if (detail_on > 0.5) { // o volume é da malha; o ruído mancha a folhagem de longe e a desmancha em folhas de perto
		vec3 lean = abs(n);
		vec2 at = lean.y > max(lean.x, lean.z) ? wpos.xz : lean.x > lean.z ? wpos.zy : wpos.xy;
		vec4 mottle = texture(detail, vec3(at * 0.33, CLUMP));
		col *= mix(0.74, 1.20, smoothstep(0.3, 0.7, mottle.b));
		thin = 0.9 + (mottle.b - 0.5) * 2.0;
#ifndef CLOSE
		vec4 tufts = texture(detail, vec3(at * 0.8 + mottle.rg * 0.2, CLUMP)); // de longe a copa é lisa: os tufos dão a ela o volume que a malha não tem
		float far_seen = detail_seen(dFdx(wpos), dFdy(wpos), 0.8);
		col *= mix(1.0, mix(0.58, 1.28, smoothstep(0.38, 0.62, tufts.b)), far_seen);
		vec3 along = normalize(vec3(-n.z, 0.0, n.x) + vec3(0.0001, 0.0, 0.0));
		vec2 swell = (tufts.rg * 2.0 - 1.0) * 1.6 * far_seen;
		n = normalize(n + along * swell.x + cross(n, along) * swell.y);
		NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
#else
		float seen = detail_seen(dFdx(wpos), dFdy(wpos), 1.9);
		if (seen > 0.0) {
			vec4 leaves = calm(texture(detail, vec3(at * 1.9 + mottle.rg * 0.12, CLUMP)), seen, 0.85);
			col *= mix(1.0, mix(0.52, 1.36, smoothstep(0.40, 0.60, leaves.b)), seen);
			vec3 side = normalize(vec3(-n.z, 0.0, n.x) + vec3(0.0001, 0.0, 0.0));
			vec2 slope = (leaves.rg * 2.0 - 1.0) * 1.5;
			n = normalize(n + side * slope.x + cross(n, side) * slope.y);
			NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
		}
#endif
		snow *= smoothstep(0.35, 0.6, mottle.b + lw_snow * 0.25);
	}
	ALBEDO = mix(col * (1.0 - 0.18 * lw_wet), vec3(0.80, 0.85, 0.90), snow * 0.9);
	BACKLIGHT = mix(col * vec3(1.15, 1.25, 0.6) * through * thin, vec3(0.22, 0.26, 0.32), snow);
	ROUGHNESS = mix(0.85, 0.45, lw_wet * 0.7);
	SPECULAR = 0.3;
}
"""
static var _shaders := {}


## `close`: a copa de perto, com ramos que se veem dos dois lados. `shade`: a que só faz sombra (o contorno é o que a luz vê).
static func make(close := false, shade := false) -> ShaderMaterial:
	var key := [close, shade]
	if not _shaders.has(key):
		_shaders[key] = Shader.new()
		_shaders[key].code = SHADER.replace("DETAIL_CHUNK", Detail.chunk()).replace("FACES", "render_mode cull_disabled;\n#define CLOSE" if close else "") \
			.replace("CLUMP", "%d.0" % Detail.GRASS).replace("RIM_VIEW", "INV_VIEW_MATRIX[2].xyz" if shade else "normalize(CAMERA_POSITION_WORLD - wpos)")
	var out := ShaderMaterial.new()
	out.shader = _shaders[key]
	Detail.use(out)
	return out
