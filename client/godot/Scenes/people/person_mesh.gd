extends RefCounted
## #1188: monta a malha de uma pessoa a partir do molde: soma os traços, corta manga, barra e membro perdido, põe curativo e junta tudo em
## duas superfícies (corpo e roupa; cabelo). Só contas em listas: roda numa linha de trabalho, fora do quadro.

const Mold := preload("res://Scenes/people/person_mold.gd")
const Sewing := preload("res://Scenes/people/garb_sewing.gd")
const UPPER := 0.283
const FORE := 0.252
const ARM := 0.733038 ## 42 graus: o braço aberto do molde
const HIP_Y := 0.915
const KNEE_Y := 0.495
const ANKLE_Y := 0.084
const SKIN := 0.0
const BACK := 5.0 / 255.0 ## #1534: somado à cor que diz a parte: o ponto está nas costas (não muda a parte, que o shader arredonda)
const LINEN := 12.0 / 16.0
const ERR := [0.004, 0.018] ## metros que o nível médio e o de longe podem errar: o motor troca quando isso cabe em ~1 pixel


static func pieces_of(form: Dictionary) -> Array:
	var top := String(form.top)
	var out := ["head", "eyes", "teeth", "ears", "hands", "top_" + top, "trim_" + top]
	if _bare(form):
		out.append("arms")
	if form.belt and Mold.pieces.has("belt_" + top):
		out.append("belt_" + top)
	if form.apron:
		out.append("apron_dress" if top == "dress" else "apron_tunic_bib")
	out.append_array(["pants_boots", "boots", "boot_top"] if form.boots else ["pants_shoes", "shoes"])
	if String(form.hat) != "":
		out.append("hat_" + String(form.hat))
	out.append_array(form.get("extra", [])) # #1371: as peças costuradas
	return out


static func _bare(form: Dictionary) -> bool:
	return float(form.sleeve) < 1.85 or String(form.top) in ["tee", "smock"] or _has_arm_wound(form)


static func _has_arm_wound(form: Dictionary) -> bool:
	return form.missing.any(func(m): return m.limb == "arm")


## Os lugares dos ossos no molde para os traços desta pessoa.
static func joints(form: Dictionary) -> PackedVector3Array:
	var out := Mold.rest.duplicate()
	for t in form.traits:
		var d = Mold.move.get(t)
		if d != null:
			for i in out.size():
				out[i] += d[i] * float(form.traits[t])
	return out


const COARSE := [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 9, 9, 9, 13, 14, 15, 15, 15, 15, 19, 20, 21, 22, 23, 24, 4, 4, 4, 4, 4, 4, 4, 4, 4]


static func build(form: Dictionary, level := 0) -> Dictionary:
	form["level"] = level
	Mold.load_once()
	var j := joints(form)
	var bands := [] # as faixas da cabeça: o cabelo assenta sob elas
	var body := _join(form, j, pieces_of(form) + ["hair_" + String(form.cut), "beard_" + String(form.beard)], level, bands)
	if level > 1: # de longe o rosto e os dedos vão com a cabeça e a mão: 17 ossos a menos por pessoa
		var bone: PackedInt32Array = body.bone
		for i in bone.size():
			bone[i] = COARSE[bone[i]]
		body.bone = bone
	return {"body": body, "joints": j, "coarse": level > 1}


