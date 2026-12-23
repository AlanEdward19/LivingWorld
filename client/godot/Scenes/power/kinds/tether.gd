extends RefCounted
## #692 `tether`: o fio que voa até o alvo e prende: chicoteia ao sair, pende com a folga, e abre uma teia onde bateu.

const STAGE := "fire"
const SOCKET := "hands"
const HITS_AT_START := false
const BOUNDS := 2.0
const SPEED := 34.0


static func parts(_fx) -> Array:
	return [["tether", "ribbon"], ["tether", "quad"]]


static func step(fx, _dt: float) -> void:
	var line: Vector3 = fx.to - fx.from
	var travel: float = maxf(line.length() / SPEED, 0.05)
	var k: float = clampf(fx.age / travel, 0.0, 1.0)
	if k >= 1.0 and not fx.landed:
		fx.landed = true
		fx.layer.impact(fx, fx.to)
	var since: float = maxf(fx.age - travel, 0.0)
	var on: float = fx.presence()
	fx.put(0, fx.from)
	fx.p0(0, Vector4(line.x, line.y, line.z, 0.0))
	fx.p1(0, Vector4(k, line.length() * 0.035 * smoothstep(0.0, 0.4, since) * (1.0 - minf(absf(line.normalized().y), 0.9)), 0.0, 0.0))
	fx.wide(0, fx.width() * 0.5)
	fx.clock(0, k, on)
	if fx.parts.size() > 1:
		var away := -line.normalized() if line.length() > 0.01 else Vector3.BACK
		var side := away.cross(Vector3.UP if absf(away.y) < 0.95 else Vector3.RIGHT).normalized()
		fx.parts[1].basis = Basis(side, away.cross(side).normalized() * -1.0, away)
		fx.put(1, fx.to + away * 0.03)
		fx.p0(1, Vector4(0.0, 0.0, 0.0, 1.0))
		fx.p1(1, Vector4(0.0, (0.36 + fx.width() * 1.6) * fx.size(), 0.0, 0.0))
		fx.clock(1, 1.0 - pow(1.0 - clampf(since / 0.14, 0.0, 1.0), 3.0), on if k >= 1.0 else 0.0)
	fx.show_light(fx.to, on * k * 0.4, 1.5)
