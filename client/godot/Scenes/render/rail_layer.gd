extends Node3D
## #1505: as linhas de trem do mundo (`Presentation.trains`, do bloco `Railways`): o viaduto de trilho duplo, as estações elevadas e os trens, que estão onde o relógio do mundo diz
## (`rail_clock.gd`, a mesma conta do motor). Quem viaja vai no vagão, de pé no corredor. Medidas em metros; cada linha leva as suas cores e a sua altura no dado.

const Kit := preload("res://Scenes/render/country_kit.gd")
const Clock := preload("res://Scenes/render/rail_clock.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const Grid := preload("res://Scenes/grid.gd")
const Keep := preload("res://Scenes/render/scenery_keep.gd")
const Avenue := preload("res://Scenes/render/avenue_layer.gd")

const CAR_M := 20.0
const CARS := 4
const GAP_M := 0.5
const LANE_M := 1.6 ## do meio do viaduto ao meio de cada trilho
const FLOOR_M := 0.62 ## do tabuleiro ao piso do vagão e à plataforma
const PLATFORM_M := 84.0
const PIECE_M := 192.0
const VIADUCT_SEEN := 1000.0 ## unidades: de lá para fora o trilho é um risco, e só a vista de mapa chega tão longe
const STATION_SEEN := 420.0 ## um pouco além do que a câmera da rua alcança
const LOOK_EVERY := 0.25 ## de quanto em quanto tempo (s) se procura quem embarcou
const CONCRETE := Color("b9bab4")
const DECK := Color("8d8f8c")
const STEEL := Color("7d868b")
const DARK := Color("20262b")
const SEAT := Color("2f5579")
const LINING := Color("e4e3dd")

var view ## `world_view.gd`
var rig ## `camera_rig.gd`
var lines: Array = [] ## [{raw, clock, land: PackedFloat32Array, trains: [Node3D]}]
var riders := {} ## id -> [linha, trem, lugar]
var left: Array[Callable] = [] ## o que falta montar: um pedaço por quadro, para o mundo abrir sem soluço
var _look := 0.0
static var _light: StandardMaterial3D
static var _pane: StandardMaterial3D


func _init() -> void:
	name = "Railways"
	process_priority = 50 # depois dos bonecos e da câmera: o trem, quem vai nele e a câmera de dentro andam no mesmo instante


func _exit_tree() -> void:
	if is_instance_valid(rig):
		rig.stop_riding()


## O vão livre do vagão do meio, nas medidas dele.
static func cabin() -> AABB:
	return AABB(Vector3(-1.35, FLOOR_M, -9.9) / Grid.cell_meters, Vector3(2.7, 2.75, 19.8) / Grid.cell_meters)


static func open(app, raw: Variant) -> void:
	var found: Variant = Keep.part(raw, "trains")
	var kept := Keep.same(app, "Railways", found)
	if kept != null: # a vista trocou de cidade e as linhas são as mesmas: quem viaja segue no lugar
		kept.rig = app.rig
		return
	Avenue.bare = {}
	if not found is Array or found.is_empty():
		return
	var layer: Node3D = new()
	layer.view = app.world_view
	layer.rig = app.rig
	layer.set_meta("drawn", found)
	app.world_view.add_child(layer)
	for one: Dictionary in found:
		layer._lay(one)


# --- o traçado

func _lay(raw: Dictionary) -> void:
	var line := {"raw": raw, "clock": Clock.new(raw, Grid.cell_meters), "land": PackedFloat32Array(), "trains": []}
	lines.append(line)
	Avenue.bare.merge(shade(line.clock))
	_level(line)
	var whole: float = line.clock.long()
	var at := 0.0
	while at < whole:
		left.append(_viaduct.bind(line, at, minf(at + PIECE_M, whole)))
		at += PIECE_M
	for i in raw.stops.size():
		left.append(_station.bind(line, i))
	var made := [_car(raw, true), _car(raw, false)]
	for k in int(raw.get("trains", 1)):
		var train := Node3D.new()
		add_child(train)
		for c in CARS:
			var car: Node3D = made[0 if c in [0, CARS - 1] else 1].duplicate()
			train.add_child(car)
		line.trains.append(train)
	for car: Node3D in made:
		car.free()


## As células sem árvore de calçada: a copa entraria no trilho, e na estação taparia a vista de quem espera e de quem chega.
static func shade(clock: Clock) -> Dictionary:
	var out := {}
	var at := 0.0
	while at < clock.long():
		var spot: Vector2 = clock.at(at)[0]
		var near := INF
		for mark in clock.marks:
			near = minf(near, absf(mark - at))
		var side := 12 if near < PLATFORM_M / 2.0 + 15.0 else 5
		for y in range(floori(spot.y) - side, floori(spot.y) + side + 1):
			for x in range(floori(spot.x) - side, floori(spot.x) + side + 1):
				out[Vector2i(x, y)] = true
		at += Grid.cell_meters * (1.0 if side > 5 else 4.0)
	return out


## O chão embaixo do trilho a cada 12 m, alisado: o viaduto não copia cada morrinho.
func _level(line: Dictionary) -> void:
	var raw := PackedFloat32Array()
	for i in int(line.clock.long() / 12.0) + 2:
		var spot: Vector2 = line.clock.at(i * 12.0)[0]
		raw.append(Grid.land_at(spot.x, spot.y) * Grid.cell_meters)
	for i in raw.size():
		var sum := 0.0
		var high := -INF
		for k in range(-6, 7):
			var one := raw[clampi(i + k, 0, raw.size() - 1)]
			sum += one
			high = maxf(high, one)
		line.land.append(maxf(sum / 13.0, high - 1.5))


## O tabuleiro a tantos metros do começo (m).
func deck(line: Dictionary, metres: float) -> float:
	var k := clampf(metres / 12.0, 0.0, line.land.size() - 1.001)
	return lerpf(line.land[int(k)], line.land[int(k) + 1], k - floorf(k)) + float(line.raw.heightM)


## Quanto o trilho de cada sentido se afasta do meio: nas pontas os dois se juntam num só.
static func lane(clock: Clock, metres: float) -> float:
	return LANE_M * smoothstep(50.0, 170.0, minf(metres - clock.marks[0], clock.marks[-1] - metres))


## Uma régua no trilho: x para a esquerda de quem vai para a frente, z para a frente, y = 0 no tabuleiro.
func _rule(line: Dictionary, metres: float) -> Transform3D:
	var on: Array = line.clock.at(metres)
	var ahead := Vector3(on[1].x, 0, on[1].y)
	return Transform3D(Basis(Vector3.UP.cross(ahead), Vector3.UP, ahead), Vector3(on[0].x * Grid.cell_meters, deck(line, metres), on[0].y * Grid.cell_meters))


func _kit(origin: Vector3) -> Kit:
	var kit := Kit.new()
	kit.high = INF
	kit.base = Transform3D(Basis.from_scale(Vector3.ONE / Grid.cell_meters), -origin / Grid.cell_meters)
	return kit


func _put(kit: Kit, origin: Vector3, seen := 0.0) -> Node3D:
	var node := Node3D.new()
	node.position = origin / Grid.cell_meters
	kit.build(node, _glass())
	if seen > 0.0:
		for part in node.get_children():
			if part is GeometryInstance3D:
				part.visibility_range_end = seen
	add_child(node)
	return node


static func _glass() -> StandardMaterial3D:
	if _pane == null:
		_pane = StandardMaterial3D.new()
		_pane.albedo_color = Color(0.16, 0.22, 0.27, 0.42)
		_pane.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		_pane.roughness = 0.08
		_pane.metallic = 0.35
		_pane.cull_mode = BaseMaterial3D.CULL_DISABLED
	return _pane


static func _glow() -> StandardMaterial3D:
	if _light == null:
		_light = StandardMaterial3D.new()
		_light.albedo_color = Color("fff6df")
		_light.emission_enabled = true
		_light.emission = Color("fff1cf")
		_light.emission_energy_multiplier = 1.6
	return _light


func _viaduct(line: Dictionary, from: float, to: float) -> void:
	var origin := _rule(line, from).origin
	var kit := _kit(origin)
	var steps := maxi(1, ceili((to - from) / 8.0))
	var was := _rule(line, from)
	var lane_was := lane(line.clock, from)
	for i in range(1, steps + 1):
		var metres := lerpf(from, to, float(i) / steps)
		var now := _rule(line, metres)
		var apart := lane(line.clock, metres)
		var half := 1.7 + lane_was
		var half_now := 1.7 + apart
		# o corte do tabuleiro: laje larga em cima, viga-caixão estreita embaixo, mureta dos dois lados
		var a := [Vector3(-half, 0.55, 0), Vector3(-half, -0.25, 0), Vector3(-1.1, -0.55, 0), Vector3(-0.9, -1.7, 0), Vector3(0.9, -1.7, 0), Vector3(1.1, -0.55, 0), Vector3(half, -0.25, 0), Vector3(half, 0.55, 0),
			Vector3(half - 0.16, 0.55, 0), Vector3(half - 0.16, 0, 0), Vector3(-half + 0.16, 0, 0), Vector3(-half + 0.16, 0.55, 0)]
		var b := [Vector3(-half_now, 0.55, 0), Vector3(-half_now, -0.25, 0), a[2], a[3], a[4], a[5], Vector3(half_now, -0.25, 0), Vector3(half_now, 0.55, 0),
			Vector3(half_now - 0.16, 0.55, 0), Vector3(half_now - 0.16, 0, 0), Vector3(-half_now + 0.16, 0, 0), Vector3(-half_now + 0.16, 0.55, 0)]
		for e in a.size():
			var f := (e + 1) % a.size()
			var edge: Vector3 = a[f] - a[e]
			_strip(kit, was, now, a[e], a[f], b[e], b[f], Vector3(edge.y, -edge.x, 0), DECK if e == 9 else CONCRETE, Detail.GRAVEL if e == 9 else Detail.STONE)
		for side: float in [-1.0, 1.0]:
			if side > 0.0 and apart < 0.05 and lane_was < 0.05:
				continue
			for rail: float in [-0.72, 0.72]:
				var x := side * lane_was + rail
				var y := side * apart + rail
				for e in 3: # o lado de lá, o topo e o lado de cá do trilho
					var p: Vector3 = [Vector3(-0.05, 0, 0), Vector3(-0.05, 0.17, 0), Vector3(0.05, 0.17, 0), Vector3(0.05, 0, 0)][e]
					var q: Vector3 = [Vector3(-0.05, 0.17, 0), Vector3(0.05, 0.17, 0), Vector3(0.05, 0, 0)][e]
					_strip(kit, was, now, p + Vector3(x, 0, 0), q + Vector3(x, 0, 0), p + Vector3(y, 0, 0), q + Vector3(y, 0, 0), [Vector3.LEFT, Vector3.UP, Vector3.RIGHT][e], STEEL, Detail.METAL)
		was = now
		lane_was = apart
	for pillar: Array in line.raw.get("pillars", []):
		if pillar[0] >= from and pillar[0] < to:
			_pillar(kit, line, pillar[0], pillar[1] > 0.0)
	_put(kit, origin, VIADUCT_SEEN)


func _strip(kit: Kit, was: Transform3D, now: Transform3D, a: Vector3, b: Vector3, c: Vector3, d: Vector3, out: Vector3, color: Color, kind: int) -> void:
	kit.quad(was * a, was * b, now * d, now * c, was.basis * out, color, kind)


func _pillar(kit: Kit, line: Dictionary, metres: float, gate: bool) -> void:
	kit.here = _rule(line, metres)
	var foot: float = _foot(line, metres) - 0.4
	if not gate:
		kit.tube(0.85, 0.7, -1.7 - foot, Vector3(0, (foot - 1.7) / 2.0, 0), CONCRETE, Detail.STONE, 12)
		kit.box(Vector3(3.0, 0.5, 1.8), Vector3(0, -1.75, 0), CONCRETE, Detail.STONE)
		return
	kit.box(Vector3(8.8, 1.0, 1.3), Vector3(0, -2.1, 0), CONCRETE, Detail.STONE)
	for side: float in [-1.0, 1.0]:
		kit.box(Vector3(0.8, -2.6 - foot, 1.0), Vector3(side * 3.9, (foot - 2.6) / 2.0, 0), CONCRETE, Detail.STONE)


## O chão embaixo do trilho, visto do tabuleiro (m, negativo); dentro do rio, o fundo.
func _foot(line: Dictionary, metres: float) -> float:
	var spot: Vector2 = line.clock.at(metres)[0]
	return minf(Grid.land_at(spot.x, spot.y), Grid.bed_at(spot.x, spot.y)) * Grid.cell_meters - deck(line, metres)


# --- as estações

func _station(line: Dictionary, index: int) -> void:
	var stop: Dictionary = line.raw.stops[index]
	var metres: float = line.clock.marks[index]
	var rule := _rule(line, metres)
	var kit := _kit(rule.origin)
	kit.here = rule
	var inner := lane(line.clock, metres) + 1.62
	var outer := float(stop.get("edgeM", 6.4))
	var at := Vector3((stop.at[0] + 0.5) * Grid.cell_meters, rule.origin.y, (stop.at[1] + 0.5) * Grid.cell_meters)
	var near := 1.0 if (rule.affine_inverse() * at).x >= 0.0 else -1.0 # o lado da rua em que se embarca
	var foot := _foot(line, metres)
	var tint := Color(String(line.raw.colors[1]))
	var wide := outer - inner
	var half := PLATFORM_M / 2.0
	for side: float in [-1.0, 1.0]:
		var mid := side * (inner + outer) / 2.0
		var well := minf(1.7, wide - 1.0) # o vão da escada, encostado na mureta
		var run := (FLOOR_M - foot) / 0.62
		if side == near:
			var start := 8.0
			kit.box(Vector3(wide, 0.5, start + half), Vector3(mid, FLOOR_M - 0.25, (start - half) / 2.0), CONCRETE, Detail.STONE)
			kit.box(Vector3(wide, 0.5, half - start - run), Vector3(mid, FLOOR_M - 0.25, (half + start + run) / 2.0), CONCRETE, Detail.STONE)
			kit.box(Vector3(wide - well, 0.5, run), Vector3(side * (inner + (wide - well) / 2.0), FLOOR_M - 0.25, start + run / 2.0), CONCRETE, Detail.STONE)
			_steps(kit, side * (outer - well / 2.0), start, run, foot, well)
			for rail: float in [0.5, 1.0]:
				kit.bar(Vector3(side * (outer - well), FLOOR_M + rail, start), Vector3(side * (outer - well), FLOOR_M + rail, start + run), 0.05, STEEL, Detail.METAL)
		else:
			kit.box(Vector3(wide, 0.5, PLATFORM_M), Vector3(mid, FLOOR_M - 0.25, 0), CONCRETE, Detail.STONE)
		kit.box(Vector3(0.45, 0.02, PLATFORM_M), Vector3(side * (inner + 0.45), FLOOR_M + 0.011, 0), Color("e8c12e")) # a faixa de segurança
		kit.glass.append([kit.base * kit.here * Transform3D(Basis.IDENTITY, Vector3(side * (outer - 0.05), FLOOR_M + 0.65, 0)), Vector3(0.05, 1.1, PLATFORM_M)])
		kit.box(Vector3(0.1, 0.08, PLATFORM_M), Vector3(side * (outer - 0.05), FLOOR_M + 1.22, 0), STEEL, Detail.METAL)
		for i in 9:
			var z := -36.0 + i * 9.0
			kit.box(Vector3(0.22, 3.9, 0.22), Vector3(side * (outer - 0.35), FLOOR_M + 1.95, z), Color("e9ecec"), Detail.METAL)
			kit.bar(Vector3(side * (outer - 0.35), FLOOR_M + 3.0, z), Vector3(side * (inner + 0.6), FLOOR_M + 4.15, z), 0.14, Color("e9ecec"), Detail.METAL)
			if i % 2 == 0 and (side != near or z < 4.0):
				kit.box(Vector3(0.5, 0.08, 2.2), Vector3(side * (outer - 0.95), FLOOR_M + 0.46, z + 3.0), Color("8a6a48"), Detail.BOARDS)
				for e: float in [-0.9, 0.9]:
					kit.box(Vector3(0.42, 0.42, 0.08), Vector3(side * (outer - 0.95), FLOOR_M + 0.21, z + 3.0 + e), STEEL, Detail.METAL)
		# a cobertura: uma asa que sobe para o trilho
		kit.quad(Vector3(side * outer, FLOOR_M + 3.7, -half + 3), Vector3(side * outer, FLOOR_M + 3.7, half - 3), Vector3(side * inner, FLOOR_M + 4.5, half - 3), Vector3(side * inner, FLOOR_M + 4.5, -half + 3), Vector3.UP, Color("eef1f0"), Detail.METAL)
		kit.quad(Vector3(side * outer, FLOOR_M + 3.6, -half + 3), Vector3(side * outer, FLOOR_M + 3.6, half - 3), Vector3(side * inner, FLOOR_M + 4.4, half - 3), Vector3(side * inner, FLOOR_M + 4.4, -half + 3), Vector3.DOWN, LINING)
		kit.box(Vector3(0.12, 0.34, PLATFORM_M - 6.0), Vector3(side * inner, FLOOR_M + 4.42, 0), tint, Detail.METAL)
		for z: float in [-22.0, 0.0, 22.0]:
			for face: float in [0.0, PI]: # o nome, para quem chega dos dois lados
				kit.here = rule * Transform3D(Basis(Vector3.UP, face), Vector3(mid, FLOOR_M + 3.0, z))
				if face == 0.0:
					kit.box(Vector3(wide - 0.5, 0.5, 0.12), Vector3.ZERO, DARK, Detail.METAL)
				kit.sign_text(String(stop.name), wide - 0.7, 0.34, Vector3(0, 0, 0.07))
			kit.here = rule
		if outer > 5.5: # a torre do elevador; na avenida, a pista chega a 6 m do trilho, e a torre fica encostada na beira de fora
			var lift := side * (outer - 1.05) if outer > 7.0 else mid
			kit.glass.append([kit.base * kit.here * Transform3D(Basis.IDENTITY, Vector3(lift, (foot + FLOOR_M + 2.8) / 2.0, -14.0)), Vector3(1.9, FLOOR_M + 2.8 - foot, 1.9)])
			for c in 4:
				kit.box(Vector3(0.14, FLOOR_M + 2.8 - foot, 0.14), Vector3(lift + (0.95 if c % 2 == 0 else -0.95), (foot + FLOOR_M + 2.8) / 2.0, -14.0 + (0.95 if c < 2 else -0.95)), tint, Detail.METAL)
		for z: float in [-34.0, -12.0, 12.0, 34.0]:
			kit.bar(Vector3(side * 3.9, -2.4, z), Vector3(side * (outer - 0.6), FLOOR_M - 0.5, z), 0.3, CONCRETE, Detail.STONE)
	# o letreiro da fachada, virado para a rua
	kit.here = rule * Transform3D(Basis(Vector3.UP, near * PI / 2.0), Vector3(near * (outer + 0.02), FLOOR_M - 0.2, -2.0))
	kit.box(Vector3(11.0, 1.5, 0.16), Vector3(0, -0.5, 0), tint, Detail.METAL)
	kit.sign_text("%s · %s" % [String(line.raw.name), String(stop.name)], 10.4, 0.95, Vector3(0, -0.5, 0.1))
	_put(kit, rule.origin, STATION_SEEN)


## A escada da calçada à plataforma, com um patamar no meio.
func _steps(kit: Kit, x: float, start: float, run: float, foot: float, wide: float) -> void:
	var tall := FLOOR_M - foot
	var count := ceili(tall / 0.19)
	for i in count:
		var k := (i + 0.5) / count
		kit.box(Vector3(wide - 0.15, 0.2, run / count + 0.05), Vector3(x, foot + tall * (i + 1) / count - 0.1, start + run * (1.0 - k)), CONCRETE, Detail.STONE)
	for side: float in [-1.0, 1.0]:
		var s := x + side * (wide / 2.0 - 0.08)
		kit.bar(Vector3(s, foot - 0.1, start + run), Vector3(s, FLOOR_M - 0.1, start), 0.22, CONCRETE, Detail.STONE)
		kit.bar(Vector3(s, foot + 1.0, start + run), Vector3(s, FLOOR_M + 1.0, start), 0.06, STEEL, Detail.METAL)


# --- o trem

## Um vagão com o meio em z = 0 e o piso em `FLOOR_M`; `head` = com a cabine na frente (+z).
func _car(raw: Dictionary, head: bool) -> Node3D:
	var kit := _kit(Vector3.ZERO)
	var paint := Color(String(raw.colors[0]))
	var tint := Color(String(raw.colors[1]))
	var back := -CAR_M / 2.0
	var front := CAR_M / 2.0 - (8.0 if head else 0.0)
	var long := front - back
	var mid := (front + back) / 2.0
	kit.plot()
	kit.box(Vector3(2.7, 0.14, long), Vector3(0, FLOOR_M - 0.07, mid), Color("6f7478"), Detail.PLAIN)
	kit.box(Vector3(2.3, 0.3, long - 0.6), Vector3(0, FLOOR_M - 0.28, mid), DARK, Detail.METAL)
	for z: float in [back + 3.0, front - 3.0]:
		for side: float in [-0.72, 0.72]:
			for w: float in [-1.1, 1.1]:
				kit.tube(0.42, 0.42, 0.14, Vector3(side, 0.52, z + w), Color("4a4f53"), Detail.METAL, 14, Vector3(0, 0, 90))
	var doors: Array = [back + 1.7] if head else [back + 1.7, front - 1.7]
	for side: float in [-1.0, 1.0]:
		var x := side * 1.42
		kit.box(Vector3(0.08, 0.78, long), Vector3(x, FLOOR_M + 0.33, mid), paint, Detail.METAL)
		kit.box(Vector3(0.09, 0.16, long), Vector3(x + side * 0.005, FLOOR_M + 0.24, mid), tint, Detail.METAL)
		kit.box(Vector3(0.08, 0.5, long), Vector3(x, FLOOR_M + 1.97, mid), paint, Detail.METAL)
		kit.box(Vector3(0.05, 0.9, long), Vector3(x - side * 0.05, FLOOR_M + 0.38, mid), LINING)
		kit.glass.append([kit.base * Transform3D(Basis.IDENTITY, Vector3(x, FLOOR_M + 1.22, mid)), Vector3(0.03, 1.0, long)])
		var posts := maxi(2, roundi(long / 2.2))
		for i in posts + 1:
			kit.box(Vector3(0.09, 1.0, 0.24), Vector3(x, FLOOR_M + 1.22, lerpf(back + 0.12, front - 0.12, float(i) / posts)), DARK, Detail.METAL)
		for z: float in doors:
			kit.box(Vector3(0.1, 2.05, 1.2), Vector3(x + side * 0.01, FLOOR_M + 1.05, z), tint, Detail.METAL)
			kit.box(Vector3(0.11, 0.8, 0.5), Vector3(x + side * 0.015, FLOOR_M + 1.35, z), DARK, Detail.METAL)
		# a curva do teto, por fora e por dentro
		for k in 3:
			var a := [Vector3(1.46, 2.2, 0), Vector3(1.3, 2.62, 0), Vector3(0.8, 2.86, 0), Vector3(0, 2.94, 0)][k] as Vector3
			var b := [Vector3(1.3, 2.62, 0), Vector3(0.8, 2.86, 0), Vector3(0, 2.94, 0)][k] as Vector3
			for inside in 2:
				var p := Vector3(side * (a.x - inside * 0.07), FLOOR_M + a.y - inside * 0.09, 0)
				var q := Vector3(side * (maxf(b.x - inside * 0.07, 0.0)), FLOOR_M + b.y - inside * 0.09, 0)
				var out := Vector3(side * (a.y - b.y) * -1.0, a.x - b.x, 0) * (1.0 if inside == 0 else -1.0)
				kit.quad(p + Vector3(0, 0, back), q + Vector3(0, 0, back), q + Vector3(0, 0, front), p + Vector3(0, 0, front), out, paint if inside == 0 else LINING, Detail.METAL if inside == 0 else 0)
		for i in int((long - 5.6) / 1.05):
			_seat(kit, side * 0.92, back + 3.0 + i * 1.05)
		kit.bar(Vector3(side * 0.42, FLOOR_M + 2.05, back + 1.0), Vector3(side * 0.42, FLOOR_M + 2.05, front - 1.0), 0.035, STEEL, Detail.METAL)
	for end: float in [back + 0.05] + ([front - 0.05] if not head else []):
		for side: float in [-1.0, 1.0]:
			kit.box(Vector3(0.95, 2.6, 0.08), Vector3(side * 0.95, FLOOR_M + 1.3, end), LINING)
		kit.box(Vector3(1.0, 0.6, 0.08), Vector3(0, FLOOR_M + 2.4, end), LINING)
	if head:
		kit.box(Vector3(2.75, 2.75, 0.1), Vector3(0, FLOOR_M + 1.4, front), LINING)
		_nose(kit, front, paint, tint)
	var car := Node3D.new()
	kit.build(car, _glass())
	for side: float in [-0.7, 0.7]:
		_lit(car, Vector3(0.14, 0.03, long - 1.2), Vector3(side, FLOOR_M + 2.7, mid))
		if head:
			_lit(car, Vector3(0.5, 0.12, 0.3), Vector3(side * 1.05, FLOOR_M + 0.42, CAR_M / 2.0 - 2.55))
	return car


func _seat(kit: Kit, x: float, z: float) -> void:
	kit.box(Vector3(0.9, 0.12, 0.46), Vector3(x, FLOOR_M + 0.42, z), SEAT, Detail.FABRIC)
	kit.box(Vector3(0.9, 0.72, 0.12), Vector3(x, FLOOR_M + 0.78, z - 0.27), SEAT, Detail.FABRIC, Vector3(-9, 0, 0))
	kit.box(Vector3(0.84, 0.16, 0.1), Vector3(x, FLOOR_M + 1.15, z - 0.33), LINING, Detail.FABRIC)
	kit.box(Vector3(0.5, 0.36, 0.3), Vector3(x, FLOOR_M + 0.18, z), DARK, Detail.METAL)


## O bico: anéis da mesma boca do vagão, cada vez menores e mais baixos; o para-brisa é a faixa escura de cima.
func _nose(kit: Kit, from: float, paint: Color, tint: Color) -> void:
	var mouth := [Vector2(-1.46, 0.0), Vector2(-1.46, 0.5), Vector2(-1.46, 1.2), Vector2(-1.46, 2.2), Vector2(-1.3, 2.62), Vector2(-0.8, 2.86), Vector2(0, 2.94), Vector2(0.8, 2.86), Vector2(1.3, 2.62), Vector2(1.46, 2.2),
		Vector2(1.46, 1.2), Vector2(1.46, 0.5), Vector2(1.46, 0.0)]
	var rings := 12
	var last: Array = []
	for r in rings + 1:
		var k := float(r) / rings
		var side := sqrt(maxf(1.0 - pow(k, 2.6), 0.0)) * 0.94 + 0.06
		var tall := lerpf(1.0, 0.16, smoothstep(0.0, 1.0, pow(k, 0.85)))
		var ring: Array = mouth.map(func(p: Vector2) -> Vector3: return Vector3(p.x * side, FLOOR_M - 0.1 + 0.12 * k + p.y * tall, from + 8.0 * k))
		if r > 0:
			for i in mouth.size() - 1:
				var color := paint
				if i in [4, 5, 6, 7] and r in [3, 4, 5, 6]:
					color = DARK
				elif i in [0, 11]:
					color = tint
				var middle: Vector3 = (ring[i] + ring[i + 1]) / 2.0
				kit.quad(last[i], last[i + 1], ring[i + 1], ring[i], middle - Vector3(0, FLOOR_M + 0.8 * tall, from + 8.0 * k - 1.5), color, Detail.METAL)
		last = ring
	var tip := Vector3(0, FLOOR_M + 0.2, from + 8.02)
	for i in mouth.size() - 1:
		kit.tri(last[i], last[i + 1], tip, Vector3(0, 0, 1), tint, Detail.METAL)


func _lit(car: Node3D, size: Vector3, at: Vector3) -> void:
	var node := MeshInstance3D.new()
	var mesh := BoxMesh.new()
	mesh.size = size / Grid.cell_meters
	node.mesh = mesh
	node.material_override = _glow()
	node.position = at / Grid.cell_meters
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.visibility_range_end = 260.0
	car.add_child(node)


# --- a cada quadro

func _process(delta: float) -> void:
	if not left.is_empty():
		(left.pop_front() as Callable).call()
	if view == null or view.npcs == null:
		return
	var now: float = view.npcs.clock.tick * 3600000.0
	for line in lines:
		for k in line.trains.size():
			move(line, k, now)
	_look -= delta
	if _look <= 0.0:
		_look = LOOK_EVERY
		_board()
	elif rig != null and is_instance_valid(rig.following) and "npc_id" in rig.following: # quem joga senta no mesmo quadro em que embarca
		_sit(int(rig.following.npc_id))
	_ride(now, delta)


## Põe o trem `k` onde ele está a esta hora: cada vagão no seu ponto do trilho, virado para onde o trilho vai.
func move(line: Dictionary, k: int, now: float) -> void:
	var on: Dictionary = line.clock.where(k, now)
	for c in CARS:
		var off := ((CARS - 1) / 2.0 - c) * (CAR_M + GAP_M)
		var metres: float = on.metres + off
		var rule := _rule(line, metres)
		var apart := lane(line.clock, clampf(metres, line.clock.marks[0], line.clock.marks[-1])) * (-1.0 if on.forward else 1.0)
		var turn := Basis(Vector3.UP, PI) if c == CARS - 1 else Basis.IDENTITY # a cabine de trás olha para trás
		(line.trains[k].get_child(c) as Node3D).transform = Transform3D(rule.basis * turn, rule * Vector3(apart, 0, 0) / Grid.cell_meters)


func _aboard(id: Variant) -> bool:
	var body = view.npcs.nodes.get(id)
	if riders.has(id) and is_instance_valid(body) and body.has_meta("orphan"):
		return true # o corpo de quem joga atravessa a troca de vista sem a ficha: segue no lugar até o retrato novo dizer onde ele está
	return is_instance_valid(body) and view.store.npcs.get(id, {}).get("power", {}).get("air", {}).get("kind", "") == "rail"


## Esta pessoa já tem lugar num vagão desenhado? Enquanto não tem, quem a move é a posição do motor.
static func carries(world, id: int) -> bool:
	var layer = world.get_node_or_null("Railways")
	return layer != null and layer.riders.has(id) and layer._aboard(id)


func _board() -> void:
	for id in view.npcs.nodes:
		_sit(id)


func _sit(id: Variant) -> void:
	if riders.has(id) or not view.npcs.nodes.has(id) or not _aboard(id):
		return
	var found: Variant = _nearest(view.npcs.nodes[id].position, riders.size())
	if found != null:
		riders[id] = found


func _ride(now: float, delta: float) -> void:
	var mine: Variant = null
	for id in riders.keys():
		if not _aboard(id):
			riders.erase(id)
			if is_instance_valid(view.npcs.nodes.get(id)) and view.npcs.nodes[id].has_meta("aboard"):
				view.npcs.nodes[id].remove_meta("aboard")
			continue
		var line: Dictionary = lines[riders[id][0]]
		var car := line.trains[riders[id][1]].get_child(1) as Node3D
		var place := Vector3(0, FLOOR_M, -6.0 + (riders[id][2] % 11) * 1.1)
		var body: Node3D = view.npcs.nodes[id]
		if not body.has_meta("aboard"):
			body.set_meta("aboard", true) # a câmera o segue no lugar dele no vagão, longe do meio do trilho (`app.gd`)
		body.position = car.transform * ((place - Vector3(0, float(line.raw.heightM) if body.get("power") != null else 0.0, 0)) / Grid.cell_meters) # a altura do trilho quem põe é o corpo no ar, se já há um
		if rig != null and rig.following == body:
			mine = id
			var ahead: Vector3 = car.transform.basis.z * (1.0 if line.clock.where(riders[id][1], now).forward else -1.0)
			rig.ride(car.transform * (place / Grid.cell_meters), car.transform, cabin(), atan2(-ahead.x, -ahead.z), delta)
	if mine == null and rig != null:
		rig.stop_riding()


func _nearest(at: Vector3, seat: int) -> Variant:
	var best := 400.0
	var out: Variant = null
	for i in lines.size():
		for k in lines[i].trains.size():
			var far: float = (lines[i].trains[k].get_child(1) as Node3D).position.distance_to(at)
			if far < best:
				best = far
				out = [i, k, seat]
	return out
