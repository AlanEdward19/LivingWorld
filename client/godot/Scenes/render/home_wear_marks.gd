extends RefCounted
## #424: o móvel gasto ou quebrado pelo uso, só do que o motor diz (`career.food.account.wear` da ficha: `[{piece, object, name, wear, worn, broken}]`, o índice da peça
## na mobília da casa). A peça quebrada ganha a etiqueta laranja do conserto (a mesma da geladeira, #298) e não solta mais o efeito do uso (o chuveiro queimado não
## solta vapor: o banho é frio); a gasta ganha as marcas do uso (manchas escuras e um remendo na frente). Estilizado e barato: os nós nascem uma vez por peça e
## depois só aparecem e somem; nada por quadro. #428: a marca é do modelo (`model.kind` da peça, guardado no nó como `model_kind`): o sofá gasto rasga (a espuma
## aparece no assento), o colchão gasto afunda (a cova no meio da cama), o fogão quebrado fica sem chama (as bocas pretas de fuligem) e a lâmpada queimada escurece
## a cúpula por dentro (o abajur não acende: a luz é do motor). O resto ganha as manchas e o remendo de antes.

const Grid := preload("res://Scenes/grid.gd")
const FurnitureModels := preload("res://Scenes/render/furniture_models.gd")
const HomeFoodMarks := preload("res://Scenes/render/home_food_marks.gd")

const WORN := "worn"
const BROKEN := "broken"
const SCUFF := Color("4a3a2c")
const PATCH := Color("8a7a5a")
const FOAM := Color("e6d8b4")
const SOOT := Color("141210")
const SAG := Color("2a2f38")


## O que desenhar: {índice da peça: "worn" | "broken"} da conta da casa (`food.account.wear`). Sem `wear` (motor antigo, ou nada gasto): vazio.
static func state_of(food: Variant) -> Dictionary:
	var out := {}
	if not food is Dictionary or not food.get("account") is Dictionary:
		return out
	for item in food.account.get("wear", []) if food.account.get("wear") is Array else []:
		if item is Dictionary and item.get("piece") != null:
			if bool(item.get("broken", false)):
				out[int(item.piece)] = BROKEN
			elif bool(item.get("worn", false)):
				out[int(item.piece)] = WORN
	return out


## Aplica o estado nas peças (`pieces`: índice -> nó da peça). Devolve os nós criados ({"<índice>:tag", "<índice>:worn", "<índice>:broken"}) para reaproveitar.
## #428: a marca do gasto e a da quebra vêm do modelo da peça (`model_kind` no nó): sofá rasgado, colchão afundado, fogão sem chama, lâmpada queimada.
static func apply(state: Dictionary, pieces: Dictionary, nodes: Dictionary) -> Dictionary:
	for piece in pieces:
		var node: Node3D = pieces[piece]
		if node == null or not is_instance_valid(node):
			continue
		var mark: String = String(state.get(piece, ""))
		var kind := String(node.get_meta("model_kind", ""))
		var tag_key := "%d:tag" % int(piece)
		var worn_key := "%d:worn" % int(piece)
		var broken_key := "%d:broken" % int(piece)
		if mark == BROKEN and not nodes.has(tag_key):
			nodes[tag_key] = HomeFoodMarks._repair_tag(node)
		if mark != "" and not nodes.has(worn_key) and kind != "lamp": # a lâmpada não gasta por fora: só queima
			nodes[worn_key] = worn_mark(node, kind)
		if mark == BROKEN and not nodes.has(broken_key):
			var made: Variant = broken_mark(node, kind)
			if made != null:
				nodes[broken_key] = made
		if nodes.has(tag_key) and is_instance_valid(nodes[tag_key]):
			nodes[tag_key].visible = mark == BROKEN
		if nodes.has(worn_key) and is_instance_valid(nodes[worn_key]):
			nodes[worn_key].visible = mark != "" # a quebrada também está gasta
		if nodes.has(broken_key) and is_instance_valid(nodes[broken_key]):
			nodes[broken_key].visible = mark == BROKEN
	return nodes


const BROKEN_NODE := "WearBroken"


## #428: a marca do gasto pelo modelo: o sofá rasgado, o colchão afundado; o resto, as manchas e o remendo.
static func worn_mark(piece: Node3D, kind: String) -> Node3D:
	match kind:
		"sofa":
			return _torn(piece)
		"bed":
			return _sagged(piece)
	return _scuffs(piece)


## #428: a marca da quebra pelo modelo (além da etiqueta do conserto): o fogão sem chama (bocas pretas de fuligem), a lâmpada queimada (a cúpula escura por
## dentro). Nulo para o modelo sem marca própria.
static func broken_mark(piece: Node3D, kind: String) -> Variant:
	match kind:
		"stove":
			return _cold_burners(piece)
		"lamp":
			return _dead_bulb(piece)
	return null


