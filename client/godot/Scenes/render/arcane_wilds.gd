extends "res://Scenes/render/arcane_places.gd"
## #1371: mais três lugares do mundo escondido, pela mesma receita com semente: o poço do Conselho (um salão redondo, enterrado, com a árvore de latão no
## meio), a mata velha e o campo de arco-e-vento, o jogo de vassoura. Desenho nosso.


static func council(seed_value: int) -> Dictionary:
	var made := new()
	made._begin(seed_value)
	made._council()
	return made._made()


static func forest(seed_value: int) -> Dictionary:
	var made := new()
	made._begin(seed_value)
	made._forest()
	return made._made()


static func pitch(seed_value: int) -> Dictionary:
	var made := new()
	made._begin(seed_value)
	made._pitch()
	return made._made()


## Tubo que segue pontos e afina: galho, raiz, braço de latão.
func limb(points: Array[Vector3], from: float, to: float, color: Color, sides := 6) -> void:
	var last: Array[Vector3] = []
	for i in points.size():
		var ahead := (points[mini(i + 1, points.size() - 1)] - points[maxi(i - 1, 0)]).normalized()
		var u := ahead.cross(Vector3.FORWARD if absf(ahead.z) < 0.9 else Vector3.RIGHT).normalized()
		var v := ahead.cross(u)
		var r := lerpf(from, to, float(i) / (points.size() - 1))
		var ring: Array[Vector3] = []
		for k in sides:
			ring.append(points[i] + (u * cos(TAU * k / sides) + v * sin(TAU * k / sides)) * r)
		if i > 0:
			for k in sides:
				var n := (k + 1) % sides
				quad(last[k], last[n], ring[n], ring[k], (last[k] + ring[n]) / 2 - (points[i] + points[i - 1]) / 2, color)
		last = ring


# --- o Conselho ----------------------------------------------------------------------------------------------------------------------------

