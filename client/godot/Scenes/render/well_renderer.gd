extends Node3D
## Poços e chafarizes prontos (#194) e a obra deles (a cova com o monte de terra). Uma malha por forma (caixa, cilindro, disco de água)
## em MultiMesh: 3 chamadas de desenho com sombra desligada, seja qual for o número de poços; só refaz quando um deles muda de aparência.

const Grid := preload("res://Scenes/grid.gd")
const Wells := preload("res://Store/well_book.gd")

const STONE := Color("8c8a86")
const WORN := Color("6f6a5f")
const WOOD := Color("7a5a3a")
const ROOF := Color("8f5b3c")
const PLASTER := Color("c9c0ae")
const WATER := Color("3f7fa6")
const DARK := Color("1f1b18")
const EARTH := Color("7b5b3d")
const RIM := 12 ## pedras da borda

var store
var bounds_filter := Rect2i()
var positions: Dictionary = {} ## "well:id" | "work:id" -> Vector3 (seleção, "Ir até lá")
var _multis: Dictionary = {}
var _drawn := 0


func _init() -> void:
	for shape in ["box", "cylinder"]:
		var multi := MultiMesh.new()
		multi.transform_format = MultiMesh.TRANSFORM_3D
		multi.use_colors = true
		multi.mesh = _mesh(shape)
		var instance := MultiMeshInstance3D.new()
		instance.name = "Wells_%s" % shape
		instance.multimesh = multi
		instance.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		var material := StandardMaterial3D.new()
		material.vertex_color_use_as_albedo = true
		material.roughness = 0.85
		instance.material_override = material
		add_child(instance)
		_multis[shape] = instance


static func _mesh(shape: String) -> Mesh:
	if shape == "box":
		return BoxMesh.new() # 1 × 1 × 1
	var cylinder := CylinderMesh.new()
	cylinder.top_radius = 0.5
	cylinder.bottom_radius = 0.5
	cylinder.height = 1.0
	cylinder.radial_segments = 12
	cylinder.rings = 1
	return cylinder


## O que o desenho mostra (a água por décimo, gasto ou não, a obra por quinto): igual = não refaz.
func signature() -> int:
	var parts: Array = [bounds_filter]
	for id in store.wells:
		var well: Dictionary = store.wells[id]
		parts.append([id, well.cell, well.kind, well.dry, well.fill, float(well.condition) <= Wells.POOR, well.building_id >= 0])
	for id in store.works:
		if Wells.is_water_work(store.works[id]):
			parts.append([id, store.works[id].cell, int(float(store.works[id].progress) * 5.0)])
	return hash(parts)


func refresh() -> void:
	if signature() != _drawn:
		rebuild()


func rebuild() -> void:
	_drawn = signature()
	positions.clear()
	var lists := {"box": [], "cylinder": []}
	for id in store.wells:
		var well: Dictionary = store.wells[id]
		if _visible(well.cell):
			var at := Grid.to_world(well.cell)
			if String(well.kind) == "chafariz":
				_fountain(lists, at, well)
			else:
				_well(lists, at, well)
			positions["well:%d" % int(id)] = at + Vector3(0, 0.45, 0)
	for id in store.works:
		var work: Dictionary = store.works[id]
		if Wells.is_water_work(work) and int(work.building_id) < 0 and _visible(work.cell):
			_dig(lists, Grid.to_world(work.cell), float(work.progress))
			positions["work:%d" % int(id)] = Grid.to_world(work.cell) + Vector3(0, 0.3, 0)
	for shape in lists:
		var list: Array = lists[shape]
		var multi: MultiMesh = _multis[shape].multimesh
		multi.instance_count = list.size()
		for i in list.size():
			multi.set_instance_transform(i, list[i][0])
			multi.set_instance_color(i, list[i][1])
		_multis[shape].visible = not list.is_empty()


func instance_count() -> int:
	return _multis.box.multimesh.instance_count + _multis.cylinder.multimesh.instance_count


func _visible(cell: Vector2i) -> bool:
	return bounds_filter.size == Vector2i.ZERO or bounds_filter.has_point(cell)


