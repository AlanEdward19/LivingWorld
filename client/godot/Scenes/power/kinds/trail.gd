extends RefCounted
## #692 `trail`: a fita dos últimos lugares do corpo (corrida, voo). Só desenha o que o corpo andou: parado, some sozinha. O material é
## deste rastro (os pontos vão por ele); a reserva guarda os que já serviram.

const STAGE := "loop"
const SOCKET := "chest"
const HITS_AT_START := false
const BOUNDS := 8.0
const POINTS := 16
const GAP := 0.20 ## u entre dois pontos guardados
const LINGER := 0.70 ## s que um ponto dura; apaga aos poucos nesse tempo
const MIDDLE := 0.52 ## o meio da fita, em alturas do corpo
const HALF := 0.44 ## e a meia altura dela correndo: do tornozelo ao alto da cabeça, sem tocar o chão

static var _spare: Array[ShaderMaterial] = []


static func parts(fx) -> Array:
	var own: ShaderMaterial = _spare.pop_back() if not _spare.is_empty() else fx.layer.Kit.own_material("trail")
	fx.memory.material = own
	fx.memory.points = []
	return [["trail", "ribbon", own], ["spark", "cloud16"]]


static func done(fx) -> void:
	_spare.append(fx.memory.material)


static func step(fx, dt: float) -> void:
	var lasts: float = LINGER * fx.size()
	var points: Array = fx.memory.points # [lugar, idade], o mais novo primeiro
	var center: Vector3 = fx.feet + Vector3(0, fx.tall * MIDDLE, 0) if fx.had_actor else fx.from
	for point in points:
		point[1] += dt
	if points.is_empty() or (points[0][0] as Vector3).distance_to(center) > GAP * maxf(fx.size(), 0.4):
		points.push_front([center, 0.0])
	while points.size() > POINTS - 1 or (not points.is_empty() and points[-1][1] > lasts and points.size() > 1):
		points.pop_back()
	var sent := PackedVector4Array()
	sent.append(Vector4(center.x, center.y, center.z, clampf(points[0][1] / lasts, 0.0, 1.0)))
	for i in points.size(): # some pela idade e pela distância: a ponta de trás nunca acaba num corte
		var point: Array = points[i]
		sent.append(Vector4(point[0].x, point[0].y, point[0].z, maxf(clampf(point[1] / lasts, 0.0, 1.0), pow(float(i + 1) / points.size(), 1.6))))
	while sent.size() < POINTS:
		sent.append(sent[sent.size() - 1])
	fx.memory.material.set_shader_parameter("points", sent)
	var gone: float = (points[-1][0] as Vector3).distance_to(center)
	var moving: float = smoothstep(0.25, 0.9, gone)
	var flat: float = clampf(Vector2(center.x - points[-1][0].x, center.z - points[-1][0].z).length() / maxf(gone, 0.01), 0.0, 1.0)
	fx.memory.length = gone
	fx.put(0, center)
	fx.p0(0, Vector4(float(points.size()) / POINTS, flat, 0.0, 0.0)) # de pé quando corre; de lado para a câmera quando sobe
	fx.wide(0, maxf(fx.width() * 0.5, fx.tall * lerpf(0.20, HALF, flat)) if fx.had_actor else fx.width() * 0.5) # do pé à cabeça de quem passa
	fx.wide(1, 0.01)
	fx.clock(0, 0.0, fx.presence() * moving)
	fx.put(1, center.lerp(points[-1][0], 0.35))
	fx.p0(1, Vector4(0.0, 0.25, 0.0, 0.05))
	fx.p1(1, Vector4(2.0, minf(gone * 0.4 + 0.1, fx.tall * MIDDLE), 0.0, 0.0))
	fx.clock(1, 0.0, fx.presence() * moving * 0.8)
	fx.show_light(fx.from, fx.presence() * moving * 1.1, 2.6)
