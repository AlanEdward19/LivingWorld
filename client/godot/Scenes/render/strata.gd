extends RefCounted
## #308 (ADR-0072): o que há embaixo do chão, para ler: a cor e o nome de cada camada que o motor manda (`/world/section`,
## `/world/ground`), e a malha do corte vertical. Só desenha o dado: a espécie de rocha, o veio, a gruta e o lençol são do motor.

const Grid := preload("res://Scenes/grid.gd")

const SOIL := Color("6b4a2f")
const ORE := Color("c8541f")
const CAVE := Color("15161a")
const WATER := Color("3f7fb8")
const TABLE := Color("6fb7ea")
const DUG := Color("2a2018")
const TIMBER := Color("a87b4a")
## rocha -> [nome, cor]
const ROCKS := {
	"limestone": ["Calcário", Color("c9c2ab")], "sandstone": ["Arenito", Color("c49a6a")], "shale": ["Folhelho", Color("6c7079")],
	"granite": ["Granito", Color("b08d86")], "basalt": ["Basalto", Color("4d5058")], "gneiss": ["Gnaisse", Color("8f8a94")],
	"slate": ["Ardósia", Color("59687a")],
}
const JOIN_M := 5.0 ## camadas iguais de colunas vizinhas se ligam por uma reta até este desnível
const DEEP := Color("33343a") ## abaixo do que o motor descreveu
const DEEP_M := 80.0
const TABLE_M := 0.18 ## espessura do traço do lençol freático


static func color_of(layer: Dictionary) -> Color:
	match String(layer.kind):
		"soil": return SOIL
		"ore": return ORE
		"cave": return CAVE
	return ROCKS[String(layer.rock)][1] if ROCKS.has(layer.get("rock")) else Color("8a8a8a")


## `ore_name`: o nome do recurso no catálogo do cenário (o cliente não o inventa).
static func name_of(layer: Dictionary, ore_name := "Minério") -> String:
	match String(layer.kind):
		"soil": return "Solo"
		"ore": return ore_name
		"cave": return "Gruta"
	return ROCKS[String(layer.rock)][0] if ROCKS.has(layer.get("rock")) else "Rocha"


static func key_of(layer: Dictionary) -> String:
	return "%s|%s|%s" % [layer.kind, layer.get("rock", ""), layer.get("resourceId", "")]


## A camada da coluna `x` na altura `height_m` (metros do mapa) e a profundidade dela: {layer, depth}; {} no ar, na água ou abaixo do corte.
static func layer_at(section: Dictionary, x: int, height_m: float) -> Dictionary:
	if x < 0 or x >= section.columns.size():
		return {}
	var column: Dictionary = section.columns[x]
	var depth := float(column.heightMeters) - height_m
	for layer in column.layers:
		if depth >= float(layer.topMeters) and depth < float(layer.bottomMeters):
			return {"layer": layer, "depth": depth}
	return {}


## As listas da malha do corte no plano z = 0 (x em unidades da grade, y na altura do mapa): {vertices, colors, indices}. Cada camada de cada
## coluna é um trapézio: a borda que continua na coluna vizinha vai em reta até ela, então a camada dobrada sai contínua, sem degraus.
static func section_arrays(section: Dictionary) -> Dictionary:
	var vertices := PackedVector3Array()
	var colors := PackedColorArray()
	var columns: Array = section.columns
	var base := float(section.baseMeters)
	var tops: Array = [] # por coluna: chave da camada -> [[topo, fundo] em metros do mapa, ...] na ordem
	for column in columns:
		var by_key := {}
		for layer in column.layers:
			var h := float(column.heightMeters)
			by_key.get_or_add(key_of(layer), []).append(Vector2(h - float(layer.topMeters), h - float(layer.bottomMeters)))
		tops.append(by_key)
	for x in columns.size():
		var column: Dictionary = columns[x]
		var h := float(column.heightMeters)
		var last: int = column.layers.size() - 1
		var ground := [_mid(columns, x, -1), _mid(columns, x, 1)] # onde a camada de cima acabou de cada lado: a de baixo começa ali, sem fresta
		for k in column.layers.size():
			var layer: Dictionary = column.layers[k]
			var own := Vector2(h - float(layer.topMeters), h - float(layer.bottomMeters))
			var edge := [_joined(tops, x - 1, key_of(layer), own), _joined(tops, x + 1, key_of(layer), own)]
			for side in 2:
				edge[side].x = ground[side]
				edge[side].y = base if k == last else clampf(edge[side].y, base, ground[side])
				ground[side] = edge[side].y
			_quad(vertices, colors, x, edge[0], edge[1], color_of(layer))
		_quad(vertices, colors, x, Vector2(base, base - DEEP_M), Vector2(base, base - DEEP_M), DEEP)
		if bool(column.water): # a lâmina d'água por cima do leito
			_quad(vertices, colors, x, Vector2(h + 0.15, h - 0.5), Vector2(h + 0.15, h - 0.5), WATER, 0.02)
		elif x % 3 != 2: # o lençol freático, tracejado
			var table := h - float(column.waterTableMeters)
			if table > base:
				_quad(vertices, colors, x, Vector2(table, table - TABLE_M), Vector2(table, table - TABLE_M), TABLE, 0.02)
	var indices := PackedInt32Array()
	for q in vertices.size() / 4:
		indices.append_array([q * 4, q * 4 + 1, q * 4 + 2, q * 4, q * 4 + 2, q * 4 + 3])
	return {"vertices": vertices, "colors": colors, "indices": indices}


