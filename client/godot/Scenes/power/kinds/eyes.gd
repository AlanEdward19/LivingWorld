extends RefCounted
## #692 `eyes`: os dois olhos acesos, com risco de luz e um fio de chama. Com alvo, sai deles um raio fino por olho.

const STAGE := "charge"
const SOCKET := "eyes"
const HITS_AT_START := false
const BOUNDS := 2.0
const APART := 0.043 ## u entre o centro e cada olho, no boneco de escala 1
const SPEED := 60.0


static func parts(fx) -> Array:
	var out := [["glow", "quad"], ["glow", "quad"]]
	if fx.had_target or fx.memory.fixed_to:
		out.append_array([["beam", "ribbon"], ["beam", "ribbon"], ["glow", "quad"]])
	return out


static func step(fx, _dt: float) -> void:
	var unit: float = fx.tall / 1.15
	var side := Vector3.RIGHT
	if fx.actor != null and is_instance_valid(fx.actor):
		side = Vector3(cos(fx.actor.rotation.y), 0, -sin(fx.actor.rotation.y))
	var on: float = fx.presence()
	var flick: float = 1.0 + 0.12 * sin(fx.age * 23.0)
	for i in 2:
		var eye: Vector3 = fx.from + side * APART * unit * (-1.0 if i == 0 else 1.0)
		fx.put(i, eye)
		fx.p0(i, Vector4(3.0, 0.24 * unit * fx.size() * flick, 0.05, 0.0))
		fx.clock(i, 0.0, on)
		if fx.parts.size() > 3:
			var line: Vector3 = fx.to - eye
			var gone: float = clampf(fx.age / maxf(line.length() / SPEED, 0.03), 0.0, 1.0)
			fx.put(2 + i, eye)
			fx.p0(2 + i, Vector4(line.x, line.y, line.z, gone))
			fx.wide(2 + i, maxf(fx.width() * 0.22, 0.012))
			fx.clock(2 + i, gone, on)
			if gone >= 1.0 and not fx.landed:
				fx.landed = true
				fx.layer.impact(fx, fx.to)
			fx.put(4, fx.to)
			fx.p0(4, Vector4(2.0, fx.width() * 1.6 * flick, 0.1, 0.0))
			fx.clock(4, 0.0, on if gone >= 1.0 else 0.0)
	fx.show_light(fx.from + Vector3(0, 0.05, 0), on * 0.5 * flick, 1.6 * unit)
