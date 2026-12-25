extends Node3D
## Espólio no chão (AD-168/170 `leavings`) e objetos inventados (`objects`) desenhados com a forma e o material do design:
## o espólio é um saco com uma trouxa (e o recipiente, se havia) onde a pessoa morreu; a peça fora de casa (no chão ou
## numa banca) usa a forma da peça raiz e a cor do material de `/designs/{id}` (paleta pelo id até o design chegar). Peça
## na mão de alguém vai no corpo da pessoa; peça dentro de prédio não aparece aqui. Um MultiMesh por forma.

const Grid := preload("res://Scenes/grid.gd")
const Props := preload("res://Scenes/npc_props.gd")
const SkyWatch := preload("res://Scenes/sky/sky_watch.gd")

const SHAPES := ["box", "cylinder", "sphere", "capsule"]
const MATERIAL_PALETTE: Array[Color] = [Color("8a6a43"), Color("9a9ea6"), Color("b0603a"), Color("c8b070"), Color("6a8a5a"),
	Color("5a6a8a"), Color("d8cfb8")]
const SIZE := 0.22

var store
var bounds_filter := Rect2i()
var design_of: Callable = func(_id: int) -> Variant: return null
var request_design: Callable = func(_id: int) -> void: pass
var ground_at := Callable() ## #611: (ponto do mundo) -> altura do chão desenhado ou NAN (o plano); o world_view liga
var positions: Dictionary = {} ## "leaving:id" | "item:id" -> Vector3 (seleção)
var built := 0 ## #1192: quantas vezes a lista foi refeita (quem guarda um índice sabe que ele caducou)
var landed := {} ## id do que caiu do céu e já tocou o chão -> true
var _multis: Dictionary = {}


func _init() -> void:
	for shape in SHAPES:
		var multi := MultiMesh.new()
		multi.transform_format = MultiMesh.TRANSFORM_3D
		multi.use_colors = true
		multi.mesh = Props.shape_mesh(shape, 1.0)
		var instance := MultiMeshInstance3D.new()
		instance.name = "Items_%s" % shape
		instance.multimesh = multi
		instance.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		var material := StandardMaterial3D.new()
		material.vertex_color_use_as_albedo = true
		material.roughness = 0.8
		instance.material_override = material
		add_child(instance)
		_multis[shape] = instance


## Forma e cor de um design: {shape, color}; sem o design ainda, a forma da projeção e a paleta pelo material.
func look_of(design_id: int, shape: String, material: int) -> Dictionary:
	var body = design_of.call(design_id)
	if body is Dictionary:
		var parts: Array = body.get("parts", [])
		var materials: Array = body.get("materials", [])
		var drawn := String(parts[0].get("shape", shape)) if not parts.is_empty() else shape
		return {"shape": drawn if drawn in SHAPES else "box",
			"color": Color(String(materials[0].get("color", "#8a6a43"))) if not materials.is_empty() else MATERIAL_PALETTE[0]}
	if design_id > 0:
		request_design.call(design_id)
	return {"shape": shape if shape in SHAPES else "box", "color": MATERIAL_PALETTE[posmod(material, MATERIAL_PALETTE.size())]}


## #47: a peça com as partes e o tamanho que o motor mediu (uma instância por parte, nas mesmas quatro malhas); devolve a altura dela, ou 0 se o
## design ainda não chegou ou não diz como se usa (fica a forma genérica).
func _measured(design_id: int, at: Vector3, lists: Dictionary) -> float:
	var body = design_of.call(design_id)
	if not (body is Dictionary) or not (body.get("usePoints") is Array):
		return 0.0
	var colors := {}
	for look in body.get("materials", []):
		colors[int(look.id)] = Color(String(look.get("color", "#8a6a43")))
	var unit := Grid.units(1.0)
	var laid := Transform3D(Grid.laid(Basis.from_scale(Vector3.ONE * unit), at), at) # #308: na encosta a peça se deita nela: nem ponta enterrada, nem ponta no ar
	var low := INF
	for part in body.get("parts", []):
		if lists.has(String(part.shape)):
			low = minf(low, (part_transform(part) * AABB(Vector3.ONE * -0.5, Vector3.ONE)).position.y)
	if low == INF:
		return 0.0
	laid = laid.translated_local(Vector3(0.0, -low, 0.0)) # pousa no ponto mais baixo: a roda debaixo da tábua não fica enterrada
	var top := 0.0
	for part in body.get("parts", []):
		var shape := String(part.shape)
		if not lists.has(shape):
			continue
		var place := part_transform(part)
		top = maxf(top, ((place * AABB(Vector3.ONE * -0.5, Vector3.ONE)).end.y - low) * unit)
		lists[shape].append([laid * place, colors.get(int(part.material), MATERIAL_PALETTE[0])])
	return top


