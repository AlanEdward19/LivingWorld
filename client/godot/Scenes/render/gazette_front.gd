extends RefCounted
## #1504: o prédio do jornal que se chama gazeta: pedra escura e estreita, arcos ogivais no térreo, telhado íngreme e, na quina da porta, a torre do relógio. De longe é uma
## agulha fora do centro; o do globo (`tower_front.gd`, "press") é uma escada de três degraus. Só desenho: a planta, a altura e a colisão são as do motor.

const Grid := preload("res://Scenes/grid.gd")
const FACE := 99 ## o índice desta fachada, entre as sorteadas (`urban_front.FACES`) e as de bairro (`urban_district.FROM`)
const LOOK := [Color("46474c"), Color("23262a"), 0.0, 1.0, 0.75, 0.0, 0.4] ## no formato de `urban_front.FACES`, mais a fuligem
const TIERS := [[1.0, 0.16], [0.72, 1.0]] ## [largura, até que parte da altura]
const TOWER := 0.34 ## a largura da torre, em partes do lado menor da planta
const NECK := 3.0 ## quantos andares a torre sobe acima da laje antes do relógio
const LETTER := 0.3 ## u: letra menor que isto não se lê: o prédio baixo fica sem o letreiro em pé
const GILT := Color("d8b25a")
const LINE := 68.0 ## a altura de uma letra do letreiro, em pontos da fonte

static var _pane: StandardMaterial3D
static var _dial: StandardMaterial3D
static var _serif: SystemFont


static func night(glow: float) -> void:
	for light in [_pane, _dial]:
		if light != null:
			light.emission_energy_multiplier = glow


static func _lit(color: Color, light: Color) -> StandardMaterial3D:
	var material := StandardMaterial3D.new()
	material.albedo_color = color
	material.roughness = 0.35
	material.emission_enabled = true
	material.emission = light
	material.emission_energy_multiplier = 0.0
	material.set_meta("own_paint", true)
	return material


static func _ready_lights() -> void:
	if _pane == null:
		_pane = _lit(Color("26231f"), Color("c98a3a"))
		_dial = _lit(Color("efe6cc"), Color("ffdf9a"))


static func serif() -> Font:
	if _serif == null:
		_serif = SystemFont.new()
		_serif.font_names = PackedStringArray(["Georgia", "Times New Roman", "Liberation Serif", "DejaVu Serif", "serif"])
		_serif.font_weight = 700
	return _serif


static func stone(paint: Callable, shade := 0.0) -> Material:
	var wall: Color = LOOK[0]
	return paint.call(wall.lightened(shade) if shade > 0.0 else wall.darkened(-shade))


## Os arcos do térreo num painel de fachada: um por célula. `at` = o meio do painel, no chão, na face de fora.
static func arches(root: Node3D, at: Vector3, out: Vector3, long: float, high: float, paint: Callable) -> void:
	_ready_lights()
	var count := maxi(roundi(long), 1)
	var glass := _tool()
	var frame := _tool()
	var along := Vector3.UP.cross(out)
	for i in count:
		var middle := at + along * ((float(i) + 0.5) / count - 0.5) * long
		_arch(glass, frame, Transform3D(Basis(along, Vector3.UP, out), middle + Vector3(0, Grid.units(0.3), 0)), long / count * 0.64, high - Grid.units(0.3), 0.1)
	_commit(root, glass, _pane, "GazetteGlass")
	_commit(root, frame, stone(paint, 0.16), "GazetteArch")


