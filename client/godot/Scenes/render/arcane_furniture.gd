extends "res://Scenes/render/arcane_places.gd"
## #1371: os móveis do mundo mágico (`model.kind` = `arcana-*`), em metros, centrados no chão e com o fundo para -Z, dentro de `sizeM`. Uma malha de corpo e, quando
## a peça brilha, uma de luz: a mesma forma, medida e cor é uma malha só para o mundo todo.

const Merge := preload("res://Scenes/render/building_mesh.gd")
const Look := preload("res://Scenes/render/arcane_look.gd")
const KINDS := ["longtable", "bench", "dais", "lectern", "desk", "board", "dummy", "cauldron", "jars", "books", "globe", "bunk", "trunk", "hearth", "trophies", "candles", "wands", "counter",
	"brooms", "robes", "scales", "vault", "bar", "cage", "bars", "ward", "larder", "nest", "cases", "portrait"]
const Moving := preload("res://Scenes/pictures/moving_pictures.gd")
const VARIATIONS := 3
const PORTRAIT_M := 1.1 ## a altura da moldura do retrato

static var _kept: Dictionary = {}

var w: float
var h: float
var d: float
var wood: Color
var tone: Color ## a cor de destaque da peça
var iron := kind(Color("2c2f31"), Detail.METAL)
var brass := kind(Color("b88f45"), Detail.METAL)


static func has(what: String) -> bool:
	return what.begins_with("arcana-") and what.substr(7) in KINDS


static func add(parent: Node3D, what: String, size: Vector3, style: Dictionary, variation: int) -> void:
	var made := meshes(what, size, style, absi(variation) % VARIATIONS)
	for part: String in ["body", "glow"]:
		if (made[part] as ArrayMesh).get_surface_count() == 0:
			continue
		var piece := MeshInstance3D.new()
		piece.mesh = made[part]
		piece.material_override = Merge.body_material() if part == "body" else Look.glass()
		if part == "glow":
			piece.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		parent.add_child(piece)
	if what == "arcana-portrait": # a foto é de gente do mundo e se mexe: o material é o da moldura de mesmo número
		var photo := MeshInstance3D.new()
		photo.mesh = _pane(Vector2(size.x - 0.2, PORTRAIT_M - 0.2))
		photo.position = Vector3(0, size.y - PORTRAIT_M / 2, -size.z / 2 + 0.056)
		photo.material_override = Moving.frame(variation)
		photo.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		parent.add_child(photo)


static func _pane(size: Vector2) -> QuadMesh:
	if not _kept.has(size):
		_kept[size] = QuadMesh.new()
		_kept[size].size = size
	return _kept[size]


static func meshes(what: String, size: Vector3, style: Dictionary, variation: int) -> Dictionary:
	var key := [what, size, style, variation].hash()
	if not _kept.has(key):
		var made := new()
		made._begin(hash([what, variation]) % 9973)
		made.w = size.x
		made.h = size.y
		made.d = size.z
		made.wood = kind(Color(str(style.get("wood", "6a4526"))), Detail.PLANKS)
		made.tone = Color(str(style.get("accent", "c9a45c")))
		made.call("_make_" + what.substr(7))
		_kept[key] = made._meshes()
	return _kept[key]


func _at(x: float, y: float, z: float) -> Transform3D:
	return Transform3D(Basis(), Vector3(x, y, z))


func _slab(x: float, y: float, z: float, sx: float, sy: float, sz: float, color: Color, glow := false) -> void: # `y` = a base
	box(_at(x, y + sy / 2, z), Vector3(sx, sy, sz), color, glow)


func _legs(sx: float, high: float, sz: float, thick: float, color: Color) -> void:
	for x: float in [-1.0, 1.0]:
		for z: float in [-1.0, 1.0]:
			lathe(_at(x * (sx / 2 - thick), 0, z * (sz / 2 - thick)), [Vector2(thick * 0.7, 0), Vector2(thick, high * 0.25), Vector2(thick * 0.5, high * 0.5), Vector2(thick, high)], [color], 8)


func _flame(at: Vector3, s: float, color := Color("ffd58a")) -> void:
	lathe(Transform3D(Basis(), at), [Vector2(0, 0), Vector2(0.3, 0.35) * s, Vector2(0.18, 0.7) * s, Vector2(0, 1.3) * s], [color, color.lightened(0.4)], 6, 0.0, true)


func _candle(at: Vector3, tall: float) -> void:
	lathe(Transform3D(Basis(), at), [Vector2(0.028, 0), Vector2(0.026, tall), Vector2(0, tall)], [Color("efe4c8")], 7)
	_flame(at + Vector3.UP * tall, 0.055)


func _bottle(at: Vector3, s: float, color: Color) -> void:
	lathe(Transform3D(Basis(), at), [Vector2(0.09, 0) * s, Vector2(0.26, 0.12) * s, Vector2(0.27, 0.4) * s, Vector2(0.08, 0.66) * s, Vector2(0.08, 0.84) * s], [color], 8, 0.0, true)
	lathe(Transform3D(Basis(), at + Vector3.UP * 0.84 * s), [Vector2(0.1, 0) * s, Vector2(0.09, 0.14) * s, Vector2(0, 0.14) * s], [wood], 6)


