extends RefCounted
## #692 `eyes`: os dois olhos acesos, com risco de luz e um fio de chama. Com alvo (#1369), um raio por olho dentro de um clarão só,
## e o ponto em que batem arde, espirra e solta fumaça.

const STAGE := "charge"
const SOCKET := "eyes"
const HITS_AT_START := false
const BOUNDS := 2.0
const APART := 0.043 ## u entre o centro e cada olho, no boneco de escala 1
const SPEED := 60.0
const NECK := Vector2(1.1, 0.9) ## rad: quanto o pescoço vira e inclina
const Room := preload("res://Scenes/power/power_room.gd")


static func parts(fx) -> Array:
	var out := [["glow", "quad"], ["glow", "quad"]]
	if fx.had_target or fx.memory.fixed_to:
		out.append_array([["beam", "ribbon"], ["beam", "ribbon"], ["glow", "quad"], ["beam", "ribbon"], ["spark", "cloud24"], ["puff", "cloud10"]])
	return out


static func step(fx, _dt: float) -> void:
	var unit: float = fx.tall / 1.15
	var side := Vector3.RIGHT
	if fx.actor != null and is_instance_valid(fx.actor):
		side = Vector3(cos(fx.actor.rotation.y), 0, -sin(fx.actor.rotation.y))
	var on: float = fx.presence()
	var flick: float = 1.0 + 0.12 * sin(fx.age * 23.0)
	for i in 2:
		var eye: Vector3 = _eye(fx, i, side, unit)
		fx.put(i, eye)
		fx.p0(i, Vector4(3.0, 0.24 * unit * fx.size() * flick, 0.05, 0.0))
		fx.clock(i, 0.0, on)
		if fx.parts.size() > 3:
			var line: Vector3 = fx.to - eye
			var gone: float = clampf(fx.age / maxf(line.length() / SPEED, 0.03), 0.0, 1.0)
			fx.put(2 + i, eye)
			fx.p0(2 + i, Vector4(line.x, line.y, line.z, gone))
			fx.wide(2 + i, maxf(fx.width() * 0.16, 0.012))
			fx.clock(2 + i, gone, on)
			if gone >= 1.0 and not fx.landed:
				fx.landed = true
				fx.layer.impact(fx, fx.to)
			if i == 1:
				_burn(fx, gone, on, flick)
	if fx.landed: # a luz vai para onde queima: clareia a parede e quem está perto
		fx.show_light(fx.to.lerp(fx.from, 0.12), on * 1.3 * flick, 3.0 + fx.width() * 8.0)
	else:
		fx.show_light(fx.from + Vector3(0, 0.05, 0), on * 0.5 * flick, 1.6 * unit)


## #1361: o olho onde o rosto o desenha, com a cabeça de agora; a criatura e o corpo sem rosto ficam com o par em volta da boca do efeito.
static func _eye(fx, i: int, side: Vector3, unit: float) -> Vector3:
	var actor = fx.actor
	if actor != null and is_instance_valid(actor) and actor.has_method("power_socket") and (actor.power == null or actor.power.creature == null):
		return Room.at_of(actor) + actor.power_socket("eye_l" if i == 0 else "eye_r")
	return fx.from + side * APART * unit * (-1.0 if i == 0 else 1.0)


## #1361: a cabeça vira para onde o raio vai, até onde o pescoço deixa.
static func turn(fx) -> void:
	var head: Node3D = fx.actor.get("_head")
	if head == null or not head.is_inside_tree():
		return
	var to: Vector3 = head.get_parent().global_transform.affine_inverse() * fx.aim - head.position
	var flat := Vector2(to.x, to.z).length()
	head.rotation = Vector3(clampf(-atan2(to.y, flat), -NECK.y, NECK.y), clampf(atan2(to.x, to.z), -NECK.x, NECK.x), 0.0)


## O clarão em volta dos dois raios e o que acontece onde eles batem.
static func _burn(fx, gone: float, on: float, flick: float) -> void:
	var w: float = maxf(fx.width(), 0.05)
	var line: Vector3 = fx.to - fx.from
	var hit: float = on if gone >= 1.0 else 0.0
	fx.put(4, fx.to)
	fx.p0(4, Vector4(2.0, w * 3.4 * flick, 0.3, 0.0))
	fx.clock(4, 0.0, hit)
	fx.put(5, fx.from)
	fx.p0(5, Vector4(line.x, line.y, line.z, gone))
	fx.wide(5, w * 0.62)
	fx.clock(5, gone, on * 0.55, 0.45)
	var beat: float = fposmod(fx.age, 0.34) / 0.34
	fx.put(6, fx.to)
	fx.p0(6, Vector4(w * 7.0 + 0.4, w * 3.0, w * 7.0, 0.12 + w * 0.4))
	fx.p1(6, Vector4.ZERO)
	fx.wide(6, 0.008 + w * 0.03, floorf(fx.age / 0.34) * 0.37)
	fx.clock(6, beat, hit, 1.3)
	fx.put(7, fx.to)
	fx.p0(7, Vector4(w * 1.4 + 0.1, w * 2.0 + 0.5, 0.0, w * 1.2 + 0.14))
	fx.p1(7, Vector4(0.5, 0.45, w * 0.4, 0.0))
	fx.clock(7, fposmod(fx.age, 0.9) / 0.9, hit)