static func _mid(columns: Array, x: int, step: int) -> float:
	var h := float(columns[x].heightMeters)
	var other := x + step
	return (h + float(columns[other].heightMeters)) * 0.5 if other >= 0 and other < columns.size() else h


static func _joined(tops: Array, x: int, key: String, own: Vector2) -> Vector2:
	if x < 0 or x >= tops.size():
		return own
	for span: Vector2 in tops[x].get(key, []):
		if absf(span.x - own.x) <= JOIN_M or absf(span.y - own.y) <= JOIN_M:
			return Vector2((span.x + own.x) * 0.5 if absf(span.x - own.x) <= JOIN_M else own.x, (span.y + own.y) * 0.5 if absf(span.y - own.y) <= JOIN_M else own.y)
	return own


## Um trapézio da coluna `x`: `left` e `right` são (topo, fundo) em metros.
static func _quad(vertices: PackedVector3Array, colors: PackedColorArray, x: int, left: Vector2, right: Vector2, color: Color, z := 0.0) -> void:
	vertices.append(Vector3(x * Grid.CELL, Grid.units(left.x), z))
	vertices.append(Vector3((x + 1) * Grid.CELL, Grid.units(right.x), z))
	vertices.append(Vector3((x + 1) * Grid.CELL, Grid.units(right.y), z))
	vertices.append(Vector3(x * Grid.CELL, Grid.units(left.y), z))
	for i in 4:
		colors.append(color)


## A lavra que passa pelo corte (as células da mina a até uma linha dele): o vão da galeria e o poço escorado até a superfície.
static func mine_arrays(section: Dictionary, mines: Array) -> Dictionary:
	var vertices := PackedVector3Array()
	var colors := PackedColorArray()
	for mine in mines:
		for cut in mine.cuts:
			var x := int(cut.x)
			if absi(int(cut.y) - int(section.y)) > 1 or x < 0 or x >= section.columns.size() or int(cut.dug) <= 0:
				continue
			var h := float(section.columns[x].heightMeters)
			var depth := float(cut.depthMeters) * float(cut.dug) / 1000.0
			var top := h if bool(cut.shaft) else h - maxf(depth - 1.0, 0.0)
			var low := h - depth - 1.0
			_quad(vertices, colors, x, Vector2(top, low), Vector2(top, low), DUG, 0.03)
			_quad(vertices, colors, x, Vector2(top, top - 0.2), Vector2(top, top - 0.2), TIMBER, 0.04)
	var indices := PackedInt32Array()
	for q in vertices.size() / 4:
		indices.append_array([q * 4, q * 4 + 1, q * 4 + 2, q * 4, q * 4 + 2, q * 4 + 3])
	return {"vertices": vertices, "colors": colors, "indices": indices}


static func mesh_of(data: Dictionary) -> ArrayMesh:
	var mesh := ArrayMesh.new()
	if data.vertices.is_empty():
		return mesh
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = data.vertices
	arrays[Mesh.ARRAY_COLOR] = data.colors
	arrays[Mesh.ARRAY_INDEX] = data.indices
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return mesh