static func _join(form: Dictionary, j: PackedVector3Array, names: Array, p_level: int, bands: Array) -> Dictionary:
	var spot := PackedVector2Array() # #1534: onde cada ponto está no corpo parado, só de quem veste roupa desenhada (a de hoje)
	var p := PackedVector3Array(); var n := PackedVector3Array(); var uv := PackedVector2Array(); var c := PackedColorArray()
	var bone := PackedInt32Array(); var weight := PackedFloat32Array()
	var tris := [PackedInt32Array(), PackedInt32Array(), PackedInt32Array()]
	var cloth := {} # o relevo da roupa de cima pronta: o cinto e a barba assentam nela, de qualquer volume e em qualquer nível
	for name in names:
		var m = Mold.pieces.get(name)
		if m == null:
			m = Sewing.piece(String(name))
		var level := p_level - 1 if String(name).begins_with("belt") and p_level in [1, 2] else p_level # o cinto é barato, e simplificado ondula
		if m == null:
			continue
		var count: int = m.n if level == 0 else (m.mid if level == 1 else m.far if level == 2 else m.last)
		if count == 0:
			continue
		var a: PackedVector3Array = m.p.slice(0, count)
		var an: PackedVector3Array = m.nrm.slice(0, count)
		for t in m.traits:
			var k := float(form.traits.get(t, 0.0))
			if k == 0.0:
				continue
			var d: Array = m.traits[t]
			var at: PackedInt32Array = d[0]; var dp: PackedVector3Array = d[1]; var dn: PackedVector3Array = d[2]
			for i in at.size():
				var v := at[i]
				if v >= count:
					break # os índices vêm em ordem
				a[v] += dp[i] * k
				an[v] += dn[i] * k
		var col: PackedColorArray = m.col.slice(0, count)
		var ix := [m.tris[0], m.tris[1], PackedInt32Array()] # a cheia só se usa de perto: a de longe nunca entraria no lugar dela
		if p_level > 0: # um nível só: se uma peça levasse os seus, a placa trocava a pessoa inteira por ela (sobrava o cinto no ar)
			ix = [m.tris[level], PackedInt32Array(), PackedInt32Array()]
		if bool(form.get("drawn", false)):
			var clothes := String(name).begins_with("top_") or String(name).begins_with("pants")
			spot.resize(p.size()) # as faixas de curativo entram depois da peça, sem lugar
			for i in count:
				var at: Vector3 = m.p[i]
				spot.append(Vector2(at.x, at.y) if clothes else Vector2.ZERO)
				if clothes and an[i].z < 0.0 and at.z < 0.01:
					col[i].r += BACK
		_tailor(form, j, String(name), a, an, col, ix, level)
		if String(name).begins_with("top_"):
			cloth = {"p": a, "ix": ix[0] + ix[1] + ix[2]}
			cloth["over"] = a if level < 2 else _filled(a, ix[0])
		elif not cloth.is_empty() and String(name).begins_with("belt"):
			_snug(a, cloth.p, cloth.ix)
		elif not cloth.is_empty() and (String(name).begins_with("beard_") or String(name).begins_with("hair_")):
			_rest_on(a, cloth.over, j[3], 1.0)
			_rest_on(a, cloth.over, j[3], -1.0)
		elif name == "hands" and level > 1:
			_curl(a, an, m.bone, m.weight, j)
		if String(name).begins_with("hair_"):
			if level > 1: # de longe os lados da cabeça e do cabelo são retos e se cruzam: o cabelo passa por fora
				var crown: Vector3 = j[4] + Vector3(0, 0.105, -0.004)
				for i in a.size():
					a[i] = crown + (a[i] - crown) * (1.0 + (0.035 if level == 2 else 0.08) * smoothstep(-0.14, 0.0, a[i].y - crown.y))
			for w in bands:
				_flatten(w, a)
		var base := p.size()
		p.append_array(a); n.append_array(an); uv.append_array(m.uv.slice(0, count)); c.append_array(col)
		bone.append_array(m.bone.slice(0, count * 4)); weight.append_array(m.weight.slice(0, count * 4))
		if name == "head":
			_still(a, j, bone, weight, base)
		if name == "hat_felt" and bool(form.get("visor", false)):
			_visor(j, m.col[0], m.bone[0], m.weight, p, n, uv, c, bone, weight, tris, p_level)
		for k in 3:
			var from: PackedInt32Array = ix[k] if ix[k].size() > 0 else PackedInt32Array()
			if base == 0:
				tris[k].append_array(from)
			else:
				var to := from.duplicate()
				for i in to.size():
					to[i] += base
				tris[k].append_array(to)
		if String(name) in ["head", "arms"] or String(name).begins_with("top_") or String(name).begins_with("pants"):
			for w in _wraps(form, j, String(name)):
				_band(w, a, m, count, p, n, uv, c, bone, weight, tris)
				if name == "head":
					bands.append(w)
	if not spot.is_empty():
		spot.resize(p.size())
	for i in n.size():
		n[i] = n[i].normalized()
	return {"p": p, "n": n, "uv": uv, "c": c, "bone": bone, "weight": weight, "tris": tris, "spot": spot}


## #1534: a aba do boné, do quepe e do capacete: uma meia-lua à frente da testa, presa ao osso da cabeça, com dois lados.
static func _visor(j: PackedVector3Array, tint: Color, head: int, _w: PackedFloat32Array, p: PackedVector3Array, n: PackedVector3Array, uv: PackedVector2Array, c: PackedColorArray,
		bone: PackedInt32Array, weight: PackedFloat32Array, tris: Array, p_level: int) -> void:
	var steps := 8 if p_level < 2 else 4
	var base := p.size()
	for under in 2:
		for i in steps + 1:
			var turn := lerpf(-1.05, 1.05, float(i) / steps)
			for out in 2:
				var reach := (0.062 * cos(turn * 1.35) + 0.004) * out
				var at := Vector3(sin(turn) * (0.083 + reach * 0.35), 0.142 - 0.022 * out - 0.010 * absf(sin(turn)) - 0.003 * under, cos(turn) * 0.094 + reach)
				p.append(j[4] + at)
				n.append(Vector3(0, -1, 0) if under == 1 else Vector3(0, 0.9, 0.44))
				uv.append(Vector2(at.x, at.z) * 2.0)
				c.append(Color(tint.r, 0.9 if under == 0 else 0.6, 0.0, 0.0))
				bone.append_array([head, 0, 0, 0])
				weight.append_array([1.0, 0.0, 0.0, 0.0])
	for under in 2:
		for i in steps:
			var at := base + under * (steps + 1) * 2 + i * 2
			var quad := [at, at + 1, at + 3, at, at + 3, at + 2] if under == 1 else [at, at + 3, at + 1, at, at + 2, at + 3]
			for k in 3 if p_level == 0 else 1:
				tris[k].append_array(quad)


const TURNS := 32

