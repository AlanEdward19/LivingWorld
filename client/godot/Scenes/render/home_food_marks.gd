extends RefCounted
## #322: a comida da casa no desenho, só do que o motor diz (`career.food` da ficha: os itens com `passing`/`spoiled` e a conta com `storage`) e dos
## avisos do livro da casa (`food-threw`). Estilizado e barato: um prato com a comida passando (amarelada) ou estragada (esverdeada, com moscas) na
## mesa ou na bancada, o saco de lixo ao lado da pia depois de jogar comida fora e a geladeira apagada (luz do painel desligada e uma poça do
## degelo) quando a comida está no ambiente numa casa com geladeira (a conta de luz cortada). #298: o freezer também (LED e poça), e a peça
## quebrada (`account.broken`) ganha a etiqueta laranja do conserto até o técnico vir. Malhas e materiais do cache de furniture_models.gd;
## os nós nascem uma vez por casa e depois só aparecem e somem; nada por quadro além das poucas partículas das moscas enquanto há o que estragou.

const Grid := preload("res://Scenes/grid.gd")
const FurnitureModels := preload("res://Scenes/render/furniture_models.gd")

const TRASH_HOURS := 24.0 ## o saco fica à vista um dia de mundo depois de jogar a comida fora (o motor não tem o lixo como estado: é só o sinal do aviso)
const HOUR_MS := 3600000.0
const PLATE_ON := ["table", "sink", "stove", "fridge"] ## onde o prato aparece, na ordem (o primeiro que a casa tem)
const TRASH_BY := ["sink", "fridge", "stove", "table"] ## ao lado de que peça fica o saco de lixo
const COLD_KINDS := ["fridge", "freezer"] ## #298: as peças que gelam (o LED, a poça e a etiqueta do conserto)
const COUNTER_M := {"sink": 0.77, "stove": 0.9} ## altura do tampo (m) das peças cuja caixa inclui o espelho de trás
const PASSING_FOOD := Color("c9a54a")
const SPOILED_FOOD := Color("7d8a4a")

static var _fly_mesh: QuadMesh


## O que desenhar: {known, passing, spoiled, trash, fridge_off, fridge_broken, freezer_off, freezer_broken}. `notices` = os avisos da ficha (`career.notices`),
## `now_ms` = a hora do mundo. #298: a geladeira está apagada com a comida no ambiente (luz cortada, ou ela quebrada: `account.broken`); o freezer, quando quebrado ou
## quando a casa não tem freezer gelando (`account.freezer` falso: a luz cortada). Sem `freezer` na conta (motor antigo), o freezer segue a geladeira.
static func state_of(food: Variant, notices: Variant, now_ms: float) -> Dictionary:
	var passing := 0
	var spoiled := 0
	var storage := ""
	var broken: Array = []
	var freezer_on: Variant = null
	if food is Dictionary:
		for item in food.get("items", []) if food.get("items") is Array else []:
			if item is Dictionary:
				passing += int(item.get("passing", 0))
				spoiled += int(item.get("spoiled", 0))
		if food.get("account") is Dictionary:
			storage = String(food.account.get("storage", ""))
			broken = food.account.get("broken") if food.account.get("broken") is Array else []
			freezer_on = food.account.get("freezer") if food.account.get("freezer") is bool else null
	var trash := false
	for notice in notices if notices is Array else []:
		if notice is Dictionary and String(notice.get("kind", "")) == "food-threw" and notice.get("ms") != null:
			var age := now_ms - float(notice.ms)
			trash = trash or (now_ms > 0.0 and age >= 0.0 and age < TRASH_HOURS * HOUR_MS)
	var fridge_off: bool = storage == "room" or "fridge" in broken
	return {"known": food is Dictionary, "passing": passing, "spoiled": spoiled, "trash": trash, "fridge_off": fridge_off, "fridge_broken": "fridge" in broken,
		"freezer_off": "freezer" in broken or (not bool(freezer_on) if freezer_on != null else fridge_off), "freezer_broken": "freezer" in broken}


