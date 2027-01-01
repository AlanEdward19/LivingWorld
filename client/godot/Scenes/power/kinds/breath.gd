extends RefCounted
## #1369 `breath`: o sopro que sai da boca e abre em cone até onde o golpe chega: hálito que corre, fiapos riscados e o chão de lá mudado. Frio
## (a cor tem mais azul que vermelho) deixa geada; quente arde e deixa o queimado. `width` = metros da boca do cone na ponta; `noise` = quanto revolve.

const STAGE := "fire"
const SOCKET := "eyes"
const HITS_AT_START := false
const BOUNDS := 4.0
const TAIL_S := 0.45 ## s: o hálito que ainda se desfaz no fim; a marca que fica no chão é a do motor (`ground_marks.gd`)
const MOUTH := 0.075 ## u abaixo dos olhos, no boneco de escala 1
const SPEED := 13.0 ## u/s: a ponta do hálito até chegar


static func parts(_fx) -> Array:
	return [["puff", "cloud40"], ["puff", "cloud40"], ["ground", "quad"], ["beam", "ribbon"], ["spark", "cloud40"]]


static func step(fx, _dt: float) -> void:
	var mouth: Vector3 = fx.from - Vector3(0, MOUTH * fx.tall / 1.15, 0)
	var line: Vector3 = fx.to - mouth
	var far: float = maxf(line.length(), 0.4)
	var ahead: Vector3 = line / far
	var cold: bool = fx.color(0).b > fx.color(0).r
	var open: float = maxf(fx.width() * 0.5, 0.25) * minf(far / 3.0, 1.0)
	var blow: float = fx.life - TAIL_S if fx.life < INF else INF # o sopro em si
	var reach: float = clampf(fx.age * SPEED / far, 0.0, 1.0)
	var on: float = smoothstep(0.0, 0.08, fx.age) * (1.0 - smoothstep(blow - 0.1, blow + 0.45, fx.age))
	if fx.leaving >= 0.0:
		on *= fx.presence()
	var turned := Basis.looking_at(ahead, Vector3.UP if absf(ahead.y) < 0.98 else Vector3.RIGHT, true)
	for i in 2: # o miolo estreito e denso, e a névoa larga em volta
		if i < fx.parts.size():
			fx.parts[i].basis = turned
		fx.put(i, mouth + ahead * 0.06)
		fx.p0(i, Vector4(far * reach * (1.0 if i == 0 else 1.12), (-0.12 if cold else 0.5) * open, 0.0, open * (0.34 if i == 0 else 0.62)))
		fx.p1(i, Vector4(0.0 if cold else 1.0, 0.62 if i == 0 else 0.34, open * (0.5 if i == 0 else 1.05), 1.0))
		fx.wide(i, 0.1, 0.31 * i)
		fx.clock(i, 1.0, on)
	fx.put(3, mouth) # o jato que se lê de longe: um feixe fosco e revolto por dentro da névoa
	fx.p0(3, Vector4(line.x, line.y, line.z, reach))
	fx.p1(3, Vector4(1.0, 0.0, 0.0, 0.0))
	fx.wide(3, open * 0.16)
	fx.clock(3, reach, on * 0.75, 0.6)
	if reach >= 1.0 and not fx.landed:
		fx.landed = true
		fx.memory.landed_at = fx.age
		fx.layer.impact(fx, fx.to)
	var since: float = fx.age - float(fx.memory.landed_at) if fx.landed else 0.0
	var floor_y: float = fx.layer.height_under(fx.to) if fx.layer.ground_at.is_valid() else fx.feet.y
	var low: float = 1.0 - smoothstep(open * 0.8, open * 2.0, fx.to.y - floor_y)
	fx.put(2, Vector3(fx.to.x, floor_y + 0.03, fx.to.z))
	fx.p0(2, Vector4(4.0 if cold else 0.0, open * 1.7, exp(-since * 0.9), 0.0))
	fx.clock(2, clampf(since / 0.9, 0.0, 1.0), low * (1.0 - smoothstep(fx.life - 0.9, fx.life, fx.age) if fx.life < INF else 1.0) if fx.landed else 0.0, 0.5)
	fx.put(4, fx.to)
	fx.p0(4, Vector4(open * 1.6, open * 0.5, open * 0.9, 0.07 + open * 0.05))
	fx.wide(4, 0.008, floorf(since / 0.5) * 0.37)
	fx.p1(4, Vector4.ZERO)
	fx.clock(4, fposmod(since, 0.5) / 0.5, on if fx.landed else 0.0, 0.9)
	fx.show_light(mouth.lerp(fx.to, 0.6), on, 2.0 + open * 2.0)
