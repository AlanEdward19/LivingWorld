extends RefCounted
## #540: a forma da casa (altura da parede de fora, perfil do telhado, acabamento) pelo que o motor manda: função, andares, planta,
## material e período do mundo; o que ele não diz sai do id do prédio (mesma casa, mesma forma sempre). O número de andares é o do motor:
## na casa rural o último andar fica SOB o telhado (sótão com janela na empena), por isso ela se lê como casa baixa e continua com dois
## andares por dentro. Telhado = perfil (z ao longo do vão, y acima da parede) levado ao longo da cumeeira; a empena é parede.
## Cada malha nasce uma vez por medida e fica guardada (o lote do quadrado, `building_batches.gd`, junta tudo num desenho).

const Palette := preload("res://Scenes/render/palette.gd")
const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")

const THATCH := Color("a58d58")
const SHINGLE := Color("6d5c4a")
const SLATE := Color("5f6670")
const PLASTER: Array[Color] = [Color("ddd0b4"), Color("d3c19c"), Color("e2dccb"), Color("cfae8a")]
const MODERN_WALLS: Array[Color] = [Color("dcd8cf"), Color("c4b7a2"), Color("b9c2c4"), Color("d0b59c"), Color("a9b39c")]
const TIMBER := Color("4e3a2b")

## Forma -> {loft: quanto do último andar fica acima da parede (0 = telhado sobre andares inteiros), rise: altura do telhado pelo vão,
## eave: beiral em metros, thick: espessura em metros, roof, walls: planks (tábua) | timber (enxaimel) | plaster (reboco) | plain}.
const FORMS := {
	"thatched": {"loft": 0.72, "rise": 0.5, "eave": 0.45, "thick": 0.32, "roof": THATCH, "walls": "plaster"},
	"cottage": {"loft": 0.62, "rise": 0.46, "eave": 0.35, "thick": 0.14, "roof": SHINGLE, "walls": "planks"},
	"saltbox": {"loft": 0.0, "rise": 0.34, "eave": 0.3, "thick": 0.14, "roof": SHINGLE, "walls": "planks"},
	"timbered": {"loft": 0.0, "rise": 0.42, "eave": 0.35, "thick": 0.14, "roof": Palette.ROOFS[0], "walls": "timber"},
	"hipped": {"loft": 0.0, "rise": 0.3, "eave": 0.4, "thick": 0.14, "roof": Palette.ROOFS[3], "walls": "plaster"},
	"gambrel": {"loft": 0.55, "rise": 0.52, "eave": 0.3, "thick": 0.14, "roof": SLATE, "walls": "timber"},
	"flat": {"loft": 0.0, "rise": 0.0, "eave": 0.0, "thick": 0.2, "roof": Color("8a8781"), "walls": "modern"},
	"shed": {"loft": 0.0, "rise": 0.16, "eave": 0.35, "thick": 0.14, "roof": SLATE, "walls": "modern"},
	"gable": {"loft": 0.0, "rise": 0.3, "eave": 0.3, "thick": 0.14, "roof": Palette.ROOFS[0], "walls": "plain"},
}
const OLD_SMALL: Array[String] = ["thatched", "cottage", "timbered", "saltbox"]
const OLD_LARGE: Array[String] = ["hipped", "timbered", "gambrel", "cottage"]
const NEW_HOMES: Array[String] = ["gable", "flat", "hipped", "shed"]
const SMALL_CELLS := 28 ## até aqui (células de planta) a casa antiga é das pequenas; a do motor cresce com os moradores e a posse

const SETBACK := 0.004 ## #965: a parede da divisa recua um fio onde há janela acima da vizinha: o vidro aparece sem passar da linha

static var _meshes: Dictionary = {} ## "forma|medidas" -> {roof, gable}


## A forma do prédio: casa (e o tipo -1, a casa inicial) varia; celeiro tem telhado de quatro quedas; o resto é duas águas com a altura e a
## cor da função (`building_dress.BODIES`). `cells` = células da planta; ids seguidos caem em formas diferentes (passo áureo).
static func pick(id: int, style: String, starter: bool, cells: int, floors: int, era: String) -> String:
	if style == "farm":
		return "gambrel"
	if not (style == "dwelling" or (starter and style == "")):
		return "gable"
	var options: Array[String] = NEW_HOMES if era == "modern" else (OLD_SMALL if cells <= SMALL_CELLS else OLD_LARGE)
	var form := options[int(roll(id, 0) * options.size()) % options.size()]
	return "timbered" if floors < 2 and era != "modern" and form == "gambrel" else form