## Aplica o estado nas peças da casa (`anchors`: `model.kind` -> nó da peça). Devolve os nós criados ({plate, trash, led, puddle}) para reaproveitar.
static func apply(state: Dictionary, anchors: Dictionary, nodes: Dictionary) -> Dictionary:
	var plate_anchor := _first(anchors, PLATE_ON)
	var show_plate: bool = int(state.get("spoiled", 0)) > 0 or int(state.get("passing", 0)) > 0
	if show_plate and plate_anchor != null and not nodes.has("plate"):
		nodes["plate"] = _plate(plate_anchor, _plate_kind(anchors, plate_anchor))
	if nodes.has("plate") and is_instance_valid(nodes.plate):
		_set_plate(nodes.plate, show_plate, int(state.get("spoiled", 0)) > 0)
	var trash_anchor := _first(anchors, TRASH_BY)
	if bool(state.get("trash", false)) and trash_anchor != null and not nodes.has("trash"):
		nodes["trash"] = _trash(trash_anchor)
	if nodes.has("trash") and is_instance_valid(nodes.trash):
		nodes.trash.visible = bool(state.get("trash", false))
	for kind in COLD_KINDS: # #298: a geladeira e o freezer: o LED, a poça do degelo e a etiqueta do conserto
		var piece: Node3D = anchors.get(kind)
		if piece == null or not is_instance_valid(piece) or not bool(state.get("known", false)):
			continue
		var prefix: String = "" if kind == "fridge" else kind + "_"
		if not nodes.has(prefix + "led"):
			nodes[prefix + "led"] = _led(piece, kind)
			nodes[prefix + "puddle"] = _puddle(piece)
		var off := bool(state.get(kind + "_off", false))
		nodes[prefix + "led"].material_override = FurnitureModels._mat("screen", Color(0.12, 0.12, 0.12)) if off else FurnitureModels._mat("plastic", Color("6fe3a1"), 1.6)
		nodes[prefix + "puddle"].visible = off
		var broken := bool(state.get(kind + "_broken", false))
		if broken and not nodes.has(prefix + "tag"):
			nodes[prefix + "tag"] = _repair_tag(piece)
		if nodes.has(prefix + "tag") and is_instance_valid(nodes[prefix + "tag"]):
			nodes[prefix + "tag"].visible = broken
	return nodes


static func _first(anchors: Dictionary, order: Array) -> Node3D:
	for kind in order:
		var node: Node3D = anchors.get(kind)
		if node != null and is_instance_valid(node):
			return node
	return null


static func _plate_kind(anchors: Dictionary, anchor: Node3D) -> String:
	for kind in anchors:
		if anchors[kind] == anchor:
			return String(kind)
	return ""


## A caixa da peça como o gerador a fez (guardada antes de pôr as marcas nela: o prato e a poça não a aumentam).
static func _bounds(anchor: Node3D) -> AABB:
	if not anchor.has_meta("food_bounds"):
		anchor.set_meta("food_bounds", FurnitureModels.node_bounds(anchor))
	return anchor.get_meta("food_bounds")


## Um nó em metros (como o `Body` dos móveis) no ponto `at` (unidades) da peça.
static func _meters(anchor: Node3D, name: String, at: Vector3) -> Node3D:
	var node := Node3D.new()
	node.name = name
	node.scale = Vector3.ONE / Grid.cell_meters
	node.position = at
	anchor.add_child(node)
	return node


static func _plate(anchor: Node3D, kind: String) -> Node3D:
	var box := _bounds(anchor)
	var top := Grid.units(float(COUNTER_M[kind])) if COUNTER_M.has(kind) else box.end.y
	if kind == "fridge":
		top = 0.0 # sem mesa nem bancada: o prato vai ao chão, ao lado da geladeira
	var at := Vector3(box.get_center().x, top, box.get_center().z + (box.size.z * 0.2 if kind != "fridge" else box.size.z * 0.5 + Grid.units(0.2)))
	var node := _meters(anchor, "SpoiledFood", at)
	FurnitureModels._cyl(node, 0.11, 0.1, 0.012, Vector3(0, 0.006, 0), FurnitureModels._mat("ceramic", Color("eeeae2")))
	var food := FurnitureModels._ball(node, 0.06, Vector3(0, 0.03, 0), FurnitureModels._mat("fabric", PASSING_FOOD), Vector3(1.3, 0.55, 1.0))
	food.name = "Food"
	var flies := CPUParticles3D.new()
	flies.name = "Flies"
	flies.position = Vector3(0, 0.14, 0)
	flies.amount = 5
	flies.lifetime = 1.4
	flies.preprocess = 1.0
	flies.mesh = _fly()
	flies.emission_shape = CPUParticles3D.EMISSION_SHAPE_SPHERE
	flies.emission_sphere_radius = 0.07
	flies.direction = Vector3.UP
	flies.spread = 180.0
	flies.gravity = Vector3.ZERO
	flies.initial_velocity_min = 0.05
	flies.initial_velocity_max = 0.12
	flies.tangential_accel_min = -0.6
	flies.tangential_accel_max = 0.6
	flies.emitting = false
	node.add_child(flies)
	return node


