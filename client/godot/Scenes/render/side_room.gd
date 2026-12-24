extends RefCounted
## #653 (AD-418): quanto cabe de lado a quem desvia na rua, no caminho que ele ainda vai andar. O desvio começa 2 m antes de quem está
## parado e volta devagar: a parede que conta é a da boca da viela, da quina ou do batente adiante, não só a da célula em que ele está.
## Os obstáculos são os mesmos do golpe de trabalho (#673: faces de parede e cercas) e os postes e enfeites de fachada (#636, #669).

const Grid := preload("res://Scenes/grid.gd")

const STRAIGHT := 0.0001 ## rumo reto (um eixo só): a conta curta
const TOUCH := 0.001


## [mínimo, máximo] do desvio (células, + = direita) em que um corpo de meia largura `half` não toca parede, cerca nem poste, andando
## pelos pontos `way` (o eixo da rota) com `shift` de lado (a faixa em que anda). Obstáculo atravessado pela própria rota (o vão da porta, a
## porteira) não deixa desvio nenhum: 0.
static func limits(way: PackedVector3Array, shift: float, half: float, reach: float, room) -> Vector2:
	var out := Vector2(-INF, INF)
	var spare := reach + half
	for i in way.size() - 1:
		var a := Vector2(way[i].x, way[i].z)
		var b := Vector2(way[i + 1].x, way[i + 1].z)
		var length := a.distance_to(b)
		if length < TOUCH:
			continue
		var dir := (b - a) / length
		var right := Vector2(-dir.y, dir.x)
		a += right * shift
		b += right * shift
		var low := Vector2i((a.min(b) - Vector2(spare, spare)).floor()) - Vector2i.ONE # a face de parede é guardada na célula de antes dela
		var high := Vector2i((a.max(b) + Vector2(spare, spare)).floor())
		for y in range(low.y, high.y + 1):
			for x in range(low.x, high.x + 1):
				var cell := Vector2i(x, y)
				for rect: Rect2 in room.edges(cell):
					out = _narrow(out, rect.grow(half), a, dir, right, length)
				if room.water.is_valid() and room.water.call(cell):
					out = _narrow(out, Rect2(Vector2(cell), Vector2.ONE).grow(half), a, dir, right, length)
				if room.posts != null:
					var clear: float = room.posts.clearance()
					for post: Vector2 in room.posts.near(Vector2(x, y) + Vector2(0.5, 0.5)):
						out = _narrow(out, Rect2(post - Vector2(clear, clear), Vector2(clear, clear) * 2.0), a, dir, right, length)
	return out


## `out` apertado pelo retângulo `rect` (já com a folga do corpo) no trecho que sai de `a` no rumo `dir`.
static func _narrow(out: Vector2, rect: Rect2, a: Vector2, dir: Vector2, right: Vector2, length: float) -> Vector2:
	var middle := rect.get_center() - a
	var size := rect.size * 0.5
	var s := middle.dot(dir)
	var ahead := absf(dir.x) * size.x + absf(dir.y) * size.y
	if s + ahead <= TOUCH or s - ahead >= length - TOUCH:
		return out
	var d := middle.dot(right)
	var wide := absf(right.x) * size.x + absf(right.y) * size.y
	var from := d - wide
	var to := d + wide
	if from >= out.y or to <= out.x: # já há coisa mais perto desse lado
		return out
	if absf(dir.x * dir.y) > STRAIGHT: # em diagonal: a sombra do retângulo só no trecho andado (o extremo está num canto ou numa ponta)
		from = INF
		to = -INF
		for corner: Vector2 in [Vector2(-1, -1), Vector2(1, -1), Vector2(-1, 1), Vector2(1, 1)]:
			var at := a + dir * clampf((middle + size * corner).dot(dir), 0.0, length)
			var x0 := (rect.position.x - at.x) / right.x
			var x1 := (rect.end.x - at.x) / right.x
			var y0 := (rect.position.y - at.y) / right.y
			var y1 := (rect.end.y - at.y) / right.y
			var enter := maxf(minf(x0, x1), minf(y0, y1))
			var leave := minf(maxf(x0, x1), maxf(y0, y1))
			if enter < leave:
				from = minf(from, enter)
				to = maxf(to, leave)
		if from > to:
			return out
	if from < -TOUCH and to > TOUCH:
		return Vector2(maxf(out.x, 0.0), minf(out.y, 0.0))
	return Vector2(out.x, minf(out.y, maxf(from, 0.0))) if from + to > 0.0 else Vector2(maxf(out.x, minf(to, 0.0)), out.y)