## Sorteio estável 0..1 do prédio: a sequência áurea espalha ids vizinhos (oito casas seguidas nunca caem todas na mesma forma).
static func roll(id: int, salt: int) -> float:
	return fposmod(absf(float(id)) * 0.6180339887 + salt * 0.381966, 1.0)


## {form, wall_top, rise, eave, thick, roof, finish, axis_x, along, span, profile}: as medidas em unidades do mundo. `pitch` > 0 = a
## altura do telhado que a função pede (oficina, templo); `floor_h` = altura do andar do motor; `size` = planta (células).
static func shape(form: String, size: Vector2i, floors: int, floor_h: float, pitch: float, unit: float, id: int, full := false) -> Dictionary:
	var spec: Dictionary = FORMS[form]
	var axis_x := size.x >= size.y
	var along := float(size.x if axis_x else size.y)
	var span := float(size.y if axis_x else size.x)
	var top := floors * floor_h
	var loft: float = float(spec.loft) if floors >= 2 and not full else 0.0 # #1365: `full` = o último andar de pé
	var wall_top := top - loft * floor_h
	var rise := pitch if pitch > 0.0 else span * float(spec.rise)
	if loft > 0.0: # o sótão tem de caber: a cumeeira passa do teto do último andar
		rise = maxf(rise, loft * floor_h + 0.3 * unit)
	var half := span / 2.0
	var profile := PackedVector2Array()
	match form:
		"saltbox": # a água de trás é comprida e baixa; a cumeeira fica para a frente
			profile = PackedVector2Array([Vector2(-half, 0), Vector2((0.3 if roll(id, 3) < 0.5 else -0.3) * half, rise), Vector2(half, 0)])
		"gambrel":
			profile = PackedVector2Array([Vector2(-half, 0), Vector2(-half * 0.62, rise * 0.64), Vector2(0, rise), Vector2(half * 0.62, rise * 0.64), Vector2(half, 0)])
		"shed":
			var sign := 1.0 if roll(id, 3) < 0.5 else -1.0
			profile = PackedVector2Array([Vector2(-half, rise * (0.5 - sign * 0.5)), Vector2(half, rise * (0.5 + sign * 0.5))])
		"flat":
			profile = PackedVector2Array([Vector2(-half, 0), Vector2(half, 0)])
			rise = 0.0
		_:
			profile = PackedVector2Array([Vector2(-half, 0), Vector2(0, rise), Vector2(half, 0)])
	return {"form": form, "wall_top": wall_top, "rise": rise, "eave": float(spec.eave) * unit, "thick": float(spec.thick) * unit,
		"finish": String(spec.walls), "roof": spec.roof, "axis_x": axis_x, "along": along, "span": span, "profile": profile}


## A altura do telhado por dentro (acima da parede) num ponto da planta, medido do centro: `u` ao longo da cumeeira, `v` pelo vão.
static func roof_at(made: Dictionary, u: float, v: float) -> float:
	var profile: PackedVector2Array = made.profile
	var y := 0.0
	for i in profile.size() - 1:
		if v >= profile[i].x and v <= profile[i + 1].x:
			y = lerpf(profile[i].y, profile[i + 1].y, (v - profile[i].x) / maxf(profile[i + 1].x - profile[i].x, 0.0001))
			break
	if made.form == "hipped": # as cabeceiras também descem
		y = minf(y, (float(made.along) / 2.0 - absf(u)) / (float(made.span) / 2.0) * float(made.rise))
	return maxf(y, 0.0)


## Até onde a parede sobe naquele trecho: na empena segue o telhado; nas outras, a altura da parede.
static func wall_reach(made: Dictionary, on_gable: bool, v: float) -> float:
	return float(made.wall_top) + (roof_at(made, 0.0, v) if on_gable and made.form != "hipped" else 0.0)


## O ponto mais alto da casa (cumeeira ou platibanda).
static func top_of(made: Dictionary) -> float:
	return float(made.wall_top) + (meshes(made).roof as Mesh).get_aabb().end.y


