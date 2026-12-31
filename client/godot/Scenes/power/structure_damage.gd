extends RefCounted
## #692 (ADR-0075): o prédio ferido por poder. O motor diz quanto da estrutura está destruído (`damagePm`, milésimos); aqui viram trincas,
## fuligem e buracos na parede e no telhado e entulho rente ao pé dela. Só o prédio ferido ganha peças (parede, telhado, entulho); quando o
## degrau muda, ou no conserto, trocam só as malhas (quem guarda as peças do prédio segue com as mesmas); nada roda por quadro. O mesmo prédio tem sempre as mesmas feridas (semente = id).

const Room := preload("res://Scenes/power/power_room.gd")
const WOUND := preload("res://shaders/power/structure_wound.gdshader")
const NODE := "Damage"
const STEPS := 8 ## degraus de desenho entre inteiro e destruído
const OUT := 0.012 ## a camada fica isto por fora da parede
const RUBBLE_FROM := 3 ## degrau em que cai entulho
const RUBBLE_DEEP := 0.10 ## o entulho não passa disto da parede: menos que a folga do corpo (`player_body.RADIUS`)
const PLAIN := Color("8d8579")
const DIRS: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]

static var _skin: ShaderMaterial
static var _stone: StandardMaterial3D


static func level(info: Dictionary) -> int:
	return clampi(ceili(float(info.get("damage_pm", 0)) * STEPS / 1000.0), 0, STEPS)


## Veste (ou despe) o prédio já desenhado; de graça quando o degrau é o mesmo. Verdadeiro = nasceram peças (quem o vê translúcido as acerta).
static func dress(node: Node3D, info: Dictionary, colors: Dictionary = {}) -> bool:
	var now := level(info)
	if node == null or int(node.get_meta("damage", 0)) == now:
		return false
	node.set_meta("damage", now)
	var root := node.get_node_or_null(NODE) as Node3D
	if now == 0 or not node.has_meta("roof"):
		for part in root.get_children() if root != null else []:
			part.mesh = null # consertada: as peças ficam, vazias (nenhum desenho), para quem as guardou
		return false
	var born := root == null
	if born:
		root = Node3D.new()
		root.name = NODE
		root.position.y = float(node.get_meta("level", 0.0)) # #308: a ferida é montada no plano, como o prédio, e fica no patamar dele
		for part in [["Wall", _skin_material()], ["Roof", _skin_material()], ["Rubble", _stone_material()]]:
			root.add_child(_part(part[0], part[1]))
	var roof: Dictionary = node.get_meta("roof")
	var id: int = node.get_meta("building_id", 0)
	var hurt := float(now) / STEPS
	var edges := _edges(roof.cells, node.get_meta("door_at", Vector3.INF))
	root.get_node("Wall").mesh = _walls(edges, roof, hurt, id, colors)
	root.get_node("Roof").mesh = _roof(roof, hurt, id)
	root.get_node("Rubble").mesh = _rubble(edges, roof.cells, hurt, id, colors) if now >= RUBBLE_FROM else null
	if born:
		node.add_child(root)
	return born


## As faces de rua: [célula, lado]; a da porta fica livre.
static func _edges(cells: Dictionary, door: Vector3) -> Array:
	var out: Array = []
	for cell: Vector2i in cells:
		for dir in DIRS:
			var middle := Vector3(cell.x + 0.5 + dir.x * 0.5, 0, cell.y + 0.5 + dir.y * 0.5)
			if not cells.has(cell + dir) and (door == Vector3.INF or Vector2(door.x - middle.x, door.z - middle.z).length() > 0.7):
				out.append([cell, dir])
	return out


static func _walls(edges: Array, roof: Dictionary, hurt: float, id: int, colors: Dictionary) -> ArrayMesh:
	var tool := _begin()
	var high: float = roof.base
	for edge in edges:
		var dir: Vector2i = edge[1]
		var side := Vector3(-dir.y, 0, dir.x) # ao longo da face
		var middle := Vector3(edge[0].x + 0.5 + dir.x * (0.5 + OUT), 0, edge[0].y + 0.5 + dir.y * (0.5 + OUT))
		var a := middle - side * 0.5
		var b := middle + side * 0.5
		var up := Vector3(0, high, 0)
		var u := side.dot(a)
		tool.set_color((colors.get(roof.cells[edge[0]], PLAIN) as Color).srgb_to_linear()) # por baixo do reboco, a parede da casa: pedra ou madeira
		_quad(tool, [a, a + up, b + up, b], [Vector2(u, 0), Vector2(u, high), Vector2(u + 1.0, high), Vector2(u + 1.0, 0)], Vector3(dir.x, 0, dir.y), Vector2(hurt, _seed(id, DIRS.find(dir))))
	return tool.commit()