func _council() -> void:
	const R := 31.0
	var floors := rng.randi_range(7, 9)
	var dark := kind(tile.darkened(0.45), TILE_CODE)
	var marble := kind(Color("35322f"), PLASTER_CODE)
	var pale := kind(Color("b9a98c"), PLASTER_CODE)
	var brass := metal
	var fire := Color("ff9a4a")
	const N := 24
	for ring in 12: # o chão em raios, claro e escuro
		for k in N * 2:
			var a := TAU * k / (N * 2)
			var b := TAU * (k + 1) / (N * 2)
			var p := R * ring / 12.0
			var q := R * (ring + 1) / 12.0
			quad(Vector3(cos(a) * p, 0, sin(a) * p), Vector3(cos(b) * p, 0, sin(b) * p), Vector3(cos(b) * q, 0, sin(b) * q), Vector3(cos(a) * q, 0, sin(a) * q), Vector3.UP,
				brass if ring in [4, 9] else marble if (k + ring) % 2 == 0 else pale.darkened(0.3))
	var y := 0.0
	for f in floors:
		var h := 9.0 if f == 0 else 5.4
		for k in N:
			var a := TAU * k / N
			var mid := a + PI / N
			var out := Vector3(cos(mid), 0, sin(mid))
			var wide := 2.0 * R * tan(PI / N)
			var bay := Transform3D(Basis.looking_at(out, Vector3.UP), out * R + Vector3.UP * y)
			box(bay * Transform3D(Basis(), Vector3(0, h / 2, -5.0)), Vector3(wide * 1.3, h, 0.6), dark) # o fundo
			box(bay * Transform3D(Basis(), Vector3(0, -0.25, -2.4)), Vector3(wide * 1.16, 0.5, 5.4), marble)
			var post := Transform3D(Basis(Vector3.UP, -a), Vector3(cos(a), 0, sin(a)) * R + Vector3.UP * y)
			lathe(post, [Vector2(0.75, 0), Vector2(0.75, 0.5), Vector2(0.5, 0.7), Vector2(0.46, h * 0.72), Vector2(0.85, h * 0.8), Vector2(0.95, h)], [marble, brass, dark, brass, pale], 10)
			for s in 8: # o arco
				var p := PI * s / 8
				var q := PI * (s + 1) / 8
				var w := wide / 2 - 0.4
				var base := h * 0.78
				var up := h - base - 0.5
				quad(bay * Vector3(-cos(p) * w, base + sin(p) * up, 0), bay * Vector3(-cos(q) * w, base + sin(q) * up, 0), bay * Vector3(-cos(q) * w, h, 0), bay * Vector3(-cos(p) * w, h, 0), bay.basis.z, pale if f == 0 else dark)
			if f == 0: # as lareiras por onde se chega, todas acesas
				if k % 2 == 0:
					box(bay * Transform3D(Basis(), Vector3(0, 2.7, -4.4)), Vector3(4.6, 5.4, 1.0), pale)
					box(bay * Transform3D(Basis(), Vector3(0, 5.6, -4.2)), Vector3(5.2, 0.5, 1.6), brass)
					quad(bay * Vector3(-1.5, 0.1, -3.85), bay * Vector3(1.5, 0.1, -3.85), bay * Vector3(1.5, 3.8, -3.85), bay * Vector3(-1.5, 3.8, -3.85), bay.basis.z, Color("3a1d10"), true)
					for t in 5:
						lathe(bay * Transform3D(Basis(), Vector3(-1.0 + t * 0.5, 0.1, -3.4)), [Vector2(0.32, 0), Vector2(0.36, 0.5), Vector2(0, rng.randf_range(1.6, 3.0))], [Color("ffd27a"), fire], 5, 0.0, true)
					if k % 4 == 0:
						lights.append(bay * Vector3(0, 2.0, -1.6))
				else:
					lancet(bay * Transform3D(Basis(), Vector3(0, 0.0, -4.6)), 2.6, 6.2, brass, true)
			else:
				for s in 9:
					box(bay * Transform3D(Basis(), Vector3(-wide / 2 + wide * s / 8.0, 0.55, 0)), Vector3(0.09, 1.1, 0.09), brass)
				box(bay * Transform3D(Basis(), Vector3(0, 1.12, 0)), Vector3(wide, 0.12, 0.2), brass)
				panes(bay * Transform3D(Basis(), Vector3(-wide * 0.2, 0.1, -4.6)), 1.5, 3.2, dark, 3, 5)
				panes(bay * Transform3D(Basis(), Vector3(wide * 0.2, 1.0, -4.6)), 1.5, 2.2, dark, 3, 3)
				if (k + f) % 3 == 0:
					lathe(bay * Transform3D(Basis(), Vector3(0, h * 0.62, 0.1)), [Vector2(0, -0.5), Vector2(0.4, 0), Vector2(0, 0.55)], [Color("ffd994")], 8, 0.0, true)
				if f % 2 == 1 and k % 4 == 0: # estandarte
					var cloth := kind([Color("6e2f34"), Color("2f4f66"), Color("6b5a2c"), Color("35513f")][(k / 4 + f) % 4], Detail.FABRIC)
					box(bay * Transform3D(Basis(), Vector3(0, -2.4, 0.3)), Vector3(1.9, 5.6, 0.08), cloth)
					box(bay * Transform3D(Basis(), Vector3(0, -2.0, 0.36)), Vector3(0.9, 0.9, 0.05), brass)
		y += h
	for k in N: # a cúpula de vidro, com a noite do lado de fora
		for s in 6:
			var a := TAU * k / N
			var b := TAU * (k + 1) / N
			var p := PI / 2 * s / 6
			var q := PI / 2 * (s + 1) / 6
			var at := func(ang: float, t: float) -> Vector3: return Vector3(cos(ang) * cos(t) * R, y + sin(t) * R * 0.55, sin(ang) * cos(t) * R)
			quad(at.call(a, p), at.call(b, p), at.call(b, q), at.call(a, q), Vector3.DOWN, Color("2b4668").lerp(Color("5f86a8"), s / 6.0), true)
			limb([at.call(a, p), at.call(a, q)] as Array[Vector3], 0.28, 0.28, brass, 4)
			limb([at.call(a, q), at.call(b, q)] as Array[Vector3], 0.16, 0.16, brass, 4)
	# a árvore de latão: cada folha acesa é um dos que têm magia
	for i in 4:
		lathe(Transform3D.IDENTITY, [Vector2(9.0 - i * 1.3, i * 0.45), Vector2(9.0 - i * 1.3, i * 0.45 + 0.45), Vector2(0, i * 0.45 + 0.45)], [marble, pale], 24)
	for i in 9: # raízes e tronco trançado
		var a := TAU * i / 9
		var way: Array[Vector3] = []
		for s in 9:
			var t := s / 8.0
			var turn := a + t * 2.2
			way.append(Vector3(cos(turn), 0, sin(turn)) * lerpf(4.6, 0.8, sqrt(t)) + Vector3.UP * (1.8 + t * 14.0))
		limb(way, 0.75, 0.42, brass, 7)
	for i in 26:
		var a := TAU * i / 26 * 5.0 + rng.randf_range(-0.2, 0.2)
		var far := rng.randf_range(9.0, 17.0)
		var high := rng.randf_range(3.0, 17.0)
		var way: Array[Vector3] = []
		for s in 8:
			var t := s / 7.0
			way.append(Vector3(cos(a + t * 0.5), 0, sin(a + t * 0.5)) * (0.7 + far * t) + Vector3.UP * (13.5 + high * pow(t, 0.7)))
		limb(way, 0.34, 0.07, brass, 5)
		for s in range(3, 8):
			for _k in 5:
				lathe(Transform3D(Basis(), way[s] + Vector3(rng.randf_range(-1.6, 1.6), rng.randf_range(-1.5, 0.8), rng.randf_range(-1.6, 1.6))), [Vector2(0, -0.26), Vector2(0.14, 0), Vector2(0, 0.26)], [Color("ffd98a") if rng.randf() < 0.75 else Color("9fd6c8")], 4, 0.0, true)
	lights.append(Vector3(0, 12, 6))
	lights.append(Vector3(6, 24, 0))
	for _i in 70:
		var a := rng.randf() * TAU
		var d := rng.randf_range(10.5, 28.0)
		folk(Vector3(cos(a) * d, 0, sin(a) * d), [Color("3a2f52"), Color("5a2a2f"), Color("2c4a46"), Color("3d3a36"), Color("7a5a2c")][rng.randi() % 5], rng.randf_range(1.55, 1.85))