## Do chão à rua: o gablete da porta e o letreiro em pé, no lado oposto ao da torre.
static func portal(root: Node3D, paint: Callable, door: Vector3, out: Vector3, low: float) -> void:
	var along := Vector3.UP.cross(out)
	var carved := _tool()
	var gable := _tool()
	var turn := Transform3D(Basis(along, Vector3.UP, out), Vector3(door.x, 0, door.z))
	_prism(gable, turn * Transform3D(Basis(), Vector3(0, low * 0.98, 0)), low * 0.72, low * 0.62, 0.3)
	_commit(root, gable, stone(paint, 0.1), "GazetteGable")
	for side: float in [-1.0, 1.0]: # as duas colunas do portal, cada uma com a agulha dela
		_block(carved, turn * Transform3D(Basis(), Vector3(side * low * 0.36, low * 0.5, 0.14)), Vector3(0.16, low, 0.3))
		_needle(carved, turn * Transform3D(Basis(), Vector3(side * low * 0.36, low, 0.14)), 0.13, low * 0.42)
	_commit(root, carved, stone(paint, 0.2), "GazettePortal")


## O alto: o telhado íngreme com mansardas, a torre do relógio com a agulha, as gárgulas e o letreiro.
static func crown(root: Node3D, info: Dictionary, middle: Vector3, wide: Vector2, foot: float, height: float, out: Vector3, name: String, skin: Material, paint: Callable) -> void:
	_ready_lights()
	var story := Grid.floor_height()
	var along := Vector3.UP.cross(out)
	var small := minf(wide.x, wide.y)
	var hand := 1.0 if posmod(int(info.id), 2) == 0 else -1.0 # de que lado da porta fica a torre
	var front := (wide.x if out.x != 0.0 else wide.y) / 2.0
	var flank := (wide.y if out.x != 0.0 else wide.x) / 2.0
	var side := minf(maxf(small * TOWER, 2.0), small * 0.6)
	var body := wide * float(TIERS[-1][0])
	if minf(body.x, body.y) > 4.0: # o mesmo arredondado de `tower_front.raise`
		body = (body / 2.0).round() * 2.0
	var podium := story + roundf((height - story) / story * float(TIERS[0][1])) * story
	var slate: Material = paint.call(Color("20262b"))
	var trim := stone(paint, -0.25)
	var roof := _tool()
	_hip(roof, middle + Vector3(0, height, 0), body * 0.34, story * 2.4, 0.42) # em volta dele fica a laje onde se pisa
	_commit(root, roof, slate, "GazetteRoof")
	# a torre: sobe do primeiro andar, um palmo à frente das duas fachadas da quina
	var at := middle + out * (front - side / 2.0 + 0.14) + along * hand * (flank - side / 2.0 + 0.14)
	var shaft := MeshInstance3D.new()
	var box := BoxMesh.new()
	var neck := height + story * NECK
	box.size = Vector3(side, neck - foot, side)
	shaft.mesh = box
	shaft.material_override = skin
	shaft.position = at + Vector3(0, (neck + foot) / 2.0, 0)
	_named(root, shaft, "GazetteTower")
	var carved := _tool()
	var head := story * 1.9 # o andar do relógio
	_block(carved, Transform3D(Basis(), at + Vector3(0, neck + head / 2.0, 0)), Vector3(side * 0.94, head, side * 0.94))
	for level in [foot, height, neck, neck + head]:
		_block(carved, Transform3D(Basis(), at + Vector3(0, level, 0)), Vector3(side + 0.3, 0.24, side + 0.3))
	for x: float in [-1.0, 1.0]:
		for z: float in [-1.0, 1.0]: # o contraforte em cada quina e o pináculo dele
			var corner := at + Vector3(x, 0, z) * side * 0.5
			_block(carved, Transform3D(Basis(), corner + Vector3(0, (foot + neck + head) / 2.0, 0)), Vector3(0.34, neck + head - foot, 0.34))
			_needle(carved, Transform3D(Basis(), corner + Vector3(0, neck + head, 0)), 0.24, story * 1.3)
	_commit(root, carved, stone(paint, 0.08), "GazetteStone")
	var spire := _tool()
	_needle(spire, Transform3D(Basis(), at + Vector3(0, neck + head + 0.1, 0)), side * 0.46, story * 4.2)
	_commit(root, spire, slate, "GazetteSpire")
	var dials := _tool()
	var marks := _tool()
	for turn in 4:
		var look := Vector3(sin(turn * PI / 2.0), 0, cos(turn * PI / 2.0))
		var face := Transform3D(Basis(Vector3.UP.cross(look), Vector3.UP, look), at + Vector3(0, neck + head * 0.52, 0) + look * (side * 0.47 + 0.03))
		_disc(marks, face, side * 0.43, 0.0)
		_disc(dials, face, side * 0.38, 0.03)
		for hour in 12:
			var angle := hour * TAU / 12.0
			_block(marks, face * Transform3D(Basis(Vector3(0, 0, 1), -angle), Vector3(sin(angle), cos(angle), 0) * side * 0.32 + Vector3(0, 0, 0.045)), Vector3(0.05, side * 0.07, 0.03))
		for pointer: Array in [[-0.9, 0.22, 0.09], [0.95, 0.31, 0.06]]: # a hora e o minuto: dez para as dez
			var lean := Basis(Vector3(0, 0, 1), -float(pointer[0]))
			_block(marks, face * Transform3D(lean, lean.y * side * float(pointer[1]) * 0.45 + Vector3(0, 0, 0.06)), Vector3(float(pointer[2]), side * float(pointer[1]), 0.03))
	_commit(root, dials, _dial, "GazetteDial")
	_commit(root, marks, paint.call(Color("15171a")), "GazetteHands")
	var District := preload("res://Scenes/render/urban_district.gd")
	District.perch(root, middle, body, height, trim)
	District.perch(root, at, Vector2(side, side) * 1.05, neck - 0.2, trim)
	_sign(root, middle + out * (body.x if out.x != 0.0 else body.y) * 0.5 - along * hand * ((body.y if out.x != 0.0 else body.x) * 0.5 - 0.4), out, along, podium + 0.5, height - 0.3, name, paint)