## O cinto encosta no pano: em cada direção ele entra ou sai até ficar logo por fora do ponto mais saliente da roupa naquela altura.
static func _snug(a: PackedVector3Array, cloth: PackedVector3Array, ix: PackedInt32Array, out := 0.003) -> void:
	if a.is_empty():
		return
	var y := 0.0
	var line := PackedFloat32Array(); line.resize(TURNS) # o raio médio da tira em cada setor, e em que ângulo ele foi medido
	var at := PackedFloat32Array(); at.resize(TURNS)
	var seen := PackedInt32Array(); seen.resize(TURNS)
	for v in a:
		y += v.y / a.size()
		var f := _turn_of(v)
		line[int(f)] += Vector2(v.x, v.z + 0.012).length(); at[int(f)] += f; seen[int(f)] += 1
	for k in TURNS:
		if seen[k] == 0:
			return
		line[k] /= seen[k]; at[k] /= seen[k]
	var shift := PackedFloat32Array(); shift.resize(TURNS); shift.fill(-INF)
	for v in _cut(cloth, ix, y):
		var r := Vector2(v.x, v.z + 0.012).length()
		if r < 0.29: # a manga aberta do molde passa mais longe
			var f := _turn_of(v)
			shift[int(f)] = maxf(shift[int(f)], r - _between(line, at, f))
	for k in TURNS:
		if shift[k] == -INF:
			shift[k] = maxf(shift[k - 1], shift[(k + 1) % TURNS])
		if shift[k] == -INF:
			shift[k] = 0.0
	for k in TURNS: # uma dobra do pano num setor só não quebra a tira: ela passa por cima
		shift[k] = maxf(shift[k], (shift[k - 1] + shift[(k + 1) % TURNS]) * 0.5 - 0.003)
	for i in a.size():
		var by := _between(shift, at, _turn_of(a[i])) + out
		var way := Vector2(a[i].x, a[i].z + 0.012).normalized() * by
		a[i] += Vector3(way.x, 0, way.y)


## Onde os triângulos do pano cruzam a altura da tira: na malha de longe os cantos ficam longe dela, e a tira sumia dentro do lado reto entre eles.
static func _cut(cloth: PackedVector3Array, ix: PackedInt32Array, y: float) -> PackedVector3Array:
	var out := PackedVector3Array()
	for high: float in [y - 0.007, y, y + 0.007]:
		for t in range(0, ix.size(), 3):
			for e in 3:
				var u := cloth[ix[t + e]]
				var v := cloth[ix[t + (e + 1) % 3]]
				if (u.y < high) != (v.y < high):
					out.append(u.lerp(v, (high - u.y) / (v.y - u.y)))
	return out


static func _turn_of(v: Vector3) -> float:
	return fposmod(atan2(v.x, v.z + 0.012) / TAU * TURNS, TURNS - 0.0001)


## O valor na direção `f` entre os dois setores medidos em volta dela.
static func _between(value: PackedFloat32Array, at: PackedFloat32Array, f: float) -> float:
	var k := int(f)
	var n := (k + 1) % TURNS if f >= at[k] else posmod(k - 1, TURNS)
	var gap := fposmod(at[n] - at[k] if f >= at[k] else at[k] - at[n], TURNS)
	return lerpf(value[k], value[n], clampf(absf(f - at[k]) / maxf(gap, 0.01), 0.0, 1.0))


## Os vértices e mais uns pontos no meio de cada triângulo: na malha de longe eles ficam distantes, e o que está entre eles também cobre.
static func _filled(a: PackedVector3Array, ix: PackedInt32Array) -> PackedVector3Array:
	var out := a.duplicate()
	for t in range(0, ix.size(), 3):
		var u := a[ix[t]]; var v := a[ix[t + 1]]; var w := a[ix[t + 2]]
		if maxf(maxf(u.y, v.y), w.y) > 1.2: # só o peito e a nuca
			for i in 5:
				for k in 5 - i:
					out.append(u + (v - u) * (i / 4.0) + (w - u) * (k / 4.0))
	return out


const CELL := 0.03
const WIDE := 9
const TALL := 11