func _book_row(from: Vector3, long: float, tall: float, thick: float) -> void:
	var x := 0.0
	while x < long - 0.05:
		var wide := rng.randf_range(0.03, 0.065)
		var high := tall * rng.randf_range(0.72, 0.96)
		var tint: Color = [Color("8f3b34"), Color("3f5a4a"), Color("33496b"), Color("7a5a2c"), Color("54355c"), Color("a58a58")][rng.randi() % 6]
		_slab(from.x + x + wide / 2, from.y, from.z, wide * 0.92, high, thick, kind(tint, Detail.FABRIC))
		if rng.randf() < 0.5:
			_slab(from.x + x + wide / 2, from.y + high * 0.7, from.z + thick / 2, wide * 0.92, 0.015, 0.006, brass)
		x += wide


## O corpo de uma estante: laterais, fundo e `rows` prateleiras. Devolve a altura do vão de cada uma.
func _case(rows: int) -> float:
	var step := (h - 0.22) / rows
	for s: float in [-1.0, 1.0]:
		_slab(s * (w / 2 - 0.03), 0, 0, 0.06, h - 0.08, d, wood)
	_slab(0, 0, -d / 2 + 0.015, w, h - 0.08, 0.03, wood.darkened(0.25))
	for i in rows + 1:
		_slab(0, 0.06 + i * step, 0, w - 0.08, 0.035, d - 0.04, wood)
	_slab(0, h - 0.12, 0, w, 0.1, d, wood.lightened(0.05))
	lathe(_at(0, h - 0.03, 0), [Vector2(0.09, 0), Vector2(0, 0.03)], [brass], 8)
	return step


# --- escola -------------------------------------------------------------------------------------------------------------------------------

func _make_longtable() -> void:
	_slab(0, h - 0.07, 0, w, 0.07, d * 0.92, wood)
	for x: float in [-0.42, 0.0, 0.42]:
		_slab(x * w, 0, 0, 0.12, h - 0.07, d * 0.5, wood.darkened(0.12))
		_slab(x * w, 0, 0, 0.16, 0.08, d * 0.86, wood.darkened(0.12))
	_slab(0, 0.24, 0, w * 0.84, 0.07, 0.07, wood.darkened(0.2))
	_slab(0, h, 0, w * 0.98, 0.006, d * 0.26, kind(Color("7a2f38"), Detail.FABRIC))
	for i in 6: # pratos, taças e travessas
		var x := (i - 2.5) * w / 6.3
		for z: float in [-0.3, 0.3]:
			lathe(_at(x, h, z * d), [Vector2(0.06, 0), Vector2(0.13, 0.02), Vector2(0.12, 0.022), Vector2(0, 0.012)], [brass], 12)
			lathe(_at(x + 0.19, h, z * d), [Vector2(0.035, 0), Vector2(0.01, 0.02), Vector2(0.01, 0.07), Vector2(0.04, 0.11), Vector2(0.035, 0.16)], [brass], 8)
		if i % 2 == 0:
			_candle(Vector3(x + 0.1, h, 0), 0.16)
		else:
			lathe(_at(x + 0.1, h, 0), [Vector2(0.1, 0), Vector2(0.17, 0.06), Vector2(0.1, 0.12), Vector2(0, 0.17)], [brass, kind(Color("b0783c"), Detail.PLASTER)], 10)


func _make_bench() -> void:
	_slab(0, h - 0.06, 0, w, 0.06, d, wood)
	for x: float in [-0.42, 0.42]:
		_slab(x * w, 0, 0, 0.08, h - 0.06, d * 0.8, wood.darkened(0.15))
	_slab(0, h * 0.35, 0, w * 0.84, 0.06, 0.05, wood.darkened(0.2))


func _make_dais() -> void:
	_slab(0, 0, 0, w, 0.14, d, kind(Color("7d766b"), Detail.STONE))
	_slab(0, 0.14, 0, w * 0.86, 0.32, d * 0.76, wood)
	_slab(0, 0.46, 0.02, w * 0.72, 0.07, d * 0.62, kind(Color("7a2f38"), Detail.FABRIC))
	_slab(0, 0.46, -d * 0.38, w * 0.86, h - 0.72, 0.08, wood)
	_slab(0, 0.6, -d * 0.31, w * 0.6, h * 0.42, 0.04, kind(Color("7a2f38"), Detail.FABRIC))
	for s: float in [-1.0, 1.0]:
		_slab(s * w * 0.4, 0.46, 0, 0.09, 0.26, d * 0.7, wood)
		lathe(_at(s * w * 0.4, h - 0.32, -d * 0.38), [Vector2(0.06, 0), Vector2(0.075, 0.08), Vector2(0, 0.3)], [brass], 8)
	lathe(Transform3D(Basis(Vector3.RIGHT, PI / 2), Vector3(0, h - 0.24, -d * 0.36)), [Vector2(0, 0), Vector2(0.17, 0), Vector2(0.17, 0.05), Vector2(0, 0.07)], [brass], 14)


func _make_lectern() -> void:
	lathe(_at(0, 0, 0), [Vector2(w * 0.34, 0), Vector2(w * 0.3, 0.06), Vector2(0.06, 0.14), Vector2(0.05, h * 0.55), Vector2(0.12, h * 0.72)], [wood, wood, wood.lightened(0.05)], 10)
	var top := Transform3D(Basis(Vector3.RIGHT, 0.42), Vector3(0, h * 0.82, 0))
	box(top, Vector3(w * 0.92, 0.04, d * 0.78), wood)
	for s: float in [-1.0, 1.0]: # o livro aberto
		box(top * Transform3D(Basis(Vector3.BACK, s * 0.12), Vector3(s * w * 0.2, 0.05, 0)), Vector3(w * 0.38, 0.05, d * 0.56), kind(Color("e9dfc2"), Detail.FABRIC))
	box(top * _at(0, 0.03, d * 0.36), Vector3(w * 0.9, 0.05, 0.03), brass)
	_candle(Vector3(w * 0.36, h * 0.86, -d * 0.3), h * 0.09)


