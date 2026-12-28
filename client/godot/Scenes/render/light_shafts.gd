extends MeshInstance3D
## #1320: feixe de luz barato: lâminas finas somadas à cena, na direção do sol do motor, com poeira que anda dentro. Serve à janela
## (`through_windows`) e à mata (`among_trees`). Cada lâmina se apaga nas bordas, no comprimento, rente ao olho e onde encosta em alguma
## coisa, então não há quina. Sem sol, sem janela virada para ele ou sem árvore perto, o nó não é desenhado.

const Grid := preload("res://Scenes/grid.gd")

const SHADER := """
shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded, shadows_disabled, fog_disabled;
uniform sampler2D noise : filter_linear_mipmap, repeat_enable;
uniform sampler2D depth : hint_depth_texture, filter_nearest, repeat_disable;
uniform vec3 tint : source_color = vec3(1.0, 0.9, 0.7);
uniform float strength = 0.0;
uniform float clear_of_eye = 1.6; // o feixe se apaga até esta distância do olho
varying vec3 wpos;
void vertex() {
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}
void fragment() {
	float edge = pow(sin(UV.x * 3.14159265), 2.0);
	float along = smoothstep(0.0, UV2.x, UV.y) * (1.0 - smoothstep(0.35, 1.0, UV.y));
	float dust = texture(noise, vec2(wpos.x + wpos.z, wpos.y) * 0.35 + vec2(TIME * 0.006, -TIME * 0.004)).r;
	vec4 back = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, textureLod(depth, SCREEN_UV, 0.0).r, 1.0);
	float gap = VERTEX.z - back.z / back.w;
	float near = PROJECTION_MATRIX[3][3] > 0.5 ? 1.0 : smoothstep(clear_of_eye * 0.2, clear_of_eye, -VERTEX.z);
	ALBEDO = tint;
	ALPHA = strength * edge * along * mix(0.65, 1.25, dust) * smoothstep(0.0, 0.35, gap) * near;
}
"""
const SHEETS := 3 ## lâminas por janela
const REACH := 2.6 ## comprimento do feixe da janela (unidades)
const TREE_SHAFTS := 18
const TREE_REACH := 9.0 ## da vista: a mata mais longe não ganha feixe

static var _shader: Shader
var material := ShaderMaterial.new()


func _init() -> void:
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER
	material.shader = _shader
	material.set_shader_parameter("noise", preload("res://Scenes/render/sky_noise.gd").texture())
	material.render_priority = 2
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	visible = false


## `strength` 0 apaga (e deixa de desenhar).
func shine(strength: float, tint: Color) -> void:
	visible = strength > 0.004 and mesh != null
	if visible:
		material.set_shader_parameter("strength", strength)
		material.set_shader_parameter("tint", tint)


## `windows`: [[centro, para fora (Vector3), largura, altura]]; `sun`: a direção até o sol. A janela que não olha para o sol fica de fora.
func through_windows(windows: Array, sun: Vector3) -> int:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	var lit := 0
	for window: Array in windows:
		var out: Vector3 = window[1]
		if out.dot(sun) < 0.12 or sun.y <= 0.0:
			continue
		lit += 1
		var side := out.cross(Vector3.UP).normalized() * float(window[2]) * 0.5
		for k in SHEETS:
			var at: Vector3 = window[0] + Vector3.UP * float(window[3]) * (float(k) + 0.5 - SHEETS * 0.5) / SHEETS
			_sheet(tool, at - side, at + side, -sun * REACH, 0.05)
		var up := Vector3.UP * float(window[3]) * 0.5 # e uma em pé, para o feixe ter corpo visto de lado
		_sheet(tool, window[0] - up, window[0] + up, -sun * REACH, 0.05)
	mesh = _done(tool, lit)
	return lit


## Os feixes entre as copas: `crowns` = [ponto alto da copa] já escolhidas perto da vista; descem na direção da luz até o chão.
func among_trees(crowns: PackedVector3Array, sun: Vector3, eye: Vector3) -> int:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	var made := 0
	for top in crowns:
		if made >= TREE_SHAFTS or sun.y < 0.05:
			break
		var fall := -sun * minf((top.y - Grid.lift_at(top.x, top.z)) / sun.y, 7.0)
		var side := fall.cross(eye - top).normalized() * (0.14 + 0.16 * fposmod(top.x * 3.7 + top.z * 1.9, 1.0))
		var beside := side.normalized() * 0.55
		_sheet(tool, top + beside - side, top + beside + side, fall, 0.3)
		made += 1
	mesh = _done(tool, made)
	return made


func _done(tool: SurfaceTool, count: int) -> Mesh:
	if count == 0:
		return null
	var out := tool.commit()
	out.surface_set_material(0, material)
	return out


static func _sheet(tool: SurfaceTool, a: Vector3, b: Vector3, along: Vector3, soft: float) -> void:
	var at := [a, b, b + along, a + along]
	var uv := [Vector2(0, 0), Vector2(1, 0), Vector2(1, 1), Vector2(0, 1)]
	for i: int in [0, 1, 2, 0, 2, 3]:
		tool.set_uv(uv[i])
		tool.set_uv2(Vector2(soft, 0))
		tool.add_vertex(at[i])
