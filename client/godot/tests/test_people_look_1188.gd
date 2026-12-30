extends "res://tests/test_base.gd"
## #1188: a aparência em números: o que as fotos mostraram de errado (barba dentro da roupa, saia furada, mão aberta no cabo, corpos iguais,
## linha na testa, cinto e rabo soltos, criança com traço de adulto) fica medido na malha pronta.

const Form := preload("res://Scenes/people/person_form.gd")
const From := preload("res://Scenes/people/person_from_npc.gd")
const PersonMesh := preload("res://Scenes/people/person_mesh.gd")
const Mold := preload("res://Scenes/people/person_mold.gd")
const HAIR := 14
const TOP := 3
const PANTS := 4
const LEATHER := 6


func _built(data: Dictionary, level: int) -> Dictionary:
	return PersonMesh.build(Form.of(data), level)


func _part(body: Dictionary, i: int) -> int:
	return int(body.c[i].r * 16.0 + 0.5)


## Os pontos usados por algum triângulo, da peça de cor `part`.
func _used(body: Dictionary, part: int) -> Array:
	var seen := {}
	for v in body.tris[0]:
		if _part(body, v) == part:
			seen[v] = true
	return seen.keys()


## A frente do pano em (x, y), pelos triângulos; -INF onde não há pano.
func _cloth_front(tris: Array, x: float, y: float) -> float:
	var best := -INF
	for t in tris:
		var a: Vector3 = t[0]; var b: Vector3 = t[1]; var c: Vector3 = t[2]
		if maxf(a.x, maxf(b.x, c.x)) < x or minf(a.x, minf(b.x, c.x)) > x or maxf(a.y, maxf(b.y, c.y)) < y or minf(a.y, minf(b.y, c.y)) > y:
			continue
		var d := (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y)
		if absf(d) < 1e-9:
			continue
		var u := ((b.y - c.y) * (x - c.x) + (c.x - b.x) * (y - c.y)) / d
		var v := ((c.y - a.y) * (x - c.x) + (a.x - c.x) * (y - c.y)) / d
		if u >= 0.0 and v >= 0.0 and u + v <= 1.0:
			best = maxf(best, a.z * u + b.z * v + c.z * (1.0 - u - v))
	return best


func test_the_long_beard_rests_on_the_tunic_of_any_chest() -> void:
	for body in [{}, {"fat": 0.95, "fat_belly": 0.9}, {"muscle_arms": 1.0, "muscle_trunk": 1.0, "frame": 1.0}]:
		for level in 3:
			var b: Dictionary = _built({"sex": "Male", "age": 45, "height_cm": 150, "body": body, "beard": 1.0, "cut": ""}, level).body
			var tris := []
			for i in range(0, b.tris[0].size(), 3):
				var t := [b.tris[0][i], b.tris[0][i + 1], b.tris[0][i + 2]]
				if _part(b, t[0]) == TOP and b.p[t[0]].z > 0.0:
					tris.append(t.map(func(v): return b.p[v]))
			var neck: float = Mold.rest[3].y
			var low := 0; var under := 0
			for v in _used(b, HAIR):
				var p: Vector3 = b.p[v]
				if p.y < neck - 0.03:
					low += 1
					if _cloth_front(tris, p.x, p.y) > p.z + 0.005:
						under += 1
			check(low > [10, 3, 1][level], "a barba comprida desce sobre o peito (nível %d: %d pontos)" % [level, low])
			check(under <= low * 0.03, "a barba não entra na túnica (nível %d, corpo %s: %d de %d)" % [level, body, under, low])


func test_no_trouser_is_left_under_the_skirt() -> void:
	for top in [["tunic", 0.585], ["smock", 0.64], ["dress", 0.15]]:
		for level in 4:
			var b: Dictionary = _built({"age": 30, "wear": {"top": top[0]}}, level).body
			var high := 0.0
			for v in _used(b, PANTS):
				high = maxf(high, b.p[v].y)
			check(high <= float(top[1]) + 0.051, "nada da calça sobe por baixo da saia, que ela furava com a perna dobrada (%s, nível %d: %.2f)" % [top[0], level, high])