## O que cai do rosto ou da nuca descansa por fora da roupa: onde o fio de dentro ficaria sob o pano, a mecha inteira anda para fora.
static func _rest_on(a: PackedVector3Array, cloth: PackedVector3Array, neck: Vector3, front: float) -> void:
	var low := INF
	for v in a:
		if (v.z - neck.z) * front > 0.0:
			low = minf(low, v.y)
	var top := neck.y + 0.03
	if low > neck.y - 0.015:
		return
	if front < 0.0: # nas costas a mecha se junta entre os ombros e acaba em ponta arredondada, não numa barra reta que abre em leque
		for i in a.size():
			if a[i].z < neck.z and a[i].y < top:
				var down := smoothstep(top, low, a[i].y)
				var side := minf(absf(a[i].x) / 0.13, 1.3)
				a[i] = Vector3(a[i].x * (1.0 - 0.30 * down), a[i].y + 0.055 * down * down * side * side, a[i].z)
	var cover := PackedFloat32Array(); cover.resize(WIDE * TALL); cover.fill(-INF)
	var inner := PackedFloat32Array(); inner.resize(WIDE * TALL); inner.fill(INF)
	for v in cloth:
		var c := _cell(v, top)
		if c >= 0 and (v.z - neck.z) * front > 0.0:
			cover[c] = maxf(cover[c], v.z * front)
	for v in a:
		var c := _cell(v, top)
		if c >= 0 and (v.z - neck.z) * front > 0.0:
			inner[c] = minf(inner[c], v.z * front)
	var push := PackedFloat32Array(); push.resize(WIDE * TALL)
	for y in TALL:
		for x in WIDE:
			var c := y * WIDE + x
			var over := cover[c]
			if over == -INF: # sem ponto do pano na casa (malha de longe): o vizinho mais alto vale
				for q in [c - 1 if x > 0 else c, c + 1 if x < WIDE - 1 else c, c - WIDE if y > 0 else c, c + WIDE if y < TALL - 1 else c]:
					over = maxf(over, cover[q])
			if inner[c] < INF and over > -INF:
				push[c] = clampf(over + 0.006 - inner[c], 0.0, 0.09)
	for x in WIDE: # a mecha que já saiu por cima do ombro não volta para dentro mais abaixo: dobrava em ziguezague
		for y in range(1, TALL):
			var c := y * WIDE + x
			push[c] = maxf(push[c], push[c - WIDE] - 0.018)
	var even := push.duplicate() # e uma mecha não se separa da vizinha num degrau
	for y in TALL:
		for x in WIDE:
			var c := y * WIDE + x
			var beside := (even[c - 1 if x > 0 else c] + even[c + 1 if x < WIDE - 1 else c]) * 0.5
			push[c] = maxf(even[c], beside)
	for i in a.size():
		var v := a[i]
		if (v.z - neck.z) * front <= 0.0 or v.y > top:
			continue
		var fx := clampf(v.x / CELL + WIDE * 0.5 - 0.5, 0.0, WIDE - 1.001); var fy := clampf((top - v.y) / CELL - 0.5, 0.0, TALL - 1.001)
		var x := int(fx); var y := int(fy); fx -= x; fy -= y
		var c := y * WIDE + x
		var by := lerpf(lerpf(push[c], push[c + 1], fx), lerpf(push[c + WIDE], push[c + WIDE + 1], fx), fy)
		by = maxf(by, push[clampi(int(roundf(y + fy)), 0, TALL - 1) * WIDE + clampi(int(roundf(x + fx)), 0, WIDE - 1)] * 0.9)
		a[i].z += by * front * smoothstep(top, neck.y - 0.012, v.y) * smoothstep(WIDE * CELL * 0.5 + 0.03, WIDE * CELL * 0.5 - 0.01, absf(v.x))


static func _cell(v: Vector3, top: float) -> int:
	var x := int(floorf(v.x / CELL + WIDE * 0.5)); var y := int(floorf((top - v.y) / CELL))
	return y * WIDE + x if x >= 0 and x < WIDE and y >= 0 and y < TALL else -1


const CURL := 0.72

## De longe os dedos vão com a mão, sem osso próprio: ficam fechados na malha, que serve ao cabo que ela segura e à mão solta.
static func _curl(a: PackedVector3Array, an: PackedVector3Array, bone: PackedInt32Array, weight: PackedFloat32Array, j: PackedVector3Array) -> void:
	for side in 2:
		var s := 1.0 if side == 0 else -1.0
		var hand: int = [9, 15][side] # depois dele: dedos, pontas, polegar
		var frame := Basis(Vector3.BACK, ARM * s)
		var fing := Basis(Vector3.BACK, -1.15 * CURL * s); var tip := Basis(Vector3.BACK, -1.25 * CURL * s)
		var thumb := frame * Basis.from_euler(Vector3(0.15 * CURL, 0.5 * CURL * s, -0.65 * CURL * s)) * frame.inverse()
		for i in a.size():
			if a[i].x * s <= 0.0:
				continue
			var at := Vector3.ZERO; var way := Vector3.ZERO; var left := 1.0
			for q in 4:
				var b: int = bone[i * 4 + q] - hand
				var w := weight[i * 4 + q]
				if w <= 0.0 or b < 1 or b > 3:
					continue
				left -= w
				if b == 3:
					at += (j[hand + 3] + thumb * (a[i] - j[hand + 3])) * w; way += thumb * an[i] * w
				else:
					var p := a[i]; var n := an[i]
					if b == 2:
						p = j[hand + 2] + tip * (p - j[hand + 2]); n = tip * n
					at += (j[hand + 1] + fing * (p - j[hand + 1])) * w; way += fing * n * w
			a[i] = at + a[i] * left; an[i] = way + an[i] * left


## O colo sob o pano fica com o peito quando a cabeça vira: só o pescoço que se vê torce.
static func _still(a: PackedVector3Array, j: PackedVector3Array, bone: PackedInt32Array, weight: PackedFloat32Array, base: int) -> void:
	var chest: int = Mold.bones.find("chest")
	for i in a.size():
		var under := smoothstep(j[3].y + 0.022, j[3].y - 0.012, a[i].y)
		if under <= 0.0:
			continue
		var at := (base + i) * 4
		var slot := 0
		for k in 4:
			weight[at + k] *= 1.0 - under
			if bone[at + k] == chest:
				slot = k
			elif bone[at + slot] != chest and weight[at + k] < weight[at + slot]:
				slot = k
		bone[at + slot] = chest
		weight[at + slot] += under