static func _put(list: Array, at: Vector3, size: Vector3, color: Color, turn := 0.0) -> void:
	list.append([Transform3D(Basis(Vector3.UP, turn) * Basis.from_scale(size), at), color])


## Borda redonda de pedra, a boca escura com a água no nível, dois postes e o sarilho com o balde.
func _well(lists: Dictionary, at: Vector3, well: Dictionary) -> void:
	var worn := float(well.condition) <= Wells.POOR
	_rim(lists, at, 0.3, 0.32, WORN if worn else STONE, worn)
	_put(lists.cylinder, at + Vector3(0, 0.03, 0), Vector3(0.52, 0.02, 0.52), DARK)
	if not bool(well.dry):
		_put(lists.cylinder, at + Vector3(0, 0.05 + 0.18 * float(well.fill), 0), Vector3(0.5, 0.02, 0.5), WATER)
	for side in [-1.0, 1.0]:
		_put(lists.box, at + Vector3(side * 0.34, 0.42, 0), Vector3(0.06, 0.84, 0.06), WOOD)
	_put(lists.box, at + Vector3(0, 0.74, 0), Vector3(0.74, 0.07, 0.07), WOOD)
	if not worn: # o gasto perdeu o telhadinho
		_put(lists.box, at + Vector3(0, 0.88, 0), Vector3(0.86, 0.05, 0.5), ROOF)
	_put(lists.box, at + Vector3(0, 0.56, 0), Vector3(0.015, 0.34, 0.015), WOOD) # a corda
	_put(lists.cylinder, at + Vector3(0, 0.38, 0), Vector3(0.13, 0.13, 0.13), WOOD) # o balde


## Tanque largo de pedra, coluna com a bica e a água.
func _fountain(lists: Dictionary, at: Vector3, well: Dictionary) -> void:
	var stone := WORN if float(well.condition) <= Wells.POOR else PLASTER
	for side in [-1.0, 1.0]:
		_put(lists.box, at + Vector3(side * 0.4, 0.17, 0), Vector3(0.08, 0.34, 0.88), stone)
		_put(lists.box, at + Vector3(0, 0.17, side * 0.4), Vector3(0.72, 0.34, 0.08), stone)
	_put(lists.box, at + Vector3(0, 0.03, 0), Vector3(0.72, 0.04, 0.72), DARK)
	_put(lists.box, at + Vector3(0, 0.45, 0), Vector3(0.2, 0.9, 0.2), stone)
	_put(lists.box, at + Vector3(0, 0.93, 0), Vector3(0.3, 0.07, 0.3), stone)
	if not bool(well.dry):
		_put(lists.box, at + Vector3(0, 0.08 + 0.18 * float(well.fill), 0), Vector3(0.72, 0.02, 0.72), WATER)
		for side in [-1.0, 1.0]:
			_put(lists.box, at + Vector3(side * 0.14, 0.45, 0), Vector3(0.03, 0.42, 0.03), WATER)


## A cova: o buraco escuro, a terra tirada que cresce com a obra e a borda que sobe no fim.
func _dig(lists: Dictionary, at: Vector3, progress: float) -> void:
	var stage := floorf(progress * 5.0) / 5.0
	_put(lists.cylinder, at + Vector3(0, 0.02, 0), Vector3(0.56, 0.02, 0.56), DARK)
	_put(lists.cylinder, at + Vector3(0.36, 0.05 + 0.12 * stage, 0.3), Vector3(0.36, 0.1 + 0.24 * stage, 0.36), EARTH)
	if stage >= 0.6:
		_rim(lists, at, 0.3, 0.32 * stage, STONE, false)
	for side in [-1.0, 1.0]:
		_put(lists.box, at + Vector3(side * 0.42, 0.2, -0.36), Vector3(0.05, 0.4, 0.05), WOOD)


static func _rim(lists: Dictionary, at: Vector3, radius: float, height: float, color: Color, broken: bool) -> void:
	for i in RIM:
		if broken and i % 5 == 0:
			continue # pedra caída
		var turn := TAU * i / RIM
		var shade := color.darkened(0.08 * (i % 3))
		_put(lists.box, at + Vector3(sin(turn) * radius, height / 2.0, cos(turn) * radius), Vector3(0.17, height, 0.1), shade, turn)