func test_the_far_hand_is_closed() -> void:
	var reach := []
	for level in [1, 2, 3]:
		var out: Dictionary = _built({"age": 30}, level)
		var wrist: Vector3 = out.joints[9]
		var along: Vector3 = (wrist - out.joints[8]).normalized()
		var most := 0.0
		for i in out.body.p.size():
			if out.body.p[i].x > 0.3:
				most = maxf(most, (out.body.p[i] - wrist).dot(along))
		reach.append(most)
	for i in [1, 2]:
		check(reach[i] < reach[0] * 0.86, "de longe, sem osso nos dedos, a mão já vem fechada em volta do cabo (%.3f contra %.3f aberta)" % [reach[i], reach[0]])


func test_the_belt_touches_the_cloth() -> void:
	for data in [{"age": 30}, {"age": 30, "body": {"fat": 0.95, "fat_belly": 0.95}}, {"sex": "Female", "age": 35, "body": {"fat": 0.1}}, {"age": 30, "body": {"frame": 0.9, "fat": 0.6}}, {"age": 30, "body": {"frame": 0.1, "fat": 0.05, "muscle_trunk": 0.8}}, {"sex": "Female", "age": 70, "body": {"fat": 0.8, "fat_hips": 0.9}}]:
		for level in 2:
			var b: Dictionary = _built(data, level).body
			var belt := _used(b, LEATHER).filter(func(v): return b.p[v].y > 0.95 and b.p[v].y < 1.2)
			check(belt.size() > 20, "o cinto está lá")
			var gaps := []; var sunk := 0.0; var y := 0.0
			for v in belt:
				y += b.p[v].y / belt.size()
			var faces := [] # onde o pano cruza a altura do cinto, também no meio dos triângulos grandes da malha de longe
			for ix in b.tris:
				for t in range(0, ix.size(), 3):
					if _part(b, ix[t]) == TOP:
						for e in 3:
							var u: Vector3 = b.p[ix[t + e]]; var v: Vector3 = b.p[ix[t + (e + 1) % 3]]
							if (u.y < y) != (v.y < y):
								var x := u.lerp(v, (y - u.y) / (v.y - u.y))
								if Vector2(x.x, x.z + 0.012).length() < 0.29:
									faces.append(Vector2(x.x, x.z + 0.012))
			for k in 24: # em cada direção, o lado de dentro da tira contra o pano
				var way := Vector2.from_angle(k * TAU / 24.0)
				var near := 0.0; var inner := INF; var outer := 0.0
				for v in belt:
					var w := Vector2(b.p[v].x, b.p[v].z + 0.012)
					if absf(way.angle_to(w)) < 0.12:
						inner = minf(inner, w.length()); outer = maxf(outer, w.length())
				for w in faces:
					if absf(way.angle_to(w)) < 0.05:
						near = maxf(near, w.length())
				if near > 0.0 and inner < INF:
					gaps.append(inner - near); sunk = maxf(sunk, near - outer)
			gaps.sort()
			check(gaps.size() >= 5 and absf(gaps[gaps.size() / 2]) < 0.007, "o cinto encosta na roupa (nível %d, %s: %.1f cm)" % [level, data, gaps[gaps.size() / 2] * 100.0])
			check(gaps[-1] < 0.024, "e só passa por cima do fundo de uma dobra (nível %d, %s: %.1f cm)" % [level, data, gaps[-1] * 100.0])
			check(sunk < 0.006, "e não some dentro dela (nível %d, %s: %.1f cm)" % [level, data, sunk * 100.0])


## 18 adultos quaisquer: a largura da cintura da roupa, medida na malha.
func test_adults_have_many_volumes() -> void:
	for sex in ["Male", "Female"]:
		var wide := []
		for id in range(1, 19):
			var body := {"frame": From.spread_of(id, 131), "fat": From.spread_of(id, 130), "fat_belly": From.level(id, 132), "fat_hips": From.level(id, 133), "muscle_arms": From.spread_of(id, 135) * 0.85, "muscle_trunk": From.spread_of(id, 135) * 0.8}
			var b: Dictionary = _built({"sex": sex, "age": 32, "body": body}, 1).body
			var most := 0.0
			for i in b.p.size():
				if _part(b, i) == TOP and absf(b.p[i].y - 1.05) < 0.05 and absf(b.p[i].x) < 0.29:
					most = maxf(most, b.p[i].x)
			wide.append(most)
		wide.sort()
		check(wide[-1] > wide[0] * 1.45, "do mais fino ao mais largo a cintura muda mais de 45%% (%s: %.3f a %.3f)" % [sex, wide[0], wide[-1]])
		var steps := {}
		for w in wide:
			steps[int(w / 0.008)] = true
		check(steps.size() >= 7, "18 pessoas têm pelo menos 7 larguras diferentes (%s: %d)" % [sex, steps.size()])


