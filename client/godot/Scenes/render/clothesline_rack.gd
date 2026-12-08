extends RefCounted
## #316: o varal da casa, só do que o motor diz (`clothesline` da ficha de um morador: as peças que ainda secam, de quem são, a cor do dado e a hora de
## secar; a lavagem na chuva já pôs a hora mais longe). Um varal de chão dobrável ao lado da máquina de lavar (sem ela, do tanque, do chuveiro ou da pia)
## com as peças penduradas nas varetas, na cor de cada uma. A peça some na hora em que o motor diz que secou (o cliente compara com a hora do mundo
## entre uma leitura da ficha e outra). Nós nascem uma vez por casa (a armação e um punhado de panos) e depois só trocam de cor e aparecem/somem.

const Grid := preload("res://Scenes/grid.gd")
const FurnitureModels := preload("res://Scenes/render/furniture_models.gd")
const Look := preload("res://Scenes/npc_look.gd")

const NEAR := ["washer", "sink", "shower", "bathtub"] ## ao lado de que peça o varal fica (a primeira que a casa tem)
const SLOTS := 8 ## panos no varal (4 varetas × 2 lugares); mais peças que isso não cabem à vista
const RAIL_Z := [-0.18, -0.06, 0.06, 0.18] ## onde corre cada vareta (m, de um lado ao outro do varal)
const RAIL_Y := 0.95 ## altura das varetas (m)
const LENGTH := 0.8 ## comprimento das varetas (m)
const CLOTH := Color("cfcac0") ## pano sem cor no dado


## As cores do que ainda seca agora (`line`: a lista da ficha; `now_ms`: a hora do mundo), na ordem do motor. Vazia = varal recolhido.
static func state_of(line: Variant, now_ms: float) -> Array:
	var colors: Array = []
	for piece in line if line is Array else []:
		if piece is Dictionary and (now_ms <= 0.0 or float(piece.get("readyMs", 0)) > now_ms):
			var hex: Variant = piece.get("color")
			colors.append(Color(hex) if hex is String and Color.html_is_valid(hex) else Look.WEAR_COLORS.get(String(piece.get("kind", "")), CLOTH))
	return colors


## Desenha `colors` no varal ao lado da peça certa (`anchors`: `model.kind` -> nó da peça). `rack`: o varal já feito (ou nulo). `blockers`: caixas
## globais (AABB) do que o varal não pode atravessar (paredes e móveis da casa); ele vai ao primeiro lugar livre ao lado da peça. Devolve o varal.
static func apply(colors: Array, anchors: Dictionary, rack: Node3D, blockers: Array = []) -> Node3D:
	if rack == null or not is_instance_valid(rack):
		if colors.is_empty():
			return null
		var anchor := _first(anchors)
		if anchor == null:
			return null
		rack = _build(anchor)
		_place(rack, anchor, blockers)
	rack.visible = not colors.is_empty()
	var cloths: Array = rack.get_meta("cloths")
	for i in cloths.size():
		var cloth: MeshInstance3D = cloths[i]
		cloth.visible = i < colors.size()
		if cloth.visible:
			cloth.material_override = FurnitureModels._mat("fabric", colors[i])
	return rack


static func _first(anchors: Dictionary) -> Node3D:
	for kind in NEAR:
		var node: Node3D = anchors.get(kind)
		if node != null and is_instance_valid(node):
			return node
	return null


## A armação (dois pés em X nas pontas e as varetas) à esquerda da peça, e os panos já criados (escondidos) sobre as varetas.
static func _build(anchor: Node3D) -> Node3D:
	var rack := Node3D.new()
	rack.name = "Clothesline"
	rack.scale = Vector3.ONE / Grid.cell_meters
	anchor.add_child(rack)
	var metal := FurnitureModels._mat("metal", Color("b9bec4"))
	for side in [-1.0, 1.0]:
		var x: float = side * LENGTH / 2.0
		FurnitureModels._cyl(rack, 0.008, 0.008, 1.04, Vector3(x, RAIL_Y / 2.0, 0.0), metal, Vector3(12, 0, 0)) # os pés em X nas pontas
		FurnitureModels._cyl(rack, 0.008, 0.008, 1.04, Vector3(x, RAIL_Y / 2.0, 0.0), metal, Vector3(-12, 0, 0))
	var cloths: Array = []
	for z in RAIL_Z:
		FurnitureModels._cyl(rack, 0.005, 0.005, LENGTH, Vector3(0, RAIL_Y, z), metal, Vector3(0, 0, 90))
	for i in SLOTS:
		var rail: int = i % RAIL_Z.size()
		var x: float = -LENGTH / 4.0 if i < RAIL_Z.size() else LENGTH / 4.0
		var cloth := FurnitureModels._box(rack, Vector3(0.3, 0.34, 0.012), Vector3(x, RAIL_Y - 0.17, RAIL_Z[rail]), FurnitureModels._mat("fabric", CLOTH), 0.004)
		cloth.visible = false
		cloths.append(cloth)
	rack.set_meta("cloths", cloths)
	return rack


## Os lugares ao lado da peça (no referencial dela: x ao longo da parede, z para a frente, a parede atrás): à esquerda e à direita com as varetas
## saindo da parede, e na frente com as varetas ao longo dela. O primeiro cuja caixa não bate em parede nem em móvel vale; nenhum livre, o da frente.
static func _place(rack: Node3D, anchor: Node3D, blockers: Array) -> void:
	if not anchor.has_meta("food_bounds"): # a caixa da peça antes de pôr qualquer marca nela (a mesma que home_food_marks.gd guarda)
		anchor.set_meta("food_bounds", FurnitureModels.node_bounds(anchor))
	var box: AABB = anchor.get_meta("food_bounds")
	var gap := Grid.units(0.08)
	var half_len := Grid.units(LENGTH / 2.0 + 0.04)
	var half_wide := Grid.units(0.24)
	var back := box.position.z + half_len + gap
	var spots := [
		[Vector3(box.position.x - gap - half_wide, 0.0, back), PI / 2.0],
		[Vector3(box.end.x + gap + half_wide, 0.0, back), PI / 2.0],
		[Vector3(box.get_center().x, 0.0, box.end.z + Grid.units(0.55) + half_wide), 0.0],
	]
	var local := FurnitureModels.node_bounds(rack)
	for spot in spots:
		rack.position = spot[0]
		rack.rotation.y = spot[1]
		var here: AABB = (rack.global_transform * local).grow(-0.01)
		var free := true
		for blocker: AABB in blockers:
			if blocker.intersects(here):
				free = false
				break
		if free:
			return