## Manga e barra no comprimento da pessoa, membro que falta fechado em volta do coto, curativo por cima.
static func _tailor(form: Dictionary, j: PackedVector3Array, name: String, a: PackedVector3Array, an: PackedVector3Array, col: PackedColorArray, ix: Array, level := 0) -> void:
	if name.begins_with("hair_") and String(form.hat) != "": # sob o chapéu o cabelo assenta
		var c: Vector3 = j[4] + Vector3(0, 0.105, -0.004)
		var line := {"straw": 0.055, "felt": 0.067, "pointed": 0.055, "wide": 0.055}.get(form.hat, -1.0) as float
		for i in a.size():
			var d := a[i] - c
			if line < 0.0:
				if a[i].y > j[4].y - 0.02: a[i] = c + d.normalized() * minf(d.length(), 0.055)
			elif d.y > line - 0.07: # nenhuma mecha passa do couro para fora da copa
				var out := Vector2(d.x / 0.074, d.z / 0.092).length()
				var room := lerpf(1.45, 0.94, smoothstep(line - 0.07, line - 0.034, d.y)) * lerpf(1.0, 0.45, smoothstep(line - 0.034, line + 0.010, d.y))
				if out > room:
					d.x *= room / out; d.z *= room / out
				d.y = minf(d.y, line + 0.01)
				a[i] = c + d
	var bulk := clampf(0.8 * float(form.traits.get("muscle", 0.0)) + 0.5 * maxf(float(form.traits.get("neck", 0.0)), 0.0), 0.0, 1.0)
	var loose := 0.70 * maxf(float(form.size.head) / float(form.size.wide) - 1.0, 0.0) # em quem é estreito o osso do pescoço é mais largo que o do peito: a gola acompanha
	if name == "head": # o colo por baixo do pano recua um pouco: nada de pele furando a gola
		for i in a.size():
			if bulk > 0.0: # o músculo do ombro de quem é forte sobe pelo lado do pescoço: do lado de fora ele fica sob a gola
				a[i].y -= 0.030 * bulk * smoothstep(0.052, 0.088, Vector2(a[i].x, minf(a[i].z - j[3].z, 0.0)).length()) * smoothstep(j[3].y + 0.075, j[3].y + 0.035, a[i].y)
			var edge: float = j[3].y - lerpf(0.004, 0.030, smoothstep(-0.02, 0.03, a[i].z - j[3].z))
			var under := smoothstep(edge, edge - 0.034, a[i].y)
			if under > 0.0:
				a[i].x *= 1.0 - (0.09 + 0.08 * float(form.baby)) * under
				a[i].z = j[3].z + (a[i].z - j[3].z) * (1.0 - (0.12 + 0.08 * float(form.baby) + 0.6 * loose) * under)
	if name == "hands" and not _bare(form): # sem braço por baixo, o punho entra na manga: entre os dois não sobra vão
		for side in 2:
			var wrist: Vector3 = j[[9, 15][side]]
			var along: Vector3 = (wrist - j[[8, 14][side]]).normalized()
			var from := INF
			for v in a:
				if v.x * wrist.x > 0.0:
					from = minf(from, (v - wrist).dot(along))
			for i in a.size():
				var at := (a[i] - wrist).dot(along)
				if a[i].x * wrist.x > 0.0 and at < from + 0.012:
					var k := smoothstep(from + 0.012, from + 0.002, at)
					var core := wrist + along * at
					a[i] = core.lerp(a[i], 1.0 - 0.12 * k) - along * (0.03 if level < 3 else 0.045) * k
	var is_top := name.begins_with("top_") or name.begins_with("trim_")
	if bulk > 0.0 and name.begins_with("trim_"): # e o cordão da gola engrossa com ele, para cobrir a beira do pano
		for i in a.size():
			if a[i].y > j[3].y - 0.06 and absf(a[i].x) < 0.13:
				a[i] += an[i].normalized() * 0.0035 * bulk
	if is_top: # a gola encosta no pescoço de quem é largo ou curvado, em vez de abrir atrás
		var tight := 0.13 + 0.30 * float(form.stoop) + 0.45 * maxf(float(form.size.wide) / float(form.size.head) - 1.0, 0.0)
		tight *= 1.0 - 0.75 * bulk
		for i in a.size():
			var up := smoothstep(j[3].y - 0.034, j[3].y - 0.004, a[i].y)
			if (up > 0.0 or loose > 0.0) and absf(a[i].x) < 0.12:
				var d := Vector2(a[i].x, a[i].z - j[3].z)
				d *= 1.0 - up * minf(tight, 0.32) * lerpf(0.15, 1.0, smoothstep(0.5, -0.6, d.normalized().y))
				d *= 1.0 + smoothstep(j[3].y - 0.050, j[3].y - 0.004, a[i].y) * loose
				a[i].x = d.x; a[i].z = j[3].z + d.y
	var dead := PackedByteArray(); dead.resize(a.size())
	var any := false
	var arms := is_top or name == "arms" or name == "hands"
	if arms:
		for side in [1.0, -1.0]:
			var sh: Vector3 = j[Mold.bones.find("armL")]; sh.x *= side
			var dir := Vector3(sin(ARM) * side, -cos(ARM), 0)
			var lost := _lost(form, "arm", side)
			var stop := INF if lost == INF else (UPPER * lost if lost <= 1.0 else UPPER + FORE * (lost - 1.0))
			var sleeve := float(form.sleeve)
			var roll := INF if not is_top or sleeve >= 1.9 else (UPPER * sleeve if sleeve <= 1.0 else UPPER + FORE * (sleeve - 1.0))
			# a pele do braço só existe da boca da manga para baixo: nada fura o ombro
			var bare := -INF
			if name == "arms":
				var reach := minf(sleeve, {"tee": 0.66, "smock": 1.40}.get(form.top, 2.0))
				bare = (UPPER * reach if reach <= 1.0 else UPPER + FORE * (reach - 1.0)) - 0.05
			if stop == INF and roll == INF and bare == -INF:
				continue
			for i in a.size():
				if a[i].x * side < 0.10:
					continue
				var rel := a[i] - sh
				var l := rel.dot(dir)
				if l < bare:
					dead[i] = 1; any = true
				if l < 0.02 or (rel - dir * l).length() > 0.13:
					continue
				var axis := sh + dir * l
				if l > roll:
					if l > roll + 0.022:
						dead[i] = 1; any = true
					a[i] = sh + dir * roll + (a[i] - axis) * 1.04
				elif l > roll - 0.034:
					a[i] = axis + (a[i] - axis) * (1.0 + 0.10 * smoothstep(roll - 0.034, roll - 0.026, l))
					an[i] = (an[i] + Vector3.ZERO).normalized()
				if l > stop - 0.05:
					var u := clampf((l - (stop - 0.05)) / 0.05, 0.0, 1.0)
					if l > stop:
						dead[i] = 1; any = true
						a[i] = sh + dir * stop
						an[i] = dir
					else:
						a[i] = axis + (a[i] - axis) * sqrt(maxf(1.0 - u * u, 0.0)) * (0.85 if name == "arms" else 1.0)
						an[i] = an[i].lerp(dir, u * u)
	if name.begins_with("pants"): # sob a roupa de cima a calça não existe: nada fura
		var hem: float = maxf(float(form.hem), {"tunic": 0.585, "dress": 0.15, "smock": 0.64}.get(form.top, 0.84))
		var hip: Vector3 = j[Mold.bones.find("thighL")]; var knee: Vector3 = j[Mold.bones.find("shinL")]
		for i in a.size():
			var y := a[i].y
			var most := hem + (0.05 - 0.04 * minf(level, 1) if hem < 0.8 else 0.02)
			if y > most: # o ponto descartado desce ao corte: de longe os triângulos são compridos e o que sobra deles furava a saia de quem dobra a perna
				dead[i] = 1; any = true
				y = most
			if y > hem - 0.03: # e perto da barra ela recolhe para a perna
				var x := lerpf(hip.x, knee.x, clampf((hip.y - y) / (hip.y - knee.y), 0.0, 1.0)) * signf(a[i].x)
				var k := lerpf(1.0, 0.80 if hem < 0.8 else 0.93, smoothstep(hem - 0.03, hem + 0.03, y))
				a[i] = Vector3(x + (a[i].x - x) * k, y, hip.z + (a[i].z - hip.z) * k)
		if float(form.get("bare", 0.0)) > 0.0: # #1534: de saia, vestido ou bermuda, a perna de fora é a pele: mais justa que a calça
			var foot: Vector3 = j[Mold.bones.find("footL")]
			for i in a.size():
				var in_skin := smoothstep(float(form.bare) + 0.004, float(form.bare) - 0.012, a[i].y)
				if in_skin <= 0.0:
					continue
				var axis := hip.lerp(knee, clampf((hip.y - a[i].y) / (hip.y - knee.y), 0.0, 1.0)) if a[i].y > knee.y else knee.lerp(foot, clampf((knee.y - a[i].y) / (knee.y - foot.y), 0.0, 1.0))
				var at := Vector3(axis.x * signf(a[i].x), a[i].y, axis.z)
				a[i] = at + (a[i] - at) * lerpf(1.0, 0.84, in_skin)
	if is_top or name.begins_with("apron") or name.begins_with("belt"):
		var extra := 0.0
		for t in ["belly", "hips", "fatup", "preg", "old", "muscle"]:
			extra += maxf(float(form.traits.get(t, 0.0)), 0.0)
		if name.begins_with("top_"):
			var low: float = {"tunic": 0.585, "dress": 0.150, "tee": 0.850, "shirt": 0.835, "smock": 0.640}[form.top]
			if form.top == "dress" and float(form.hem) > low: # #1534: a barra no joelho: o que passa dela não existe
				low = float(form.hem)
				for i in a.size():
					if a[i].y < low: # o ponto descartado sobe à barra e volta à roda que a saia tem ali, senão ela abria em bicos
						dead[i] = 1; any = true
						var ring := (0.13 + 0.10 * (1.0 - low)) / (0.13 + 0.10 * (1.0 - a[i].y))
						a[i].x *= ring; a[i].z *= ring
			for i in a.size():
				a[i].y = maxf(a[i].y, low) # nenhum bico abaixo da barra
		elif not is_top: # avental e cinto por cima do pano, em corpo de qualquer volume
			for i in a.size():
				a[i] += Vector3(an[i].x, 0, an[i].z) * (extra * 0.0055 + [0.0, 0.0, 0.008, 0.026][level] if name.begins_with("apron") else 0.0)
	if name.begins_with("pants") or name in ["boots", "shoes", "boot_top"]:
		for side in [1.0, -1.0]:
			var lost := _lost(form, "leg", side)
			if lost == INF:
				continue
			var stop := -INF if lost == INF else (lerpf(HIP_Y, KNEE_Y, lost) if lost <= 1.0 else lerpf(KNEE_Y, ANKLE_Y, lost - 1.0))
			var hip: Vector3 = j[Mold.bones.find("thighL")]; var knee: Vector3 = j[Mold.bones.find("shinL")]; var foot: Vector3 = j[Mold.bones.find("footL")]
			for i in a.size():
				if a[i].x * side <= 0.004:
					continue
				var y := a[i].y
				var axis := hip.lerp(knee, clampf((hip.y - y) / (hip.y - knee.y), 0.0, 1.0)) if y > knee.y else knee.lerp(foot, clampf((knee.y - y) / (knee.y - foot.y), 0.0, 1.0))
				axis = Vector3(axis.x * side, y, axis.z)
				if y < stop + 0.07:
					var u := clampf((stop + 0.07 - y) / 0.07, 0.0, 1.0)
					if y < stop:
						dead[i] = 1; any = true
						a[i] = Vector3(axis.x, stop, axis.z)
						an[i] = Vector3.DOWN
					else:
						a[i] = axis + (a[i] - axis) * sqrt(maxf(1.0 - u * u, 0.0))
						an[i] = an[i].lerp(Vector3.DOWN, u * u)
	if any:
		for k in 3:
			var out := PackedInt32Array()
			var from: PackedInt32Array = ix[k]
			for i in range(0, from.size(), 3):
				if dead[from[i]] + dead[from[i + 1]] + dead[from[i + 2]] < 3:
					out.append(from[i]); out.append(from[i + 1]); out.append(from[i + 2])
			ix[k] = out