## A luz na testa anda aos poucos do rosto ao alto da cabeça: nenhuma quebra vira linha no careca.
func test_no_line_across_the_forehead() -> void:
	for data in [{"age": 30, "cut": ""}, {"age": 60, "cut": "", "face": {"forehead": 1.0, "brow": 1.0}}, {"sex": "Female", "age": 25, "cut": ""}]:
		var out: Dictionary = _built(data, 0)
		var b: Dictionary = out.body
		var head: Vector3 = out.joints[4]
		var column := []
		for i in b.p.size():
			if _part(b, i) == 1 and absf(b.p[i].x) < 0.003 and b.p[i].z > head.z and b.p[i].y > head.y + 0.115:
				column.append(i)
		column.sort_custom(func(x, y): return b.p[x].y < b.p[y].y)
		check(column.size() >= 6, "a coluna do meio da testa existe (%d)" % column.size())
		var bend := []
		for k in column.size() - 1:
			var far: float = b.p[column[k]].distance_to(b.p[column[k + 1]])
			if far > 0.002:
				bend.append(b.n[column[k]].angle_to(b.n[column[k + 1]]) / far)
		bend.sort()
		check(bend[-1] < bend[bend.size() / 2] * 2.6, "a testa não quebra (curva %.1f contra %.1f do comum)" % [bend[-1], bend[bend.size() / 2]])


func test_the_tail_leaves_from_the_nape() -> void:
	for cut in ["tail", "braid"]:
		var out: Dictionary = _built({"sex": "Female", "age": 25, "cut": cut}, 0)
		var b: Dictionary = out.body
		var neck: Vector3 = out.joints[3]
		for up in [0.01, 0.04]: # do ombro ao meio do pescoço
			var back := INF; var inner := -INF
			for i in b.p.size():
				if absf(b.p[i].y - neck.y - up) < 0.012 and absf(b.p[i].x) < 0.03 and b.p[i].z < neck.z:
					if _part(b, i) == HAIR:
						inner = maxf(inner, b.p[i].z)
					elif _part(b, i) <= 1 or _part(b, i) == TOP: # a pele, ou a gola por cima dela
						back = minf(back, b.p[i].z)
			check(inner > -INF and back - inner < 0.022, "%s: a %.0f cm do ombro o cabelo encosta no pescoço (vão %.1f cm)" % [cut, up * 100.0, (back - inner) * 100.0])


func test_a_child_has_no_adult_features() -> void:
	var face := {"nose_long": 1.0, "nose_out": 1.0, "nose_hump": 1.0, "jaw": 1.0, "chin": 1.0, "cheek": 1.0, "brow": 1.0, "long": 1.0}
	var grown: Dictionary = Form.of({"age": 30, "face": face}).traits
	for age in [3, 7, 10, 12]:
		var t: Dictionary = Form.of({"age": age, "face": face}).traits
		for key in ["nose_l", "nose_out", "nose_hump", "jaw", "chin", "cheek", "brow", "long"]:
			check(float(t.get(key, 0.0)) < float(grown[key]) * 0.5, "aos %d anos o traço %s ainda não é de adulto (%.2f)" % [age, key, float(t.get(key, 0.0))])


## Os níveis que a placa escolhe sozinha trazem a pessoa inteira: com um só do cinto, a isométrica desenhava um cinto no ar.
func test_what_the_card_swaps_in_is_the_whole_person() -> void:
	for data in [{"age": 30}, {"sex": "Female", "age": 30}, {"age": 60, "beard": 1.0, "wear": {"hat": "straw", "apron": true}}, {"age": 8}]:
		for level in 4:
			var b: Dictionary = _built(data, level).body
			var parts := func(ix: PackedInt32Array) -> Dictionary:
				var out := {}
				for i in ix:
					out[_part(b, i)] = true
				return out
			var full: Dictionary = parts.call(b.tris[0])
			for k in [1, 2]:
				if b.tris[k].is_empty():
					continue
				var got: Dictionary = parts.call(b.tris[k])
				for what in [1, TOP, HAIR]:
					check(got.has(what) or not full.has(what), "nível %d, troca %d: a peça %d está nela (%s)" % [level, k, what, data])


