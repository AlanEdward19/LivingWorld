extends RefCounted
## #692 `projectile`: orbe de plasma com cauda; vai ao ponto mirado na saída (o motor não corrige a mira no ar) e chega no instante do motor (`plan`) ou no
## fim da duração dita; o estouro vem depois.

const STAGE := "fire"
const SOCKET := "hands"
const HITS_AT_START := false
const BOUNDS := 3.0
const AFTER_S := 0.34 ## s do estouro, depois da chegada (a camada os soma à duração)
const WAIT_S := 3600.0 ## com o instante do motor a vida acaba na chegada (o mundo pausado segura o orbe no ar)


static func parts(_fx) -> Array:
	return [["glow", "quad"], ["beam", "ribbon"], ["spark", "cloud24"], ["shell", "ball"]]


static func step(fx, _dt: float) -> void:
	if not fx.memory.has("start"):
		fx.memory.start = fx.from
		fx.memory.aim = fx.to
		fx.memory.flight = maxf(fx.life - AFTER_S, 0.05)
		if not fx.plan.is_empty():
			fx.life = WAIT_S
	fx.to = fx.memory.aim
	var start: Vector3 = fx.memory.start
	var k: float = fx.flown(fx.memory.flight)
	var line: Vector3 = fx.to - start
	var at: Vector3 = start + line * k + Vector3(0, sin(k * PI) * line.length() * 0.035, 0)
	var r: float = maxf(fx.width() * 0.5 * fx.size(), 0.03)
	var born: float = smoothstep(0.0, 0.10, fx.age)
	if k >= 1.0 and not fx.landed:
		fx.landed = true
		fx.memory.landed_at = fx.age
		fx.life = fx.age + AFTER_S
		fx.layer.impact(fx, fx.to)
	var after: float = clampf((fx.age - fx.memory.landed_at) / AFTER_S, 0.0, 1.0) if fx.landed else 0.0
	fx.put(0, at)
	if k < 1.0:
		fx.p0(0, Vector4(0.0, r / 0.42 * (0.5 + 0.5 * born) * (1.0 + 0.05 * sin(fx.age * 40.0)), 0.0, 0.0))
		fx.clock(0, k, born)
	else: # o orbe vira o clarão
		fx.p0(0, Vector4(1.0, r * (4.0 + 4.5 * after), 0.4, 0.0))
		fx.clock(0, after, (1.0 - smoothstep(0.35, 1.0, after)) * fx.layer.burst_scale())
	var tail: float = minf(line.length() * k, r * 11.0 + 0.4) # a cauda é um feixe curto que afina para trás
	var back: Vector3 = -line.normalized() * tail
	fx.put(1, at)
	fx.p0(1, Vector4(back.x, back.y, back.z, 1.0))
	fx.p1(1, Vector4(1.0, 0.0, 0.0, 0.0))
	fx.wide(1, r * 0.95)
	fx.clock(1, 1.0, born * 0.75 * (1.0 - smoothstep(0.0, 0.4, after)) if tail > 0.05 else 0.0, 0.7)
	fx.put(2, at)
	fx.wide(2, 0.010 + r * 0.05)
	if k < 1.0:
		fx.p0(2, Vector4(0.0, 0.0, 0.0, r * 0.5))
		fx.p1(2, Vector4(2.0, r * 2.4, 0.0, 0.0))
		fx.clock(2, k, born)
	else:
		fx.p0(2, Vector4(r * 9.0 + 0.4, r * 3.0, r * 6.0, 0.12 + r * 0.6))
		fx.p1(2, Vector4.ZERO)
		fx.clock(2, after, 1.0, 1.4)
	fx.put(3, fx.to)
	fx.p0(3, Vector4(0.0, r * (1.5 + 7.0 * (1.0 - pow(1.0 - after, 3.0))), 0.0, 0.0))
	fx.clock(3, after, (1.0 - after) if k >= 1.0 else 0.0)
	fx.show_light(at, (born * 1.2 if k < 1.0 else 3.0 * (1.0 - after)), 3.2 + r * 8.0)