## O letreiro em pé: uma lâmina que sai da fachada, com o nome de cima para baixo dos dois lados.
static func _sign(root: Node3D, at: Vector3, out: Vector3, along: Vector3, low: float, high: float, name: String, paint: Callable) -> void:
	var said := name.to_upper()
	var tall := minf((high - low) / maxi(said.length(), 1), 1.05)
	if tall < LETTER:
		return
	var long := tall * said.length()
	var broad := tall * 1.12
	var middle := at + out * (broad / 2.0 + 0.2) + Vector3(0, low + long / 2.0, 0)
	var blade := _tool()
	var turn := Basis(along, Vector3.UP, out)
	_block(blade, Transform3D(turn, middle), Vector3(0.22, long + 0.4, broad))
	_commit(root, blade, paint.call(Color("16191d")), "GazetteBlade")
	var rim := _tool()
	for end: float in [-1.0, 1.0]:
		_block(rim, Transform3D(turn, middle + Vector3(0, end * (long / 2.0 + 0.2), 0)), Vector3(0.3, 0.1, broad + 0.08))
		_block(rim, Transform3D(turn, middle + out * broad * 0.46 + along * end * 0.11), Vector3(0.03, long + 0.4, 0.05))
	_commit(root, rim, paint.call(GILT.darkened(0.25)), "GazetteRim")
	var tape := "\n".join(said.replace(" ", "·").split("")) # a linha só de espaço some no desenho
	for side: float in [-1.0, 1.0]: # uma letra por linha, numa peça só
		var letters := Label3D.new()
		letters.text = tape
		letters.font = serif()
		letters.font_size = 64
		letters.line_spacing = LINE - serif().get_height(64)
		letters.outline_size = 0
		letters.modulate = GILT
		letters.double_sided = false
		letters.pixel_size = tall / LINE
		letters.position = middle + along * side * 0.125
		letters.rotation.y = atan2(along.x * side, along.z * side)
		letters.visibility_range_end = 160.0
		letters.name = "SignLetters"
		root.add_child(letters, true)


# ---------------- as peças ----------------