## As faixas que esta peça leva: {base, along, side, from, to, shut, bone}: a linha do meio, o eixo e de onde a onde vai.
static func _wraps(form: Dictionary, j: PackedVector3Array, name: String) -> Array:
	var out := []
	var long := float(form.sleeve) >= 1.85
	for sign in [1.0, -1.0]:
		var sh: Vector3 = j[Mold.bones.find("armL")]; sh.x *= sign
		var dir := Vector3(sin(ARM) * sign, -cos(ARM), 0)
		var lost := _lost(form, "arm", sign)
		if name == "arms" and lost != INF and lost > minf(form.sleeve, {"tee": 0.66, "smock": 1.40}.get(form.top, 2.0)): # o coto coberto; sob a manga é ela que o cobre
			var stop := UPPER * lost if lost <= 1.0 else UPPER + FORE * (lost - 1.0)
			out.append({"base": sh, "along": dir, "from": stop - 0.105, "to": stop + 0.010, "shut": true})
		for w in form.wounds:
			if String(w.state) != "bandage" or (String(w.get("side", "L")) == "L") != (sign > 0.0):
				continue
			var part := String(w.part)
			if part in ["arm", "fore"] and (name.begins_with("top_") if long else name == "arms"):
				var mid := UPPER * 0.62 if part == "arm" else UPPER + FORE * 0.50
				out.append({"base": sh, "along": dir, "from": mid - 0.058, "to": mid + 0.058, "shut": false})
			elif part in ["leg", "shin"] and name.begins_with("pants"):
				var a: Vector3 = j[Mold.bones.find("thighL" if part == "leg" else "shinL")]; var b: Vector3 = j[Mold.bones.find("shinL" if part == "leg" else "footL")]
				a.x *= sign; b.x *= sign
				var len := a.distance_to(b)
				out.append({"base": a, "along": (b - a) / len, "from": len * (0.70 if part == "leg" else 0.10), "to": len * (0.90 if part == "leg" else 0.34), "shut": false})
			elif part in ["head", "eye"] and name == "head":
				var tilt: float = (0.10 if part == "head" else 0.50) * sign
				out.append({"base": j[4] + Vector3(0, 0.138 if part == "head" else 0.106, 0.0), "along": Vector3(sin(tilt), cos(tilt), 0.10).normalized(), "from": -0.019, "to": 0.019, "shut": false, "head": true})
	return out


