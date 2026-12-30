extends RefCounted
## #692: os desenhos do painel de poderes, feitos de traço: um por `kind` de efeito, nas cores do dado. Nenhuma imagem.


static func draw(on: CanvasItem, kind: String, at: Vector2, r: float, colors: Array, alpha: float) -> void:
	var a := Color((colors[0] as Color).lightened(0.15), alpha)
	var b := Color((colors[1] as Color).lightened(0.1), alpha)
	var core := Color((colors[2] as Color).lerp(Color.WHITE, 0.5), alpha)
	match kind:
		"beam":
			for w in [[9.0, b], [5.0, a], [2.0, core]]:
				on.draw_line(at + Vector2(-r, r * 0.7), at + Vector2(r, -r * 0.7), w[1], w[0], true)
			on.draw_circle(at + Vector2(-r, r * 0.7), r * 0.32, core)
		"projectile":
			for i in 3:
				on.draw_line(at + Vector2(-r, (i - 1) * r * 0.45 + r * 0.25), at + Vector2(0, (i - 1) * r * 0.3), Color(b, alpha * 0.8), 2.5, true)
			on.draw_circle(at + Vector2(r * 0.35, -r * 0.05), r * 0.62, a)
			on.draw_circle(at + Vector2(r * 0.35, -r * 0.05), r * 0.32, core)
		"burst":
			on.draw_colored_polygon(_star(at, r * 1.1, r * 0.5, 8, 0.2), a)
			on.draw_colored_polygon(_star(at, r * 0.6, r * 0.3, 8, 0.6), core)
		"trail":
			for i in 3:
				var y := (i - 1) * r * 0.55
				on.draw_line(at + Vector2(-r, y), at + Vector2(r * (0.9 - 0.35 * absf(i - 1)), y), [b, a, b][i], 3.0, true)
			on.draw_circle(at + Vector2(r * 0.8, 0), r * 0.22, core)
		"tether":
			on.draw_arc(at + Vector2(-r * 0.2, -r * 0.9), r * 1.5, PI * 0.18, PI * 0.62, 16, a, 3.0, true)
			on.draw_line(at + Vector2(-r, -r), at + Vector2(r, r * 0.2), core, 1.8, true)
			on.draw_circle(at + Vector2(-r, -r) * 0.9, r * 0.24, core)
		"transform":
			on.draw_colored_polygon(_flame(at, r * 1.25), a)
			on.draw_colored_polygon(_flame(at + Vector2(0, r * 0.35), r * 0.7), core)
		"shield":
			on.draw_circle(at, r, Color(a, alpha * 0.3))
			on.draw_arc(at, r, 0, TAU, 28, a, 3.0, true)
			on.draw_arc(at, r * 0.66, -2.6, -1.2, 12, core, 2.5, true)
		"eyes":
			var lid := PackedVector2Array()
			for i in 17:
				lid.append(at + Vector2(cos(PI * i / 16.0) * r * 1.1, -sin(PI * i / 16.0) * r * 0.65))
			for i in range(1, 16):
				lid.append(at + Vector2(-cos(PI * i / 16.0) * r * 1.1, sin(PI * i / 16.0) * r * 0.65))
			on.draw_colored_polygon(lid, a)
			on.draw_circle(at, r * 0.42, core)
			on.draw_circle(at, r * 0.18, Color(b.darkened(0.5), alpha))
		"ground":
			for i in 5:
				var dir := Vector2.from_angle(PI + PI * (i + 0.5) / 5.0) * Vector2(1.1, 0.75)
				on.draw_line(at + Vector2(0, r * 0.6), at + Vector2(0, r * 0.6) + dir * r * 1.2, a if i % 2 == 0 else b, 3.0, true)
			on.draw_line(at + Vector2(-r, r * 0.65), at + Vector2(r, r * 0.65), core, 2.5, true)
		"sky":
			on.draw_circle(at + Vector2(-r * 0.4, -r * 0.45), r * 0.42, b)
			on.draw_circle(at + Vector2(r * 0.3, -r * 0.5), r * 0.55, b)
			on.draw_polyline(PackedVector2Array([at + Vector2(r * 0.2, -r * 0.2), at + Vector2(-r * 0.25, r * 0.4), at + Vector2(r * 0.15, r * 0.35), at + Vector2(-r * 0.2, r * 1.1)]), core, 3.0, true)
		"portal":
			on.draw_arc(at, r, 0.3, TAU - 0.4, 28, a, 4.0, true)
			on.draw_arc(at, r * 0.62, 1.8, TAU + 0.9, 24, b, 3.0, true)
			on.draw_circle(at, r * 0.26, core)
		"wing":
			for k in 3:
				var tip := at + Vector2(r * (1.15 - 0.3 * k), r * (-0.9 + 0.6 * k))
				on.draw_line(at + Vector2(-r * 0.9, r * 0.75), tip, [a, b, a][k], 4.0, true)
			on.draw_polyline(PackedVector2Array([at + Vector2(-r * 0.9, r * 0.75), at + Vector2(-r * 0.35, -r * 0.55), at + Vector2(r * 1.15, -r * 0.9)]), core, 2.5, true)
		"leap":
			on.draw_arc(at + Vector2(0, r * 0.6), r * 0.95, PI, TAU - 0.35, 20, a, 3.0, true)
			on.draw_line(at + Vector2(-r, r * 0.8), at + Vector2(r, r * 0.8), b, 2.5, true)
			on.draw_circle(at + Vector2(r * 0.8, r * 0.05), r * 0.3, core)
		"grab":
			on.draw_circle(at, r * 0.36, core)
			for k in 4:
				var side := Vector2.from_angle(PI * 0.25 + PI * 0.5 * k)
				on.draw_line(at + side * r * 1.2, at + side * r * 0.5, a, 3.0, true)
			on.draw_arc(at, r * 0.8, 0, TAU, 24, b, 2.5, true)
		"heal":
			on.draw_circle(at, r, Color(a, alpha * 0.3))
			on.draw_line(at + Vector2(0, -r * 0.8), at + Vector2(0, r * 0.8), a, 5.0, true)
			on.draw_line(at + Vector2(-r * 0.8, 0), at + Vector2(r * 0.8, 0), a, 5.0, true)
		"clock":
			on.draw_arc(at, r, 0, TAU, 28, a, 3.0, true)
			on.draw_line(at, at + Vector2(0, -r * 0.7), core, 2.5, true)
			on.draw_line(at, at + Vector2(r * 0.5, r * 0.2), core, 2.5, true)
		"strength":
			on.draw_line(at + Vector2(-r * 0.7, 0), at + Vector2(r * 0.7, 0), core, 3.0, true)
			for side in [-1.0, 1.0]:
				on.draw_line(at + Vector2(side * r * 0.6, -r * 0.75), at + Vector2(side * r * 0.6, r * 0.75), a, 4.5, true)
				on.draw_line(at + Vector2(side * r, -r * 0.45), at + Vector2(side * r, r * 0.45), b, 3.5, true)
		_: # aura, ou poder sem efeito declarado
			on.draw_colored_polygon(_flame(at, r * 1.1), a)
			on.draw_circle(at + Vector2(0, r * 0.35), r * 0.36, core)