## O telhado, água por água, da malha que está na tela (qualquer feitio).
static func _roof(roof: Dictionary, hurt: float, id: int) -> ArrayMesh:
	var tool := _begin()
	tool.set_color(PLAIN.srgb_to_linear())
	for tile in roof.tiles:
		for face in Room.slopes(tile[0], tile[1]):
			var normal: Vector3 = face.normal
			var side := Vector3.UP.cross(normal).normalized() if normal.y < 0.999 else Vector3.RIGHT # ao longo da água
			var up := normal.cross(side)
			_triangle(tool, face.points.map(func(p: Vector3) -> Vector3: return p + normal * OUT), face.points.map(func(p: Vector3) -> Vector2: return Vector2(side.dot(p), up.dot(p))),
				normal, Vector2(hurt, _seed(id, 5 + roundi(normal.x * 2.0) + roundi(normal.z * 2.0) * 7)))
	return tool.commit()


## Pedaços da parede caídos rente ao pé dela, da cor dela.
static func _rubble(edges: Array, cells: Dictionary, hurt: float, id: int, colors: Dictionary) -> ArrayMesh:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	for index in edges.size():
		var cell: Vector2i = edges[index][0]
		var dir: Vector2i = edges[index][1]
		var color: Color = colors.get(cells[cell], PLAIN)
		for n in roundi(lerpf(1.0, 11.0, hurt) * (0.4 + 0.9 * _roll(id, index, 0))):
			var size := lerpf(0.018, 0.045, _roll(id, index, n * 7 + 1) * hurt)
			var out := size + (RUBBLE_DEEP - size * 2.0) * pow(_roll(id, index, n * 7 + 2), 1.6)
			var at := Vector3(cell.x + 0.5 + dir.x * (0.5 + out), 0, cell.y + 0.5 + dir.y * (0.5 + out)) + Vector3(-dir.y, 0, dir.x) * (_roll(id, index, n * 7 + 3) - 0.5) * 0.96
			var turn := Basis.from_euler(Vector3(_roll(id, index, n * 7 + 4), _roll(id, index, n * 7 + 5) * 3.0, _roll(id, index, n * 7 + 6)) * 0.9)
			tool.set_color(color.darkened(0.15 + 0.35 * _roll(id, index, n * 7 + 7)))
			_block(tool, at + Vector3.UP * size * 0.35, turn.scaled(Vector3(size * 0.7, size * 0.55, size * 0.6)))
	return tool.commit()


static func _block(tool: SurfaceTool, at: Vector3, turn: Basis) -> void:
	for face in [[Vector3.UP, Vector3.RIGHT], [Vector3.RIGHT, Vector3.UP], [Vector3.LEFT, Vector3.UP], [Vector3.BACK, Vector3.UP], [Vector3.FORWARD, Vector3.UP]]:
		var n: Vector3 = face[0]
		var u: Vector3 = face[1]
		var v := n.cross(u)
		tool.set_normal((turn * n).normalized())
		for corner in [[-1, -1], [1, 1], [1, -1], [-1, -1], [-1, 1], [1, 1]]:
			tool.add_vertex(at + turn * (n + u * corner[0] + v * corner[1]))


static func _begin() -> SurfaceTool:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	return tool


static func _quad(tool: SurfaceTool, p: Array, uv: Array, normal: Vector3, wound: Vector2) -> void:
	_triangle(tool, [p[0], p[1], p[2]], [uv[0], uv[1], uv[2]], normal, wound)
	_triangle(tool, [p[0], p[2], p[3]], [uv[0], uv[2], uv[3]], normal, wound)


## Um triângulo virado para `normal`, seja qual for a ordem em que veio (no Godot a frente é horária).
static func _triangle(tool: SurfaceTool, p: Array, uv: Array, normal: Vector3, wound: Vector2) -> void:
	var order := [0, 1, 2] if (p[1] - p[0]).cross(p[2] - p[0]).dot(normal) < 0.0 else [0, 2, 1]
	tool.set_normal(normal)
	for i in order:
		tool.set_uv(uv[i])
		tool.set_uv2(wound)
		tool.add_vertex(p[i])


static func _part(name: String, material: Material) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.name = name
	node.material_override = material
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.set_meta("casts", false)
	return node


static func _seed(id: int, face: int) -> float:
	return _roll(id, face, 91)


static func _roll(a: int, b: int, c: int) -> float:
	return float(hash(Vector3i(a, b, c)) % 10007) / 10007.0


static func _skin_material() -> ShaderMaterial:
	if _skin == null:
		_skin = ShaderMaterial.new()
		_skin.shader = WOUND
	return _skin


static func _stone_material() -> StandardMaterial3D:
	if _stone == null:
		_stone = StandardMaterial3D.new()
		_stone.vertex_color_use_as_albedo = true
		_stone.vertex_color_is_srgb = true
		_stone.roughness = 1.0
	return _stone