const AROUND := 18

## O pano enrolado: um tubo que assenta nos pontos mais altos da peça por baixo, com a beira virada para dentro.
static func _band(w: Dictionary, a: PackedVector3Array, m: Dictionary, count: int, p: PackedVector3Array, n: PackedVector3Array, uv: PackedVector2Array, c: PackedColorArray, bone: PackedInt32Array, weight: PackedFloat32Array, tris: Array) -> void:
	var along: Vector3 = w.along
	var e1 := along.cross(Vector3.BACK if absf(along.z) < 0.8 else Vector3.RIGHT).normalized()
	var e2 := along.cross(e1)
	var is_head: bool = w.get("head", false)
	var far := 0.16 if is_head else 0.12
	var t0: float = w.from; var t1: float = w.to
	var got := [] # [ao longo, ângulo, raio, vértice]
	for i in count:
		var d: Vector3 = a[i] - w.base
		var l := d.dot(along)
		if l < t0 - 0.03 or l > t1 + 0.03:
			continue
		var q := Vector2(d.dot(e1), d.dot(e2))
		if q.length() < far:
			got.append([l, q.angle(), q.length(), i])
	if got.is_empty():
		return
	var rings := 6 if is_head else 8
	var first := p.size()
	var radius := []
	for r in rings:
		var t := lerpf(t0, t1, float(r) / (rings - 1))
		var row := PackedFloat32Array(); row.resize(AROUND)
		var mean := 0.0; var seen := 0
		for k in AROUND:
			var ang := TAU * k / AROUND
			var best := 0.0
			for g in got:
				if absf(g[0] - t) < 0.024 and absf(angle_difference(g[1], ang)) < 0.42:
					best = maxf(best, g[2] * cos(angle_difference(g[1], ang) * 0.6))
			row[k] = best
			if best > 0.0:
				mean += best; seen += 1
		for k in AROUND:
			if row[k] == 0.0:
				row[k] = mean / maxi(seen, 1)
		radius.append(row)
	for r in rings:
		var t := lerpf(t0, t1, float(r) / (rings - 1))
		for k in AROUND:
			var row: PackedFloat32Array = radius[r]
			var ang := TAU * k / AROUND
			var out := e1 * cos(ang) + e2 * sin(ang)
			var rad: float = (row[k] * 2.0 + row[(k + 1) % AROUND] + row[k - 1]) * 0.25 + 0.0036 + 0.0008 * sin(r * 2.4 + k * 0.35)
			if r == 0 or (r == rings - 1 and not w.shut):
				rad -= 0.0025
			elif w.shut:
				rad *= sqrt(maxf(1.0 - pow(maxf((t - (t1 - 0.045)) / 0.046, 0.0), 2.0), 0.02))
			var at: Vector3 = w.base + along * t + out * rad
			var pick := 0; var close := INF
			for g in got:
				var s := absf(g[0] - t) + absf(angle_difference(g[1], ang)) * 0.03
				if s < close:
					close = s; pick = g[3]
			p.append(at)
			var tip := smoothstep(t1 - 0.04, t1, t) if w.shut else 0.0
			n.append((out * (1.02 - tip) + along * tip).normalized())
			uv.append(Vector2(absf(ang - PI) * 0.05, t))
			c.append(Color(LINEN, 0.72 if r == 0 or r == rings - 1 and not w.shut else 1.0, 0.0, 0.0))
			for q in 4:
				bone.append(m.bone[pick * 4 + q]); weight.append(m.weight[pick * 4 + q])
	var ix := PackedInt32Array()
	for r in rings - 1:
		for k in AROUND:
			var x := first + r * AROUND + k; var y := first + r * AROUND + (k + 1) % AROUND
			ix.append_array([x, y + AROUND, y, x, x + AROUND, y + AROUND])
	for k in 3:
		if k == 0 or not tris[k].is_empty():
			tris[k].append_array(ix)
	w["radius"] = radius[rings / 2]; w["e1"] = e1; w["e2"] = e2


