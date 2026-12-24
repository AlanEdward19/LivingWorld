extends MultiMeshInstance3D
## #540: a luz dos lampiões na rua: uma mancha morna no chão e na parede atrás de cada poste, todas num só draw. Só à noite; de dia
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
var covered := -1 ## o prédio que a casa aberta substitui (`interior_stage.gd`): some do desenho, e a luz dele também
var covered_plan := Rect2()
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
	_material.cull_mode = BaseMaterial3D.CULL_DISABLED
	multimesh = MultiMesh.new()
	multimesh.transform_format = MultiMesh.TRANSFORM_3D
	multimesh.mesh = _patch()
	_show()


## `level`: 0 de dia, 1 de noite.
func set_level(level: float) -> void:
	if level != _level:
		_level = level
		_material.albedo_color = Color(COLOR, STRENGTH * level)
		_show()


## A casa `id` abriu (-1 = fechou); `plan` = a planta dela (unidades).
func cover(id: int, plan := Rect2()) -> void:
	if id != covered or plan != covered_plan:
		covered = id
		covered_plan = plan
		posts.lamps_moved = true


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


## Um lugar por poste. Fica de fora o da casa aberta (`covered`) e o de quem jogaria luz no chão dela.
func places() -> Array[Transform3D]:
	var out: Array[Transform3D] = []
	for id in posts._lamps:
		if id == covered:
			continue
		var face: Vector3 = posts.faces.get(id, Vector3(0, 0, 1))
		for at: Vector2 in posts._lamps[id]:
			if covered < 0 or not reach(at, face).intersects(covered_plan):
				var spot := Vector3(at.x, Grid.lift_at(at.x, at.y), at.y) # #308: deitada no chão da encosta
				out.append(Transform3D(Grid.laid(Basis(Vector3.UP, atan2(face.x, face.z)), spot), spot))
	return out


## A planta da mancha do chão do poste em `at`: da face da parede para fora.
static func reach(at: Vector2, face: Vector3) -> Rect2:
	var out := Vector2(face.x, face.z)
	var side := Vector2(face.z, face.x).abs() * GROUND / 2.0
	var back := at - out * behind()
	return Rect2(back - side, Vector2.ZERO).expand(back + side).expand(at + out * GROUND * 0.7 + side)


## Do eixo do poste até onde a luz vai para trás: um fio antes da face da parede.
static func behind() -> float:
	return Grid.units(LampPosts.WALL_GAP_M - WALL_OUT_M)


## A mancha de um poste (z = para onde a fachada olha): a do chão, cortada na parede, e a que sobe por ela. Uma malha, um draw para todas.
func _patch() -> ArrayMesh:
	var half := GROUND / 2.0
	var ahead := GROUND * 0.2 # o meio da mancha fica à frente do poste
	var back := -behind()
	var cut := (back - ahead + half) / GROUND # onde a parede corta o disco (0 = a borda de trás)
	var low := BULB_Y - WALL / 2.0
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	for quad: Array in [
		[Vector3(-half, GROUND_Y, back), Vector3(half, GROUND_Y, back), Vector3(half, GROUND_Y, ahead + half), Vector3(-half, GROUND_Y, ahead + half), cut, 1.0],
		[Vector3(-WALL / 2.0, low + WALL, back), Vector3(WALL / 2.0, low + WALL, back), Vector3(WALL / 2.0, low, back), Vector3(-WALL / 2.0, low, back), 0.0, 1.0]]:
		var uv := [Vector2(0, quad[4]), Vector2(1, quad[4]), Vector2(1, quad[5]), Vector2(0, quad[5])]
		for i: int in [0, 1, 2, 0, 2, 3]:
			tool.set_uv(uv[i])
			tool.add_vertex(quad[i])
	var mesh := tool.commit()
	mesh.surface_set_material(0, _material)
	return mesh