## Da malha de lado 1 (`Props.shape_mesh`) à parte medida, em metros: o tamanho, o deitar do eixo e o lugar dela na peça.
static func part_transform(part: Dictionary) -> Transform3D:
	var size: Array = part.size
	var by := Vector3.ONE
	match String(part.shape):
		"cylinder":
			by = Vector3(float(size[0]) * 2.0, float(size[1]), float(size[0]) * 2.0)
		"capsule":
			by = Vector3(float(size[0]) / 0.3, float(size[1]), float(size[0]) / 0.3)
		"sphere":
			by = Vector3.ONE * float(size[0]) * 2.0
		_:
			by = Vector3(float(size[0]), float(size[1]), float(size[2]))
	var turn := Basis(Vector3.BACK, PI / 2.0) if String(part.get("axis", "")) == "x" else Basis()
	return Transform3D(turn * Basis.from_scale(by), Vector3(float(part.offset[0]), float(part.offset[1]), float(part.offset[2])))


func _covered() -> Dictionary:
	var cells := {}
	for building in store.buildings.values():
		for entry in building.footprint:
			cells[building.cell + entry.cell] = true
	return cells


## #611: o ponto no chão desenhado (no rio, o leito; no resto, o plano).
func _grounded(at: Vector3) -> Vector3:
	var y: float = ground_at.call(at) if ground_at.is_valid() else NAN
	return at if is_nan(y) else Vector3(at.x, y, at.z)


func _visible(cell: Vector2i) -> bool:
	return bounds_filter.size == Vector2i.ZERO or bounds_filter.has_point(cell)


## #904: o que caiu do céu só se aponta e se clica depois que a tela o viu tocar o chão. `ids`: os que já tocaram.
func set_landed(ids: Dictionary) -> void:
	if ids == landed:
		return
	for id in landed:
		positions.erase("leaving:%d" % int(id))
	landed = ids
	for id in landed:
		_put_landed(id)


func _put_landed(id: int) -> void:
	var leaving: Variant = store.leavings.get(id) if store != null else null
	if leaving != null and _visible(leaving.cell):
		positions["leaving:%d" % id] = _grounded(Grid.to_world(leaving.cell)) + Vector3(0, 0.4, 0)


func rebuild() -> void:
	positions.clear()
	built += 1
	var lists: Dictionary = {}
	for shape in SHAPES:
		lists[shape] = []
	for id in store.leavings:
		var leaving: Dictionary = store.leavings[id]
		if not _visible(leaving.cell):
			continue
		if SkyWatch.from_the_sky(leaving): # #904: caiu do céu: não é saco de ninguém, e quem o desenha é `sky/sky_marks.gd`
			if landed.has(int(id)):
				_put_landed(int(id))
			continue
		var at := _grounded(Grid.to_world(leaving.cell) + Vector3(0.18, 0, -0.12))
		lists.sphere.append([Transform3D(Basis().scaled(Vector3(0.3, 0.24, 0.3)), at + Vector3(0, 0.12, 0)), Color("8a7048")])
		lists.box.append([Transform3D(Basis(Vector3.UP, 0.4) * Basis.from_scale(Vector3(0.26, 0.12, 0.18)), at + Vector3(0.2, 0.06, 0.1)), Color("6a5a48")])
		if int(leaving.design_id) > 0:
			var look := look_of(int(leaving.design_id), "cylinder", 0)
			lists[look.shape].append([Transform3D(Basis().scaled(Vector3.ONE * SIZE * 0.8), at + Vector3(-0.2, 0.09, 0.05)), look.color])
		positions["leaving:%d" % int(id)] = at + Vector3(0, 0.2, 0)
	var covered := _covered()
	for id in store.objects:
		var object: Dictionary = store.objects[id]
		if not object.has_cell or int(object.holder_id) >= 0 or covered.has(object.cell) or not _visible(object.cell):
			continue
		var look := look_of(int(object.design_id), String(object.shape), int(object.material))
		var at := _grounded(Grid.to_world(object.cell) + Vector3(-0.2, 0, 0.2))
		var top := _measured(int(object.design_id), at, lists)
		if top > 0.0:
			positions["item:%d" % int(id)] = at + Vector3(0, top, 0)
			continue
		lists[look.shape].append([Transform3D(Basis().scaled(Vector3.ONE * SIZE), at + Vector3(0, SIZE / 2.0, 0)), look.color])
		positions["item:%d" % int(id)] = at + Vector3(0, SIZE, 0)
	for shape in SHAPES:
		var list: Array = lists[shape]
		var multi: MultiMesh = _multis[shape].multimesh
		multi.instance_count = list.size()
		for i in list.size():
			multi.set_instance_transform(i, list[i][0])
			multi.set_instance_color(i, list[i][1])
		_multis[shape].visible = not list.is_empty()


func instance_count() -> int:
	var total := 0
	for shape in SHAPES:
		total += _multis[shape].multimesh.instance_count
	return total
