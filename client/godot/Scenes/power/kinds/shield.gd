extends RefCounted
## #692 `shield`: casca de favos que se fecha de baixo para cima, acende onde encosta no chão e ondula de onde veio o golpe (`note_hit`).

const STAGE := "charge"
const SOCKET := ""
const HITS_AT_START := false
const BOUNDS := 2.0


static func parts(_fx) -> Array:
	return [["shell", "ball"], ["ground", "quad"]]


static func step(fx, _dt: float) -> void:
	var r: float = fx.tall * 0.86 * fx.size()
	var shut: float = smoothstep(0.0, 0.38, fx.age)
	var on: float = fx.presence()
	fx.put(0, fx.feet + Vector3(0, fx.tall * 0.52, 0))
	fx.p0(0, Vector4(1.0, r, 0.0, 0.0))
	fx.p1(0, Vector4(fx.hit_from.x, fx.hit_from.y, fx.hit_from.z, fx.hit_age))
	fx.clock(0, shut, on)
	fx.put(1, fx.feet + Vector3(0, 0.03, 0))
	fx.p0(1, Vector4(2.0, r * 1.5, 0.0, 0.0))
	fx.clock(1, 0.0, on * 0.45)
	var hit: float = exp(-fx.hit_age * 5.0) if fx.hit_age >= 0.0 else 0.0
	fx.show_light(fx.feet + Vector3(0, fx.tall * 0.7, 0), on * (0.8 + 3.0 * hit), r * 2.6)
