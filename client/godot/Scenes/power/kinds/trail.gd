extends RefCounted
## #692 `trail`: a fita dos últimos lugares do corpo (corrida, voo). Só desenha o que o corpo andou: parado, some sozinha. O material é
## deste rastro (os pontos vão por ele); a reserva guarda os que já serviram.

const STAGE := "loop"
const SOCKET := "chest"
const HITS_AT_START := false
const BOUNDS := 8.0
const POINTS := 16
const GAP := 0.16 ## u entre dois pontos guardados
const LINGER := 0.45 ## s que um ponto dura

static var _spare: Array[ShaderMaterial] = []


static func parts(fx) -> Array:
	var own: ShaderMaterial = _spare.pop_back() if not _spare.is_empty() else fx.layer.Kit.own_material("trail")
	fx.memory.material = own
	fx.memory.points = []
	return [["trail", "ribbon", own], ["spark", "cloud16"]]


static func done(fx) -> void:
	_spare.append(fx.memory.material)


static func step(fx, dt: float) -> void:
	var points: Array = fx.memory.points # [lugar, idade], o mais novo primeiro
	for point in points:
		point[1] += dt
	if points.is_empty() or (points[0][0] as Vector3).distance_to(fx.from) > GAP * maxf(fx.size(), 0.4):
		points.push_front([fx.from, 0.0])
	while points.size() > POINTS - 1 or (not points.is_empty() and points[-1][1] > LINGER * fx.size() and points.size() > 1):
		points.pop_back()
	var sent := PackedVector4Array()
	sent.append(Vector4(fx.from.x, fx.from.y, fx.from.z, 0))
	for point in points:
		sent.append(Vector4(point[0].x, point[0].y, point[0].z, 0))
	while sent.size() < POINTS:
		sent.append(sent[sent.size() - 1])
	fx.memory.material.set_shader_parameter("points", sent)
	var gone: float = (points[-1][0] as Vector3).distance_to(fx.from)
	var moving: float = smoothstep(0.25, 1.1, gone)
	var flat: float = clampf(Vector2(fx.from.x - points[-1][0].x, fx.from.z - points[-1][0].z).length() / maxf(gone, 0.01), 0.0, 1.0)
	fx.memory.length = gone
	fx.put(0, fx.from)
	fx.p0(0, Vector4(float(points.size()) / POINTS, flat, 0.0, 0.0)) # de pé quando corre; de lado para a câmera quando sobe
	fx.wide(0, fx.width() * 0.5)
	fx.wide(1, 0.01)
	fx.clock(0, 0.0, fx.presence() * moving)
	fx.put(1, fx.from.lerp(points[-1][0], 0.35))
	fx.p0(1, Vector4(0.0, 0.25, 0.0, 0.05))
	fx.p1(1, Vector4(2.0, gone * 0.4 + 0.1, 0.0, 0.0))
	fx.clock(1, 0.0, fx.presence() * moving * 0.8)
	fx.show_light(fx.from, fx.presence() * moving * 1.1, 2.6)
