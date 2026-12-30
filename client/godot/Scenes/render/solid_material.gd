extends RefCounted
## #1320: o material de prédio, rua, cerca, tronco, pedra: a cor de sempre (do vértice ou da peça) com o relevo de `material_detail.gd`. O tipo
## vem no alfa da cor do vértice (`code`) ou no uniforme `kind` da peça solta. Chuva escurece e dá brilho; a neve do motor pousa no que olha
## para cima. Um programa só para todos: o prédio do lote, o prédio sozinho e a peça solta são idênticos.

const Shared := preload("res://Scenes/render/shared_make.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const KIND_META := "surface_kind"

const SHADER := """
shader_type spatial;
DETAIL_CHUNK
uniform vec4 tint : source_color = vec4(1.0);
uniform float kind = -1.0; // -1: vem no alfa do vértice
uniform float linear_colors = 0.0; // 1: a cor do vértice já é linear (a malha das ruas sempre foi assim)
uniform float by_colour = 0.0; // 1: rua e quintal: o tipo sai da cor (cinza é laje, que já é peça e só ganha grão; verde é capim, o resto terra) e o lado é madeira
uniform float open_sky = 1.0; // 0: debaixo da terra: nem chuva nem neve
varying vec3 wpos;
varying vec3 wnormal;
varying vec3 clouded;
varying flat vec3 paint;
varying flat float layer;
varying vec2 plane; // onde se lê a camada, na face
varying flat vec3 along; // os dois rumos da face, já na vista: por face, não em cada ponto da tela
varying flat vec3 upward;
varying flat vec2 traits; // a escala e a aspereza da camada: lidas aqui, a tabela não é copiada em cada ponto da tela
void vertex() {
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	clouded = open_sky > 0.5 ? cloud_at(wpos) : vec3(1.0);
	wnormal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	vec3 c = COLOR.rgb;
	paint = mix(mix(pow((c + 0.055) / 1.055, vec3(2.4)), c / 12.92, vec3(lessThan(c, vec3(0.04045)))), c, linear_colors) * tint.rgb;
	layer = kind >= 0.0 ? kind : floor((1.0 - COLOR.a) * 32.0 + 0.5);
	if (by_colour > 0.5) {
		float v = max(c.r, max(c.g, c.b));
		float s = (v - min(c.r, min(c.g, c.b))) / max(v, 0.01);
		layer = wnormal.y < 0.5 ? PLANKS_LAYER : s < 0.17 ? SLAB_LAYER : c.g > c.r ? GRASS_LAYER : SOIL_LAYER;
	}
	traits = vec2(SCALES[int(layer)], ROUGHS[int(layer)]);
	vec3 side;
	vec3 rise;
	surface_axes(wnormal, side, rise);
	plane = vec2(dot(wpos, side), -dot(wpos, rise)) * traits.x;
	along = (VIEW_MATRIX * vec4(side, 0.0)).xyz;
	upward = (VIEW_MATRIX * vec4(rise, 0.0)).xyz;
}
void fragment() {
	vec3 col = paint;
	float rough = 0.9;
	float snow = open_sky * lw_snow * smoothstep(0.3, 0.75, wnormal.y);
	float seen = detail_on > 0.5 ? detail_seen(vec3(dFdx(plane), 0.0), vec3(dFdy(plane), 0.0), 1.0) : 0.0;
	rough = mix(0.9, traits.y, detail_on);
	if (seen > 0.0) {
		vec4 d = calm(texture(detail, vec3(plane, layer)), seen, rough);
		float close = layer == ROCK_LAYER ? detail_seen(vec3(dFdx(plane), 0.0), vec3(dFdy(plane), 0.0), GRAIN) : 0.0;
		if (close > 0.0) {
			vec4 g = texture(detail, vec3(plane.yx * GRAIN, layer));
			d.rgb += (g.rgb - 0.5) * vec3(0.8, 0.8, 0.7) * close;
		}
		if (by_colour > 0.5 && layer == SLAB_LAYER) { // a laje da rua é grão fino: com a luz rasante da lua o relevo cheio parecia reboco rachado
			d.rgb = mix(vec3(0.5), d.rgb, 0.4);
		}
		vec2 slope = (d.rg * 2.0 - 1.0) * (1.0 - snow * 0.8);
		NORMAL = normalize(NORMAL + along * slope.x - upward * slope.y);
		col *= mix(d.b * 2.0, 1.0, snow);
		rough = d.a;
		snow *= smoothstep(0.0, 0.25, lw_snow - (d.b - 0.5) * 0.6); // a neve rala deixa o relevo à mostra
	}
	float soaked = open_sky * lw_wet * (0.55 + 0.45 * smoothstep(-0.2, 0.8, wnormal.y));
	col *= 1.0 - 0.26 * soaked;
	rough = mix(rough, 0.34, soaked * 0.75);
	ALBEDO = mix(col, vec3(0.80, 0.85, 0.90), snow * 0.85) * clouded;
	ROUGHNESS = mix(rough, 0.75, snow);
	SPECULAR = 0.4;
}
"""
static var _cache := {}
const KEPT := 512 ## cores guardadas: passou disso, a lista recomeça (quem usa um material o segura)


static func shader() -> Shader:
	return Shared.once("solid", func() -> Shader:
		var made := Shader.new()
		made.code = SHADER.replace("DETAIL_CHUNK", Detail.chunk()).replace("ROCK_LAYER", "%d.0" % Detail.ROCK).replace("PLANKS_LAYER", "%d.0" % Detail.PLANKS) \
			.replace("SLAB_LAYER", "%d.0" % Detail.PLASTER).replace("GRASS_LAYER", "%d.0" % Detail.GRASS).replace("SOIL_LAYER", "%d.0" % Detail.SOIL)
		return made)


static func make(kind := -1, color := Color.WHITE) -> ShaderMaterial:
	var out := ShaderMaterial.new()
	out.shader = shader()
	out.set_shader_parameter("tint", color)
	out.set_shader_parameter("kind", float(kind))
	Detail.use(out)
	return out


## A peça de uma cor e um tipo, uma por combinação para a cidade inteira.
static func of(color: Color, kind: int) -> ShaderMaterial:
	var key := [color, kind]
	if not _cache.has(key):
		if _cache.size() >= KEPT:
			_cache.clear()
		var out := make(kind, color)
		out.set_meta(KIND_META, kind)
		_cache[key] = out
	return _cache[key]


## A cor de vértice de uma peça com este material: o tipo vai no alfa (32 passos de folga nos 8 bits).
static func paint_of(material: Material) -> Color:
	if material is ShaderMaterial and material.has_meta(KIND_META):
		var color: Color = material.get_shader_parameter("tint")
		color.a = code(int(material.get_meta(KIND_META)))
		return color
	return (material as BaseMaterial3D).albedo_color if material is BaseMaterial3D else Color.WHITE


static func code(kind: int) -> float:
	return 1.0 - kind / 32.0
