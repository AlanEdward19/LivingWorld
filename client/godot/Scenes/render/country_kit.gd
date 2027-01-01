extends RefCounted
## #1369: a bancada de quem desenha a cidade pequena, a fazenda e as peças do filme: caixa, tubo, telhado e janela numa malha só por cor. Tudo é medido na planta do prédio: x ao
## longo da frente, z para fora, y = 0 no chão; `face(i)` leva a régua para uma das quatro paredes (0 frente, 1 direita, 2 fundos, 3 esquerda).

const Forms := preload("res://Scenes/render/house_forms.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const Solid := preload("res://Scenes/render/solid_material.gd")
const Urban := preload("res://Scenes/render/urban_front.gd")

var base := Transform3D.IDENTITY ## da planta para o mundo
var here := Transform3D.IDENTITY ## da régua de agora para a planta
var wide := 1.0
var deep := 1.0
var high := 2.0 ## a altura da parede
var door := 0.0 ## onde a porta está, ao longo da frente
var glass: Array = [] ## [Transform3D, medida]
var signs: Array = [] ## [texto, largura, altura, lugar, para onde olha, cor]
var _parts := {} ## [cor, matéria, é telhado] -> [vértices, normais]


func face(i: int) -> float:
	here = Transform3D(Basis(Vector3.UP, i * PI / 2.0), [Vector3(0, 0, deep / 2.0), Vector3(wide / 2.0, 0, 0), Vector3(0, 0, -deep / 2.0), Vector3(-wide / 2.0, 0, 0)][i])
	return wide if i % 2 == 0 else deep


func plot(at := Vector3.ZERO, turn := 0.0) -> void:
	here = Transform3D(Basis(Vector3.UP, turn), at)


func tri(a: Vector3, b: Vector3, c: Vector3, out: Vector3, color: Color, kind := 0) -> void:
	var xf := base * here
	var key := [color, kind, (xf * ((a + b + c) / 3.0)).y > high + 0.02]
	if not _parts.has(key):
		_parts[key] = [PackedVector3Array(), PackedVector3Array()]
	var v := PackedVector3Array()
	var n := PackedVector3Array()
	Forms._tri(v, n, xf * a, xf * b, xf * c, xf.basis * out)
	_parts[key][0].append_array(v)
	_parts[key][1].append_array(n)


func quad(a: Vector3, b: Vector3, c: Vector3, d: Vector3, out: Vector3, color: Color, kind := 0) -> void:
	tri(a, b, c, out, color, kind)
	tri(a, c, d, out, color, kind)


## Caixa de `size` com o meio em `at`; `rot` em graus.
func box(size: Vector3, at: Vector3, color: Color, kind := 0, rot := Vector3.ZERO) -> void:
	var b := Basis.from_euler(rot * PI / 180.0)
	for axis in 3:
		for side: float in [-1.0, 1.0]:
			var n := Vector3.ZERO
			n[axis] = side
			var u := Vector3.ZERO
			u[(axis + 1) % 3] = size[(axis + 1) % 3] / 2.0
			var w := Vector3.ZERO
			w[(axis + 2) % 3] = size[(axis + 2) % 3] / 2.0
			var m := n * size[axis] / 2.0
			quad(at + b * (m - u - w), at + b * (m + u - w), at + b * (m + u + w), at + b * (m - u + w), b * n, color, kind)


## Tubo ou tronco de cone em pé (`rot` o deita): raio de baixo e de cima.
func tube(low: float, top: float, tall: float, at: Vector3, color: Color, kind := 0, sides := 20, rot := Vector3.ZERO) -> void:
	var b := Basis.from_euler(rot * PI / 180.0)
	for i in sides:
		var p := Vector3(cos(TAU * i / sides), 0, sin(TAU * i / sides))
		var q := Vector3(cos(TAU * (i + 1) / sides), 0, sin(TAU * (i + 1) / sides))
		var up := Vector3(0, tall / 2.0, 0)
		var out := b * ((p + q).normalized() + Vector3(0, (low - top) / tall, 0))
		if low > 0.0:
			tri(at + b * (p * low - up), at + b * (q * low - up), at + b * (q * top + up), out, color, kind)
			tri(at + b * (p * low - up), at + b * -up, at + b * (q * low - up), b * Vector3.DOWN, color, kind)
		if top > 0.0:
			tri(at + b * (p * low - up), at + b * (q * top + up), at + b * (p * top + up), out, color, kind)
			tri(at + b * (p * top + up), at + b * up, at + b * (q * top + up), b * Vector3.UP, color, kind)


## Meia bola (a tampa do silo, a cúpula): `rise` = altura.
func dome(radius: float, rise: float, at: Vector3, color: Color, kind := 0, sides := 20) -> void:
	for ring in 5:
		var a := PI / 2.0 * ring / 5.0
		var z := PI / 2.0 * (ring + 1) / 5.0
		tube(radius * cos(a), radius * cos(z) if ring < 4 else 0.0, absf(rise) * (sin(z) - sin(a)), at + Vector3(0, rise * (sin(a) + sin(z)) / 2.0, 0), color, kind, sides, Vector3.ZERO if rise > 0.0 else Vector3(180, 0, 0))


## Barra de `a` até `b` (viga de torre, cabo, corrimão).
func bar(a: Vector3, b: Vector3, thick: float, color: Color, kind := 0) -> void:
	var way := b - a
	var y := way.normalized()
	var x := y.cross(Vector3.FORWARD if absf(y.z) < 0.9 else Vector3.RIGHT).normalized()
	var was := here
	here = here * Transform3D(Basis(x, y, x.cross(y)), (a + b) / 2.0)
	box(Vector3(thick, way.length(), thick), Vector3.ZERO, color, kind)
	here = was


## Telhado de duas águas de cumeeira ao longo de x, com as empenas na cor da parede; `at` = o meio, na altura da parede.
func roof(long: float, span: float, rise: float, at: Vector3, color: Color, wall: Color, kind := Detail.TILES, wall_kind := Detail.PLANKS, eave := 0.25) -> void:
	var half := span / 2.0
	var drop := rise * eave / half
	var x := long / 2.0 + eave * 0.8
	for s: float in [-1.0, 1.0]:
		var out := Vector3(0, half, s * rise)
		var low := at + Vector3(0, -drop, s * (half + eave))
		var top := at + Vector3(0, rise, 0)
		for lift: float in [0.0, 0.12]:
			quad(low + Vector3(-x, lift, 0), low + Vector3(x, lift, 0), top + Vector3(x, lift, 0), top + Vector3(-x, lift, 0), out if lift > 0.0 else -out, color, kind)
		quad(low + Vector3(-x, 0, 0), low + Vector3(x, 0, 0), low + Vector3(x, 0.12, 0), low + Vector3(-x, 0.12, 0), Vector3(0, 0, s), color.darkened(0.2))
		for e: float in [-1.0, 1.0]:
			quad(low + Vector3(e * x, 0, 0), top + Vector3(e * x, 0, 0), top + Vector3(e * x, 0.12, 0), low + Vector3(e * x, 0.12, 0), Vector3(e, 0, 0), Color("e9e4d8"))
			tri(at + Vector3(e * long / 2.0, 0, 0), at + Vector3(e * long / 2.0, 0, s * half), at + Vector3(e * long / 2.0, rise, 0), Vector3(e, 0, 0), wall, wall_kind)


## Janela de guilhotina na parede da régua: vidro, moldura, travessas, peitoril e, com `shutter`, as venezianas. `at` = o meio, no plano da parede.
func window(at: Vector3, size: Vector2, frame: Color, shutter: Variant = null, bars := Vector2i(2, 2)) -> void:
	glass.append([base * here * Transform3D(Basis.IDENTITY, at + Vector3(0, 0, 0.025)), Vector3(size.x, size.y, 0.03)])
	for s: float in [-1.0, 1.0]:
		box(Vector3(0.09, size.y + 0.18, 0.09), at + Vector3(s * (size.x / 2.0 + 0.045), 0, 0.045), frame)
		box(Vector3(size.x, 0.09, 0.09), at + Vector3(0, s * (size.y / 2.0 + 0.045), 0.045), frame)
		if shutter != null:
			for slat in 6:
				box(Vector3(size.x * 0.44, size.y / 6.0 - 0.015, 0.05), at + Vector3(s * (size.x * 0.72 + 0.1), (slat - 2.5) * size.y / 6.0, 0.03), shutter, 0, Vector3(-12, 0, 0))
	box(Vector3(size.x + 0.32, 0.07, 0.17), at + Vector3(0, -size.y / 2.0 - 0.09, 0.08), frame)
	for i in range(1, bars.x):
		box(Vector3(0.035, size.y, 0.05), at + Vector3((float(i) / bars.x - 0.5) * size.x, 0, 0.035), frame)
	for i in range(1, bars.y):
		box(Vector3(size.x, 0.035, 0.05), at + Vector3(0, (float(i) / bars.y - 0.5) * size.y, 0.035), frame)


## Fileiras de janelas em todas as paredes; `skip` = paredes e andares que ficam de fora ([face, andar]); na frente, o vão da porta fica livre.
func windows(floors: int, story: float, step: float, size: Vector2, frame: Color, shutter: Variant = null, skip: Array = [], bars := Vector2i(2, 2)) -> void:
	for side in 4:
		var long := face(side)
		var count := maxi(int((long - 0.8) / step), 1)
		for level in floors:
			if [side, level] in skip:
				continue
			for i in count:
				var x := (i - (count - 1) / 2.0) * step
				if side == 0 and level == 0 and absf(x - door) < size.x / 2.0 + 0.75:
					continue
				window(Vector3(x, level * story + story * 0.55, 0), size, frame, shutter if side == 0 else null, bars)


func sign_text(text: String, long: float, tall: float, at: Vector3, color := Color("fbf6e6")) -> void:
	var xf := base * here
	signs.append([text, long, tall, xf * at, xf.basis * Vector3(0, 0, 1), color])


## Escada de `count` degraus que sobe até `tall`, com a frente em +z a partir de `at`.
func stairs(long: float, tall: float, count: int, at: Vector3, color: Color, kind := Detail.STONE) -> void:
	for i in count:
		var up := tall * (count - i) / count
		box(Vector3(long, up, 0.3), at + Vector3(0, up / 2.0, i * 0.3 + 0.15), color, kind)


## Põe tudo em `root`: uma malha por cor, os vidros (devolvidos, para acender) e os letreiros.
func build(root: Node3D, glass_material: Material) -> Array:
	for key: Array in _parts:
		if _parts[key][0].is_empty():
			continue
		var node := MeshInstance3D.new()
		node.mesh = Forms._mesh(_parts[key][0], _parts[key][1])
		node.material_override = Solid.of(key[0], key[1])
		var part := "RoofCountry" if key[2] else "Trim"
		node.name = part
		node.set_meta("part", part)
		node.set_meta("whole_front", true) # `party_walls.WHOLE`
		root.add_child(node)
	var panes: Array = []
	for pane: Array in glass:
		var node := MeshInstance3D.new()
		var mesh := BoxMesh.new()
		mesh.size = pane[1]
		node.mesh = mesh
		node.material_override = glass_material
		node.transform = pane[0]
		node.name = "Window"
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		root.add_child(node)
		panes.append(node)
	for said: Array in signs:
		var label := Urban._letters(said[0], said[1], said[2], said[3], said[4])
		label.modulate = said[5]
		root.add_child(label)
	return panes