# --- a mata velha --------------------------------------------------------------------------------------------------------------------------

func _forest() -> void:
	var earth := kind(Color("3f3a2c"), Detail.SOIL)
	var moss := kind(Color("46563a"), GRASS_CODE)
	var bark := [kind(Color("4a4238"), Detail.BARK), kind(Color("3d3934"), Detail.BARK), kind(Color("56493a"), Detail.BARK)]
	bend = rng.randf_range(4.0, 8.0) * (1.0 if rng.randf() < 0.5 else -1.0)
	var way := func(z: float) -> float: return sin(z * 0.045) * bend - sin(24.0 * 0.045) * bend
	var ground := func(x: float, z: float) -> float:
		var off := absf(x - way.call(z) as float)
		return smoothstep(2.0, 9.0, off) * (1.4 + 2.6 * noise.get_noise_2d(x * 4.0, z * 4.0)) + maxf(0.0, off - 14.0) * 0.1
	for i in 70:
		for k in 70:
			var x := -70.0 + i * 2.0
			var z := 34.0 - k * 2.0
			quad(Vector3(x, ground.call(x, z), z), Vector3(x + 2, ground.call(x + 2, z), z), Vector3(x + 2, ground.call(x + 2, z - 2), z - 2), Vector3(x, ground.call(x, z - 2), z - 2), Vector3.UP,
				earth if absf(x + 1.0 - way.call(z) as float) < 2.6 else moss.darkened(rng.randf() * 0.2))
	for i in 95: # as árvores: raiz em garra, tronco torcido, galho que fecha o céu
		var near := i < 20
		var z := (22.0 - i * 4.4) if near else rng.randf_range(-100.0, 26.0)
		var side := 1.0 if i % 2 == 0 else -1.0
		var x := (way.call(z) as float) + side * (rng.randf_range(5.6, 8.0) if near else rng.randf_range(10.0, 60.0))
		var foot := Vector3(x, ground.call(x, z), z)
		var fat := rng.randf_range(1.2, 2.3)
		var tall := rng.randf_range(20.0, 34.0)
		var skin: Color = bark[rng.randi() % 3]
		var lean := Vector3(-side * rng.randf_range(0.0, 0.2) if near else rng.randf_range(-0.15, 0.15), 1, rng.randf_range(-0.12, 0.12))
		var trunk: Array[Vector3] = []
		var phase := rng.randf() * TAU
		for s in 9:
			var t := s / 8.0
			trunk.append(foot + lean * tall * t + Vector3(cos(phase + t * 5.0), 0, sin(phase + t * 4.0)) * fat * 0.7 * t - Vector3.UP * 0.5)
		limb(trunk, fat, fat * 0.24, skin, 9)
		for r in 7:
			var a := TAU * r / 7 + phase
			var far := fat * rng.randf_range(2.0, 3.6)
			var root: Array[Vector3] = [foot + Vector3(cos(a), 0, sin(a)) * fat * 0.5 + Vector3.UP * fat * 1.5]
			for s in range(1, 5):
				var p := foot + Vector3(cos(a + s * 0.16), 0, sin(a + s * 0.16)) * far * s / 4.0
				root.append(Vector3(p.x, (ground.call(p.x, p.z) as float) + fat * 0.9 * pow(1.0 - s / 4.0, 2.0) - (0.4 if s == 4 else 0.0), p.z))
			limb(root, fat * 0.42, 0.08, skin, 5)
		for b in 9 if near else 5:
			var t := rng.randf_range(0.28, 0.95)
			var start := trunk[int(t * 8.0)]
			var a := rng.randf() * TAU
			var far := rng.randf_range(4.0, 10.0) * (1.2 - t * 0.5)
			var arm: Array[Vector3] = []
			for s in 6:
				var u := s / 5.0
				arm.append(start + Vector3(cos(a + u * 0.9), 0, sin(a + u * 0.7)) * far * u + Vector3.UP * (sin(u * 2.6) * far * 0.42 + rng.randf_range(-0.3, 0.3)))
			limb(arm, fat * 0.26, 0.05, skin, 5)
			for s in [3, 5]:
				lathe(Transform3D(Basis.from_euler(Vector3(rng.randf(), rng.randf() * 6.0, rng.randf())), arm[s] + Vector3.UP * 0.4), [Vector2(0, -0.9), Vector2(rng.randf_range(1.5, 2.8), -0.2), Vector2(rng.randf_range(1.0, 2.0), 0.7), Vector2(0, 1.2)], [moss.darkened(0.3)], 7)
	for i in 60: # cogumelos que acendem e olhos no escuro
		var z := rng.randf_range(-70.0, 20.0)
		var side := 1.0 if rng.randf() < 0.5 else -1.0
		var x := (way.call(z) as float) + side * rng.randf_range(2.8, 7.0)
		var foot := Vector3(x, ground.call(x, z), z)
		for _k in 4:
			var at := foot + Vector3(rng.randf_range(-0.8, 0.8), 0, rng.randf_range(-0.8, 0.8))
			var h := rng.randf_range(0.2, 0.75)
			lathe(Transform3D(Basis(), at), [Vector2(0.05, -0.2), Vector2(0.04, h)], [Color("c8c2ae")], 5)
			lathe(Transform3D(Basis(), at + Vector3.UP * h), [Vector2(h * 0.55, -0.03), Vector2(h * 0.4, h * 0.25), Vector2(0, h * 0.4)], [Color("6fd0c4") if i % 3 > 0 else Color("b48ae0")], 7, 0.0, true)
		if i % 5 == 0:
			lights.append(foot + Vector3.UP * 0.9)
		elif i % 5 == 1:
			for e: float in [-0.14, 0.14]:
				lathe(Transform3D(Basis(), foot + Vector3(side * 6.0 + e, rng.randf_range(1.6, 1.7), 0)), [Vector2(0, -0.05), Vector2(0.06, 0), Vector2(0, 0.05)], [Color("ffcf5a")], 5, 0.0, true)
	var gate := Vector3(way.call(-26.0), 0.0, -26.0) # o arco de pedra antigo, onde a trilha deixa de ser da escola
	for s: float in [-1.0, 1.0]:
		box(Transform3D(Basis(Vector3.BACK, s * 0.05), gate + Vector3(s * 3.0, 3.0, 0)), Vector3(1.5, 7.4, 1.6), stone)
		_needle(Transform3D(Basis(), gate + Vector3(s * 3.1, 6.6, 0)), 0.6, 3.4)
	for s in 10:
		var a := PI * (s + 0.5) / 10
		box(Transform3D(Basis(Vector3.BACK, a), gate + Vector3(cos(a) * 3.0, 6.4 + sin(a) * 3.0, 0)), Vector3(1.3, 1.02, 1.5), stone)
	lamp(gate + Vector3(0, 7.6, 0), 1.2, Color("a9e0d4"))
	folk(Vector3(way.call(6.0), 0.05, 6.0), Color("5a2a2f"), 1.5)
	lamp(Vector3((way.call(6.0) as float) + 0.5, 1.0, 5.8), 0.4)


