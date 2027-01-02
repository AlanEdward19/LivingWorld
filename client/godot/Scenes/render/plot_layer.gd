extends Node3D
## #1505: o que há nos terrenos sem prédio (`Presentation.plots`): praça, jardim, estacionamento, quadra, parquinho, horta, pátio de carga e obra. Só imagem: o motor anda por cima.
## O chão de cada um é desenhado inteiro; árvore, banco, poste e vaso são peças repetidas numa malha só por pedaço da cidade. Medidas em metros.

const Kit := preload("res://Scenes/render/country_kit.gd")
const NightMarks := preload("res://Scenes/render/night_marks.gd") ## #1504
const Detail := preload("res://Scenes/render/material_detail.gd")
const Solid := preload("res://Scenes/render/solid_material.gd")
const Grid := preload("res://Scenes/grid.gd")

const Keep := preload("res://Scenes/render/scenery_keep.gd")

const CHUNK := 48
const FAR := 260.0
const SLICE_MS := 4.0
const PAVER := Color("bdb4a2")
const PAVER_DARK := Color("9d9485")
const GRASS := Color("6f9a4b")
const HEDGE := Color("41703a")
const ASPHALT := Color("4b4e51")
const LINE := Color("e9e7dc")
const STEEL := Color("7d868b")
const WOOD := Color("8a6a48")
const SAND := Color("d8c492")
const DIRT := Color("8d7355")
const FLOWERS := [Color("c8443c"), Color("e2b23a"), Color("b85aa6"), Color("f0ede4"), Color("5b6fc4")]
const CRATES := [Color("b5482f"), Color("2f5d86"), Color("c9952f"), Color("52705a"), Color("8b8f90")]

static var _props: Dictionary = {} ## peça -> [[malha, material]]

var _todo: Array = []


static func parse(raw: Variant) -> Array:
	var out: Array = []
	for one in raw.get("plots", []) if raw is Dictionary and raw.get("plots") is Array else []:
		if one is Dictionary and one.has("kind"):
			out.append({"kind": String(one.kind), "rect": Rect2i(int(one.get("x", 0)), int(one.get("y", 0)), clampi(int(one.get("width", 8)), 3, 120), clampi(int(one.get("depth", 8)), 3, 120)), "name": String(one.get("name", "")) if one.get("name") != null else ""})
	return out


static func open(app, raw: Variant) -> void:
	if Keep.same(app, "Plots", Keep.part(raw, "plots")) != null:
		return
	var plots := parse(raw)
	if plots.is_empty():
		return
	var layer: Node3D = new()
	layer.name = "Plots"
	layer.set_meta("drawn", Keep.part(raw, "plots"))
	layer.take(plots)
	app.world_view.add_child(layer)


func take(plots: Array) -> void:
	var chunks := {}
	for plot in plots:
		chunks.get_or_add(plot.rect.get_center() / CHUNK, []).append(plot)
	_todo = chunks.values()


func _process(_delta: float) -> void:
	var start := Time.get_ticks_msec()
	while not _todo.is_empty() and Time.get_ticks_msec() - start < SLICE_MS:
		draw(_todo.pop_back())
	if _todo.is_empty():
		set_process(false)


## Os terrenos de um pedaço da cidade: uma malha por cor e as peças repetidas em lote.
func draw(plots: Array) -> void:
	var first: Rect2i = plots[0].rect
	var origin := Vector3(first.position.x, Grid.land_at(first.get_center().x, first.get_center().y), first.position.y)
	var kit := Kit.new()
	kit.high = INF
	kit.base = Transform3D(Basis.from_scale(Vector3.ONE / Grid.cell_meters), Vector3.ZERO)
	var placed := {} ## peça -> [Transform3D]
	for plot in plots:
		var r: Rect2i = plot.rect
		var middle := Vector2(r.position) + Vector2(r.size) / 2.0
		kit.here = Transform3D(Basis.IDENTITY, (Vector3(middle.x, Grid.land_at(middle.x, middle.y), middle.y) - origin) * Grid.cell_meters)
		_plot(kit, placed, plot, Vector2(r.size) * Grid.cell_meters, hash(r.position))
	var node := Node3D.new()
	node.position = origin
	kit.build(node, null)
	for prop: String in placed:
		for part: Array in _prop(prop):
			var many := MultiMesh.new()
			many.transform_format = MultiMesh.TRANSFORM_3D
			many.mesh = part[0]
			many.instance_count = placed[prop].size()
			for i in many.instance_count:
				many.set_instance_transform(i, kit.base * placed[prop][i])
			var lot := MultiMeshInstance3D.new()
			lot.multimesh = many
			lot.material_override = part[1]
			node.add_child(lot)
	for piece in node.get_children():
		if piece is GeometryInstance3D:
			piece.visibility_range_end = FAR
	add_child(node)