func _make_desk() -> void:
	_slab(0, h - 0.1, 0, w, 0.04, d, wood)
	_slab(0, h - 0.22, -d * 0.04, w * 0.92, 0.12, d * 0.82, wood.darkened(0.1))
	_legs(w * 0.96, h - 0.2, d * 0.94, 0.035, wood)
	_slab(-w * 0.14, h - 0.06, 0.04, 0.3, 0.008, 0.36, kind(Color("e9dfc2"), Detail.FABRIC))
	_slab(w * 0.24, h - 0.06, -d * 0.2, 0.22, 0.05, 0.16, kind(Color("8f3b34"), Detail.FABRIC))
	lathe(_at(w * 0.36, h - 0.06, d * 0.16), [Vector2(0.03, 0), Vector2(0.035, 0.04), Vector2(0.015, 0.05)], [iron], 8)
	box(Transform3D(Basis(Vector3.BACK, 0.5), Vector3(w * 0.36, h - 0.0, d * 0.16)), Vector3(0.012, 0.1, 0.03), Color("f2efe6")) # a pena


func _make_board() -> void:
	for s: float in [-1.0, 1.0]:
		_slab(s * (w / 2 - 0.04), 0, 0, 0.06, h, 0.08, kind(Color("6a4526"), Detail.PLANKS))
	_slab(0, 0.62, 0, w - 0.1, h - 0.72, 0.04, kind(Color("2f4038"), Detail.PLASTER))
	_slab(0, 0.57, 0.02, w - 0.08, 0.05, 0.08, kind(Color("6a4526"), Detail.PLANKS))
	_slab(0, h - 0.1, 0, w - 0.06, 0.06, 0.08, kind(Color("6a4526"), Detail.PLANKS))
	for i in 4: # os riscos da aula: círculos e linhas de giz
		var y := 0.8 + i * (h - 1.05) / 4
		_slab(-w * 0.2, y, 0.024, w * rng.randf_range(0.2, 0.42), 0.014, 0.004, Color("e4ecdf"))
	for i in 10:
		var a := TAU * i / 10
		box(Transform3D(Basis(Vector3.BACK, a), Vector3(w * 0.24 + cos(a) * 0.16, h * 0.62 + sin(a) * 0.16, 0.026)), Vector3(0.012, 0.1, 0.004), Color("e4ecdf"))


func _make_dummy() -> void:
	lathe(_at(0, 0, 0), [Vector2(w * 0.42, 0), Vector2(w * 0.38, 0.07), Vector2(0.05, 0.1), Vector2(0.045, 0.62)], [iron, iron, wood], 10)
	var straw := kind(tone.lerp(Color("c9a45c"), 0.8), Detail.GRASS)
	lathe(_at(0, 0.6, 0), [Vector2(0.1, 0), Vector2(0.2, 0.16), Vector2(0.23, 0.6), Vector2(0.1, 0.76)], [straw], 10)
	lathe(_at(0, 1.36, 0), [Vector2(0.06, 0), Vector2(0.14, 0.12), Vector2(0.12, 0.28), Vector2(0, 0.36)], [straw.lightened(0.05)], 9)
	_slab(0, 1.14, 0, w, 0.07, 0.07, wood)
	for k in 3: # o alvo no peito
		lathe(Transform3D(Basis(Vector3.RIGHT, PI / 2), Vector3(0, 1.0, 0.22 + k * 0.004)), [Vector2(0, 0), Vector2(0.15 - k * 0.05, 0), Vector2(0.15 - k * 0.05, 0.006), Vector2(0, 0.006)], [[Color("8c2f2a"), Color("efe4c8"), Color("8c2f2a")][k]], 14)


func _make_cauldron() -> void:
	var r := minf(w, d) * 0.46
	for k in 3:
		var a := TAU * k / 3
		box(Transform3D(Basis(Vector3.UP, -a), Vector3(cos(a) * r * 0.7, 0.12, sin(a) * r * 0.7)), Vector3(0.05, 0.24, 0.05), iron)
	for k in 6: # a brasa embaixo
		var a := TAU * k / 6
		box(Transform3D(Basis(Vector3.UP, a), Vector3(cos(a) * 0.12, 0.05, sin(a) * 0.12)), Vector3(0.34, 0.07, 0.07), kind(Color("4b2f1e"), Detail.PLANKS))
	_flame(Vector3(0, 0.05, 0), 0.16, Color("ff9a4a"))
	lathe(_at(0, 0.18, 0), [Vector2(r * 0.3, 0), Vector2(r * 0.88, 0.16), Vector2(r, 0.38), Vector2(r * 0.8, h * 0.66), Vector2(r * 0.94, h * 0.7), Vector2(r * 0.8, h * 0.7), Vector2(r * 0.72, h * 0.6)], [iron], 16)
	lathe(_at(0, 0.18 + h * 0.6, 0), [Vector2(r * 0.74, 0), Vector2(0, 0.015)], [tone], 16, 0.0, true)
	for k in 5: # bolhas
		var a := rng.randf() * TAU
		lathe(_at(cos(a) * r * 0.42, 0.18 + h * 0.6, sin(a) * r * 0.42), [Vector2(0.05, 0), Vector2(0.04, 0.03), Vector2(0, 0.05)], [tone.lightened(0.3)], 7, 0.0, true)
	box(Transform3D(Basis(Vector3.BACK, 0.5), Vector3(r * 0.3, h * 0.92, 0)), Vector3(0.04, h * 0.42, 0.04), wood)