# --- o campo de arco-e-vento -----------------------------------------------------------------------------------------------------------------

func _pitch() -> void:
	const LONG := 66.0
	const WIDE := 40.0
	var turf := [kind(Color("5e7f3f"), GRASS_CODE), kind(Color("6b8c47"), GRASS_CODE)]
	var wood := kind(Color("5a4634"), WOOD_CODE)
	var flags: Array[Color] = [Color("a8323a"), Color("2f5f9a"), Color("d09a2c"), Color("3a7a55")]
	for k in 72:
		var a := TAU * k / 72
		var b := TAU * (k + 1) / 72
		for ring in 10:
			var p := ring / 10.0
			var q := (ring + 1) / 10.0
			quad(Vector3(cos(a) * LONG * p, 0, sin(a) * WIDE * p), Vector3(cos(b) * LONG * p, 0, sin(b) * WIDE * p), Vector3(cos(b) * LONG * q, 0, sin(b) * WIDE * q), Vector3(cos(a) * LONG * q, 0, sin(a) * WIDE * q), Vector3.UP, turf[ring % 2])
		for ring in 30: # os morros em volta
			var p := 1.0 + ring * 0.28
			var q := p + 0.28
			var h := func(ang: float, t: float) -> float: return maxf(0.0, t - 1.6) * 7.0 * (1.0 + noise.get_noise_2d(cos(ang) * t * 60.0, sin(ang) * t * 60.0) * 1.8) + maxf(0.0, t - 5.0) * 26.0 * (1.0 + noise.get_noise_2d(cos(ang) * 200.0, sin(ang) * 200.0) * 1.6)
			var at := func(ang: float, t: float) -> Vector3: return Vector3(cos(ang) * LONG * t, (h.call(ang, t) as float) - 0.1, sin(ang) * WIDE * t * lerpf(1.0, 1.6, minf(1.0, t / 5.0)))
			quad(at.call(a, p), at.call(b, p), at.call(b, q), at.call(a, q), Vector3.UP, (turf[0] as Color).darkened(rng.randf_range(0.08, 0.2)))
			if ring > 3 and rng.randf() < 0.5:
				pine(at.call(rng.randf_range(a, b), rng.randf_range(p, q)), rng.randf_range(8.0, 16.0))
	var stands := rng.randi_range(12, 15)
	for i in stands: # as torres da torcida, cada uma da cor de uma casa
		var a := TAU * (i + 0.5) / stands
		var foot := Vector3(cos(a) * (LONG + 8.0), 0, sin(a) * (WIDE + 8.0))
		var turn := Basis.looking_at(Vector3(foot.x, 0, foot.z * 1.6).normalized(), Vector3.UP)
		var tall := rng.randf_range(15.0, 27.0)
		var team := i % 4
		var cloth := kind(flags[team], Detail.FABRIC)
		var xf := Transform3D(turn, foot)
		for cx: float in [-4.0, 4.0]:
			for cz: float in [-3.4, 3.4]:
				box(xf * Transform3D(Basis(), Vector3(cx, tall / 2, cz)), Vector3(0.6, tall, 0.6), wood)
		for lay in int(tall / 5.0):
			for s: float in [-1.0, 1.0]:
				for face: float in [-3.4, 3.4]:
					box(xf * Transform3D(Basis(Vector3.BACK, s * 0.56), Vector3(0, lay * 5.0 + 2.5, face)), Vector3(9.3, 0.3, 0.3), wood)
		for fold in 9: # o pano pregueado que desce da arquibancada
			box(xf * Transform3D(Basis(), Vector3(-4.0 + fold, tall * 0.72, 3.75 + (0.18 if fold % 2 == 0 else 0.0))), Vector3(1.0, tall * 0.5, 0.12), cloth if fold % 2 == 0 else lime)
		box(xf * Transform3D(Basis(), Vector3(0, tall, 0)), Vector3(9.6, 0.6, 8.4), wood)
		for row in 4:
			box(xf * Transform3D(Basis(), Vector3(0, tall + 0.5 + row * 0.8, 2.4 - row * 1.9)), Vector3(9.0, 0.9 + row * 0.1, 1.8), wood)
			for seat in 9:
				if rng.randf() < 0.82:
					folk(xf * Vector3(-4.0 + seat, tall + 0.95 + row * 0.85, 2.6 - row * 1.9), flags[team].lerp(Color("3d3a36"), rng.randf_range(0.0, 0.7)), rng.randf_range(1.4, 1.8))
		for s: float in [-1.0, 1.0]:
			box(xf * Transform3D(Basis(), Vector3(s * 4.6, tall + 4.0, -3.6)), Vector3(0.4, 8.0, 0.4), wood)
			tri(xf * Vector3(s * 4.6, tall + 13.6, -3.6), xf * Vector3(s * 4.6, tall + 11.6, -3.6), xf * Vector3(s * 4.6 + 3.4, tall + 12.4, -4.2), xf.basis.z, cloth)
			tri(xf * Vector3(s * 4.6, tall + 13.6, -3.6), xf * Vector3(s * 4.6, tall + 11.6, -3.6), xf * Vector3(s * 4.6 + 3.4, tall + 12.4, -4.2), -xf.basis.z, cloth)
		lathe(xf * Transform3D(Basis(), Vector3(0, tall + 8.0, -1.2)), [Vector2(7.6, 0), Vector2(3.4, 1.7), Vector2(0.4, 5.4), Vector2(0, 7.2)], [cloth, lime, metal], 8, PI / 8)
	for k in 7: # os aros de vento: um caminho no ar, cada um de um tamanho e virado para um lado
		var t := TAU * k / 7
		var at := Vector3(cos(t) * LONG * 0.6, rng.randf_range(11.0, 27.0), sin(t) * WIDE * 0.55)
		var r := rng.randf_range(3.0, 4.6)
		var ring: Array[Vector3] = []
		var tilt := Basis(Vector3.UP, -t + rng.randf_range(-0.4, 0.4))
		for s in 25:
			ring.append(at + tilt * Vector3(cos(TAU * s / 24) * r, sin(TAU * s / 24) * r, 0))
		limb(ring, 0.28, 0.28, metal, 6)
		for s in 12:
			lathe(Transform3D(Basis(), at + tilt * Vector3(cos(TAU * s / 12), sin(TAU * s / 12), 0) * (r + 0.4)), [Vector2(0, -0.3), Vector2(0.2, 0), Vector2(0, 0.3)], [Color("ffe2a0")], 5, 0.0, true)
		box(Transform3D(Basis(), Vector3(at.x, (at.y - r) / 2, at.z)), Vector3(0.35, at.y - r, 0.35), metal)
		for team in 2: # quem joga, no meio da curva
			var rider := at + tilt * Vector3(rng.randf_range(-6.0, 6.0), rng.randf_range(-3.0, 3.0), rng.randf_range(3.0, 10.0))
			var go := Basis(Vector3.UP, -t + PI / 2) * Basis(Vector3.BACK, rng.randf_range(-0.5, 0.5))
			limb([rider + go * Vector3(0, 0, 1.3), rider + go * Vector3(0, 0.1, -0.9)] as Array[Vector3], 0.05, 0.05, wood, 5)
			limb([rider + go * Vector3(0, 0, 1.0), rider + go * Vector3(0, 0, 1.9)] as Array[Vector3], 0.08, 0.3, kind(Color("b08a4c"), Detail.THATCH), 7)
			var c := kind(flags[(k + team * 2) % 4], Detail.FABRIC)
			limb([rider + go * Vector3(0, 0.1, 0.3), rider + go * Vector3(0, 0.75, -0.25)] as Array[Vector3], 0.26, 0.2, c, 7)
			quad(rider + go * Vector3(-0.25, 0.75, -0.1), rider + go * Vector3(0.25, 0.75, -0.1), rider + go * Vector3(0.55, 0.45, 1.8), rider + go * Vector3(-0.55, 0.45, 1.8), go.y, c)
			lathe(Transform3D(go, rider + go * Vector3(0, 0.85, -0.35)), [Vector2(0, -0.12), Vector2(0.13, 0.04), Vector2(0, 0.2)], [Color("b98a6a")], 7)
