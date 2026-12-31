extends RefCounted
## #1103: a vaga de quem está dentro de um prédio, visto da rua: o corpo inteiro do lado de dentro das paredes de fora. Quem divide a célula vai junto
## para dentro (a distância entre eles fica); quem dorme deita ao longo do lado em que a casa tem lugar. Só desenho: a célula é a do motor.
## A conta é feita quando a vaga muda (chegou, saiu, deitou, levantou), nunca por quadro.

const REACH := 0.43 ## células do eixo do corpo ao que ele alcança de pé ou sentado, em qualquer rumo
const LIE_LONG := 0.62 ## deitado: do meio do corpo aos pés ou à cabeça
const LIE_WIDE := 0.30
const FAR := 3 ## células que se olham para cada lado


## Quantas células do mesmo prédio há de `cell` para o lado `step`, sem contar ela.
static func _free(walls: Dictionary, cell: Vector2i, step: Vector2i) -> int:
	var here: int = walls[cell]
	var n := 0
	while n < FAR and int(walls.get(cell + step * (n + 1), -1)) == here:
		n += 1
	return n


## O rumo de quem deita na célula: ao longo do lado mais comprido da casa ali.
static func lie_yaw(walls: Dictionary, cell: Vector2i) -> float:
	var x := _free(walls, cell, Vector2i.RIGHT) + _free(walls, cell, Vector2i.LEFT)
	var y := _free(walls, cell, Vector2i.DOWN) + _free(walls, cell, Vector2i.UP)
	return PI / 2.0 if x > y else 0.0


## As vagas `offsets` (id -> do centro da célula, em unidades) levadas para dentro; `lying`: os ids de quem dorme, com o rumo `yaw`.
static func fit(offsets: Dictionary, walls: Dictionary, cell: Vector2i, lying: Dictionary, yaw: float, unit: float) -> Dictionary:
	var left := _free(walls, cell, Vector2i.LEFT)
	var right := _free(walls, cell, Vector2i.RIGHT)
	var up := _free(walls, cell, Vector2i.UP)
	var down := _free(walls, cell, Vector2i.DOWN)
	var lo := Vector2(-INF, -INF) # quanto o grupo tem de andar, no mínimo e no máximo, para todos caberem
	var hi := Vector2(INF, INF)
	var rooms := {}
	for id in offsets:
		var half := Vector2(REACH, REACH)
		if lying.has(id):
			half = Vector2(LIE_WIDE, LIE_LONG) if yaw == 0.0 else Vector2(LIE_LONG, LIE_WIDE)
		var from := (Vector2(-0.5 - left, -0.5 - up) + half) * unit
		var to := (Vector2(0.5 + right, 0.5 + down) - half) * unit
		var middle := (from + to) * 0.5 # a casa mais estreita que o corpo: no meio dela
		rooms[id] = [from.min(middle), to.max(middle)]
		var at := Vector2(offsets[id].x, offsets[id].z)
		lo = lo.max(rooms[id][0] - at)
		hi = hi.min(rooms[id][1] - at)
	var move := Vector2.ZERO
	for k in 2:
		move[k] = clampf(0.0, lo[k], hi[k]) if lo[k] <= hi[k] else (lo[k] + hi[k]) * 0.5
	var out := {}
	for id in offsets:
		var at := (Vector2(offsets[id].x, offsets[id].z) + move).clamp(rooms[id][0], rooms[id][1])
		var half := Vector2(REACH, REACH)
		if lying.has(id):
			half = Vector2(LIE_WIDE, LIE_LONG) if yaw == 0.0 else Vector2(LIE_LONG, LIE_WIDE)
		at = (_off_the_notch(at / unit, half, walls, cell) * unit).clamp(rooms[id][0], rooms[id][1])
		out[id] = Vector3(at.x, offsets[id].y, at.y)
	return out


## Na casa em L a célula da diagonal pode ser rua: o corpo sai de cima dela pelo lado mais curto. Tudo em células, do centro de `cell`.
static func _off_the_notch(at: Vector2, half: Vector2, walls: Dictionary, cell: Vector2i) -> Vector2:
	var here: int = walls[cell]
	for turn in 3:
		var worst := Vector2.ZERO
		for y in range(roundi(at.y - half.y), roundi(at.y + half.y) + 1):
			for x in range(roundi(at.x - half.x), roundi(at.x + half.x) + 1):
				if int(walls.get(cell + Vector2i(x, y), -1)) == here:
					continue
				var over := half + Vector2(0.5, 0.5) - (at - Vector2(x, y)).abs()
				if minf(over.x, over.y) <= 0.0001 or minf(over.x, over.y) <= worst.length():
					continue
				worst = Vector2(over.x * (1.0 if at.x >= x else -1.0), 0.0) if over.x < over.y else Vector2(0.0, over.y * (1.0 if at.y >= y else -1.0))
		if worst == Vector2.ZERO:
			break
		at += worst
	return at