func _make_jars() -> void:
	var step := _case(4)
	for i in 4:
		for k in 5:
			var x := (k - 2) * (w - 0.2) / 5
			if rng.randf() < 0.12:
				continue
			if rng.randf() < 0.55:
				_bottle(Vector3(x, 0.1 + i * step, rng.randf_range(-0.04, 0.05)), step * rng.randf_range(0.55, 0.82), [tone, Color("d8a24a"), Color("7fa6d8"), Color("c46a8a"), Color("9a7fd0")][rng.randi() % 5])
			else:
				lathe(_at(x, 0.1 + i * step, 0), [Vector2(0.08, 0), Vector2(0.09, step * 0.4), Vector2(0.06, step * 0.5), Vector2(0.07, step * 0.56), Vector2(0, step * 0.6)], [kind([Color("b98a5e"), Color("7d8a78"), Color("a8694a")][rng.randi() % 3], Detail.PLASTER), wood], 9)


func _make_books() -> void:
	var step := _case(6)
	for i in 6:
		_book_row(Vector3(-w / 2 + 0.07, 0.1 + i * step, 0.02), (w - 0.14) * rng.randf_range(0.7, 1.0), step - 0.06, d * 0.62)
	_candle(Vector3(w * 0.3, 0.1 + step * 3, d * 0.3), 0.1)


func _make_globe() -> void:
	var r := minf(w, d) * 0.44
	_legs(w * 0.6, 0.6, d * 0.6, 0.03, wood)
	lathe(_at(0, 0.58, 0), [Vector2(r * 0.7, 0), Vector2(r * 0.7, 0.06), Vector2(0, 0.08)], [wood], 14)
	var heart := Vector3(0, h - r - 0.04, 0)
	lathe(Transform3D(Basis(), heart), [Vector2(0, -0.1), Vector2(0.1, 0), Vector2(0, 0.1)], [Color("ffe6a6")], 10, 0.0, true)
	for i in 3:
		var tilt := Basis.from_euler(Vector3(0.4 + i * 0.9, i * 1.1, 0.3))
		lathe(Transform3D(tilt, heart), [Vector2(r * (1.0 - i * 0.16), -0.018), Vector2(r * (1.0 - i * 0.16), 0.018), Vector2(r * (0.95 - i * 0.16), 0.018), Vector2(r * (0.95 - i * 0.16), -0.018)], [brass], 24)
		var a := rng.randf() * TAU
		lathe(Transform3D(Basis(), heart + tilt * Vector3(cos(a), 0, sin(a)) * r * (0.97 - i * 0.16)), [Vector2(0, -0.05), Vector2(0.05, 0), Vector2(0, 0.05)], [tone], 8, 0.0, true)
	_slab(0, 0.64, 0, 0.05, h - r * 2 - 0.66, 0.05, brass)


func _make_bunk() -> void:
	for x: float in [-1.0, 1.0]: # cama de quatro colunas com cortina
		for z: float in [-1.0, 1.0]:
			lathe(_at(x * (w / 2 - 0.05), 0, z * (d / 2 - 0.05)), [Vector2(0.045, 0), Vector2(0.03, 0.5), Vector2(0.04, 1.0), Vector2(0.03, h - 0.12)], [wood], 8)
			_slab(x * (w / 2 - 0.07), 0.5, z * (d / 2 - 0.2), 0.05, h - 0.66, 0.24, kind(tone, Detail.FABRIC))
	_slab(0, 0.26, 0, w - 0.1, 0.14, d - 0.08, wood)
	_slab(0, 0.4, 0, w - 0.16, 0.14, d - 0.16, Color("e8e2d4"))
	_slab(0, 0.42, d * 0.12, w - 0.13, 0.15, d * 0.66, kind(tone, Detail.FABRIC))
	_slab(0, 0.54, -d * 0.38, w * 0.66, 0.1, 0.32, Color("f4f0e6"))
	_slab(0, 0.26, -d / 2 + 0.05, w - 0.1, 0.8, 0.05, wood)
	_slab(0, h - 0.14, 0, w, 0.1, d, wood.darkened(0.1))
	_slab(0, h - 0.2, d / 2 - 0.03, w - 0.08, 0.1, 0.03, kind(tone, Detail.FABRIC))


func _make_trunk() -> void:
	_slab(0, 0.02, 0, w, h * 0.62, d, wood)
	lathe(Transform3D(Basis(Vector3.BACK, PI / 2) * Basis.from_scale(Vector3(0.62, 1, 1)), Vector3(w / 2, 0.02 + h * 0.62, 0)), [Vector2(0, 0), Vector2(d / 2, 0), Vector2(d / 2, w), Vector2(0, w)], [wood.lightened(0.05)], 14)
	for x: float in [-0.38, 0.38]:
		_slab(x * w, 0.02, 0, 0.06, h * 0.64, d + 0.012, brass)
	_slab(0, h * 0.5, d / 2, 0.12, 0.14, 0.02, brass)


