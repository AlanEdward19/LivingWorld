extends RefCounted
## #1504: o bairro com cara própria (`Presentation.districts`): a cor das paredes, a fuligem e as gárgulas nos cantos do alto. Só imagem: a planta e a altura são as do motor.
## A fachada do bairro é a de `tower_front.gd`, com índice a partir de `FROM`: o bairro nas centenas, a parede nas unidades.

const FROM := 100
const MOST := 100 ## paredes por bairro que cabem no índice
const STONE := Color("565a5e")

static var all: Array = []
static var _figure: ArrayMesh


static func parse(raw: Variant) -> Array:
	var out: Array = []
	for one in raw.get("districts", []) if raw is Dictionary and raw.get("districts") is Array else []:
		if not one is Dictionary:
			continue
		var walls: Array[Color] = []
		for color in one.get("walls", []):
			walls.append(Color(String(color)))
		if not walls.is_empty():
			out.append({"rect": Rect2i(int(one.get("x", 0)), int(one.get("y", 0)), int(one.get("width", 0)), int(one.get("depth", 0))), "walls": walls,
				"glass": Color(String(one.get("glass", "2b3238"))), "grime": clampf(float(one.get("grime", 0.0)), 0.0, 1.0), "gargoyles": bool(one.get("gargoyles", false))})
	return out


## O bloco chegou: o que já estava desenhado com a cara de antes se refaz, do mais perto.
static func open(app, raw: Variant) -> void:
	var found := parse(raw)
	if found == all:
		return
	all = found
	preload("res://Scenes/render/tower_front.gd").forget(FROM)
	app.world_view.buildings.repaint(app.store)
	app.world_view.far.repaint() # #1600


static func at(cell: Vector2i) -> int:
	for i in all.size():
		if (all[i].rect as Rect2i).has_point(cell):
			return i
	return -1


## O verde e o chão do bairro: a fuligem tira a cor e a luz deles. Fora de bairro, a cor de sempre.
static func soot(color: Color, cell: Vector2i) -> Color:
	var found := at(cell) if not all.is_empty() else -1
	if found < 0:
		return color
	var grime: float = all[found].grime
	var grey := Color(color.v, color.v, color.v, color.a).lerp(Color(0.5, 0.5, 0.52, color.a), 0.4)
	var dull := color.lerp(grey, 0.25 + 0.45 * grime).darkened(0.12 + 0.3 * grime)
	return Color(dull.r, dull.g, dull.b, color.a)


static func grime_at(cell: Vector2i) -> float:
	var found := at(cell) if not all.is_empty() else -1
	return 0.0 if found < 0 else float(all[found].grime)


## A fachada sorteada pelo id, entre as do bairro; -1 fora de bairro.
static func face_of(info: Dictionary) -> int:
	var found := at(info.cell)
	return -1 if found < 0 else FROM + found * MOST + posmod(hash([int(info.id), 11]), all[found].walls.size())


## No formato de `urban_front.FACES`, mais a fuligem.
static func face(index: int) -> Array:
	var one: Dictionary = all[clampi((index - FROM) / MOST, 0, all.size() - 1)] if not all.is_empty() else {"walls": [STONE], "glass": Color("2b3238"), "grime": 0.0}
	var which := (index - FROM) % MOST
	return [one.walls[which % one.walls.size()], one.glass, 0.0, 1.0 if which % 2 == 0 else 0.0, 1.0 if which % 3 != 1 else 1.5, 1.0 if which % 3 == 2 else 0.0, one.grime]


static func has_gargoyles(info: Dictionary) -> bool:
	var found := at(info.cell)
	return found >= 0 and bool(all[found].gargoyles)


## Uma em cada canto, de costas para o prédio, debruçada sobre a rua.
static func perch(root: Node3D, middle: Vector3, top: Vector2, height: float, material: Material) -> void:
	for x: float in [-1.0, 1.0]:
		for z: float in [-1.0, 1.0]:
			var node := MeshInstance3D.new()
			node.mesh = figure()
			node.material_override = material
			node.position = middle + Vector3(x * top.x * 0.5, height + 0.12, z * top.y * 0.5)
			node.rotation.y = atan2(x, z)
			node.name = "TowerGargoyle"
			node.set_meta("part", "TowerGargoyle")
			root.add_child(node)


## Agachada, asas fechadas, pescoço esticado para a frente (+z). Uns 200 triângulos, uma malha só para a cidade inteira.
static func figure() -> ArrayMesh:
	if _figure != null:
		return _figure
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	_lump(tool, Vector3(0.52, 0.18, 0.62), Vector3(0, 0.09, 0.05), Vector3.ZERO) # a base
	_lump(tool, Vector3(0.4, 0.5, 0.62), Vector3(0, 0.45, 0.02), Vector3(0.5, 0, 0)) # o tronco curvado
	_lump(tool, Vector3(0.2, 0.2, 0.4), Vector3(0, 0.72, 0.36), Vector3(0.35, 0, 0)) # o pescoço
	_lump(tool, Vector3(0.26, 0.24, 0.34), Vector3(0, 0.7, 0.62), Vector3(0.2, 0, 0)) # a cabeça
	_lump(tool, Vector3(0.16, 0.1, 0.16), Vector3(0, 0.6, 0.82), Vector3.ZERO) # o focinho
	for side: float in [-1.0, 1.0]:
		_lump(tool, Vector3(0.05, 0.2, 0.05), Vector3(0.1 * side, 0.9, 0.54), Vector3(-0.5, 0, -0.35 * side)) # o chifre
		_lump(tool, Vector3(0.18, 0.34, 0.34), Vector3(0.25 * side, 0.3, 0.14), Vector3(0.3, 0, 0)) # a coxa
		_lump(tool, Vector3(0.1, 0.42, 0.1), Vector3(0.17 * side, 0.32, 0.4), Vector3(-0.15, 0, 0)) # o braço
		_lump(tool, Vector3(0.05, 0.85, 0.42), Vector3(0.3 * side, 0.72, -0.22), Vector3(0.25, 0.35 * side, -0.25 * side)) # a asa
		_lump(tool, Vector3(0.05, 0.4, 0.16), Vector3(0.38 * side, 1.15, -0.34), Vector3(0.5, 0.35 * side, -0.4 * side)) # a ponta da asa
	tool.generate_normals()
	_figure = tool.commit()
	return _figure


static func _lump(tool: SurfaceTool, size: Vector3, at_: Vector3, turn: Vector3) -> void:
	var box := BoxMesh.new()
	box.size = size
	tool.append_from(box, 0, Transform3D(Basis.from_euler(turn), at_))