## As malhas do telhado e da empena (centro da planta na origem, y = 0 no alto da parede, cumeeira no eixo x): {roof, gable|null}.
static func meshes(made: Dictionary) -> Dictionary:
	var key := "%s|%d|%d|%d|%d|%d|%s|%d" % [made.form, roundi(made.along * 1000.0), roundi(made.span * 1000.0), roundi(made.rise * 1000.0),
		roundi(made.thick * 1000.0), roundi(made.eave * 1000.0), made.profile, made.get("flush", 0)]
	if _meshes.has(key):
		return _meshes[key]
	var out := {"roof": null, "gable": null}
	if made.form == "hipped":
		out.roof = _hip(made)
	elif made.form == "flat":
		out.roof = _flat(made)
	else:
		out.roof = _sheet(made)
		out.gable = _gable(made)
	_meshes[key] = out
	return out


# --- malhas (triângulos soltos, normal por face) ------------------------------------------------------------------------------------

static func _quad(v: PackedVector3Array, n: PackedVector3Array, a: Vector3, b: Vector3, c: Vector3, d: Vector3, out: Vector3) -> void:
	_tri(v, n, a, b, c, out)
	_tri(v, n, a, c, d, out)


## Face para o lado `out` (o Godot desenha a face horária vista de fora).
static func _tri(v: PackedVector3Array, n: PackedVector3Array, a: Vector3, b: Vector3, c: Vector3, out: Vector3) -> void:
	var normal := (c - a).cross(b - a)
	if normal.length_squared() < 1e-12:
		return
	normal = normal.normalized()
	if normal.dot(out) < 0.0:
		normal = -normal
		var swap := b
		b = c
		c = swap
	v.append_array([a, b, c])
	n.append_array([normal, normal, normal])


static func _mesh(v: PackedVector3Array, n: PackedVector3Array) -> ArrayMesh:
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = v
	arrays[Mesh.ARRAY_NORMAL] = n
	var mesh := MeshArrays.mesh_from(arrays)
	mesh.set_meta(Merge.SHARED, true)
	return mesh


## #845: o beiral `eave` do lado `bit` (`made.flush`, party_walls.gd): nenhum onde a casa está colada a outra.
static func _out(made: Dictionary, bit: int, eave: float) -> float:
	return 0.0 if int(made.get("flush", 0)) & bit != 0 else eave


## A folha do telhado: o perfil com espessura, beiral dos dois lados e nas empenas.
static func _sheet(made: Dictionary) -> ArrayMesh:
	var v := PackedVector3Array()
	var n := PackedVector3Array()
	var under: PackedVector2Array = (made.profile as PackedVector2Array).duplicate()
	var last := under.size() - 1
	var eave: float = made.eave
	under[0] += (under[0] - under[1]).normalized() * _out(made, 4, eave)
	under[last] += (under[last] - under[last - 1]).normalized() * _out(made, 8, eave)
	var over := PackedVector2Array()
	for p in under:
		over.append(p + Vector2(0, made.thick))
	var x0: float = -made.along / 2.0 - _out(made, 1, eave * 0.8)
	var x1: float = made.along / 2.0 + _out(made, 2, eave * 0.8)
	for i in last:
		var normal := Vector2(-(under[i + 1].y - under[i].y), under[i + 1].x - under[i].x)
		var up := Vector3(0, normal.y, normal.x)
		_quad(v, n, _p(x0, over[i]), _p(x1, over[i]), _p(x1, over[i + 1]), _p(x0, over[i + 1]), up)
		_quad(v, n, _p(x0, under[i]), _p(x1, under[i]), _p(x1, under[i + 1]), _p(x0, under[i + 1]), -up)
		for side: float in [-1.0, 1.0]:
			var x := x0 if side < 0.0 else x1
			_quad(v, n, _p(x, under[i]), _p(x, over[i]), _p(x, over[i + 1]), _p(x, under[i + 1]), Vector3(side, 0, 0))
	_quad(v, n, _p(x0, under[0]), _p(x1, under[0]), _p(x1, over[0]), _p(x0, over[0]), Vector3(0, 0, -1))
	_quad(v, n, _p(x0, under[last]), _p(x1, under[last]), _p(x1, over[last]), _p(x0, over[last]), Vector3(0, 0, 1))
	return _mesh(v, n)


static func _p(x: float, at: Vector2) -> Vector3:
	return Vector3(x, at.y, at.x)


