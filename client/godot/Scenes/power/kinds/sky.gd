extends RefCounted
## #692 `sky`: o céu em espiral sobre quem faz, com relâmpagos por dentro que piscam na rua. Alto e raso; visto de cima fica ralo.

const STAGE := "loop"
const SOCKET := ""
const HITS_AT_START := false
const BOUNDS := 26.0
const HEIGHT := 9.5 ## u acima do chão


static func parts(_fx) -> Array:
	return [["sky", "sheet"], ["ground", "quad"]]


static func step(fx, _dt: float) -> void:
	var on: float = smoothstep(0.0, minf(1.6, fx.life * 0.3) if fx.life < INF else 1.6, fx.age) * fx.presence()
	var beat: float = floorf(fx.age * 2.6)
	var strikes: bool = fposmod(sin(beat * 12.9898 + fx.seed_value * 7.0) * 43758.5453, 1.0) > 0.62
	var since: float = fposmod(fx.age * 2.6, 1.0)
	var flash: float = (exp(-since * 9.0) + 0.6 * exp(-absf(since - 0.22) * 30.0)) * float(fx.data.noise) * 1.4 if strikes else 0.0
	if fx.layer.calm:
		flash = 0.0
	var at: Vector3 = fx.feet + Vector3(0, HEIGHT * maxf(fx.size(), 0.6), 0)
	fx.put(0, at)
	fx.p0(0, Vector4(0.0, 17.0 * fx.size(), flash, 0.0))
	fx.clock(0, 0.0, on)
	fx.put(1, fx.feet + Vector3(0, 0.03, 0))
	fx.p0(1, Vector4(2.0, 4.0 * fx.size(), 0.0, 0.0))
	fx.clock(1, 0.0, on * 0.35)
	fx.show_light(fx.feet + Vector3(0, 5.0, 0), on * (0.7 + 5.0 * flash), 15.0 * fx.size())