static func _tool() -> SurfaceTool:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	return tool


static func _commit(root: Node3D, tool: SurfaceTool, material: Material, part: String) -> void:
	var node := MeshInstance3D.new()
	var mesh := tool.commit()
	var centre := mesh.get_aabb().get_center() # o nó fica no meio da peça: o corte junto do vizinho e a casca de quem escala medem dali
	var moved := SurfaceTool.new()
	moved.append_from(mesh, 0, Transform3D(Basis(), -centre))
	node.mesh = moved.commit()
	node.position = centre
	node.material_override = material
	_named(root, node, part)


static func _named(root: Node3D, node: MeshInstance3D, part: String) -> void:
	node.name = part
	node.set_meta("part", part)
	root.add_child(node, true)


## Um triângulo virado para `normal`, seja qual for a ordem dos pontos.
static func _tri(tool: SurfaceTool, a: Vector3, b: Vector3, c: Vector3, normal: Vector3) -> void:
	for point: Vector3 in ([a, b, c] if (b - a).cross(c - a).dot(normal) < 0.0 else [a, c, b]):
		tool.set_normal(normal)
		tool.add_vertex(point)


static func _quad(tool: SurfaceTool, a: Vector3, b: Vector3, c: Vector3, d: Vector3, normal: Vector3) -> void:
	_tri(tool, a, b, c, normal)
	_tri(tool, a, c, d, normal)


static func _block(tool: SurfaceTool, turn: Transform3D, size: Vector3) -> void:
	var half := size / 2.0
	for axis in 3:
		for side: float in [-1.0, 1.0]:
			var n := Vector3.ZERO
			var u := Vector3.ZERO
			var v := Vector3.ZERO
			n[axis] = side
			u[(axis + 1) % 3] = half[(axis + 1) % 3]
			v[(axis + 2) % 3] = half[(axis + 2) % 3]
			var c := n * half[axis]
			_quad(tool, turn * (c - u - v), turn * (c + u - v), turn * (c + u + v), turn * (c - u + v), (turn.basis * n).normalized())


## A agulha de oito lados; `turn` é o pé dela.
static func _needle(tool: SurfaceTool, turn: Transform3D, radius: float, tall: float) -> void:
	for i in 8:
		var a := Vector3(cos(i * TAU / 8.0), 0, sin(i * TAU / 8.0)) * radius
		var b := Vector3(cos((i + 1) * TAU / 8.0), 0, sin((i + 1) * TAU / 8.0)) * radius
		_tri(tool, turn * a, turn * b, turn * Vector3(0, tall, 0), (turn.basis * ((a + b) * tall + Vector3(0, radius * radius * 2.0, 0))).normalized())


static func _disc(tool: SurfaceTool, turn: Transform3D, radius: float, lift: float) -> void:
	for i in 28:
		_tri(tool, turn * Vector3(0, 0, lift), turn * Vector3(cos(i * TAU / 28.0) * radius, sin(i * TAU / 28.0) * radius, lift),
			turn * Vector3(cos((i + 1) * TAU / 28.0) * radius, sin((i + 1) * TAU / 28.0) * radius, lift), turn.basis.z)


## O telhado de quatro águas, cortado antes da ponta. `half` = meia planta; `keep` = quanto da planta sobra no alto.
static func _hip(tool: SurfaceTool, foot: Vector3, half: Vector2, tall: float, keep: float) -> void:
	var low: Array[Vector3] = []
	var high: Array[Vector3] = []
	for corner: Vector2 in [Vector2(-1, -1), Vector2(1, -1), Vector2(1, 1), Vector2(-1, 1)]:
		low.append(foot + Vector3(corner.x * half.x, 0, corner.y * half.y))
		high.append(foot + Vector3(corner.x * half.x * keep, tall, corner.y * half.y * keep))
	for i in 4:
		var j := (i + 1) % 4
		var away := ((low[i] + low[j]) / 2.0 - foot)
		_quad(tool, low[i], low[j], high[j], high[i], Vector3(away.x, away.length_squared() * (1.0 - keep) / tall, away.z).normalized())
	_quad(tool, high[0], high[1], high[2], high[3], Vector3.UP)