## As duas empenas: a parede acima do beiral, fechada pelo perfil (maciça, com a espessura da parede).
static func _gable(made: Dictionary) -> ArrayMesh:
	var v := PackedVector3Array()
	var n := PackedVector3Array()
	var profile: PackedVector2Array = made.profile
	var wall := 0.22
	for side: float in [-1.0, 1.0]:
		var outer: float = side * (made.along / 2.0 - (SETBACK if int(made.get("flush", 0)) & (1 if side < 0.0 else 2) != 0 else 0.0))
		var inner: float = side * (made.along / 2.0 - wall)
		for i in profile.size() - 1:
			var a := profile[i]
			var b := profile[i + 1]
			for face: Array in [[outer, side], [inner, -side]]:
				_quad(v, n, _p(face[0], Vector2(a.x, 0)), _p(face[0], a), _p(face[0], b), _p(face[0], Vector2(b.x, 0)), Vector3(face[1], 0, 0))
	if made.form == "shed": # o lado alto também tem parede até o telhado
		for end in [profile[0], profile[profile.size() - 1]]:
			if end.y > 0.0:
				var half: float = made.along / 2.0
				_quad(v, n, _p(-half, Vector2(end.x, 0)), _p(half, Vector2(end.x, 0)), _p(half, end), _p(-half, end), Vector3(0, 0, signf(end.x)))
	return _mesh(v, n)


## Quatro águas: a cumeeira encurta metade do vão em cada cabeceira (planta quadrada = pirâmide). #845: no lado colado a um vizinho
## (`flush`) a água acaba na parede; as outras seguem no mesmo plano até o beiral delas, por isso a borda dobra no canto da parede.
static func _hip(made: Dictionary) -> ArrayMesh:
	var v := PackedVector3Array()
	var n := PackedVector3Array()
	var half: float = made.span / 2.0
	var along: float = made.along / 2.0
	var slope: float = made.rise / half
	var t: float = made.thick
	var ridge: float = maxf(0.0, along - half)
	var r0 := Vector3(-ridge, made.rise + t, 0)
	var r1 := Vector3(ridge, made.rise + t, 0)
	var outs := [_out(made, 4, made.eave), _out(made, 2, made.eave), _out(made, 8, made.eave), _out(made, 1, made.eave)] # os lados: -z, +x, +z, -x
	var low: float = -float(outs.max()) * slope
	# cada quina entre o lado i - 1 e o i: [a quina da borda, onde as duas águas se encontram]; iguais quando os dois beirais são iguais
	var corners: Array = []
	for i in 4:
		var sx := 1.0 if i in [1, 2] else -1.0
		var sz := 1.0 if i in [2, 3] else -1.0
		var ox: float = outs[1 if sx > 0.0 else 3]
		var oz: float = outs[2 if sz > 0.0 else 0]
		corners.append([Vector3(sx * (along + ox), t - maxf(ox, oz) * slope, sz * (half + oz)), Vector3(sx * along, t, sz * half)])
	for i in 4:
		var a: Array = corners[i]
		var b: Array = corners[(i + 1) % 4]
		var out: float = outs[i]
		var bent_a: bool = outs[(i + 3) % 4] != out
		var bent_b: bool = outs[(i + 1) % 4] != out
		var from: Vector3 = a[1] if bent_a and out == 0.0 else a[0]
		var to: Vector3 = b[1] if bent_b and out == 0.0 else b[0]
		var face := PackedVector3Array([from, to])
		if bent_b and out > 0.0:
			face.append(b[1])
		for top: Vector3 in [[r1, r0], [r1], [r0, r1], [r0]][i]:
			face.append(top)
		if bent_a and out > 0.0:
			face.append(a[1])
		var away: Vector3 = [Vector3(0, 1, -1), Vector3(1, 1, 0), Vector3(0, 1, 1), Vector3(-1, 1, 0)][i]
		for k in range(1, face.size() - 1):
			_tri(v, n, face[0], face[k], face[k + 1], away)
		var side := Vector3(away.x, 0, away.z)
		_edge(v, n, from, to, low if out > 0.0 else 0.0, side)
		if bent_a and out == 0.0: # o corte do beiral do lado, visto de lá
			_edge(v, n, a[0], from, low, side)
		if bent_b and out == 0.0:
			_edge(v, n, to, b[0], low, side)
	var x0: float = -along - outs[3]
	var x1: float = along + outs[1]
	var z0: float = -half - outs[0]
	var z1: float = half + outs[2]
	_quad(v, n, Vector3(x0, low, z0), Vector3(x1, low, z0), Vector3(x1, low, z1), Vector3(x0, low, z1), Vector3.DOWN)
	return _mesh(v, n)


