extends RefCounted
## #692 `tether`: o fio que voa até o alvo e prende: chicoteia ao sair, pende com a folga, e abre uma teia na parede em que bateu. Numa pessoa, a teia
## a abraça, dos joelhos aos ombros (#1124).

const STAGE := "fire"
const SOCKET := "hands"
const HITS_AT_START := false
const BOUNDS := 2.0
const SPEED := 34.0
const THREAD_MIN := 0.028 ## u de meia largura: mais fino que isto o fio some a meia distância
const WEB_OUT := 0.02 ## u: a teia fica isto por fora da superfície


const WRAP := Vector3(0.25, 0.43, 0.185) ## u: meia largura, meia altura e meia fundura do casulo num corpo de tamanho 1
const WRAP_AT := 0.52 ## u: o meio dele, dos pés


static func parts(fx) -> Array:
	return [["tether", "ribbon"], ["tether", "ball" if _wraps(fx) else "quad"]]


## Bateu numa pessoa, e não numa superfície dita pelo motor.
static func _wraps(fx) -> bool:
	return fx.had_target and fx.normal == Vector3.ZERO and not fx.memory.fixed_to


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
	fx.wide(0, maxf(fx.width() * 0.75, THREAD_MIN) * fx.size())
	fx.clock(0, k, on)
	if fx.parts.size() > 1 and _wraps(fx):
		var grown: float = 1.0 - pow(1.0 - clampf(since / 0.22, 0.0, 1.0), 2.0)
		if is_instance_valid(fx.target):
			var tall: float = fx.target.scale.y
			fx.memory.wrap = [fx.to + Vector3(0, (WRAP_AT - 0.68) * tall, 0), fx.target.rotation.y, tall] # `to` é o peito, a 0,68
		if fx.memory.has("wrap"):
			var size: Vector3 = WRAP * float(fx.memory.wrap[2])
			fx.parts[1].basis = Basis(Vector3.UP, fx.memory.wrap[1])
			fx.put(1, fx.memory.wrap[0])
			fx.p0(1, Vector4(0.0, 0.0, 0.0, 2.0))
			fx.p1(1, Vector4(size.x, size.y, size.z, 0.0))
		fx.clock(1, grown, on if k >= 1.0 else 0.0)
	elif fx.parts.size() > 1:
		var away: Vector3 = fx.normal # a teia deita na superfície em que o fio bateu; sem ela dita, de frente para quem lança
		var held: bool = away != Vector3.ZERO or fx.had_target # no ar, sem parede nem corpo, não há onde a teia abrir
		if away == Vector3.ZERO:
			away = -line.normalized() if line.length() > 0.01 else Vector3.BACK
		var side := away.cross(Vector3.UP if absf(away.y) < 0.95 else Vector3.RIGHT).normalized()
		fx.parts[1].basis = Basis(side, away.cross(side).normalized() * -1.0, away)
		fx.put(1, fx.to + away * WEB_OUT)
		fx.p0(1, Vector4(fx.room.x, fx.room.y, fx.room.z, 1.0))
		fx.p1(1, Vector4(0.0, (0.62 + fx.width() * 3.0) * fx.size(), fx.room.w, 0.0))
		fx.clock(1, 1.0 - pow(1.0 - clampf(since / 0.14, 0.0, 1.0), 3.0), on if k >= 1.0 and held else 0.0)
	fx.show_light(fx.to, on * k * 0.4, 1.5)