func _make_hearth() -> void:
	var rock := kind(Color(wood, 1.0), Detail.STONE)
	for s: float in [-1.0, 1.0]:
		_slab(s * (w / 2 - 0.2), 0, 0, 0.4, h * 0.62, d, rock)
	_slab(0, h * 0.62, 0, w, 0.16, d, rock.lightened(0.08))
	_slab(0, h * 0.7, -d * 0.1, w * 0.8, h * 0.3, d * 0.8, rock)
	_slab(0, 0, -d / 2 + 0.05, w - 0.7, h * 0.62, 0.1, kind(Color("1b1c1d"), Detail.STONE))
	_slab(0, 0, 0.05, w - 0.8, 0.06, d * 0.7, kind(Color("2a2b2c"), Detail.STONE))
	for k in 3:
		box(Transform3D(Basis(Vector3.UP, (k - 1) * 0.5), Vector3(0, 0.12 + k * 0.05, 0)), Vector3(w * 0.4, 0.08, 0.09), kind(Color("4b2f1e"), Detail.PLANKS))
	for k in 5: # o fogo verde de quem viaja por ele
		_flame(Vector3((k - 2) * w * 0.085, 0.16, 0.02 * (k % 2)), 0.26 - absf(k - 2.0) * 0.045, tone)
	lathe(_at(w * 0.36, h * 0.62 + 0.16, d * 0.2), [Vector2(0.05, 0), Vector2(0.09, 0.06), Vector2(0.07, 0.14)], [brass], 9)


func _make_trophies() -> void:
	var step := _case(3)
	for i in 3:
		for k in 3:
			var s := step * 0.7
			var at := _at((k - 1) * w * 0.28, 0.1 + i * step, 0)
			lathe(at, [Vector2(0.14, 0) * s, Vector2(0.14, 0.08) * s, Vector2(0.04, 0.16) * s, Vector2(0.04, 0.4) * s, Vector2(0.2, 0.6) * s, Vector2(0.24, 0.98) * s], [kind(tone if (i + k) % 3 != 0 else Color("c9ced2"), Detail.METAL)], 12)
			for side: float in [-1.0, 1.0]:
				box(at * _at(side * 0.27 * s, 0.76 * s, 0), Vector3(0.05, 0.28, 0.04) * s, brass)


func _make_candles() -> void:
	lathe(_at(0, 0, 0), [Vector2(w * 0.42, 0), Vector2(w * 0.36, 0.05), Vector2(0.03, 0.1), Vector2(0.025, h * 0.66), Vector2(0.05, h * 0.7)], [brass], 10)
	for k in 5:
		var a := TAU * k / 5
		var arm := Vector3(cos(a), 0, sin(a)) * w * 0.38 * (0.0 if k == 4 else 1.0)
		if k < 4:
			box(Transform3D(Basis(Vector3.UP, -a), arm / 2 + Vector3.UP * h * 0.7), Vector3(w * 0.38, 0.025, 0.025), brass)
		lathe(Transform3D(Basis(), arm + Vector3.UP * h * 0.7), [Vector2(0.02, 0), Vector2(0.05, 0.03), Vector2(0, 0.03)], [brass], 7)
		_candle(arm + Vector3.UP * (h * 0.71 + 0.02), h * (0.13 if k == 4 else 0.09))


# --- as lojas -----------------------------------------------------------------------------------------------------------------------------

func _make_wands() -> void: # caixinhas compridas, empilhadas até o teto, e três abertas na frente
	var step := _case(6)
	for i in 6:
		var x := -w / 2 + 0.1
		while x < w / 2 - 0.12:
			for k in int((step - 0.05) / 0.06):
				if rng.randf() < 0.9:
					_slab(x + rng.randf_range(-0.01, 0.01), 0.1 + i * step + k * 0.058, rng.randf_range(0.0, 0.05), 0.085, 0.05, d * 0.7, kind([tone, Color("3a2f55"), Color("2f4a44"), Color("8a7a4a"), Color("5a2a26")][rng.randi() % 5], Detail.FABRIC))
			x += 0.1


func _make_counter() -> void:
	_slab(0, 0, 0, w * 0.96, h - 0.06, d * 0.84, wood)
	_slab(0, h - 0.06, 0, w, 0.06, d, wood.lightened(0.1))
	for k in 3:
		_slab((k - 1) * w * 0.3, 0.14, d * 0.42, w * 0.26, h - 0.34, 0.02, wood.darkened(0.14))
	_slab(0, 0.02, d * 0.425, w * 0.96, 0.05, 0.02, brass)
	_slab(-w * 0.2, h, 0, 0.34, 0.03, 0.24, kind(Color("e9dfc2"), Detail.FABRIC))
	lathe(_at(w * 0.3, h, 0.05), [Vector2(0.06, 0), Vector2(0.055, 0.03), Vector2(0.02, 0.06), Vector2(0, 0.075)], [brass], 10) # a sineta


