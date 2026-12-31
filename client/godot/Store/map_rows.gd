extends RefCounted
## #1369: lê o chão que o motor manda em linhas de letras repetidas (`map=rows`): "40a3c" são quarenta células de id 0 e três de id 2.


## célula -> id do terreno.
static func cells(rows: Array) -> Dictionary:
	var out := {}
	_each(rows, func(y: int, from: int, to: int, id: int) -> void:
		for x in range(from, to):
			out[Vector2i(x, y)] = id)
	return out


## célula com água -> true.
static func wet(rows: Array) -> Dictionary:
	var out := {}
	_each(rows, func(y: int, from: int, to: int, id: int) -> void:
		if id != 0:
			for x in range(from, to):
				out[Vector2i(x, y)] = true)
	return out


static func _each(rows: Array, run: Callable) -> void:
	for y in rows.size():
		var x := 0
		var times := 0
		for letter in String(rows[y]).to_ascii_buffer():
			if letter < 58: # um algarismo
				times = times * 10 + letter - 48
				continue
			var to := x + maxi(times, 1)
			run.call(y, x, to, letter - 97)
			x = to
			times = 0