static func _plot(kit: Kit, placed: Dictionary, plot: Dictionary, size: Vector2, dice: int) -> void:
	var put := func(prop: String, at: Vector3, turn := 0.0, scale := 1.0) -> void:
		placed.get_or_add(prop, []).append(kit.here * Transform3D(Basis(Vector3.UP, turn).scaled(Vector3.ONE * scale), at))
	match String(plot.kind):
		"plaza": _plaza(kit, put, size, dice)
		"garden": _garden(kit, put, size, dice)
		"parking": _parking(kit, put, size)
		"court": _court(kit, put, size, dice)
		"playground": _playground(kit, put, size, dice)
		"allotment": _allotment(kit, put, size, dice)
		"yard": _yard(kit, put, size, dice)
		"works": _works(kit, put, size, dice)
		"sundial": _sundial(kit, put, size)
	if plot.name != "":
		for face: float in [0.0, PI]:
			var was: Transform3D = kit.here
			kit.here = was * Transform3D(Basis(Vector3.UP, face), Vector3(0, 0, size.y / 2.0 - 0.6))
			if face == 0.0:
				kit.box(Vector3(2.6, 0.7, 0.1), Vector3(0, 1.15, -0.06), Color("2f4a3a"), Detail.METAL)
				for s: float in [-1.1, 1.1]:
					kit.box(Vector3(0.1, 1.1, 0.1), Vector3(s, 0.55, -0.06), STEEL, Detail.METAL)
				kit.sign_text(String(plot.name), 2.4, 0.34, Vector3(0, 1.15, 0.0))
			kit.here = was


static func _floor(kit: Kit, size: Vector2, color: Color, kind: int, tall := 0.05) -> void:
	kit.box(Vector3(size.x, tall, size.y), Vector3(0, tall / 2.0, 0), color, kind)


static func _plaza(kit: Kit, put: Callable, size: Vector2, dice: int) -> void:
	_floor(kit, size, PAVER, Detail.STONE)
	for x in range(1, int(size.x / 3.0)):
		kit.box(Vector3(0.28, 0.02, size.y), Vector3(-size.x / 2.0 + x * size.x / floorf(size.x / 3.0), 0.055, 0), PAVER_DARK, Detail.STONE)
	var small := minf(size.x, size.y)
	if small >= 10.0:
		var r := minf(small * 0.2, 3.4)
		kit.tube(r, r, 0.55, Vector3(0, 0.3, 0), PAVER_DARK, Detail.STONE, 24)
		kit.tube(r - 0.28, r - 0.28, 0.04, Vector3(0, 0.56, 0), Color("4f8fa6"), 0, 24)
		kit.tube(0.28, 0.2, 1.3, Vector3(0, 1.0, 0), PAVER, Detail.STONE, 12)
		kit.dome(0.9, -0.35, Vector3(0, 1.75, 0), PAVER, Detail.STONE, 16)
		for i in 10: # os fios d'água
			var a := TAU * i / 10.0
			kit.bar(Vector3(cos(a) * 0.15, 2.05, sin(a) * 0.15), Vector3(cos(a) * r * 0.62, 0.6, sin(a) * r * 0.62), 0.035, Color("cfe6ec"))
	for sx: float in [-1.0, 1.0]:
		for sz: float in [-1.0, 1.0]:
			var at := Vector3(sx * (size.x / 2.0 - 1.5), 0.05, sz * (size.y / 2.0 - 1.5))
			put.call("planter", at)
			put.call("tree", at + Vector3(0, 0.45, 0), float(dice % 7) + sx + sz, 0.8)
	for i in int(size.x / 5.0):
		var x := (i + 0.5) * size.x / floorf(size.x / 5.0) - size.x / 2.0
		for sz: float in [-1.0, 1.0]:
			put.call("bench", Vector3(x, 0.05, sz * (size.y / 2.0 - 1.3)), 0.0 if sz < 0.0 else PI)
	put.call("lamp", Vector3(-size.x / 2.0 + 0.6, 0, 0))
	put.call("lamp", Vector3(size.x / 2.0 - 0.6, 0, 0))