func _make_brooms() -> void:
	_slab(0, 0, 0, w, 0.1, d, wood)
	for y: float in [h * 0.55, h * 0.82]:
		_slab(0, y, -d * 0.4, w, 0.07, 0.06, wood)
	for s: float in [-1.0, 1.0]:
		_slab(s * (w / 2 - 0.04), 0, -d * 0.4, 0.08, h * 0.95, 0.08, wood)
	for k in 5: # cabo para cima, palha embaixo, uma fora do prumo
		var at := Transform3D(Basis(Vector3.BACK, rng.randf_range(-0.05, 0.05)) * Basis(Vector3.RIGHT, -0.1), Vector3((k - 2) * w * 0.18, 0.1, d * 0.12))
		var straw := kind([Color("c79a4b"), Color("b07a3a"), Color("d9b868")][k % 3], Detail.GRASS)
		lathe(at, [Vector2(0.02, 0), Vector2(0.11, 0.05), Vector2(0.09, 0.36), Vector2(0.03, 0.5)], [straw], 9)
		lathe(at * _at(0, 0.44, 0), [Vector2(0.04, 0), Vector2(0.04, 0.07)], [brass], 9)
		lathe(at * _at(0, 0.48, 0), [Vector2(0.02, 0), Vector2(0.024, h * 0.3), Vector2(0.017, h * 0.62)], [kind([Color("5a3a20"), Color("8a5a34"), Color("3b2a20")][k % 3], Detail.PLANKS)], 7)


func _make_robes() -> void:
	lathe(_at(0, 0, 0), [Vector2(w * 0.34, 0), Vector2(w * 0.3, 0.05), Vector2(0.03, 0.09), Vector2(0.03, 0.5)], [kind(Color("6a4526"), Detail.PLANKS)], 10)
	var cloth := kind([Color(wood, 1.0), Color("2f4a44"), Color("6b2a34")][rng.randi() % 3], Detail.FABRIC)
	lathe(_at(0, 0.24, 0), [Vector2(w * 0.46, 0), Vector2(w * 0.3, 0.62), Vector2(w * 0.32, 1.0), Vector2(w * 0.2, 1.16), Vector2(0.06, 1.2)], [cloth, cloth.lightened(0.05), cloth], 12)
	for s: float in [-1.0, 1.0]:
		lathe(Transform3D(Basis(Vector3.BACK, s * 0.07), Vector3(s * w * 0.28, 1.34, 0)), [Vector2(0.1, -0.66), Vector2(0.07, -0.04), Vector2(0, 0)], [cloth.darkened(0.08)], 8)
	_slab(0, 0.3, w * 0.33, 0.03, 0.9, 0.02, kind(tone, Detail.METAL))
	lathe(_at(0, h - 0.34, 0), [Vector2(0.24, 0), Vector2(0.11, 0.03), Vector2(0.07, 0.2), Vector2(0, 0.34)], [cloth.darkened(0.2)], 12)


func _make_scales() -> void:
	_slab(0, 0, 0, w * 0.9, 0.72, d * 0.9, kind(Color("5c3c22"), Detail.PLANKS))
	_slab(0, 0.72, 0, w * 0.96, 0.05, d * 0.96, brass)
	lathe(_at(0, 0.77, 0), [Vector2(0.12, 0), Vector2(0.03, 0.05), Vector2(0.025, h - 0.86), Vector2(0, h - 0.8)], [brass], 10)
	box(Transform3D(Basis(Vector3.BACK, 0.1), Vector3(0, h - 0.12, 0)), Vector3(w * 0.82, 0.03, 0.03), brass)
	for s: float in [-1.0, 1.0]:
		var y := h - 0.44 + s * 0.04
		for k: float in [-0.08, 0.08]:
			_slab(s * w * 0.38 + k, y, 0, 0.008, 0.3, 0.008, brass)
		lathe(_at(s * w * 0.38, y, 0), [Vector2(0.04, -0.03), Vector2(0.13, 0.02), Vector2(0.12, 0.02), Vector2(0, -0.01)], [brass], 12)
		for k in 5:
			lathe(_at(s * w * 0.38 + rng.randf_range(-0.05, 0.05), y + 0.01 + k * 0.014, rng.randf_range(-0.05, 0.05)), [Vector2(0.03, 0), Vector2(0.03, 0.01), Vector2(0, 0.01)], [kind(tone, Detail.METAL)], 9)


func _make_vault() -> void:
	var steel := kind(Color(wood, 1.0), Detail.METAL)
	_slab(0, 0, -d * 0.2, w, h, d * 0.6, kind(Color("7d766b"), Detail.STONE))
	var face := Transform3D(Basis(Vector3.RIGHT, PI / 2), Vector3(0, h * 0.5, d * 0.1))
	lathe(face, [Vector2(w * 0.47, 0), Vector2(w * 0.47, 0.06), Vector2(w * 0.4, 0.08), Vector2(0, 0.08)], [brass, steel], 24)
	for k in 8:
		var a := TAU * k / 8
		lathe(Transform3D(Basis(Vector3.RIGHT, PI / 2), Vector3(cos(a) * w * 0.36, h * 0.5 + sin(a) * w * 0.36, d * 0.1 + 0.08)), [Vector2(0.035, 0), Vector2(0.03, 0.03), Vector2(0, 0.035)], [brass], 7)
	for k in 3:
		box(Transform3D(Basis(Vector3.BACK, PI * k / 3), Vector3(0, h * 0.5, d * 0.1 + 0.13)), Vector3(w * 0.42, 0.035, 0.03), brass)
	lathe(Transform3D(Basis(Vector3.RIGHT, PI / 2), Vector3(0, h * 0.5, d * 0.1 + 0.08)), [Vector2(0.07, 0), Vector2(0.06, 0.08), Vector2(0, 0.09)], [brass], 10)