## A testa do telhado entre dois pontos da borda, até a altura `low`.
static func _edge(v: PackedVector3Array, n: PackedVector3Array, a: Vector3, b: Vector3, low: float, out: Vector3) -> void:
	_quad(v, n, a, b, Vector3(b.x, low, b.z), Vector3(a.x, low, a.z), out)


## Laje com platibanda.
static func _flat(made: Dictionary) -> ArrayMesh:
	var v := PackedVector3Array()
	var n := PackedVector3Array()
	var x0: float = -made.along / 2.0 - _out(made, 1, 0.04)
	var x1: float = made.along / 2.0 + _out(made, 2, 0.04)
	var z0: float = -made.span / 2.0 - _out(made, 4, 0.04)
	var z1: float = made.span / 2.0 + _out(made, 8, 0.04)
	var rim: float = made.thick * 2.4
	var w := 0.18
	var slab: float = made.thick * 0.5
	_quad(v, n, Vector3(x0, slab, z0), Vector3(x1, slab, z0), Vector3(x1, slab, z1), Vector3(x0, slab, z1), Vector3.UP)
	for side: float in [-1.0, 1.0]:
		var z := z0 if side < 0.0 else z1
		var zi := z - w * side
		var x := x0 if side < 0.0 else x1
		var xi := x - w * side
		_quad(v, n, Vector3(x0, 0, z), Vector3(x1, 0, z), Vector3(x1, rim, z), Vector3(x0, rim, z), Vector3(0, 0, side))
		_quad(v, n, Vector3(x0, 0, zi), Vector3(x1, 0, zi), Vector3(x1, rim, zi), Vector3(x0, rim, zi), Vector3(0, 0, -side))
		_quad(v, n, Vector3(x0, rim, z), Vector3(x1, rim, z), Vector3(x1, rim, zi), Vector3(x0, rim, zi), Vector3.UP)
		_quad(v, n, Vector3(x, 0, z0), Vector3(x, 0, z1), Vector3(x, rim, z1), Vector3(x, rim, z0), Vector3(side, 0, 0))
		_quad(v, n, Vector3(xi, 0, z0), Vector3(xi, 0, z1), Vector3(xi, rim, z1), Vector3(xi, rim, z0), Vector3(-side, 0, 0))
		_quad(v, n, Vector3(x, rim, z0), Vector3(x, rim, z1), Vector3(xi, rim, z1), Vector3(xi, rim, z0), Vector3.UP)
	return _mesh(v, n)


## A cor do telhado e da parede desta casa: a da forma, com um tom por prédio (cinco degraus: poucos materiais para a cidade toda).
static func toned(base: Color, id: int, salt: int) -> Color:
	var step := floorf(roll(id, salt) * 5.0) / 4.0 # 0..1
	return Palette.muted(base.lightened((step - 0.5) * 0.16) if step >= 0.5 else base.darkened((0.5 - step) * 0.2))


## A cor da parede: pedra continua pedra e madeira continua madeira (o material é do motor); o acabamento diz como a madeira se veste.
static func wall_color(finish: String, base: Color, stone: bool, id: int) -> Color:
	if finish == "modern":
		return toned(MODERN_WALLS[int(roll(id, 2) * MODERN_WALLS.size()) % MODERN_WALLS.size()], id, 4)
	if stone:
		return toned(base, id, 4)
	if finish in ["timber", "plaster"]:
		return PLASTER[int(roll(id, 2) * PLASTER.size()) % PLASTER.size()]
	return toned(base.darkened(0.12) if finish == "planks" else base, id, 4)


const SHUTTERS: Array[Color] = [Color("5a6b4e"), Color("6d4a38"), Color("4f6272"), Color("8a6a3e")]


static func shutter_color(id: int) -> Color:
	return SHUTTERS[int(roll(id, 5) * SHUTTERS.size()) % SHUTTERS.size()]


## A largura do telhado (por dentro) a `y` acima da parede: o tamanho do tirante da empena (perfis simétricos).
static func width_at(made: Dictionary, y: float) -> float:
	var profile: PackedVector2Array = made.profile
	for i in profile.size() - 1:
		if y >= profile[i].y and y <= profile[i + 1].y and profile[i + 1].y > profile[i].y:
			return absf(lerpf(profile[i].x, profile[i + 1].x, (y - profile[i].y) / (profile[i + 1].y - profile[i].y))) * 2.0
	return 0.0