static func _garden(kit: Kit, put: Callable, size: Vector2, dice: int) -> void:
	_floor(kit, size, GRASS, Detail.GRASS, 0.03)
	var along_x := size.x >= size.y
	kit.box(Vector3(size.x if along_x else 1.5, 0.05, 1.5 if along_x else size.y), Vector3(0, 0.03, 0), PAVER, Detail.GRAVEL)
	for s: float in [-1.0, 1.0]: # as sebes, com a passagem aberta
		if along_x:
			kit.box(Vector3(size.x, 0.75, 0.55), Vector3(0, 0.38, s * (size.y / 2.0 - 0.35)), HEDGE, Detail.GRASS)
			for z: float in [-1.0, 1.0]:
				kit.box(Vector3(0.55, 0.75, size.y / 2.0 - 1.3), Vector3(s * (size.x / 2.0 - 0.35), 0.38, z * (size.y / 4.0 + 0.55)), HEDGE, Detail.GRASS)
		else:
			kit.box(Vector3(0.55, 0.75, size.y), Vector3(s * (size.x / 2.0 - 0.35), 0.38, 0), HEDGE, Detail.GRASS)
			for x: float in [-1.0, 1.0]:
				kit.box(Vector3(size.x / 2.0 - 1.3, 0.75, 0.55), Vector3(x * (size.x / 4.0 + 0.55), 0.38, s * (size.y / 2.0 - 0.35)), HEDGE, Detail.GRASS)
	var long := maxf(size.x, size.y)
	var short := minf(size.x, size.y)
	for i in maxi(1, int(long / 6.0)):
		var t := (i + 0.5) * long / maxi(1, int(long / 6.0)) - long / 2.0
		for s: float in [-1.0, 1.0]:
			var side := s * (short / 4.0 + 0.4)
			var at := Vector3(t, 0, side) if along_x else Vector3(side, 0, t)
			if (i + int(s > 0.0) + dice) % 2 == 0:
				put.call("tree", at, float((dice + i) % 11), 0.9 + 0.08 * ((dice + i) % 4))
			else:
				var color: Color = FLOWERS[(dice + i) % FLOWERS.size()]
				kit.tube(1.1, 1.0, 0.22, at + Vector3(0, 0.11, 0), Color("6a4b33"), Detail.SOIL, 12)
				for f in 9:
					var a := TAU * f / 9.0
					kit.box(Vector3(0.28, 0.24, 0.28), at + Vector3(cos(a) * 0.7, 0.34, sin(a) * 0.7), color if f % 2 == 0 else color.lightened(0.25), Detail.GRASS, Vector3(0, 40.0 * f, 0))
			if i % 2 == 0:
				var near := s * 1.35
				put.call("bench", Vector3(t + 1.8, 0.02, near) if along_x else Vector3(near, 0.02, t + 1.8), (PI if s > 0.0 else 0.0) if along_x else (-PI / 2.0 if s > 0.0 else PI / 2.0))
	put.call("lamp", Vector3(0, 0, 1.1) if along_x else Vector3(1.1, 0, 0))