func _make_bar() -> void: # barril deitado sobre o cavalete, com a torneira
	var r := minf(d, h * 0.62) * 0.48
	for s: float in [-1.0, 1.0]:
		_slab(s * w * 0.3, 0, 0, 0.1, h - r * 1.7, d * 0.8, wood.darkened(0.15))
	var lying := Transform3D(Basis(Vector3.BACK, -PI / 2), Vector3(-w * 0.46, h - r - 0.02, 0))
	lathe(lying, [Vector2(0, 0.03), Vector2(r * 0.82, 0.03), Vector2(r * 0.84, 0), Vector2(r, w * 0.46), Vector2(r * 0.84, w * 0.92), Vector2(r * 0.82, w * 0.89), Vector2(0, w * 0.89)], [wood], 16)
	for t: float in [0.12, 0.32, 0.6, 0.8]:
		var bow := r * (1.0 - absf(t - 0.46) * 0.32) + 0.008
		lathe(lying * _at(0, w * t, 0), [Vector2(bow, 0), Vector2(bow, 0.05)], [iron], 16)
	box(_at(0, h - r * 1.5, d * 0.44), Vector3(0.05, 0.05, 0.12), brass)
	for k in 2:
		lathe(_at(-w * 0.2 + k * w * 0.4, 0, d * 0.36), [Vector2(0.05, 0), Vector2(0.055, 0.14), Vector2(0.045, 0.14), Vector2(0.045, 0.1)], [brass], 9)


func _make_cage() -> void:
	var r := minf(w, d) * 0.4
	lathe(_at(0, 0, 0), [Vector2(r * 0.8, 0), Vector2(r * 0.7, 0.05), Vector2(0.03, 0.09), Vector2(0.03, h * 0.42)], [brass], 12)
	lathe(_at(0, h * 0.42, 0), [Vector2(r, 0), Vector2(r, 0.05), Vector2(0, 0.06)], [brass], 14)
	for k in 14:
		var a := TAU * k / 14
		box(_at(cos(a) * r * 0.97, h * 0.62, sin(a) * r * 0.97), Vector3(0.012, h * 0.4, 0.012), brass)
	lathe(_at(0, h * 0.82, 0), [Vector2(r, 0), Vector2(r * 0.94, h * 0.05), Vector2(r * 0.5, h * 0.14), Vector2(0, h * 0.17)], [brass], 14)
	# a ave que leva as cartas
	var bird := _at(0, h * 0.46, 0)
	var feather := kind(Color(tone, 1.0), Detail.FABRIC)
	lathe(bird, [Vector2(0.03, 0.02), Vector2(0.11, 0.12), Vector2(0.1, 0.24), Vector2(0.06, 0.3)], [feather, feather.darkened(0.08)], 10)
	lathe(bird * _at(0, 0.27, 0.01), [Vector2(0.05, 0), Vector2(0.085, 0.07), Vector2(0.06, 0.14), Vector2(0, 0.16)], [feather.lightened(0.05)], 10)
	for s: float in [-1.0, 1.0]:
		lathe(Transform3D(Basis(Vector3.RIGHT, PI / 2), bird.origin + Vector3(s * 0.035, 0.36, 0.07)), [Vector2(0.026, 0), Vector2(0.02, 0.014), Vector2(0, 0.016)], [Color("ffc24a"), Color("1a1512")], 8)
		box(bird * Transform3D(Basis(Vector3.BACK, s * 0.2), Vector3(s * 0.1, 0.17, -0.01)), Vector3(0.03, 0.2, 0.12), feather.darkened(0.15))
	box(bird * _at(0, 0.325, 0.09), Vector3(0.02, 0.04, 0.03), Color("d08a2c"))


# --- a casa das feras e a cozinha --------------------------------------------------------------------------------------------------------------

func _make_larder() -> void: # o armário que o gelo nunca deixa: madeira com geada nas frestas
	_slab(0, 0, 0, w, h, d * 0.92, wood)
	_slab(0, h - 0.06, 0.01, w * 1.05, 0.08, d, wood.lightened(0.08))
	for k in 2:
		_slab(0, 0.1 + k * (h * 0.48), d * 0.47, w * 0.86, h * 0.42, 0.03, wood.lightened(0.12))
		_slab(0, 0.06 + k * (h * 0.48), d * 0.47, w * 0.88, 0.02, 0.035, tone, true)
		_slab(w * 0.34, h * 0.28 + k * h * 0.46, d * 0.5, 0.03, 0.16, 0.05, iron)
	for k in 7:
		lathe(Transform3D(Basis(Vector3.RIGHT, PI), Vector3(-w * 0.42 + k * w * 0.14, h * 0.5 + 0.06, d * 0.48)), [Vector2(0.014, 0), Vector2(0, 0.05 + 0.03 * (k % 3))], [tone.lightened(0.5)], 5)


func _make_nest() -> void: # pedras em roda, brasa no meio e os ovos que ela choca
	var rock := kind(Color(wood, 1.0), Detail.ROCK)
	var r := minf(w, d) * 0.5 - 0.2
	for k in 11:
		var a := TAU * k / 11
		lathe(Transform3D(Basis(Vector3.UP, a) * Basis(Vector3.BACK, 0.2 * sin(k * 2.3)), Vector3(cos(a) * r, 0, sin(a) * r)), [Vector2(0.15, 0), Vector2(0.17, 0.14), Vector2(0.11, 0.26 + 0.05 * (k % 3)), Vector2(0, 0.32 + 0.05 * (k % 3))], [rock.darkened(0.1 * (k % 3)), rock], 6)
	lathe(_at(0, 0.05, 0), [Vector2(r * 0.9, 0), Vector2(r * 0.6, 0.05), Vector2(0, 0.08)], [tone.darkened(0.25), tone], 12, 0.0, true)
	for k in 3:
		var a := TAU * k / 3 + 0.4
		var shell := kind([Color("3f5a4a"), Color("7a3326"), Color("c9b27a")][k], Detail.ROCK)
		lathe(Transform3D(Basis(Vector3.BACK, 0.18 * (k - 1)), Vector3(cos(a) * r * 0.36, 0.1, sin(a) * r * 0.36)), [Vector2(0.03, 0), Vector2(0.13, 0.1), Vector2(0.14, 0.2), Vector2(0.08, 0.34), Vector2(0, 0.4)], [shell, shell.lightened(0.12), shell.lightened(0.2)], 10)


