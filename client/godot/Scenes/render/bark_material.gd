extends RefCounted
## #1320: a casca: sulcos em pé em volta do tronco (a volta vem do UV da malha, então não há emenda nem torção), cor própria por árvore,
## musgo no pé e do lado da sombra, molhado e neve do motor. O tronco vive à sombra da copa: `lift` devolve a luz que o chão da mata rebate
## nele, na cor dele, que a luz ambiente única da cena não tem como dar.

const Detail := preload("res://Scenes/render/material_detail.gd")

const SHADER := """
shader_type spatial;
DETAIL_CHUNK
uniform vec4 near_at = vec4(0.0); // x, z, alcance: dentro dele o tronco de longe se recolhe (entra o de `near_trees.gd`)
varying vec3 wpos;
varying float foot;
varying vec3 paint;
void vertex() {
	vec3 root = MODEL_MATRIX[3].xyz;
	if (distance(root.xz, near_at.xy) < near_at.z && INSTANCE_CUSTOM.r < 0.5) VERTEX = vec3(0.0);
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	foot = wpos.y - (MODEL_MATRIX * vec4(0.0, -0.25, 0.0, 1.0)).y;
	paint = COLOR.rgb;
}
void fragment() {
	vec3 col = paint * mix(0.62, 1.0, smoothstep(-0.05, 0.35, foot));
	vec3 n = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
	float rough = 0.95;
	float snow = lw_snow * smoothstep(0.35, 0.8, n.y + n.x * 0.35);
	vec2 uv = vec2(UV.x * 3.0, wpos.y * 0.75);
	float seen = detail_seen(dFdx(wpos), dFdy(wpos), 1.6) * detail_on;
	if (seen > 0.0) {
		vec4 d = calm(textureGrad(detail, vec3(uv, BARK_LAYER), dFdx(uv), dFdy(uv)), seen, rough);
		vec3 side = normalize(vec3(n.z, 0.0, -n.x) + vec3(0.0001, 0.0, 0.0));
		vec2 slope = d.rg * 2.0 - 1.0;
		NORMAL = normalize((VIEW_MATRIX * vec4(normalize(n + side * slope.x + vec3(0.0, slope.y, 0.0)), 0.0)).xyz);
		col *= d.b * 2.0;
		float moss = smoothstep(0.9, 0.0, foot) * smoothstep(-0.3, 0.7, -n.z) * smoothstep(0.40, 0.58, d.b);
		col = mix(col, vec3(0.10, 0.15, 0.045), moss * 0.55 * seen);
		rough = d.a;
	}
	col *= 1.0 - 0.3 * lw_wet;
	ALBEDO = mix(col, vec3(0.80, 0.85, 0.90), snow * 0.85);
	ROUGHNESS = mix(rough, 0.45, lw_wet * 0.6);
	SPECULAR = 0.3;
}
"""
static var _shader: Shader


static func make() -> ShaderMaterial:
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER.replace("DETAIL_CHUNK", Detail.chunk()).replace("BARK_LAYER", "%d.0" % Detail.BARK)
	var out := ShaderMaterial.new()
	out.shader = _shader
	Detail.use(out)
	return out


## A cor da casca: parda e quente na conífera, acinzentada na folhosa, clara numa de cada tantas espécies; `species` (0..1) e `roll` (0..1).
static func tone(conifer: bool, species: float, roll: float) -> Color:
	var out := Color("8c6246") if conifer else Color("7c6549").lerp(Color("94836a"), species)
	return out.darkened(0.16 * roll) if roll > 0.5 else out.lightened(0.10 * roll)