## O cabelo sob a faixa fica rente à cabeça.
static func _flatten(w: Dictionary, a: PackedVector3Array) -> void:
	if not w.has("radius"):
		return
	for i in a.size():
		var d: Vector3 = a[i] - w.base
		var l := d.dot(w.along)
		if l < w.from - 0.02 or l > w.to + 0.02:
			continue
		var q := Vector2(d.dot(w.e1), d.dot(w.e2))
		var room: float = w.radius[int(roundf(fposmod(q.angle(), TAU) / TAU * AROUND)) % AROUND] + 0.001
		room += 0.02 * smoothstep(0.0, 0.02, maxf(w.from - l, l - w.to))
		if q.length() > room:
			a[i] -= (w.e1 * q.x + w.e2 * q.y) * (1.0 - room / q.length())


static func _lost(form: Dictionary, limb: String, side: float) -> float:
	for m in form.missing:
		if String(m.limb) == limb and (String(m.side) == "L") == (side > 0.0):
			return float(m.level)
	return INF


## O corpo, a roupa e o cabelo num desenho só.
static func to_mesh(built: Dictionary, body_mat: Material) -> ArrayMesh:
	var mesh := ArrayMesh.new()
	for pair in [[built.body, body_mat]]:
		var s: Dictionary = pair[0]
		if s.is_empty() or s.p.is_empty():
			continue
		var arr := []
		arr.resize(Mesh.ARRAY_MAX)
		arr[Mesh.ARRAY_VERTEX] = s.p; arr[Mesh.ARRAY_NORMAL] = s.n; arr[Mesh.ARRAY_TEX_UV] = s.uv; arr[Mesh.ARRAY_COLOR] = s.c
		arr[Mesh.ARRAY_BONES] = s.bone; arr[Mesh.ARRAY_WEIGHTS] = s.weight; arr[Mesh.ARRAY_INDEX] = s.tris[0]
		if not s.get("spot", PackedVector2Array()).is_empty():
			arr[Mesh.ARRAY_TEX_UV2] = s.spot
		var lods := {}
		if s.tris[1].size() > 0: lods[ERR[0]] = s.tris[1]
		if s.tris[2].size() > 0: lods[ERR[1]] = s.tris[2]
		mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arr, [], lods)
		mesh.surface_set_material(mesh.get_surface_count() - 1, pair[1])
	return mesh
