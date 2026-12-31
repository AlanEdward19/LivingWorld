extends RefCounted
## #692 `ground`: a marca no chão: poeira ao abrir, rachaduras em brasa que esfriam e o queimado que some aos poucos.

const Grid := preload("res://Scenes/grid.gd")
const STAGE := "impact"
const SOCKET := ""
const HITS_AT_START := true
const BOUNDS := 4.0


static func parts(_fx) -> Array:
	return [["ground", "quad"], ["puff", "cloud16"], ["spark", "cloud16"]]


static func step(fx, _dt: float) -> void:
	if not fx.memory.has("at"):
		var at: Vector3 = fx.to if fx.memory.fixed_to or fx.had_target else fx.feet
		fx.memory.at = Vector3(at.x, fx.layer.height_under(at) if fx.layer.ground_at.is_valid() else fx.feet.y, at.z)
	var at: Vector3 = fx.memory.at
	var s: float = fx.size()
	var life: float = fx.life if fx.life < INF else 6.0
	var hot: float = exp(-fx.age * 3.2 / minf(life, 6.0)) * (0.35 if fx.life == INF else 1.0) + (0.65 if fx.life == INF else 0.0)
	var on: float = smoothstep(0.0, 0.05, fx.age) * (1.0 - smoothstep(0.55, 1.0, fx.progress())) * (1.0 - smoothstep(0.0, fx.FADE_OUT, maxf(fx.leaving, 0.0)))
	fx.put(0, at + Vector3(0, 0.02, 0))
	if not fx.parts.is_empty():
		fx.parts[0].basis = Grid.laid(Basis(Vector3.UP, fx.seed_value * TAU), at) # #1128: deitada na encosta
	fx.p0(0, Vector4(0.0, 1.25 * s * (0.75 + 0.25 * smoothstep(0.0, 0.12, fx.age)), hot, 0.0))
	fx.clock(0, fx.progress(), on)
	var dust: float = clampf(fx.age / 1.1, 0.0, 1.0)
	fx.put(1, at + Vector3(0, 0.05, 0))
	fx.p0(1, Vector4(1.2 * s, 0.35 * s, 0.75, 0.30 * s))
	fx.p1(1, Vector4(0.0, 0.5, 0.2 * s, 0.0))
	fx.clock(1, dust, 1.0 if dust < 1.0 else 0.0)
	fx.put(2, at)
	fx.p0(2, Vector4(1.2 * s, 1.1 * s, 1.6 * s, 0.1))
	fx.p1(2, Vector4.ZERO)
	fx.wide(2, 0.013)
	fx.clock(2, clampf(fx.age / 0.7, 0.0, 1.0), 1.0 if fx.age < 0.7 else 0.0)
	fx.show_light(at + Vector3(0, 0.25, 0), hot * hot * on * 1.4, 2.4 * s)