static func _parking(kit: Kit, put: Callable, size: Vector2) -> void:
	_floor(kit, size, ASPHALT, Detail.GRAVEL)
	var along_x := size.x >= size.y
	var long := maxf(size.x, size.y)
	var short := minf(size.x, size.y)
	var bay := minf(5.0, short - 1.0)
	for s: float in [-1.0, 1.0] if short >= 14.0 else [-1.0]:
		for i in int(long / 2.6) + 1:
			var t := -long / 2.0 + 0.3 + i * 2.6
			if t > long / 2.0:
				break
			var at := Vector3(t, 0.056, s * (short / 2.0 - bay / 2.0)) if along_x else Vector3(s * (short / 2.0 - bay / 2.0), 0.056, t)
			kit.box(Vector3(0.1, 0.012, bay) if along_x else Vector3(bay, 0.012, 0.1), at, LINE)
			if i > 0: # o calço da vaga
				var stop := Vector3(t - 1.3, 0.11, s * (short / 2.0 - 0.5)) if along_x else Vector3(s * (short / 2.0 - 0.5), 0.11, t - 1.3)
				kit.box(Vector3(1.6, 0.13, 0.16) if along_x else Vector3(0.16, 0.13, 1.6), stop, Color("cfc9ba"), Detail.STONE)
	put.call("lamp", Vector3(-size.x / 2.0 + 0.5, 0, size.y / 2.0 - 0.5))
	put.call("lamp", Vector3(size.x / 2.0 - 0.5, 0, size.y / 2.0 - 0.5))


static func _fence(kit: Kit, size: Vector2, tall: float, color: Color) -> void:
	for side in 4:
		var long := size.x if side % 2 == 0 else size.y
		var away := (size.y if side % 2 == 0 else size.x) / 2.0 - 0.1
		var turn := Basis(Vector3.UP, side * PI / 2.0)
		var posts := maxi(2, int(long / 3.0))
		for i in posts + 1:
			var x := (float(i) / posts - 0.5) * (long - 0.2)
			kit.bar(turn * Vector3(x, 0, away), turn * Vector3(x, tall, away), 0.07, color, Detail.METAL)
		for row in 4: # a tela: quatro arames; no meio da frente fica a passagem
			var y := tall * (row + 1) / 4.0
			if side == 0 and row < 3:
				kit.bar(turn * Vector3(-long / 2.0, y, away), turn * Vector3(-1.2, y, away), 0.025, color, Detail.METAL)
				kit.bar(turn * Vector3(1.2, y, away), turn * Vector3(long / 2.0, y, away), 0.025, color, Detail.METAL)
			else:
				kit.bar(turn * Vector3(-long / 2.0, y, away), turn * Vector3(long / 2.0, y, away), 0.025, color, Detail.METAL)


static func _court(kit: Kit, put: Callable, size: Vector2, dice: int) -> void:
	var tint: Color = [Color("2f6a86"), Color("3f7a4c"), Color("a14a35")][dice % 3]
	_floor(kit, size, tint.darkened(0.25), Detail.PLASTER)
	var inner := size - Vector2(2.0, 2.0)
	kit.box(Vector3(inner.x, 0.012, inner.y), Vector3(0, 0.056, 0), tint, Detail.PLASTER)
	for s: float in [-1.0, 1.0]:
		kit.box(Vector3(inner.x, 0.01, 0.08), Vector3(0, 0.066, s * inner.y / 2.0), LINE)
		kit.box(Vector3(0.08, 0.01, inner.y), Vector3(s * inner.x / 2.0, 0.066, 0), LINE)
	var along_x := size.x >= size.y
	kit.box(Vector3(0.08, 0.01, inner.y) if along_x else Vector3(inner.x, 0.01, 0.08), Vector3(0, 0.066, 0), LINE)
	for i in 20:
		var a := TAU * i / 20.0
		var b := TAU * (i + 1) / 20.0
		kit.bar(Vector3(cos(a) * 1.5, 0.066, sin(a) * 1.5), Vector3(cos(b) * 1.5, 0.066, sin(b) * 1.5), 0.06, LINE)
	for s: float in [-1.0, 1.0]:
		var away := (inner.x if along_x else inner.y) / 2.0
		put.call("hoop", Vector3(s * away, 0, 0) if along_x else Vector3(0, 0, s * away), (-s * PI / 2.0) if along_x else (PI if s > 0.0 else 0.0))
	_fence(kit, size, 3.0, Color("3c5a48"))