## A silhueta de uma forma: cabeça, ombros e o halo da cor dela; a que ainda não se sabe é só o contorno.
static func figure(on: CanvasItem, at: Vector2, r: float, color: Color, alpha: float, known: bool) -> void:
	var c := Color(color.lightened(0.2), alpha)
	var body := PackedVector2Array()
	for i in 13:
		body.append(at + Vector2(cos(PI + PI * i / 12.0) * r * 0.95, r * 0.95 + sin(PI + PI * i / 12.0) * r * 0.8))
	if known:
		on.draw_circle(at, r * 1.35, Color(c, alpha * 0.14))
		on.draw_colored_polygon(body, c)
		on.draw_circle(at + Vector2(0, -r * 0.42), r * 0.46, c.lightened(0.25))
	else:
		body.append(body[0])
		on.draw_polyline(body, c, 2.0, true)
		on.draw_arc(at + Vector2(0, -r * 0.42), r * 0.46, 0, TAU, 20, c, 2.0, true)


static func _star(at: Vector2, outer: float, inner: float, points: int, turn: float) -> PackedVector2Array:
	var out := PackedVector2Array()
	for i in points * 2:
		out.append(at + Vector2.from_angle(turn + PI * i / points) * (outer if i % 2 == 0 else inner))
	return out


static func _flame(at: Vector2, r: float) -> PackedVector2Array:
	var out := PackedVector2Array()
	for p in [Vector2(0, -1.0), Vector2(0.28, -0.45), Vector2(0.5, -0.6), Vector2(0.66, 0.1), Vector2(0.5, 0.62), Vector2(0, 0.85), Vector2(-0.5, 0.62),
			Vector2(-0.66, 0.1), Vector2(-0.42, -0.3), Vector2(-0.2, -0.2)]:
		out.append(at + p * r)
	return out