func _make_cases() -> void: # prateleiras de maletas; a de cima está entreaberta e há luz dentro dela
	for s: float in [-1.0, 1.0]:
		_slab(s * (w / 2 - 0.03), 0, 0, 0.06, h, d, wood)
	for k in 4:
		_slab(0, k * (h - 0.05) / 3, 0, w, 0.05, d, wood.lightened(0.05))
	for k in 6:
		var hide := kind([Color("6b3f22"), Color("2f3b46"), Color("5a2a2a"), Color("7a6238"), Color("35402c"), Color("4a3550")][k], Detail.FABRIC)
		var at := Vector3((k % 2 - 0.5) * w * 0.46, 0.05 + (k / 2) * (h - 0.05) / 3, 0.02)
		box(_at(at.x, at.y + 0.17, at.z), Vector3(w * 0.38, 0.32, d * 0.7), hide)
		for s: float in [-1.0, 1.0]:
			box(_at(at.x + s * w * 0.13, at.y + 0.17, at.z), Vector3(0.03, 0.33, d * 0.72), brass)
		box(_at(at.x, at.y + 0.17, at.z + d * 0.37), Vector3(0.14, 0.05, 0.03), iron)
	box(_at(w * 0.23, h * 0.965 - 0.28, d * 0.36), Vector3(w * 0.36, 0.025, 0.04), tone, true)


func _make_portrait() -> void: # a moldura entalhada; a foto entra por cima
	var mid := h - PORTRAIT_M / 2
	var gilt := kind(tone, Detail.METAL)
	box(_at(0, mid, -d / 2 + 0.02), Vector3(w - 0.04, PORTRAIT_M - 0.04, 0.04), wood.darkened(0.3))
	for s: float in [-1.0, 1.0]:
		box(_at(s * (w / 2 - 0.05), mid, -d / 2 + 0.045), Vector3(0.1, PORTRAIT_M, 0.07), gilt)
		box(_at(0, mid + s * (PORTRAIT_M / 2 - 0.05), -d / 2 + 0.045), Vector3(w, 0.1, 0.07), gilt.darkened(0.06))
		for t: float in [-1.0, 1.0]:
			lathe(Transform3D(Basis(Vector3.RIGHT, PI / 2), Vector3(s * (w / 2 - 0.05), mid + t * (PORTRAIT_M / 2 - 0.05), -d / 2 + 0.07)), [Vector2(0.075, 0), Vector2(0.06, 0.03), Vector2(0, 0.045)], [gilt.lightened(0.1)], 8)
	box(_at(0, h - PORTRAIT_M - 0.05, -d / 2 + 0.03), Vector3(0.3, 0.06, 0.02), brass)


# --- a prisão -----------------------------------------------------------------------------------------------------------------------------

func _make_bars() -> void: # o catre de pedra e a corrente
	_slab(0, 0, 0, w, h * 0.7, d, kind(Color(wood, 1.0), Detail.ROCK))
	_slab(0, h * 0.7, d * 0.05, w * 0.9, 0.05, d * 0.84, kind(Color("7d745f"), Detail.GRASS))
	_slab(0, h * 0.76, d * 0.2, w * 0.86, 0.04, d * 0.46, kind(Color("55524a"), Detail.FABRIC))
	for k in 6:
		box(Transform3D(Basis(Vector3.UP, PI / 2 * (k % 2)), Vector3(w * 0.44, h * 0.62 - k * 0.055, -d * 0.36)), Vector3(0.05, 0.06, 0.014), iron)


func _make_ward() -> void: # o marco que guarda a sala: pedra em pé com um sinal aceso
	var rock := kind(Color(wood, 1.0), Detail.ROCK)
	lathe(_at(0, 0, 0), [Vector2(w * 0.46, 0), Vector2(w * 0.4, 0.14), Vector2(w * 0.24, 0.2), Vector2(w * 0.2, h * 0.7), Vector2(w * 0.28, h * 0.76)], [rock, rock.lightened(0.05)], 6)
	for k in 4:
		var a := PI / 2 * k + PI / 4
		box(Transform3D(Basis(Vector3.UP, -a) * Basis(Vector3.BACK, 0.22), Vector3(cos(a) * w * 0.24, h * 0.86, sin(a) * w * 0.24)), Vector3(0.04, h * 0.2, 0.04), iron)
		box(Transform3D(Basis(Vector3.UP, -a), Vector3(cos(a), 0, sin(a)) * w * 0.205 + Vector3.UP * h * 0.45), Vector3(0.02, h * 0.3, 0.035), tone, true)
	lathe(_at(0, h * 0.78, 0), [Vector2(0, 0), Vector2(0.11, 0.1), Vector2(0.08, 0.2), Vector2(0, 0.26)], [tone, tone.lightened(0.4)], 8, 0.0, true)
