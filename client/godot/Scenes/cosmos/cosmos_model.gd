extends RefCounted
## #689: onde cada coisa do cosmos está agora, em metros e em precisão dupla, com a estrela do sistema em foco na origem e os eixos da
## eclíptica (Y = polo). As posições saem da mesma conta de Kepler do motor; nada chega por mensagem a cada quadro.
## As órbitas são desenhadas COMPRIMIDAS na escala do sistema (r^0,45): na proporção real, os planetas de dentro seriam um ponto só.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Names := preload("res://Scenes/cosmos/cosmos_names.gd")
const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")

const SQUEEZE := 0.45
const DEFAULT_SITE := Vector2(0.70, 0.0) ## latitude do mapa quando o servidor não diz (a longitude sai da rotação: `find_site`)
const BUBBLE := 2.2e21 ## raio da bolha de um universo (m): cabe a galáxia com folga
const GALAXY_TILT := 1.05 ## a eclíptica é inclinada em relação ao disco da galáxia
const SETTLE_S := 1.2 ## o conjunto de universos que chega ou muda com a vista aberta se arruma neste tempo
const HOLE_VIEW := 9.0 ## o disco do buraco negro vai longe do horizonte: o enquadramento conta com ele

var data
var scale := Scale.new()
var universe_id := ""
var system_id := ""
var body_id := ""
var system := {}
var a_ref := M.AU
var home_offset := PackedFloat64Array([0.0, 0.0, 0.0]) ## da casa à estrela em foco (m)
var positions := {} ## corpo -> PackedFloat64Array (m, da estrela)
var bases := {} ## corpo -> Basis (eixos do corpo na eclíptica)
var spins := {} ## corpo -> giro (rad) em volta do próprio eixo
var universe_at := {} ## universo -> PackedFloat64Array (m, do centro do conjunto)
var spread := BUBBLE * 1.4
var world_name := "Mundo" ## o nome do mundo salvo
var mix := 1.0 ## 0..1: do arranjo de antes ao de agora
var _was := {} ## {at, spread} de antes
var _will := {} ## e o de agora
var map_height := 300.0
var _site := DEFAULT_SITE
var galaxy_basis := tilted()


static func tilted() -> Basis:
	return Basis(Vector3(1.0, 0.0, 0.35).normalized(), GALAXY_TILT)


func _init(p_data) -> void:
	data = p_data


func at_home() -> bool:
	return universe_id == data.universe.id


## Está no planeta do mapa (é dali que se desce até a casa)?
func on_home_body() -> bool:
	return at_home() and system_id == data.universe.system and body_id == data.universe.body


func site() -> Vector2:
	return Vector2(data.universe.lat, data.universe.lon) if data.universe.has_site else _site


## Sem lugar na rota, a longitude do mapa ainda sai do motor: é a do meridiano que está na hora do relógio do mundo.
func find_site(t_ms: float, hour: float) -> void:
	var home := body(data.universe.body)
	var axis := M.axis_basis(home, t_ms)
	var at := M.orbit_position(home, t_ms)
	var sun := axis.inverse() * -M.to3(M.mul(at, 1.0 / maxf(M.length(at), 1.0)))
	_site = Vector2(DEFAULT_SITE.x, wrapf(atan2(-sun.z, sun.x) - home.rotation0 - M.turn(t_ms, home.rotation_ms) + (hour - 12.0) / 24.0 * TAU, -PI, PI))


## Troca o que está em foco. Sem o sistema lido, falso (quem chama espera).
func anchor(p_universe: String, p_system: String, p_body: String) -> bool:
	if p_universe == data.universe.id and not data.systems.has(p_system):
		return false
	universe_id = p_universe
	if at_home():
		system_id = p_system
		system = data.systems[p_system]
		body_id = p_body if system.bodies.has(p_body) else system.star
		home_offset = system_offset(system_id)
	a_ref = _reference()
	if universe_at.is_empty():
		_layout_universes()
	_set_scale()
	return true


func _set_scale() -> void:
	scale.setup(map_height, view_radius(body_id), _moon_reach(body_id), squeeze(system_reach(), 1.0), data.universe.galaxy.radius, spread)