## O triângulo do gablete, com a espessura dele; `turn` é o meio da base.
static func _prism(tool: SurfaceTool, turn: Transform3D, wide: float, tall: float, deep: float) -> void:
	var a := Vector3(-wide / 2.0, 0, 0)
	var b := Vector3(wide / 2.0, 0, 0)
	var c := Vector3(0, tall, 0)
	var z := Vector3(0, 0, deep)
	_tri(tool, turn * (a + z), turn * (b + z), turn * (c + z), turn.basis.z)
	_quad(tool, turn * a, turn * (a + z), turn * (c + z), turn * c, (turn.basis * Vector3(-tall, wide / 2.0, 0)).normalized())
	_quad(tool, turn * b, turn * (b + z), turn * (c + z), turn * c, (turn.basis * Vector3(tall, wide / 2.0, 0)).normalized())
	_quad(tool, turn * a, turn * (a + z), turn * (b + z), turn * b, -turn.basis.y)


## Um arco ogival: o vidro e a moldura que sai `deep` da parede. `turn` é o meio da soleira.
static func _arch(glass: SurfaceTool, frame: SurfaceTool, turn: Transform3D, wide: float, tall: float, deep: float) -> void:
	var inner := _ogive(wide, tall)
	var outer := _ogive(wide * 1.3, tall + wide * 0.17)
	for i in inner.size() - 1:
		_tri(glass, turn * Vector3(0, tall * 0.4, 0.02), turn * (inner[i] + Vector3(0, 0, 0.02)), turn * (inner[i + 1] + Vector3(0, 0, 0.02)), turn.basis.z)
		var z := Vector3(0, 0, deep)
		_quad(frame, turn * (inner[i] + z), turn * (inner[i + 1] + z), turn * (outer[i + 1] + z), turn * (outer[i] + z), turn.basis.z)
		var run := (inner[i + 1] - inner[i]).normalized()
		var away := Vector3(run.y, -run.x, 0)
		if away.dot((inner[i] + inner[i + 1]) / 2.0 - Vector3(0, tall * 0.4, 0)) < 0.0:
			away = -away
		_quad(frame, turn * outer[i], turn * outer[i + 1], turn * (outer[i + 1] + z), turn * (outer[i] + z), turn.basis * away)
		_quad(frame, turn * inner[i], turn * inner[i + 1], turn * (inner[i + 1] + z), turn * (inner[i] + z), turn.basis * -away)
	_tri(glass, turn * Vector3(0, tall * 0.4, 0.02), turn * (inner[0] + Vector3(0, 0, 0.02)), turn * (inner[-1] + Vector3(0, 0, 0.02)), turn.basis.z)
	_block(frame, turn * Transform3D(Basis(), Vector3(0, tall * 0.43, 0.04)), Vector3(0.05, tall * 0.86, 0.06)) # o montante do meio


## Da soleira esquerda à direita, pelo alto: dois lados retos e dois arcos de círculo que se encontram em ponta.
static func _ogive(wide: float, tall: float) -> PackedVector3Array:
	var out := PackedVector3Array([Vector3(-wide / 2.0, 0, 0)])
	var spring := tall - wide * sqrt(3.0) / 2.0
	for i in 6: # o centro de cada arco é o pé do outro
		var angle := PI - (PI / 3.0) * i / 5.0
		out.append(Vector3(wide / 2.0 + cos(angle) * wide, spring + sin(angle) * wide, 0))
	for i in range(4, -1, -1):
		var angle := (PI / 3.0) * i / 5.0
		out.append(Vector3(-wide / 2.0 + cos(angle) * wide, spring + sin(angle) * wide, 0))
	out.append(Vector3(wide / 2.0, 0, 0))
	return out