## De longe a pessoa tem o mesmo contorno que de perto, de braço baixo, à frente e dobrado: medida só na pose do molde, a manga virava uma asa.
func test_the_far_person_keeps_the_shape_when_she_bends() -> void:
	const Thin := preload("res://tools/people/thin.gd")
	for data in [{"age": 30}, {"sex": "Female", "age": 30, "wear": {"top": "dress"}}, {"age": 30, "wear": {"top": "smock"}}]:
		for turns in [Thin._down(0.0), Thin._down(1.45), Thin._down(0.75, 1.7)]:
			var near := _shadow(data, 1, turns)
			for level in [2, 3]:
				var far := _shadow(data, level, turns)
				var off := 0; var all := 0
				for k in near.size():
					off += int(near[k] != far[k]); all += near[k]
				check(off < all * [0.0, 0.0, 0.10, 0.16][level], "nível %d, %s: %d de %d quadradinhos fora do contorno" % [level, data, off, all])


## O contorno visto de frente e de lado, em quadradinhos de 1,5 cm.
func _shadow(data: Dictionary, level: int, turns: Dictionary) -> PackedByteArray:
	const Thin := preload("res://tools/people/thin.gd")
	const STEP := 0.015
	const SIDE := 140
	var made := _built(data, level)
	var b: Dictionary = made.body
	var bones := PackedByteArray()
	for i in b.bone:
		bones.append(i)
	var p: PackedVector3Array = Thin._posed(b.p, bones, b.weight, made.joints, turns)
	var out := PackedByteArray(); out.resize(SIDE * SIDE * 2)
	for view in 2:
		for t in range(0, b.tris[0].size(), 3):
			var c := []
			for k in 3:
				var v := p[b.tris[0][t + k]]
				c.append(Vector2(v.x if view == 0 else v.z, v.y) / STEP + Vector2(SIDE * 0.5, 4))
			var low := Vector2(c[0]).min(c[1]).min(c[2]).floor(); var high := Vector2(c[0]).max(c[1]).max(c[2]).ceil()
			for y in range(maxi(int(low.y), 0), mini(int(high.y), SIDE)):
				for x in range(maxi(int(low.x), 0), mini(int(high.x), SIDE)):
					if out[(view * SIDE + y) * SIDE + x] == 0 and Geometry2D.point_is_inside_triangle(Vector2(x + 0.5, y + 0.5), c[0], c[1], c[2]):
						out[(view * SIDE + y) * SIDE + x] = 1
	return out


## A pele mais clara não é giz (menos claro, mais vermelho e amarelo), as claras seguem em ordem e do tom médio para baixo nada muda.
func test_the_fairest_skin_is_skin_and_not_chalk() -> void:
	var ramp: Array = preload("res://Scenes/npc_actor.gd").SKIN_RAMP
	var form := preload("res://Scenes/people/person_form.gd")
	var last := INF
	for i in ramp.size():
		var c: Color = form.fair(ramp[i])
		check(c.get_luminance() < last, "a rampa segue do claro ao escuro")
		last = c.get_luminance()
		if i >= 3:
			eq(c, ramp[i], "o tom médio e o escuro não mudam")
	var top: Color = form.fair(ramp[0])
	check(top.get_luminance() < 0.76 and top.s > 0.33, "a mais clara: luz %.2f, cor %.2f" % [top.get_luminance(), top.s])
	eq(form.fair(Color(0.4, 0.8, 0.9)), Color(0.4, 0.8, 0.9), "a cor de uma forma de poder fica como é")


## Os olhos que o motor não diz seguem os tons que ele diz: claros são comuns em pele e cabelo claros, raros em pele escura, e nunca proibidos.
func test_light_eyes_are_as_rare_as_in_life() -> void:
	var look := preload("res://Scenes/npc_look.gd")
	var ramp: Array = preload("res://Scenes/npc_actor.gd").SKIN_RAMP
	var hair: Array = preload("res://Scenes/npc_actor.gd").HAIR_RAMP
	var share := func(skin: Color, tone: Color) -> float:
		var light := 0
		for id in 4000:
			light += int(look.eyes_for(id, skin, tone) in [look.EYE_COLORS[3], look.EYE_COLORS[4]])
		return light / 4000.0
	var fair: float = share.call(ramp[0], hair[0])
	var dark: float = share.call(ramp[6], hair[4])
	var mixed: float = share.call(ramp[6], hair[0])
	check(fair > 0.45 and fair < 0.85, "pele e cabelo claros: %.3f" % fair)
	check(dark < 0.02 and mixed > 0.0 and mixed < 0.03, "pele escura: %.4f; com cabelo claro: %.4f" % [dark, mixed])