## A lista de universos chegou ou mudou com a vista aberta: o arranjo novo entra aos poucos, então nem a altura nem as bolhas pulam.
func relayout() -> void:
	_was = {"at": universe_at.duplicate(), "spread": spread}
	_layout_universes()
	if universe_at == _was.at and spread == _was.spread:
		return
	_will = {"at": universe_at.duplicate(), "spread": spread}
	mix = 0.0
	_blend()


func settle(delta: float) -> void:
	if mix < 1.0:
		mix = minf(1.0, mix + delta / SETTLE_S)
		_blend()


func _blend() -> void:
	var k := smoothstep(0.0, 1.0, mix)
	spread = lerpf(_was.spread, _will.spread, k)
	for id in _will.at:
		universe_at[id] = M.add(M.mul(_was.at.get(id, _will.at[id]), 1.0 - k), _will.at[id], k) if k < 1.0 else _will.at[id]
	_set_scale()


## Da casa à estrela `id` (m), pelas posições do servidor.
func system_offset(id: String) -> PackedFloat64Array:
	return data.neighbour(id).get("pos", PackedFloat64Array([0.0, 0.0, 0.0]))


func body(id: String) -> Dictionary:
	return system.bodies[id]


func body_name(id: String) -> String:
	return Names.body(body(id), system, data.universe, world_name)


## Distância de referência: o corpo em foco não sai do lugar quando as órbitas se comprimem.
func _reference() -> float:
	var id := body_id
	while id != "" and system.bodies[id].parent != "" and system.bodies[id].parent != system.star:
		id = system.bodies[id].parent
	if id != "" and not system.bodies[id].is_star and system.bodies[id].a > 0.0:
		return system.bodies[id].a
	return maxf(system_reach() * 0.05, 1.0)


## Até onde o sistema vai (m): cinturões e planetas, sem os cometas (que fogem longe).
func system_reach() -> float:
	var reach := 0.0
	for id in system.order:
		var b: Dictionary = system.bodies[id]
		if b.parent == system.star and b.kind != "comet":
			reach = maxf(reach, b.a * (1.0 + b.e))
	for belt in system.belts:
		reach = maxf(reach, belt.outer)
	return maxf(reach, float(system.bodies[system.star].radius) * 60.0)


func _moon_reach(id: String) -> float:
	var reach := 0.0
	for other in system.order:
		if system.bodies[other].parent == id and id != system.star:
			reach = maxf(reach, system.bodies[other].a * (1.0 + system.bodies[other].e))
	return reach


## Raio do que se vê: anéis e disco contam no enquadramento.
func view_radius(id: String) -> float:
	var b := body(id)
	if b.kind == "blackHole":
		return b.radius * HOLE_VIEW
	if b.kind == "neutron":
		return b.radius * 3.0
	if not b.rings.is_empty():
		return b.radius * lerpf(1.0, b.rings.outer / b.radius, 0.62 * b.rings.opacity)
	return b.radius


## Distância desenhada de quem está a `r` metros da estrela, com a compressão `k` (0 = real, 1 = escala do sistema).
func squeeze(r: float, k: float) -> float:
	return a_ref * pow(r / a_ref, lerpf(1.0, SQUEEZE, k)) if r > 0.0 else 0.0


## #1376: a altura `h` da vista em metros de verdade, sem a compressão das órbitas. Ela muda de tamanho com o corpo em foco; esta não: trocar de
## um planeta a outro na escala do sistema não muda o que se vê nem o número na tela.
func real_height(h: float, u: float) -> float:
	var k := squeeze_at(u) if at_home() else 0.0
	if k <= 0.0 or u >= Scale.STARS:
		return h
	k *= 1.0 - smoothstep(Scale.SYSTEM + 0.05, Scale.STARS - 0.05, u) # daí para cima mandam as distâncias entre estrelas
	return a_ref * pow(h / a_ref, 1.0 / lerpf(1.0, SQUEEZE, k))


static func squeeze_at(u: float) -> float:
	return smoothstep(1.2, Scale.SYSTEM, u)