static func _playground(kit: Kit, put: Callable, size: Vector2, dice: int) -> void:
	_floor(kit, size, GRASS, Detail.GRASS, 0.03)
	kit.box(Vector3(size.x - 2.0, 0.05, size.y - 2.0), Vector3(0, 0.04, 0), SAND, Detail.SAND)
	var along := Vector3(1, 0, 0) if size.x >= size.y else Vector3(0, 0, 1)
	var long := maxf(size.x, size.y)
	var turn := 0.0 if size.x >= size.y else PI / 2.0
	put.call("slide", along * -long * 0.24, turn)
	put.call("swings", along * long * 0.2, turn)
	if long > 15.0:
		put.call("carousel", Vector3.ZERO)
	for s: float in [-1.0, 1.0]:
		put.call("bench", Vector3(s * (size.x / 2.0 - 0.9), 0.02, 0), -s * PI / 2.0)
		put.call("tree", Vector3(s * (size.x / 2.0 - 1.2), 0, s * (size.y / 2.0 - 1.2)), float(dice % 9), 0.85)


static func _allotment(kit: Kit, put: Callable, size: Vector2, dice: int) -> void:
	_floor(kit, size, GRASS.darkened(0.05), Detail.GRASS, 0.03)
	var cols := maxi(1, int((size.x - 1.6) / 2.2))
	var rows := maxi(1, int((size.y - 1.6) / 3.6))
	for c in cols:
		for r in rows:
			var at := Vector3((c - (cols - 1) / 2.0) * 2.2, 0, (r - (rows - 1) / 2.0) * 3.6)
			if c == cols - 1 and r == 0:
				put.call("shed", at)
				continue
			kit.box(Vector3(1.5, 0.3, 2.8), at + Vector3(0, 0.15, 0), WOOD, Detail.PLANKS)
			kit.box(Vector3(1.36, 0.03, 2.66), at + Vector3(0, 0.31, 0), Color("5b412d"), Detail.SOIL)
			var green: Color = [Color("5f8f3d"), Color("86a845"), Color("48763a"), Color("9a5a7a")][(dice + c * 3 + r) % 4]
			for i in 8:
				var tall := 0.22 + 0.1 * ((dice + i + c) % 4)
				kit.box(Vector3(0.34, tall, 0.34), at + Vector3(0.34 if i % 2 == 0 else -0.34, 0.32 + tall / 2.0, (i / 2 - 1.5) * 0.66), green, Detail.GRASS, Vector3(0, 30.0 * i, 0))
	_fence(kit, size, 1.1, WOOD)


static func _yard(kit: Kit, put: Callable, size: Vector2, dice: int) -> void:
	_floor(kit, size, Color("84817a"), Detail.GRAVEL, 0.04)
	var along_x := size.x >= size.y
	var long := maxf(size.x, size.y)
	var short := minf(size.x, size.y)
	var turn := 0.0 if along_x else PI / 2.0
	for i in maxi(1, int((long - 2.0) / 7.4)):
		for high in 1 + (dice + i) % 2:
			var t := (i + 0.5) * 7.4 - maxi(1, int((long - 2.0) / 7.4)) * 3.7
			var side := -short / 2.0 + 1.9
			var at := Vector3(t, 1.34 + high * 2.6, side) if along_x else Vector3(side, 1.34 + high * 2.6, t)
			var color: Color = CRATES[(dice + i * 2 + high) % CRATES.size()]
			var was := kit.here
			kit.here = was * Transform3D(Basis(Vector3.UP, turn), at)
			kit.box(Vector3(6.1, 2.55, 2.4), Vector3.ZERO, color, Detail.METAL)
			for rib in 9:
				kit.box(Vector3(0.14, 2.3, 2.5), Vector3((rib - 4) * 0.68, 0, 0), color.darkened(0.14), Detail.METAL)
			kit.here = was
	for i in maxi(1, int(long / 6.0)):
		var t := (i + 0.5) * 6.0 - maxi(1, int(long / 6.0)) * 3.0
		put.call("pallets", Vector3(t, 0, short / 2.0 - 1.5) if along_x else Vector3(short / 2.0 - 1.5, 0, t), float((dice + i) % 5) * 0.2)
	_fence(kit, size, 2.4, STEEL)


