extends RefCounted
## #692: os desenhos do painel de poderes, feitos de traço: um por `kind` de efeito, nas cores do dado. Nenhuma imagem.

## #1361: o desenho que diz o que o poder faz, pela família do efeito do motor. Os que movem o corpo valem mais que o efeito visual deles (o rastro de um voo é um voo).
const MOVES := {"movement.sprint": "run", "movement.speed-multiplier": "run", "movement.leap": "leap", "movement.ascend": "wings", "movement.flight": "wings",
	"movement.climb": "climb", "movement.tether": "tether", "movement.glide": "wings", "multiverse.cross": "portal", "multiverse.jump": "portal", "multiverse.tear": "portal", "multiverse.mend": "portal"}
const DOES := {"combat.beam": "beam", "combat.projectile": "projectile", "combat.burst": "burst", "combat.strike": "fist", "combat.grab": "fist", "attribute.strength": "fist",
	"combat.resist": "shield", "perception.see-through": "eyes", "attribute.perception": "eyes", "combat.danger-sense": "eyes", "movement.trail": "trail", "health": "heal"}


## O desenho de um poder: `shown` é o `kind` do efeito visual que o dado lhe deu ("" = nenhum).
static func kind_of(effects: Variant, shown: String) -> String:
	var heads: Array[String] = []
	for token in effects if effects is Array else []:
		heads.append(String(token).get_slice(":", 0))
	for head in heads:
		if MOVES.has(head):
			return MOVES[head]
	if shown != "":
		return shown
	for head in heads:
		if DOES.has(head):
			return DOES[head]
		if head.begins_with("mind."):
			return "mind"
	return ""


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
		"run": # quem corre, inclinado, com o vento atrás
			_limbs(on, at, r, [[Vector2(0.35, -0.55), Vector2(-0.1, 0.15)], [Vector2(-0.1, 0.15), Vector2(0.5, 0.4), Vector2(0.35, 1.0)], [Vector2(-0.1, 0.15), Vector2(-0.45, 0.6), Vector2(-1.0, 0.55)],
				[Vector2(0.25, -0.4), Vector2(0.75, -0.05), Vector2(1.05, -0.35)], [Vector2(0.25, -0.4), Vector2(-0.35, -0.4), Vector2(-0.5, 0.0)]], a)
			on.draw_circle(at + Vector2(0.58, -0.88) * r, r * 0.27, core)
			for i in 3:
				on.draw_line(at + Vector2(-1.25, -0.75 + i * 0.38) * r, at + Vector2(-0.75 + i * 0.05, -0.75 + i * 0.38) * r, b, 2.0, true)
		"leap": # quem salta, com o arco do salto embaixo
			_limbs(on, at, r, [[Vector2(0.1, -0.55), Vector2(0.0, 0.05)], [Vector2(0.0, 0.05), Vector2(0.55, 0.05), Vector2(0.5, 0.5)], [Vector2(0.0, 0.05), Vector2(-0.4, 0.35), Vector2(-0.75, 0.2)],
				[Vector2(0.1, -0.45), Vector2(0.6, -0.95)], [Vector2(0.1, -0.45), Vector2(-0.45, -0.8)]], a)
			on.draw_circle(at + Vector2(0.14, -0.92) * r, r * 0.27, core)
			on.draw_arc(at + Vector2(0, r * 1.35), r * 0.95, PI * 1.12, PI * 1.88, 16, b, 2.5, true)
		"wings":
			for side: float in [-1.0, 1.0]:
				for i in 3:
					on.draw_polyline(PackedVector2Array([at + Vector2(side * 0.12, -0.1 + i * 0.28) * r, at + Vector2(side * (0.75 - i * 0.12), -0.75 + i * 0.42) * r,
						at + Vector2(side * (1.25 - i * 0.25), -0.55 + i * 0.5) * r]), a if i != 1 else b, 3.0, true)
			on.draw_line(at + Vector2(0, -r * 0.5), at + Vector2(0, r * 0.8), core, 3.0, true)
		"climb":
			on.draw_line(at + Vector2(0.75, -1.1) * r, at + Vector2(0.75, 1.1) * r, b, 4.0, true)
			_limbs(on, at, r, [[Vector2(-0.1, -0.35), Vector2(-0.15, 0.35)], [Vector2(-0.1, -0.3), Vector2(0.65, -0.75)], [Vector2(-0.1, -0.2), Vector2(0.65, -0.05)],
				[Vector2(-0.15, 0.35), Vector2(0.25, 0.25), Vector2(0.65, 0.5)], [Vector2(-0.15, 0.35), Vector2(0.1, 0.75), Vector2(0.65, 1.0)]], a)
			on.draw_circle(at + Vector2(-0.12, -0.72) * r, r * 0.27, core)
		"fist":
			for i in 4:
				on.draw_circle(at + Vector2(-0.6 + i * 0.4, -0.35) * r, r * 0.28, a)
			on.draw_rect(Rect2(at + Vector2(-0.85, -0.3) * r, Vector2(1.7, 0.85) * r), a)
			on.draw_line(at + Vector2(-0.7, 0.05) * r, at + Vector2(0.45, 0.05) * r, b, 4.0, true)
			on.draw_rect(Rect2(at + Vector2(-0.5, 0.55) * r, Vector2(1.0, 0.45) * r), core)
		"mind":
			for i in 3:
				on.draw_arc(at, r * (0.35 + 0.35 * i), -PI * 0.8, -PI * 0.2, 14, [core, a, b][i], 3.0, true)
			on.draw_circle(at + Vector2(0, r * 0.35), r * 0.4, a)
		"heal":
			on.draw_rect(Rect2(at + Vector2(-0.3, -1.0) * r, Vector2(0.6, 2.0) * r), a)
			on.draw_rect(Rect2(at + Vector2(-1.0, -0.3) * r, Vector2(2.0, 0.6) * r), a)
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


## Os traços de um corpo: cada linha é um membro, em partes de `r`.
static func _limbs(on: CanvasItem, at: Vector2, r: float, lines: Array, color: Color) -> void:
	for line: Array in lines:
		var points := PackedVector2Array()
		for point: Vector2 in line:
			points.append(at + point * r)
		on.draw_polyline(points, color, 3.2, true)
		for point in points:
			on.draw_circle(point, 1.6, color)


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