## Tudo no instante `t_ms`, com o mapa na hora `hour` (0..24): o sol do planeta e o do mapa são o mesmo.
func compute(t_ms: float, hour: float, u: float) -> void:
	var k := squeeze_at(u)
	for id in system.order:
		var b: Dictionary = system.bodies[id]
		if id == system.star or b.a <= 0.0:
			positions[id] = PackedFloat64Array([0.0, 0.0, 0.0])
		elif b.parent == system.star:
			var p := M.orbit_position(b, t_ms)
			var r := M.length(p)
			positions[id] = M.mul(p, squeeze(r, k) / r)
	for id in system.order:
		var b: Dictionary = system.bodies[id]
		if id != system.star and b.parent != system.star and b.a > 0.0:
			positions[id] = M.add(positions.get(b.parent, PackedFloat64Array([0.0, 0.0, 0.0])), M.orbit_position(b, t_ms))
	for id in system.order:
		var b: Dictionary = system.bodies[id]
		var axis := M.axis_basis(b, t_ms)
		var spin := 0.0
		if at_home() and id == data.universe.body and system_id == data.universe.system:
			spin = _home_spin(axis, positions[id], hour)
		else:
			spin = b.rotation0 + M.turn(t_ms, b.rotation_ms)
		spins[id] = spin
		bases[id] = axis * Basis(Vector3.UP, spin)


## #1181: onde se desenha o que está a `gone` metros do mundo, no rumo `way`: comprimido como as órbitas na escala do sistema, na distância
## de verdade entre as estrelas.
func off_home(way: Vector3, gone: float, t_ms: float, u: float) -> PackedFloat64Array:
	var home: Dictionary = data.systems[data.universe.system].bodies[data.universe.body]
	var real := M.add(M.orbit_position(home, t_ms), M.from3(way, gone))
	var far := M.length(real)
	if system_id != data.universe.system:
		return M.add(real, home_offset, -1.0)
	return M.mul(real, squeeze(far, squeeze_at(u) * (1.0 - smoothstep(2.05, 2.45, u))) / maxf(far, 1.0))


## Giro do planeta da casa: ao meio-dia do mapa o sol passa no meridiano do mapa.
func _home_spin(axis: Basis, at: PackedFloat64Array, hour: float) -> float:
	return spin_at(axis, at, site(), hour)


static func spin_at(axis: Basis, at: PackedFloat64Array, place: Vector2, hour: float) -> float:
	var sun := axis.inverse() * -M.to3(M.mul(at, 1.0 / maxf(M.length(at), 1.0)))
	return atan2(-sun.z, sun.x) - (place.y - (hour - 12.0) / 24.0 * TAU)


## Centro da galáxia em foco, a partir da estrela em foco (m, na eclíptica).
func galaxy_center() -> PackedFloat64Array:
	if not at_home():
		return PackedFloat64Array([0.0, 0.0, 0.0])
	var home := galaxy_basis * M.to3(data.universe.galaxy.home, 1.0e-20)
	return M.mul(M.add(M.from3(home, 1.0e20), home_offset), -1.0)


## Centro do conjunto de universos, a partir da estrela em foco.
func multiverse_center() -> PackedFloat64Array:
	return M.add(galaxy_center(), universe_at.get(universe_id, PackedFloat64Array([0.0, 0.0, 0.0])), -1.0)


## Os universos do servidor vêm em unidades próprias: a menor distância entre dois vira pouco mais que duas bolhas.
func _layout_universes() -> void:
	universe_at.clear()
	var list: Array = data.universes
	if list.is_empty():
		universe_at[data.universe.id] = PackedFloat64Array([0.0, 0.0, 0.0])
		spread = BUBBLE * 1.4
		return
	var mid := Vector3.ZERO
	for item in list:
		mid += M.to3(item.position) / list.size()
	var gap := INF
	for i in list.size():
		for j in i:
			var d := M.to3(list[i].position).distance_to(M.to3(list[j].position))
			if d > 1e-6:
				gap = minf(gap, d)
	var unit := BUBBLE * 2.7 / (gap if is_finite(gap) else 1.0)
	spread = BUBBLE * 1.4
	for item in list:
		var p := M.from3(M.to3(item.position) - mid, unit)
		universe_at[item.id] = p
		spread = maxf(spread, M.length(p) + BUBBLE)
	if not universe_at.has(data.universe.id):
		universe_at[data.universe.id] = PackedFloat64Array([0.0, 0.0, 0.0])