static func _works(kit: Kit, put: Callable, size: Vector2, dice: int) -> void:
	_floor(kit, size, DIRT, Detail.SOIL, 0.04)
	var area := size - Vector2(3.0, 3.0)
	var nx := maxi(2, int(area.x / 4.5) + 1)
	var nz := maxi(2, int(area.y / 4.5) + 1)
	var floors := 1 + dice % 3
	for level in floors:
		for x in nx:
			for z in nz:
				kit.box(Vector3(0.4, 3.1, 0.4), Vector3((float(x) / (nx - 1) - 0.5) * (area.x - 0.4), level * 3.3 + 1.55, (float(z) / (nz - 1) - 0.5) * (area.y - 0.4)), Color("a9a69d"), Detail.STONE)
		kit.box(Vector3(area.x, 0.22, area.y), Vector3(0, level * 3.3 + 3.2, 0), Color("b6b3aa"), Detail.STONE)
	for x in nx: # os ferros de espera
		for z in nz:
			kit.box(Vector3(0.05, 1.0, 0.05), Vector3((float(x) / (nx - 1) - 0.5) * (area.x - 0.4), floors * 3.3 + 0.5, (float(z) / (nz - 1) - 0.5) * (area.y - 0.4)), Color("8a4a2e"), Detail.METAL)
	for side in 4: # o tapume
		var long := size.x if side % 2 == 0 else size.y
		var away := (size.y if side % 2 == 0 else size.x) / 2.0 - 0.1
		var turn := side * PI / 2.0
		var was := kit.here
		kit.here = was * Transform3D(Basis(Vector3.UP, turn), Vector3.ZERO)
		for half: float in [-1.0, 1.0]:
			var w := long / 2.0 - (1.5 if side == 0 else 0.0)
			kit.box(Vector3(w, 2.0, 0.07), Vector3(half * (long / 2.0 - w / 2.0), 1.0, away), Color("d08a2c") if side % 2 == 0 else Color("3d6b8c"), Detail.METAL)
		kit.here = was
	put.call("pallets", Vector3(size.x / 2.0 - 1.4, 0, size.y / 2.0 - 1.4))


## O relógio de sol da praça: o mostrador de pedra, as doze horas e o ponteiro alto que faz a sombra.
static func _sundial(kit: Kit, put: Callable, size: Vector2) -> void:
	var r := minf(size.x, size.y) / 2.0 - 1.0
	kit.tube(r, r, 0.3, Vector3(0, 0.15, 0), Color("d9d2c1"), Detail.STONE, 40)
	kit.tube(r * 0.8, r * 0.8, 0.04, Vector3(0, 0.31, 0), Color("b8ad97"), Detail.STONE, 40)
	for i in 12:
		var a := TAU * i / 12.0
		kit.box(Vector3(0.35, 0.05, r * (0.16 if i % 3 else 0.26)), Vector3(sin(a) * r * 0.86, 0.33, cos(a) * r * 0.86), Color("8f6a2c"), Detail.METAL, Vector3(0, rad_to_deg(a), 0))
	var tip := Vector3(0, r * 0.95, -r * 0.55)
	for s: float in [-1.0, 1.0]:
		kit.tri(Vector3(s * 0.16, 0.3, r * 0.5), Vector3(s * 0.16, 0.3, -r * 0.55), tip + Vector3(s * 0.05, 0, 0), Vector3(s, 0, 0), Color("c9952f"), Detail.METAL)
	kit.quad(Vector3(-0.16, 0.3, r * 0.5), Vector3(0.16, 0.3, r * 0.5), tip + Vector3(0.05, 0, 0), tip - Vector3(0.05, 0, 0), Vector3(0, 1, 1), Color("e0b04a"), Detail.METAL)
	kit.quad(Vector3(-0.16, 0.3, -r * 0.55), Vector3(0.16, 0.3, -r * 0.55), tip + Vector3(0.05, 0, 0), tip - Vector3(0.05, 0, 0), Vector3(0, 0, -1), Color("c9952f"), Detail.METAL)
	for i in 8:
		var a := TAU * (i + 0.5) / 8.0
		put.call("bench", Vector3(sin(a), 0, cos(a)) * (r + 0.8), a)


