extends RefCounted
## #692 `transform`: a transformação: o círculo se traça no chão, a energia é sugada, a coluna sobe, estoura (é quando a forma troca, em
## `SWAP`), a onda corre e a poeira assenta. Quem troca o corpo é `form_look.gd`, no mesmo instante.

const STAGE := "charge"
const SOCKET := ""
const HITS_AT_START := false
const BOUNDS := 7.0
const SWAP := 0.45 ## fração da vida em que estoura


static func parts(_fx) -> Array:
	return [["pillar", "quad"], ["glow", "quad"], ["ground", "quad"], ["spark", "cloud40"], ["shell", "ball"], ["puff", "cloud24"], ["ground", "quad"]]


static func step(fx, _dt: float) -> void:
	var s: float = fx.size()
	var k: float = fx.progress() if fx.life < INF else fposmod(fx.age / 2.4, 1.0)
	var gather: float = clampf(k / SWAP, 0.0, 1.0)
	var after: float = clampf((k - SWAP) / (1.0 - SWAP), 0.0, 1.0)
	var chest: Vector3 = fx.feet + Vector3(0, fx.tall * 0.6, 0)
	var burst: bool = k >= SWAP
	var sun: float = fx.layer.daylight_now() # de dia a cena já é clara: o mesmo brilho apagaria a silhueta
	var bright: float = fx.layer.burst_scale() * (1.0 - 0.55 * sun)
	if burst and not fx.landed:
		fx.landed = true
		fx.layer.impact(fx, chest)
	var tremble: float = 1.0 + 0.10 * sin(fx.age * 43.0) * gather
	fx.put(0, fx.feet)
	fx.p0(0, Vector4(1.5 * s, (1.4 + 2.8 * gather + 2.4 * after) * s, (0.62 + 0.16 * gather if not burst else 0.95 + 1.3 * after) * tremble, 0.0))
	fx.clock(0, k, smoothstep(0.10, 0.80, gather) if not burst else pow(1.0 - smoothstep(0.0, 0.30, after), 1.6), (0.6 if not burst else 0.85) * (1.0 - 0.42 * sun))
	fx.put(1, chest)
	fx.p0(1, Vector4(1.0, (0.7 + 0.5 * gather if not burst else 2.3 + 1.6 * after) * s, 0.5 if not burst else 0.9, 0.0))
	fx.clock(1, 0.1 if not burst else after, (gather * 0.6 if not burst else exp(-after * 15.0)) * bright, 0.9 if not burst else 0.8)
	fx.put(2, fx.feet + Vector3(0, 0.03, 0))
	fx.p0(2, Vector4(3.0, 1.35 * s, 0.0, 0.0))
	fx.clock(2, minf(gather * 1.3, 1.0), 1.0 if not burst else 1.0 - smoothstep(0.3, 0.9, after), 0.8 + 0.6 * gather)
	fx.put(3, chest if not burst else fx.feet)
	fx.wide(3, 0.014 * s)
	if not burst:
		fx.p0(3, Vector4(0.0, 0.0, 0.0, 0.10 * s))
		fx.p1(3, Vector4(2.0, 1.9 * s, 0.0, 0.0))
	else:
		fx.p0(3, Vector4(0.0, 3.0 * s, 0.0, 0.14 * s))
		fx.p1(3, Vector4(1.0, 0.8 * s, 0.0, 0.0))
	fx.clock(3, k, smoothstep(0.0, 0.2, gather) if not burst else 1.0 - after, 1.2)
	var ring: float = clampf(after / 0.55, 0.0, 1.0)
	fx.put(4, fx.feet) # a onda nasce nos pés e corre rente ao chão
	fx.p0(4, Vector4(0.0, (0.4 + 3.6 * (1.0 - pow(1.0 - ring, 2.6))) * s, 1.0, 0.0))
	fx.clock(4, ring, pow(1.0 - ring, 1.4) if burst else 0.0, 1.1)
	fx.put(5, fx.feet + Vector3(0, 0.06, 0))
	fx.p0(5, Vector4(2.7 * s, 0.3 * s, 1.0, 0.42 * s))
	fx.p1(5, Vector4(0.0, 0.45, 0.35 * s, 0.0))
	fx.clock(5, after, 1.0 if burst else 0.0)
	fx.put(6, fx.feet + Vector3(0, 0.05, 0))
	fx.p0(6, Vector4(1.0, 3.8 * s, 0.0, 0.0))
	fx.clock(6, 1.0 - pow(1.0 - ring, 2.4), 1.0 if burst else 0.0)
	fx.show_light(chest, (0.3 + 1.2 * gather) * tremble if not burst else (3.6 - 1.8 * sun) * exp(-after * 6.0) + 0.6 * (1.0 - after), 5.0 + 4.0 * s)
