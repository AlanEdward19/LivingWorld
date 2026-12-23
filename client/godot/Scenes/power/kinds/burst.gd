extends RefCounted
## #692 `burst`: clarão, bola de fogo que vira fumaça, onda de choque, anel que corre no chão, poeira que rola, fagulhas e o chão queimado. Cada peça tem o
## tempo dela: o clarão é um décimo de segundo; a fumaça é o resto da vida.

const STAGE := "fire"
const SOCKET := "chest"
const HITS_AT_START := true
const BOUNDS := 9.0


static func parts(_fx) -> Array:
	return [["puff", "cloud40"], ["glow", "quad"], ["ground", "quad"], ["puff", "cloud40"], ["shell", "ball"], ["spark", "cloud40"], ["ground", "quad"]]


static func step(fx, _dt: float) -> void:
	if not fx.memory.has("at"): # a explosão fica onde estourou, mesmo que o corpo ande
		var from: Vector3 = fx.to if fx.memory.fixed_to or fx.had_target else fx.from
		fx.memory.at = from
		fx.memory.floor = Vector3(from.x, fx.layer.height_under(from) if fx.layer.ground_at.is_valid() else fx.feet.y, from.z)
	var at: Vector3 = fx.memory.at
	var under: Vector3 = fx.memory.floor
	var s: float = fx.size()
	var k: float = fx.progress()
	var reach: float = 1.35 * s
	var close: float = 1.0 - smoothstep(0.6, 3.0, (at.y - under.y) / maxf(s, 0.2)) # estouro no alto não levanta poeira
	fx.put(0, at)
	fx.p0(0, Vector4(reach * 0.90, reach * 1.25, 0.0, reach * 0.50))
	fx.p1(0, Vector4(1.0, 0.80, 0.0, 0.0))
	fx.clock(0, minf(k * 1.15, 1.0), 1.0)
	var wide: float = minf(1.0, pow(s, -0.45)) # estouro grande: o clarão cresce menos que a bola e a onda, e a cena não some no branco
	var flash: float = clampf(fx.age / 0.22, 0.0, 1.0)
	fx.put(1, at)
	fx.p0(1, Vector4(1.0, reach * (2.2 + 1.6 * flash) * wide, 0.8 * s, 0.0))
	fx.clock(1, flash, pow(1.0 - flash, 1.6) * fx.layer.burst_scale(), 1.25 * wide)
	var ring: float = clampf(fx.age / minf(0.55 + 0.12 * s, fx.life), 0.0, 1.0)
	var ease_: float = 1.0 - pow(1.0 - ring, 2.6)
	fx.put(2, under + Vector3(0, 0.05, 0))
	fx.p0(2, Vector4(1.0, reach * 3.4, 0.0, 0.0))
	fx.clock(2, ease_, close, 1.1)
	fx.put(3, under + Vector3(0, 0.06, 0))
	fx.p0(3, Vector4(reach * 2.4, 0.25 * s, 1.0, reach * 0.34))
	fx.p1(3, Vector4(0.0, 0.62, reach * 0.25, 0.0))
	fx.clock(3, minf(k * 1.05, 1.0), close)
	fx.put(4, at.lerp(under, close)) # perto do chão a onda é uma cúpula que corre por ele; no alto, uma esfera
	fx.p0(4, Vector4(0.0, reach * 0.3 + reach * 2.6 * ease_, close, 0.0))
	fx.clock(4, ring, pow(1.0 - ring, 1.9), 1.0)
	fx.put(5, at)
	fx.p0(5, Vector4(reach * 2.7, reach * 0.9, reach * 2.3, 0.14 + 0.16 * s))
	fx.p1(5, Vector4.ZERO)
	fx.wide(5, 0.013 + 0.006 * s)
	fx.clock(5, clampf(fx.age / minf(0.9, fx.life), 0.0, 1.0), 1.0, 1.4)
	fx.put(6, under + Vector3(0, 0.02, 0)) # o queimado aparece debaixo do fogo, esfria e só some no fim
	fx.p0(6, Vector4(0.0, reach * 1.45, pow(1.0 - k, 2.2), 0.0))
	fx.clock(6, k, close * smoothstep(0.0, 0.12, fx.age) * (1.0 - smoothstep(0.72, 1.0, k)))
	fx.show_light(at + Vector3(0, 0.3 * s, 0), 5.0 * exp(-fx.age * 6.5) + 1.2 * maxf(0.0, 1.0 - k * 2.2), 4.0 + 4.5 * minf(s, 6.0))