# --- as peças repetidas

static func _prop(name: String) -> Array:
	if _props.has(name):
		return _props[name]
	var kit := Kit.new()
	kit.high = INF
	match name:
		"tree":
			kit.tube(0.16, 0.1, 2.4, Vector3(0, 1.2, 0), Color("6b513a"), Detail.BARK, 7)
			for i in 5:
				var a := TAU * i / 4.0
				var r := 1.35 if i == 4 else 1.05
				var at := Vector3(0, 3.5, 0) if i == 4 else Vector3(cos(a) * 0.75, 2.75 + 0.2 * (i % 2), sin(a) * 0.75)
				var green := Color("55803c") if i % 2 == 0 else Color("628e45")
				kit.dome(r, r * 0.95, at, green, Detail.GRASS, 9)
				kit.dome(r, -r * 0.55, at, green.darkened(0.12), Detail.GRASS, 9)
		"bench":
			for i in 3:
				kit.box(Vector3(1.7, 0.05, 0.13), Vector3(0, 0.45, 0.02 + i * 0.16), WOOD, Detail.BOARDS)
			for i in 2:
				kit.box(Vector3(1.7, 0.13, 0.05), Vector3(0, 0.65 + i * 0.18, -0.08 - i * 0.03), WOOD, Detail.BOARDS)
			for s: float in [-0.7, 0.7]:
				kit.box(Vector3(0.07, 0.45, 0.45), Vector3(s, 0.22, 0.17), Color("2b3136"), Detail.METAL)
				kit.box(Vector3(0.07, 0.5, 0.06), Vector3(s, 0.66, -0.13), Color("2b3136"), Detail.METAL)
		"lamp":
			kit.tube(0.09, 0.06, 3.6, Vector3(0, 1.8, 0), Color("2b3136"), Detail.METAL, 8)
			kit.tube(0.16, 0.24, 0.4, Vector3(0, 3.8, 0), Color("f3ead0"), 0, 8)
			kit.tube(0.3, 0.05, 0.16, Vector3(0, 4.08, 0), Color("2b3136"), Detail.METAL, 8)
		"planter":
			kit.box(Vector3(1.5, 0.5, 1.5), Vector3(0, 0.25, 0), PAVER_DARK, Detail.STONE)
			kit.box(Vector3(1.28, 0.14, 1.28), Vector3(0, 0.5, 0), HEDGE, Detail.GRASS)
		"hoop":
			kit.tube(0.09, 0.07, 3.3, Vector3(0, 1.65, -0.2), STEEL, Detail.METAL, 8)
			kit.bar(Vector3(0, 3.2, -0.2), Vector3(0, 3.3, 0.8), 0.07, STEEL, Detail.METAL)
			kit.box(Vector3(1.8, 1.05, 0.05), Vector3(0, 3.5, 0.85), Color("f0eee6"))
			kit.box(Vector3(0.6, 0.45, 0.06), Vector3(0, 3.35, 0.86), Color("c8443c"))
			for i in 12:
				var a := TAU * i / 12.0
				var b := TAU * (i + 1) / 12.0
				kit.bar(Vector3(cos(a) * 0.23, 3.05, 1.12 + sin(a) * 0.23), Vector3(cos(b) * 0.23, 3.05, 1.12 + sin(b) * 0.23), 0.03, Color("d8642a"), Detail.METAL)
		"slide":
			for s: float in [-0.5, 0.5]:
				for z: float in [-1.6, -0.6]:
					kit.box(Vector3(0.08, 2.7, 0.08), Vector3(s, 1.35, z), Color("c8443c"), Detail.METAL)
			kit.box(Vector3(1.1, 0.08, 1.1), Vector3(0, 1.6, -1.1), Color("e2b23a"), Detail.METAL)
			kit.roof(1.3, 1.3, 0.6, Vector3(0, 2.7, -1.1), Color("2f6a86"), Color("2f6a86"), Detail.METAL, Detail.METAL, 0.1)
			kit.quad(Vector3(-0.35, 1.62, -0.55), Vector3(0.35, 1.62, -0.55), Vector3(0.35, 0.25, 1.8), Vector3(-0.35, 0.25, 1.8), Vector3(0, 1, 0.6), Color("4f8fa6"), Detail.METAL)
			kit.quad(Vector3(-0.35, 1.57, -0.55), Vector3(0.35, 1.57, -0.55), Vector3(0.35, 0.2, 1.8), Vector3(-0.35, 0.2, 1.8), Vector3(0, -1, -0.6), Color("4f8fa6"), Detail.METAL)
			for s: float in [-0.38, 0.38]:
				kit.bar(Vector3(s, 1.75, -0.55), Vector3(s, 0.36, 1.8), 0.08, Color("e2b23a"), Detail.METAL)
			for i in 6:
				kit.box(Vector3(0.6, 0.05, 0.08), Vector3(0, 0.25 + i * 0.26, -1.95 + i * 0.05), STEEL, Detail.METAL)
		"swings":
			for s: float in [-1.7, 1.7]:
				for z: float in [-0.9, 0.9]:
					kit.bar(Vector3(s, 0, z), Vector3(s, 2.4, 0), 0.08, Color("2f6a86"), Detail.METAL)
			kit.bar(Vector3(-1.7, 2.4, 0), Vector3(1.7, 2.4, 0), 0.1, Color("2f6a86"), Detail.METAL)
			for x: float in [-0.8, 0.8]:
				for s: float in [-0.25, 0.25]:
					kit.bar(Vector3(x + s, 0.5, 0), Vector3(x + s, 2.4, 0), 0.025, STEEL, Detail.METAL)
				kit.box(Vector3(0.6, 0.05, 0.25), Vector3(x, 0.5, 0), Color("2b3136"))
		"carousel":
			kit.tube(1.1, 1.1, 0.1, Vector3(0, 0.3, 0), Color("c8443c"), Detail.METAL, 18)
			kit.tube(0.1, 0.1, 1.0, Vector3(0, 0.6, 0), STEEL, Detail.METAL, 8)
			for i in 4:
				var a := TAU * i / 4.0
				kit.bar(Vector3(0, 1.05, 0), Vector3(cos(a), 1.05, sin(a)), 0.05, Color("e2b23a"), Detail.METAL)
				kit.bar(Vector3(cos(a), 0.3, sin(a)), Vector3(cos(a), 1.05, sin(a)), 0.05, Color("e2b23a"), Detail.METAL)
		"shed":
			kit.box(Vector3(1.6, 1.9, 2.0), Vector3(0, 0.95, 0), Color("7d5f43"), Detail.BOARDS)
			kit.roof(2.0, 1.6, 0.5, Vector3(0, 1.9, 0), Color("5a6a58"), Color("7d5f43"), Detail.METAL, Detail.BOARDS, 0.12)
			kit.box(Vector3(0.7, 1.6, 0.04), Vector3(0, 0.8, 1.01), Color("5a4330"), Detail.BOARDS)
		"pallets":
			for i in 5:
				for j in 3:
					kit.box(Vector3(1.2, 0.03, 0.26), Vector3(0, 0.13 + i * 0.16, (j - 1) * 0.36), WOOD, Detail.BOARDS)
				for j in 3:
					kit.box(Vector3(0.1, 0.1, 1.0), Vector3((j - 1) * 0.5, 0.06 + i * 0.16, 0), WOOD.darkened(0.15), Detail.BOARDS)
	var made: Array = []
	for key: Array in kit._parts:
		made.append([kit.Forms._mesh(kit._parts[key][0], kit._parts[key][1]), Solid.of(key[0], key[1])])
	if name == "lamp":
		made.append_array(NightMarks.street_lamp())
	_props[name] = made
	return made
