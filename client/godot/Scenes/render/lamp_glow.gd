extends MultiMeshInstance3D
## #540: a luz dos lampiões na rua: uma mancha morna no chão e outra na parede atrás de cada poste, todas num só draw. Só à noite; de dia
## nem é desenhada. É pintura somada à cena, não luz de verdade: o custo não cresce com o número de casas acesas.

const Grid := preload("res://Scenes/grid.gd")
const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const UseFx := preload("res://Scenes/render/use_fx.gd")

const COLOR := Color("ff9f45")
const GROUND := 3.4 ## diâmetro da mancha (unidades)
const WALL := 2.0
const STRENGTH := 0.42
const GROUND_Y := 0.05 ## acima da calçada
const WALL_OUT_M := 0.07 ## fora da parede e das peças finas dela
const BULB_Y := 0.9

var posts ## LampPosts
var in_city := false: ## no mapa-múndi não há prédio desenhado
	set(value):
		in_city = value
		_show()
var _level := 0.0
var _material := StandardMaterial3D.new()


func _init() -> void:
	name = "LampGlow"
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	_material.blend_mode = BaseMaterial3D.BLEND_MODE_ADD
	_material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_material.albedo_texture = UseFx._soft_dot()
	_material.disable_fog = true
	var quad := QuadMesh.new()
	quad.material = _material
	multimesh = MultiMesh.new()
	multimesh.transform_format = MultiMesh.TRANSFORM_3D
	multimesh.mesh = quad
	_show()


## `level`: 0 de dia, 1 de noite.
func set_level(level: float) -> void:
	if level != _level:
		_level = level
		_material.albedo_color = Color(COLOR, STRENGTH * level)
		_show()


func _show() -> void:
	visible = in_city and _level > 0.02
	set_process(visible)


func _process(_delta: float) -> void:
	if posts != null and posts.lamps_moved:
		refresh()


## Refaz as manchas quando um poste nasceu, mudou ou saiu (a entrada da cidade em fatias junta vários por quadro).
func refresh() -> void:
	posts.lamps_moved = false
	var spots := places()
	multimesh.instance_count = spots.size()
	for i in spots.size():
		multimesh.set_instance_transform(i, spots[i])


## Por poste, a mancha do chão e a da parede.
func places() -> Array[Transform3D]:
	var out: Array[Transform3D] = []
	for id in posts._lamps:
		var face: Vector3 = posts.faces.get(id, Vector3(0, 0, 1))
		for at: Vector2 in posts._lamps[id]:
			var foot := Vector3(at.x, 0, at.y)
			out.append(Transform3D(Basis(Vector3.RIGHT, -PI / 2.0).scaled(Vector3.ONE * GROUND), foot + face * GROUND * 0.2 + Vector3(0, GROUND_Y, 0)))
			var wall := foot - face * Grid.units(LampPosts.WALL_GAP_M - WALL_OUT_M)
			out.append(Transform3D(Basis(Vector3.UP, atan2(face.x, face.z)).scaled(Vector3.ONE * WALL), wall + Vector3(0, BULB_Y, 0)))
	return out
