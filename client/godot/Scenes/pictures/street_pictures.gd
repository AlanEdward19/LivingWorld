extends Node3D
## #1371: o que se vê na rua do mundo mágico: os murais de cartazes que se mexem (quem é procurado e, no que sobra, a capa do jornal) e os objetos velhos que são chaves de
## portal, que brilham nas horas em que acordam. Uma malha por desenho, para o mundo todo; só é desenhado de perto.

const Moving := preload("res://Scenes/pictures/moving_pictures.gd")
const Forms := preload("res://Scenes/render/arcane_forms.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const Grid := preload("res://Scenes/grid.gd")
const SLOTS := 3
const SHEET := Vector2(0.62, 0.92) ## metros de um cartaz
const PHOTO := Vector2(0.5, 0.56)
const FAR_M := 55.0
const TEXT_M := 16.0
const KEY_M := 70.0
const PAPER := Color("e4d6b0")
const INK := Color("2a1f16")
const GLOW := Color("7fd6ff")

static var _meshes: Dictionary = {}

var ground_at: Callable
var clock_ms: Callable
var _hours: Array = []
var _lights: Array = [] ## o brilho de cada chave
var _aura: StandardMaterial3D
var _next := 0.0


static func build(shown: Dictionary, p_ground: Callable, p_clock: Callable) -> Node3D:
	var made = load("res://Scenes/pictures/street_pictures.gd").new()
	made.name = "StreetPictures"
	made.ground_at = p_ground
	made.clock_ms = p_clock
	made._hours = shown.get("hours", [])
	for i in shown.get("walls", []).size():
		made._board(shown.walls[i], shown, i)
	for key: Dictionary in shown.get("keys", []):
		made._key(key)
	return made


## O que vai em cada lugar do mural: os procurados primeiro; no resto, as notícias com foto.
static func sheets(shown: Dictionary, board: int) -> Array:
	var wanted: Array = shown.get("wanted", [])
	var out: Array = []
	for i in mini(SLOTS, wanted.size()):
		out.append([wanted[(i + board) % wanted.size()], true])
	for story: Dictionary in shown.get("stories", []):
		if out.size() < SLOTS:
			out.append([story.merged({"title": shown.get("paper", "")}, true), false])
	return out


func _spot(cell: Vector2i) -> Vector3:
	var at := Grid.flat(cell)
	var y: float = ground_at.call(at) if ground_at.is_valid() else 0.0
	at.y = 0.0 if is_nan(y) else y
	return at


func _board(wall: Dictionary, shown: Dictionary, number: int) -> void:
	var root := Node3D.new()
	var out := Vector3(wall.turn.x, 0, wall.turn.y)
	root.transform = Transform3D(Basis.looking_at(-out, Vector3.UP).scaled(Vector3.ONE / Grid.cell_meters), _spot(wall.at) - out * 0.3)
	add_child(root)
	_piece(root, _mesh("board"), FAR_M)
	var list := sheets(shown, number)
	for i in list.size():
		_sheet(root, list[i][0], list[i][1], Vector3((i - (list.size() - 1) / 2.0) * (SHEET.x + 0.06), 1.42 + 0.03 * ((i + number) % 2), 0.055), 0.03 * (((i * 7 + number * 3) % 5) - 2))


func _sheet(root: Node3D, picture: Dictionary, sought: bool, at: Vector3, tilt: float) -> void:
	var sheet := Node3D.new()
	sheet.transform = Transform3D(Basis(Vector3.BACK, tilt), at)
	root.add_child(sheet)
	_piece(sheet, _mesh("sheet"), FAR_M)
	var photo := MeshInstance3D.new()
	photo.mesh = _mesh("photo")
	photo.position = Vector3(0, 0.02, 0.008)
	photo.material_override = Moving.material(picture, sought)
	_reach(photo, FAR_M)
	sheet.add_child(photo)
	_text(sheet, String(picture.title).to_upper(), Vector3(0, 0.38, 0.01), 0.085, PHOTO.x, 1)
	_text(sheet, String(picture.text), Vector3(0, -0.355, 0.01), 0.042, PHOTO.x + 0.06, 3)


func _text(parent: Node3D, text: String, at: Vector3, high: float, wide: float, lines: int) -> void:
	var label := Label3D.new()
	label.font_size = 48
	label.outline_size = 0
	label.modulate = INK
	label.pixel_size = high / 48.0
	if lines == 1: # o título cabe na folha
		label.pixel_size = minf(label.pixel_size, wide / (30.0 * maxi(1, text.length())))
	else:
		label.width = wide / label.pixel_size
		label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		var most := int(lines * wide / (high * 0.62))
		if text.length() > most:
			text = text.substr(0, most - 1).strip_edges() + "…"
	label.text = text
	label.position = at
	_reach(label, TEXT_M)
	parent.add_child(label)


func _key(key: Dictionary) -> void:
	var root := Node3D.new()
	var turn := float(hash(key.id + str(key.at)) % 628) / 100.0
	var aside := Vector3(0.28, 0, 0.28).rotated(Vector3.UP, turn) # duas chaves na mesma célula não se encavalam
	root.transform = Transform3D(Basis(Vector3.UP, turn).scaled(Vector3.ONE / Grid.cell_meters), _spot(key.at) + aside)
	root.name = "Key"
	add_child(root)
	_piece(root, _mesh(key.form if Keys.FORMS.has(key.form) else ""), KEY_M)
	if _aura == null:
		_aura = StandardMaterial3D.new()
		_aura.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		_aura.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		_aura.blend_mode = BaseMaterial3D.BLEND_MODE_ADD
		_aura.cull_mode = BaseMaterial3D.CULL_DISABLED
		_aura.vertex_color_use_as_albedo = true
	var light := MeshInstance3D.new()
	light.mesh = _mesh("aura")
	light.material_override = _aura
	light.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_reach(light, KEY_M)
	light.visible = false
	root.add_child(light)
	_lights.append(light)


## A chave está acordada a esta hora? (`hours` do motor; a hora inteira em que ela acorda.)
static func awake(hours: Array, hour: int) -> bool:
	return hour in hours


func _process(delta: float) -> void:
	_next -= delta
	if _next <= 0.0:
		_next = 1.0
		var hour := int(fposmod(float(clock_ms.call()) / 3600000.0, 24.0)) if clock_ms.is_valid() else -1
		var on := awake(_hours, hour)
		for light: Node3D in _lights:
			light.visible = on
	if _aura != null:
		_aura.albedo_color = Color(GLOW, 0.75 + 0.25 * sin(Time.get_ticks_msec() * 0.003))


func _piece(parent: Node3D, mesh: Mesh, far: float) -> void:
	var piece := MeshInstance3D.new()
	piece.mesh = mesh
	piece.material_override = Merge.body_material()
	_reach(piece, far)
	parent.add_child(piece)


func _reach(piece: GeometryInstance3D, far: float) -> void:
	piece.visibility_range_end = far / Grid.cell_meters
	piece.visibility_range_end_margin = 2.0


static func _mesh(what: String) -> Mesh:
	if not _meshes.has(what):
		if what == "photo":
			_meshes[what] = QuadMesh.new()
			_meshes[what].size = PHOTO
		else:
			var made := Keys.new()
			made.draw(what)
			_meshes[what] = made._meshes()["glow" if what == "aura" else "body"]
	return _meshes[what]


## Os desenhos, em metros, apoiados no chão.
class Keys:
	extends Forms

	const FORMS := ["boot", "kettle", "umbrella", "can", "tire", "tin", "clock"]
	var metal := kind(Color("7d7a72"), Detail.METAL)
	var hide := kind(Color("4a3222"), Detail.FABRIC)
	var wood := kind(Color("5a3f28"), Detail.PLANKS)

	func _at(x: float, y: float, z: float) -> Transform3D:
		return Transform3D(Basis(), Vector3(x, y, z))

	func draw(what: String) -> void:

		match what:
			"board":
				for s: float in [-1.0, 1.0]:
					box(_at(s * 1.08, 1.05, 0), Vector3(0.1, 2.1, 0.1), wood)
				box(_at(0, 1.43, 0), Vector3(2.14, 1.16, 0.07), wood.lightened(0.14))
				for s: float in [-1.0, 1.0]:
					box(Transform3D(Basis(Vector3.RIGHT, s * 0.6), Vector3(0, 2.14, s * 0.13)), Vector3(2.5, 0.04, 0.36), kind(Color("3c4650"), Detail.PLANKS))
			"sheet":
				box(_at(0, 0, 0), Vector3(SHEET.x, SHEET.y, 0.006), PAPER)
				box(_at(0, SHEET.y / 2 - 0.03, 0.005), Vector3(0.03, 0.03, 0.012), metal)
			"aura":
				for k in 9:
					var a := TAU * k / 9
					var b := TAU * (k + 1) / 9
					for s in 6: # anéis cada vez mais fracos: a luz sobe do objeto e some
						var low := 0.34 - s * 0.03
						var high := low - 0.03
						quad(Vector3(cos(a) * low, s * 0.13, sin(a) * low), Vector3(cos(b) * low, s * 0.13, sin(b) * low), Vector3(cos(b) * high, (s + 1) * 0.13, sin(b) * high), Vector3(cos(a) * high, (s + 1) * 0.13, sin(a) * high), Vector3(cos(a), 0, sin(a)), Color(GLOW, 0.30 * (1.0 - s / 6.0)), true)
			"boot":
				box(_at(0, 0.02, 0.05), Vector3(0.1, 0.04, 0.3), kind(Color("241812"), Detail.FABRIC))
				box(_at(0, 0.08, 0.1), Vector3(0.1, 0.09, 0.19), hide)
				lathe(_at(0, 0.04, -0.05), [Vector2(0.06, 0), Vector2(0.055, 0.14), Vector2(0.07, 0.3), Vector2(0.06, 0.3), Vector2(0.045, 0.16)], [hide, hide.lightened(0.1)], 10)
			"kettle":
				lathe(_at(0, 0, 0), [Vector2(0.1, 0), Vector2(0.15, 0.07), Vector2(0.12, 0.16), Vector2(0.05, 0.2), Vector2(0.02, 0.23), Vector2(0, 0.24)], [metal, metal.lightened(0.15)], 14)
				lathe(Transform3D(Basis(Vector3.BACK, -0.9), Vector3(0.11, 0.08, 0)), [Vector2(0.03, 0), Vector2(0.015, 0.14)], [metal], 8)
				box(_at(-0.17, 0.11, 0), Vector3(0.02, 0.13, 0.02), metal.darkened(0.3))
			"umbrella":
				var lying := Transform3D(Basis(Vector3.BACK, 1.45), Vector3(0.35, 0.05, 0))
				lathe(lying, [Vector2(0.01, -0.1), Vector2(0.012, 0.0), Vector2(0.06, 0.06), Vector2(0.04, 0.5), Vector2(0.01, 0.62)], [metal, kind(Color("27324a"), Detail.FABRIC)], 8)
				box(lying * Transform3D(Basis(Vector3.BACK, 0.5), Vector3(0.02, -0.14, 0)), Vector3(0.025, 0.1, 0.025), hide)
			"can":
				lathe(_at(0, 0, 0), [Vector2(0.12, 0), Vector2(0.12, 0.2), Vector2(0.1, 0.2), Vector2(0.1, 0.06)], [kind(Color("5f7f74"), Detail.METAL)], 14)
				lathe(Transform3D(Basis(Vector3.BACK, -0.8), Vector3(0.1, 0.06, 0)), [Vector2(0.02, 0), Vector2(0.018, 0.24), Vector2(0.05, 0.28)], [metal], 8)
			"tire":
				lathe(_at(0, 0.02, 0), [Vector2(0.24, 0), Vector2(0.3, 0), Vector2(0.31, 0.03), Vector2(0.3, 0.06), Vector2(0.24, 0.06), Vector2(0.24, 0)], [kind(Color("1f1f21"), Detail.FABRIC)], 20)
			"tin":
				box(Transform3D(Basis(Vector3.UP, 0.3) * Basis(Vector3.BACK, 0.06), Vector3(0, 0.06, 0)), Vector3(0.26, 0.11, 0.18), kind(Color("9a4a38"), Detail.METAL))
				box(Transform3D(Basis(Vector3.UP, 0.36) * Basis(Vector3.BACK, 0.12), Vector3(0.01, 0.13, 0)), Vector3(0.28, 0.03, 0.2), kind(Color("c7a24c"), Detail.METAL))
			"clock":
				var face := Transform3D(Basis(Vector3.RIGHT, PI / 2 - 0.15), Vector3(0, 0.14, -0.03))
				lathe(face, [Vector2(0, 0), Vector2(0.11, 0), Vector2(0.11, 0.07), Vector2(0.095, 0.07), Vector2(0.09, 0.06), Vector2(0, 0.06)], [metal, metal, metal, metal, Color("efe6cf")], 18)
				for s: float in [-1.0, 1.0]:
					lathe(_at(s * 0.06, 0.24, 0), [Vector2(0.045, 0), Vector2(0.03, 0.035), Vector2(0, 0.045)], [kind(Color("b88f45"), Detail.METAL)], 10)
					box(_at(s * 0.06, 0.02, 0), Vector3(0.02, 0.06, 0.02), metal)
				box(_at(0.015, 0.165, 0.04), Vector3(0.01, 0.06, 0.006), INK)
			_:
				box(_at(0, 0.1, 0), Vector3(0.3, 0.2, 0.22), wood)