static func _set_plate(node: Node3D, visible: bool, spoiled: bool) -> void:
	node.visible = visible
	var food := node.get_node_or_null("Food") as MeshInstance3D
	if food != null:
		food.material_override = FurnitureModels._mat("fabric", SPOILED_FOOD if spoiled else PASSING_FOOD)
	var flies := node.get_node_or_null("Flies") as CPUParticles3D
	if flies != null:
		flies.emitting = visible and spoiled
		flies.visible = visible and spoiled


static func _trash(anchor: Node3D) -> Node3D:
	var box := _bounds(anchor)
	var node := _meters(anchor, "TrashBag", Vector3(box.end.x + Grid.units(0.2), 0.0, box.end.z - Grid.units(0.18)))
	var plastic := FurnitureModels._mat("ceramic", Color("2b2f2c"))
	FurnitureModels._ball(node, 0.17, Vector3(0, 0.19, 0), plastic, Vector3(1.0, 1.15, 0.9))
	FurnitureModels._ball(node, 0.05, Vector3(0.0, 0.4, 0.0), plastic, Vector3(1.0, 0.7, 1.0))
	FurnitureModels._cyl(node, 0.012, 0.012, 0.08, Vector3(0.03, 0.45, 0.0), plastic, Vector3(0, 0, 35))
	return node


## O LED do painel (aceso verde; apagado sem luz): na geladeira, no canto de cima da porta; no freezer (#298), na placa do termostato, embaixo à direita.
static func _led(piece: Node3D, kind: String = "fridge") -> MeshInstance3D:
	var box := _bounds(piece)
	var y := box.end.y - Grid.units(0.12) if kind == "fridge" else box.position.y + Grid.units(0.16)
	var node := _meters(piece, "FridgeLed" if kind == "fridge" else "FreezerLed", Vector3(box.end.x - Grid.units(0.12), y, box.end.z + Grid.units(0.004)))
	return FurnitureModels._box(node, Vector3(0.05, 0.02, 0.008), Vector3.ZERO, FurnitureModels._mat("plastic", Color("6fe3a1"), 1.6), 0.002)


## #298: a etiqueta laranja do conserto pendurada na frente da peça quebrada (o técnico vem: o aviso `food-broke` diz quando e quanto).
static func _repair_tag(piece: Node3D) -> Node3D:
	var box := _bounds(piece)
	var node := _meters(piece, "RepairTag", Vector3(box.get_center().x - Grid.units(0.08), box.position.y + box.size.y * 0.7, box.end.z + Grid.units(0.006)))
	FurnitureModels._box(node, Vector3(0.09, 0.13, 0.006), Vector3.ZERO, FurnitureModels._mat("plastic", Color("f08a24"), 0.6), 0.003)
	FurnitureModels._box(node, Vector3(0.06, 0.012, 0.004), Vector3(0, 0.02, 0.004), FurnitureModels._mat("plastic", Color("fff1dc")), 0.001)
	FurnitureModels._box(node, Vector3(0.06, 0.012, 0.004), Vector3(0, -0.01, 0.004), FurnitureModels._mat("plastic", Color("fff1dc")), 0.001)
	node.visible = false
	return node


## A poça do degelo na frente da geladeira sem luz.
static func _puddle(fridge: Node3D) -> Node3D:
	var box := _bounds(fridge)
	var node := _meters(fridge, "MeltPuddle", Vector3(box.get_center().x, 0.0, box.end.z + Grid.units(0.12)))
	FurnitureModels._cyl(node, 0.2, 0.2, 0.004, Vector3(0, 0.003, 0), FurnitureModels._mat("glass", Color(0.55, 0.7, 0.85)), Vector3.ZERO, Vector3(1.4, 1.0, 0.8))
	node.visible = false
	return node


static func _fly() -> QuadMesh:
	if _fly_mesh != null:
		return _fly_mesh
	_fly_mesh = QuadMesh.new()
	_fly_mesh.size = Vector2(0.018, 0.018)
	var material := StandardMaterial3D.new()
	material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	material.billboard_mode = BaseMaterial3D.BILLBOARD_PARTICLES
	material.albedo_color = Color(0.08, 0.08, 0.08)
	_fly_mesh.material = material
	return _fly_mesh
