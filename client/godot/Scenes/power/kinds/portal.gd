extends RefCounted
## #692 `portal`: abre em pé à frente de quem faz (ou no lugar dito), com túnel por dentro, borda em brasa e fagulhas que giram e caem.

const STAGE := "charge"
const SOCKET := ""
const HITS_AT_START := false
const BOUNDS := 4.0
const AHEAD := 1.5
const FRAME := 0.95 ## o meio tamanho do quadro, em células, na escala 1
const RING := FRAME * 0.70 ## a meia largura do anel aceso, aberto (0,70 é a abertura no `portal.gdshader`)
const RISE := 0.95 ## do meio ao chão, em raios do quadro: a borda acesa (0,7) e as labaredas dela cabem acima do chão


static func parts(_fx) -> Array:
	return [["portal", "quad"], ["spark", "cloud40"], ["ground", "quad"]]


static func step(fx, _dt: float) -> void:
	var r: float = FRAME * fx.size()
	if not fx.memory.has("at"):
		var ahead := Vector3(0, 0, 1)
		if fx.memory.fixed_to:
			ahead = Vector3(fx.to.x - fx.feet.x, 0, fx.to.z - fx.feet.z)
			ahead = ahead.normalized() if ahead.length() > 0.05 else Vector3(0, 0, 1)
		elif fx.actor != null and is_instance_valid(fx.actor):
			ahead = Vector3(sin(fx.actor.rotation.y), 0, cos(fx.actor.rotation.y))
		var spot: Vector3 = fx.to if fx.memory.fixed_to else fx.feet + ahead * AHEAD
		fx.memory.at = Vector3(spot.x, fx.layer.height_under(spot) if fx.layer.ground_at.is_valid() else fx.feet.y, spot.z)
		fx.memory.ahead = ahead
	var ahead: Vector3 = fx.memory.ahead
	var at: Vector3 = fx.memory.at + Vector3(0, r * RISE, 0)
	var k: float = clampf(fx.age / 0.5, 0.0, 1.0)
	var open: float = 1.0 + 2.2 * pow(k - 1.0, 3.0) + 1.2 * pow(k - 1.0, 2.0) # passa um pouco e volta
	var left: float = (fx.life - fx.age) if fx.life < INF else 9.0
	if fx.leaving >= 0.0:
		left = fx.FADE_OUT - fx.leaving
	open *= smoothstep(0.0, 0.32, left)
	if not fx.parts.is_empty():
		fx.parts[0].basis = Basis(Vector3.UP.cross(ahead).normalized(), Vector3.UP, ahead)
	fx.put(0, at)
	fx.p0(0, Vector4(r, clampf(open, 0.0, 1.1), 0.0, 0.0))
	fx.clock(0, k, smoothstep(0.0, 0.08, fx.age))
	fx.put(1, at)
	fx.p0(1, Vector4(0.0, 0.0, 0.7, 0.11 * fx.size()))
	fx.p1(1, Vector4(3.0, r * 0.72 * open, ahead.x, ahead.z))
	fx.wide(1, 0.011)
	fx.clock(1, 0.0, clampf(open, 0.0, 1.0), 1.4)
	fx.put(2, fx.memory.at + Vector3(0, 0.03, 0))
	fx.p0(2, Vector4(2.0, r * 1.6, 0.0, 0.0))
	fx.clock(2, 0.0, clampf(open, 0.0, 1.0) * 0.6, 0.35)
	fx.show_light(at + ahead * 0.3, clampf(open, 0.0, 1.0) * (0.9 + 0.1 * sin(fx.age * 19.0)), 4.5 * fx.size())