## O sofá rasgado: um rasgo no assento com a espuma clara aparecendo, fios soltos nas bordas e um puído no braço.
static func _torn(piece: Node3D) -> Node3D:
	var box := HomeFoodMarks._bounds(piece)
	var marks := HomeFoodMarks._meters(piece, "WearTorn", Vector3(box.get_center().x, box.position.y + Grid.units(0.452), box.end.z - box.size.z * 0.38))
	var foam := FurnitureModels._mat("fabric", FOAM)
	var thread := FurnitureModels._mat("fabric", SCUFF)
	var width := box.size.x * Grid.cell_meters
	FurnitureModels._cyl(marks, 0.09, 0.09, 0.006, Vector3(-width * 0.18, 0.0, 0.0), foam, Vector3(0, 28, 0), Vector3(1.9, 1.0, 0.55))
	for side in [-1.0, 1.0]:
		FurnitureModels._box(marks, Vector3(0.2, 0.006, 0.006), Vector3(-width * 0.18, 0.004, side * 0.05), thread, 0.001, Vector3(0, 28 + side * 6.0, 0))
	FurnitureModels._cyl(marks, 0.06, 0.06, 0.005, Vector3(width * 0.42, 0.13, 0.05), FurnitureModels._mat("fabric", PATCH), Vector3.ZERO, Vector3(1.0, 1.0, 1.6))
	marks.visible = false
	return marks


## O colchão afundado: a cova no meio da cama (uma sombra funda e larga no lençol) e o vinco em volta.
static func _sagged(piece: Node3D) -> Node3D:
	var box := HomeFoodMarks._bounds(piece)
	var marks := HomeFoodMarks._meters(piece, "WearSag", Vector3(box.get_center().x, box.position.y + Grid.units(0.603), box.get_center().z + box.size.z * 0.08))
	var width := box.size.x * Grid.cell_meters
	var depth := box.size.z * Grid.cell_meters
	FurnitureModels._cyl(marks, 0.5, 0.5, 0.004, Vector3.ZERO, FurnitureModels._mat("fabric", SAG), Vector3.ZERO, Vector3(width * 0.62, 1.0, depth * 0.42))
	FurnitureModels._cyl(marks, 0.5, 0.5, 0.003, Vector3(0, 0.002, 0), FurnitureModels._mat("fabric", SAG.darkened(0.35)), Vector3.ZERO, Vector3(width * 0.36, 1.0, depth * 0.22))
	marks.visible = false
	return marks


## O fogão quebrado, sem chama: as quatro bocas pretas de fuligem e uma trempe torta.
static func _cold_burners(piece: Node3D) -> Node3D:
	var box := HomeFoodMarks._bounds(piece)
	var marks := HomeFoodMarks._meters(piece, BROKEN_NODE, Vector3(box.get_center().x, box.end.y, box.get_center().z))
	var soot := FurnitureModels._mat("metal", SOOT)
	for sx in [-1.0, 1.0]:
		for sz in [-1.0, 1.0]:
			FurnitureModels._cyl(marks, 0.085, 0.085, 0.004, Vector3(sx * 0.14, 0.002, sz * 0.14 - 0.01), soot)
	FurnitureModels._box(marks, Vector3(0.16, 0.012, 0.012), Vector3(0.14, 0.012, 0.13), soot, 0.002, Vector3(0, 0, 14))
	marks.visible = false
	return marks


## A lâmpada queimada: a cúpula escura por dentro (a fuligem da lâmpada) e a lâmpada cinza à vista por baixo.
static func _dead_bulb(piece: Node3D) -> Node3D:
	var box := HomeFoodMarks._bounds(piece)
	var marks := HomeFoodMarks._meters(piece, BROKEN_NODE, Vector3(box.get_center().x, box.end.y, box.get_center().z))
	var height := box.size.y * Grid.cell_meters
	var soot := FurnitureModels._mat("fabric", SOOT)
	FurnitureModels._cyl(marks, 0.085, 0.085, 0.006, Vector3(0, -0.012, 0), soot)
	FurnitureModels._ball(marks, 0.035, Vector3(0, -height * 0.14, 0), FurnitureModels._mat("glass", Color("5a5a58")))
	marks.visible = false
	return marks


## As marcas do uso: três manchas escuras no tampo, perto da frente, e um remendo de outro tom na frente da peça.
static func _scuffs(piece: Node3D) -> Node3D:
	var box := HomeFoodMarks._bounds(piece)
	var marks := Node3D.new()
	marks.name = "WearMarks"
	piece.add_child(marks)
	var top := HomeFoodMarks._meters(marks, "WearStains", Vector3(box.get_center().x, box.end.y, box.end.z - box.size.z * 0.25))
	var stain := FurnitureModels._mat("fabric", SCUFF)
	var width := box.size.x * Grid.cell_meters
	for i in 3:
		var x := (float(i) - 1.0) * width * 0.22
		FurnitureModels._cyl(top, 0.05 + 0.015 * i, 0.05 + 0.015 * i, 0.004, Vector3(x, 0.002, 0.02 * (i % 2)), stain, Vector3.ZERO, Vector3(1.4, 1.0, 0.8))
	var front := HomeFoodMarks._meters(marks, "WearPatch", Vector3(box.get_center().x + box.size.x * 0.18, box.position.y + box.size.y * 0.45, box.end.z + Grid.units(0.004)))
	FurnitureModels._box(front, Vector3(0.12, 0.09, 0.006), Vector3.ZERO, FurnitureModels._mat("fabric", PATCH), 0.002)
	FurnitureModels._box(front, Vector3(0.13, 0.006, 0.004), Vector3(0, 0.048, 0.003), stain, 0.001)
	FurnitureModels._box(front, Vector3(0.13, 0.006, 0.004), Vector3(0, -0.048, 0.003), stain, 0.001)
	marks.visible = false
	return marks
