extends RefCounted
## #692 `beam`: sai da mão, corre até o alvo, segura e afina. A boca arde, o impacto espirra. O golpe (som, tremor) é quando a ponta chega.

const STAGE := "fire"
const SOCKET := "hands"
const HITS_AT_START := false
const BOUNDS := 3.0
const TRAVEL := 0.16 ## fração da vida até a ponta chegar
const SPEED := 46.0 ## u/s: em efeito longo a ponta não arrasta


static func parts(_fx) -> Array:
	return [["beam", "ribbon"], ["glow", "quad"], ["glow", "quad"], ["spark", "cloud24"], ["puff", "cloud10"]]


static func step(fx, _dt: float) -> void:
	var line: Vector3 = fx.to - fx.from
	var travel: float = minf(line.length() / SPEED, fx.life * TRAVEL) if fx.life < INF else line.length() / SPEED
	var gone: float = fx.flown(travel)
	var w: float = maxf(fx.width() * 0.5 * fx.size(), 0.012)
	var on: float = fx.presence()
	if gone >= 1.0 and not fx.landed:
		fx.landed = true
		fx.memory.landed_at = fx.age
		fx.layer.impact(fx, fx.to)
	fx.put(0, fx.from)
	fx.p0(0, Vector4(line.x, line.y, line.z, gone))
	fx.wide(0, w)
	fx.clock(0, gone, on)
	var beat: float = 1.0 + 0.16 * sin(fx.age * 61.0) + 0.08 * sin(fx.age * 37.0)
	fx.put(1, fx.from)
	fx.p0(1, Vector4(2.0, w * 3.3 * beat, 0.15, 0.0))
	fx.clock(1, 0.0, on)
	var hit: float = on if gone >= 1.0 else 0.0
	var since: float = fx.age - fx.memory.landed_at if fx.landed else 0.0
	fx.put(2, fx.to)
	fx.p0(2, Vector4(2.0, w * 4.4 * beat * (1.0 + 0.8 * exp(-since * 9.0)), 0.35, 0.0))
	fx.clock(2, 0.0, hit, 1.1)
	fx.put(3, fx.to)
	fx.p0(3, Vector4(w * 11.0 + 0.5, w * 3.0, w * 7.0, 0.16 + w * 0.6))
	fx.wide(3, 0.010 + w * 0.05, floorf(since / 0.34) * 0.37)
	fx.p1(3, Vector4(0.0, 0.0, 0.0, 0.0))
	fx.clock(3, fposmod(since, 0.34) / 0.34, hit, 1.3)
	fx.put(4, fx.to)
	fx.p0(4, Vector4(w * 1.8 + 0.15, w * 1.2 + 0.25, 0.0, w * 1.3 + 0.12))
	fx.p1(4, Vector4(0.55, 0.35, w * 0.5, 0.0))
	fx.clock(4, fposmod(since, 0.8) / 0.8, hit)
	var lit: Vector3 = fx.from.lerp(fx.to, gone * 0.5 if gone < 1.0 else 0.8)
	fx.show_light(lit, on * 1.7 * beat, 4.0 + w * 10.0 + line.length() * 0.25)
