extends RefCounted
## #1600: a versão simples de uma cidade: cada prédio no lugar certo, com a planta, a altura, as cores e o telhado do modelo completo e poucas faces. Três passos: `read` lê o que o motor manda
## (`GET /world/far-cities`), `dress` tira de quem desenha o modelo completo (`building_dress`, `country_front`, `urban_front`, `party_walls`) a cara de cada um, e `build` faz as malhas.
## `read` e `build` só fazem conta e correm fora do fio principal; `dress` lê o que é comum a todo desenho (ruas, bairros) e fica nele, às fatias.

const Grid := preload("res://Scenes/grid.gd")
const AvenueBook := preload("res://Store/avenue_book.gd")
const Parse := preload("res://Store/observable_parse.gd")
const Dress := preload("res://Scenes/render/building_dress.gd")
const Forms := preload("res://Scenes/render/house_forms.gd")
const PartyWalls := preload("res://Scenes/render/party_walls.gd")
const Country := preload("res://Scenes/render/country_front.gd")
const Kit := preload("res://Scenes/render/country_kit.gd")
const Urban := preload("res://Scenes/render/urban_front.gd")
const Tower := preload("res://Scenes/render/tower_front.gd")
const Arcane := preload("res://Scenes/render/arcane_look.gd")
const Renderer := preload("res://Scenes/render/building_renderer.gd")

const CHUNK := 64 ## lado do quadrado de desenho, em células: a cidade inteira cabe em poucos, e o que a câmera não vê fica de fora
const LAMPS := 10 ## uma poça de luz por quadrado de tantas células de calçada
const LAMP_REACH := 6.5
const TINY := 0.06 ## triângulo de peça de marco menor que isto (unidades²) não se vê de longe
const BARE: Array[String] = ["cottage", "store", "farmhouse", "shed"] ## nestas, a caixa e o telhado já dizem o que é
const GLASS := Color("34454f")
const RAW := Color("9c8460") ## a obra: madeira e tijolo por rebocar
const SOOT := Color("1d1b19")

## O que o vértice é, no alfa da cor (`far_city.gdshaderinc`).
const PLAIN := 1.0
const PANE := 0.75
const FRONT := 0.5
const LAMP := 0.25


## {id, version, rows: [{raw, kind, info, state, box, door, out}], roads, lamps: [Vector3], top}. `raw` é a resposta do servidor para uma cidade, com `buildings`.
static func read(raw: Dictionary) -> Dictionary:
	var roads := {}
	if raw.get("avenues") is Dictionary:
		AvenueBook.lay(roads, [{"city": String(raw.id), "x": raw.avenues.x, "y": raw.avenues.y, "rows": raw.avenues.rows}])
	var states: Array = []
	for kind: Dictionary in raw.get("kinds", []):
		states.append(state_of(kind))
	var rows: Array = []
	var top := 0
	for one: Dictionary in raw.get("buildings", []):
		var at := Vector2i(int(one.x), int(one.y))
		var footprint: Array = []
		var box := Rect2i(at, Vector2i.ZERO)
		for part: Array in one.plan:
			var rect := Rect2i(int(part[0]), int(part[1]), int(part[2]), int(part[3]))
			box = Rect2i(at + rect.position, rect.size) if box.size == Vector2i.ZERO else box.merge(Rect2i(at + rect.position, rect.size))
			for y in range(rect.position.y, rect.end.y):
				for x in range(rect.position.x, rect.end.x):
					footprint.append({"cell": Vector2i(x, y), "material": int(one.wall)})
		if footprint.is_empty():
			continue
		var door := Vector3.INF
		var out := Vector3(0, 0, 1)
		if one.get("door") is Array:
			var d: Array = one.door
			door = Vector3(at.x + (float(d[0]) + float(d[2])) / 2.0, 0, at.y + (float(d[1]) + float(d[3])) / 2.0)
			out = Vector3(float(d[4]), 0, float(d[5]))
		top = maxi(top, int(one.floors))
		rows.append({"raw": one, "kind": raw.kinds[int(one.kind)], "state": states[int(one.kind)], "box": box, "door": door, "out": out,
			"info": {"id": int(one.id), "type": int(raw.kinds[int(one.kind)].type), "cell": at, "orientation": 0, "floors": int(one.floors), "footprint": footprint,
				"walls": [{"material": int(one.wall)}], "doors": []}})
	return {"id": String(raw.id), "version": String(raw.version), "rows": rows, "roads": roads, "lamps": _lamps(roads, rows), "top": top}


## O estado do prédio no formato da `WorldStore.building_states`: só o que muda a cara dele.
static func state_of(kind: Dictionary) -> Dictionary:
	return {"function": Parse._s(kind, "function", ""), "type_name": Parse._s(kind, "typeName", ""), "location_type_name": Parse._s(kind, "placeName", ""), "closed": bool(kind.get("closed", false)),
		"use": {"name": Parse._s(kind, "name", "")}, "fabric": Parse.building_fabric(kind.get("fabric", []) if kind.get("fabric") is Array else []), "look": Dress.Looks.parse(kind.get("look")), "workers": [], "residents": []}


## Os pontos de luz da rua: nas calçadas do asfalto; na cidade de terra, à porta de cada casa.
static func _lamps(roads: Dictionary, rows: Array) -> Array:
	var out: Array = []
	var taken := {}
	for cell: Vector2i in roads:
		if roads[cell].avenue != AvenueBook.WALK:
			continue
		var key := Vector2i(floori(cell.x / float(LAMPS)), floori(cell.y / float(LAMPS)))
		if not taken.has(key):
			taken[key] = true
			out.append(Vector3(cell.x + 0.5, 0, cell.y + 0.5))
	if roads.is_empty():
		for row: Dictionary in rows:
			if row.door.is_finite():
				out.append(row.door + row.out)
	return out


## A cara de um prédio, das mesmas contas do modelo completo (`building_renderer._assemble`). `Urban.roads` e `Country.small` já são os desta cidade.
static func dress(row: Dictionary) -> Dictionary:
	var info: Dictionary = row.info
	var id := int(info.id)
	var box: Rect2i = row.box
	var form := Dress.body_of(row.state)
	Country.fit(info, form)
	if form.wall == null or not form.urban.is_empty() or form.style == "structure":
		form.wall = Urban.wall_of(info, form)
	var roof := Color(form.roof) if form.roof != null else Renderer.ROOF_COLORS[maxi(0, int(info.type)) % Renderer.ROOF_COLORS.size()]
	var home := Renderer._is_home(info, form)
	var made := {}
	if info.footprint.size() == box.get_area():
		made = PartyWalls.made_of(info, form, box.size)
		if home:
			roof = Forms.toned(made.roof if form.roof == null else Color(form.roof), id, 1)
	var wall := Renderer.wall_color_of(form, clampi(int(row.raw.wall), 0, 1), made.get("finish", "") if home else "", id)
	var country: Dictionary = form.country
	if not country.is_empty():
		wall = country.wall
		roof = country.tiles
	var tower: bool = country.is_empty() and not made.is_empty() and Tower.takes(info, form)
	var face: Array = Urban.face(Urban.face_of(info, form)) if tower else [wall, GLASS, 0.0, 0.0, 2.6, 0.0]
	var kind := String(form.urban.get("kind", ""))
	return {"id": id, "box": box, "level": PartyWalls.level_of(info), "floors": int(info.floors), "made": made, "wall": face[0] if tower else wall, "roof": roof, "country": country, "tower": tower,
		"kind": kind, "face": face, "lift": Grid.units(Urban.LIFT_M) if tower and Urban.lofty(int(info.floors), kind) else 0.0, "door": row.door, "out": row.out, "parts": row.raw.plan, "cell": info.cell,
		"work": int(row.raw.work) if row.raw.get("work") != null else -1, "hurt": float(row.raw.damagePm) / 1000.0 if row.raw.get("damagePm") != null else 0.0,
		"burnt": float(row.raw.burntPm) / 1000.0 if row.raw.get("burntPm") != null else 0.0, "arcane": Arcane.want_of(info, box, row.door, row.out) if Arcane.has(info) else {}}


static func key_of(box: Rect2i) -> Vector2i:
	return Vector2i(floori((box.position.x + box.size.x / 2.0) / CHUNK), floori((box.position.y + box.size.y / 2.0) / CHUNK))


static func origin_of(key: Vector2i) -> Vector3:
	return Vector3(key.x * CHUNK, 0, key.y * CHUNK)


## As malhas de uma cidade, por quadrado: {chunks: {quadrado: {arrays, ids}}, glow: listas|[]}. `seen` = a cara de cada prédio (`dress`), na ordem das colunas das texturas.
static func build(seen: Array, lamps: Array) -> Dictionary:
	var brushes := {}
	for i in seen.size():
		var one: Dictionary = seen[i]
		var key := key_of(one.box)
		if not brushes.has(key):
			brushes[key] = Brush.new(origin_of(key))
		var brush: Brush = brushes[key]
		brush.start(i, one)
		_raise(brush, one)
	var chunks := {}
	for key: Vector2i in brushes:
		chunks[key] = {"arrays": brushes[key].arrays(), "ids": brushes[key].ids}
	return {"chunks": chunks, "glow": _glow(lamps)}


static func _glow(lamps: Array) -> Array:
	if lamps.is_empty():
		return []
	var v := PackedVector3Array()
	var uv := PackedVector2Array()
	for at: Vector3 in lamps:
		for corner: Vector2 in [Vector2(0, 0), Vector2(1, 0), Vector2(1, 1), Vector2(0, 0), Vector2(1, 1), Vector2(0, 1)]:
			v.append(at + Vector3((corner.x * 2.0 - 1.0) * LAMP_REACH, 0.14, (corner.y * 2.0 - 1.0) * LAMP_REACH))
			uv.append(corner)
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = v
	arrays[Mesh.ARRAY_TEX_UV] = uv
	return arrays


## As duas texturas que o shader lê, uma coluna por prédio.
static func looks_of(seen: Array) -> Image:
	var image := Image.create_empty(maxi(1, seen.size()), 3, false, Image.FORMAT_RGBAF)
	for i in seen.size():
		var one: Dictionary = seen[i]
		var face: Array = one.face
		image.set_pixel(i, 0, Color(face[1].r, face[1].g, face[1].b, face[2]))
		image.set_pixel(i, 1, Color(face[3], maxf(float(face[4]), 0.1), one.level, 0.0 if one.tower else 1.0))
		image.set_pixel(i, 2, Color(one.lift, 0, 0, 0))
	return image


# --- as formas ------------------------------------------------------------------------------------------------------------------------------

static func _raise(brush: Brush, one: Dictionary) -> void:
	var size := Vector2(one.box.size)
	var middle := Vector3(one.box.position.x + size.x / 2.0, 0, one.box.position.y + size.y / 2.0)
	var story := Grid.floor_height()
	var height := float(one.floors) * story
	if one.work >= 0: # o canteiro: as paredes até onde a obra chegou, sem telhado
		var up := maxf(height * one.work / 10.0, 0.4)
		brush.box(Vector3(size.x, up, size.y), middle + Vector3(0, up / 2.0, 0), RAW)
		return
	if not one.arcane.is_empty():
		_arcane(brush, one.arcane)
		return
	if one.made.is_empty(): # planta recortada: cada retângulo com a sua água
		for part: Array in one.parts:
			var wide := Vector2(float(part[2]), float(part[3]))
			var at := Vector3(one.cell.x + float(part[0]) + wide.x / 2.0, 0, one.cell.y + float(part[1]) + wide.y / 2.0)
			brush.box(Vector3(wide.x, height, wide.y), at + Vector3(0, height / 2.0, 0), one.wall, FRONT)
			_hip(brush, Transform3D(Basis() if wide.x >= wide.y else Basis(Vector3.UP, -PI / 2.0), at + Vector3(0, height, 0)), maxf(wide.x, wide.y), minf(wide.x, wide.y), 0.62, 0.2, one.roof)
		return
	if one.tower:
		_tower(brush, one, middle, size, height)
		return
	var made: Dictionary = one.made
	if one.country.get("roof", "-") != "":
		var wall_top := float(made.wall_top) + (float(made.thick) * 2.4 if made.form == "flat" else 0.0)
		brush.box(Vector3(size.x, wall_top, size.y), middle + Vector3(0, wall_top / 2.0, 0), one.wall, FRONT, one.roof)
		var turn := Transform3D(Basis() if made.axis_x else Basis(Vector3.UP, -PI / 2.0), middle + Vector3(0, float(made.wall_top), 0))
		if made.form == "hipped":
			_hip(brush, turn, made.along, made.span, made.rise, made.eave, one.roof, made.thick)
		elif made.form != "flat":
			_sheet(brush, turn, made, one.roof, one.wall)
	if not one.country.is_empty() and not one.country.kind in BARE:
		_landmark(brush, one, middle, size, float(made.wall_top))


## Telhado de perfil (duas águas, mansarda, uma água) levado ao longo da cumeeira, com as empenas da cor da parede.
static func _sheet(brush: Brush, turn: Transform3D, made: Dictionary, roof: Color, wall: Color) -> void:
	var profile: PackedVector2Array = (made.profile as PackedVector2Array).duplicate()
	var half: float = made.along / 2.0
	var base := Vector3(0, 0, 0)
	for side: float in [-1.0, 1.0]:
		for i in profile.size() - 1:
			var a := profile[i]
			var b := profile[i + 1]
			brush.quad(turn * Vector3(side * half, 0, a.x), turn * Vector3(side * half, a.y, a.x), turn * Vector3(side * half, b.y, b.x), turn * Vector3(side * half, 0, b.x), turn.basis * Vector3(side, 0, 0), wall)
	for end: Vector2 in [profile[0], profile[profile.size() - 1]]: # a água única tem um lado alto
		if end.y > 0.0:
			brush.quad(turn * Vector3(-half, 0, end.x), turn * Vector3(half, 0, end.x), turn * Vector3(half, end.y, end.x), turn * Vector3(-half, end.y, end.x), turn.basis * Vector3(0, 0, signf(end.x)), wall)
	var last := profile.size() - 1
	profile[0] += (profile[0] - profile[1]).normalized() * float(made.eave)
	profile[last] += (profile[last] - profile[last - 1]).normalized() * float(made.eave)
	var x := half + float(made.eave) * 0.8
	var thick := Vector3(0, made.thick, 0)
	for i in last:
		var a := Vector3(0, profile[i].y, profile[i].x) + thick
		var b := Vector3(0, profile[i + 1].y, profile[i + 1].x) + thick
		brush.quad(turn * (base + a + Vector3(-x, 0, 0)), turn * (a + Vector3(x, 0, 0)), turn * (b + Vector3(x, 0, 0)), turn * (b + Vector3(-x, 0, 0)), turn.basis * Vector3(0, b.z - a.z, a.y - b.y), roof)


## Quatro águas.
static func _hip(brush: Brush, turn: Transform3D, along: float, span: float, rise: float, eave: float, roof: Color, thick := 0.0) -> void:
	var half := span / 2.0
	var low := thick - eave * rise / half
	var x := along / 2.0 + eave
	var z := half + eave
	var ridge := maxf(0.0, along / 2.0 - half)
	var a := turn * Vector3(-ridge, rise + thick, 0)
	var b := turn * Vector3(ridge, rise + thick, 0)
	var corners := [turn * Vector3(-x, low, -z), turn * Vector3(x, low, -z), turn * Vector3(x, low, z), turn * Vector3(-x, low, z)]
	brush.quad(corners[0], corners[1], b, a, turn.basis * Vector3(0, 1, -1), roof)
	brush.quad(corners[2], corners[3], a, b, turn.basis * Vector3(0, 1, 1), roof)
	brush.tri(corners[1], corners[2], b, turn.basis * Vector3(1, 1, 0), roof)
	brush.tri(corners[3], corners[0], a, turn.basis * Vector3(-1, 1, 0), roof)


## O marco da cidade pequena, do campo e da cidade grande: as peças grandes do desenho dele (`country_kit.gd`), sem o miúdo.
static func _landmark(brush: Brush, one: Dictionary, middle: Vector3, size: Vector2, high: float) -> void:
	var out: Vector3 = one.out
	var door: Vector3 = one.door
	if not door.is_finite():
		door = middle + Vector3(0, 0, size.y / 2.0)
		out = Vector3(0, 0, 1)
	var kit := Kit.new()
	kit.base = Transform3D(Basis(Vector3.UP, atan2(out.x, out.z)), middle)
	kit.wide = size.x if out.x == 0.0 else size.y
	kit.deep = size.y if out.x == 0.0 else size.x
	kit.high = high
	kit.door = (kit.base.affine_inverse() * door).x
	Country._draw(kit, one.country)
	for key: Array in kit._parts:
		brush.take(kit._parts[key][0], kit._parts[key][1], key[0])
	for pane: Array in kit.glass:
		var at: Transform3D = pane[0]
		var half: Vector3 = pane[1] / 2.0
		if half.x * half.y * 4.0 > TINY * 4.0:
			brush.quad(at * Vector3(-half.x, -half.y, half.z), at * Vector3(half.x, -half.y, half.z), at * Vector3(half.x, half.y, half.z), at * Vector3(-half.x, half.y, half.z), at.basis.z, GLASS, PANE)


## O prédio do mundo mágico: a casca leve que ele já tem para ser visto de longe.
static func _arcane(brush: Brush, want: Dictionary) -> void:
	var drawn: Dictionary = Arcane.Halls.fit(want.fit, true)
	for part: Array in [[drawn.body, PLAIN], [drawn.glow, PANE]]:
		var v: PackedVector3Array = part[0][0]
		var n: PackedVector3Array = part[0][1]
		var c: PackedColorArray = part[0][2]
		for i in range(0, v.size(), 3):
			brush.face(want.home * v[i], want.home * v[i + 1], want.home * v[i + 2], (want.home.basis * n[i]).normalized(), c[i], part[1])


## A torre: as mesmas caixas de `tower_front.steps` e uma coroa de poucas peças que diz qual é.
static func _tower(brush: Brush, one: Dictionary, middle: Vector3, size: Vector2, height: float) -> void:
	var wall: Color = one.wall
	var luck := Tower.luck_of(one.id)
	var low := Urban.ground(one.floors, one.kind)
	var top := size
	var steps := Tower.steps(one.kind, one.floors, luck, height, size)
	var base := 0.0
	for step: Array in (steps if not steps.is_empty() else [[low, height, size]]):
		top = step[2]
		brush.box(Vector3(top.x, step[1] - base, top.y), middle + Vector3(0, (step[1] + base) / 2.0, 0), wall, FRONT, one.roof if step[1] >= height - 0.01 else wall)
		base = step[1]
	_crown(brush, one, middle, top, size, height, luck)


static func _crown(brush: Brush, one: Dictionary, middle: Vector3, top: Vector2, size: Vector2, height: float, luck: float) -> void:
	var foot := Grid.floor_height()
	var small := minf(top.x, top.y)
	var roof := middle + Vector3(0, height, 0)
	var wall: Color = one.wall
	var out: Vector3 = one.out
	var floors: int = one.floors
	match String(one.kind):
		"clock":
			brush.box(Vector3(small * 0.7, foot * 2.6, small * 0.7), roof + Vector3(0, foot * 1.3, 0), wall)
			for side: Vector3 in [Vector3(1, 0, 0), Vector3(-1, 0, 0), Vector3(0, 0, 1), Vector3(0, 0, -1)]:
				brush.drum(small * 0.24, 0.14, roof + Vector3(0, foot * 1.35, 0) + side * small * 0.35, side, Color("f4efdf"), 10, PANE)
			brush.spire(small * 0.52, foot * 2.4, roof + Vector3(0, foot * 3.8, 0), Color("3f5a55"))
			return
		"press": # o globo
			brush.drum(small * 0.5, foot * 0.9, roof + Vector3(0, foot * 0.45, 0), Vector3.UP, wall)
			brush.drum(small * 0.35, foot, roof + Vector3(0, foot * 1.3, 0), Vector3.UP, wall.lightened(0.12))
			brush.ball(small * 0.55, roof + Vector3(0, foot * 1.7 + small * 0.55, 0), Color("2f6f9c"), Color("b9a24e"))
			return
		"stone":
			brush.box(Vector3(small * 0.72, foot * 1.4, small * 0.72), roof + Vector3(0, foot * 0.7, 0), wall)
			brush.spire(small * 0.5, foot * 3.2, roof + Vector3(0, foot * 3.0, 0), wall.darkened(0.4))
			for x: float in [-1.0, 1.0]:
				for z: float in [-1.0, 1.0]:
					brush.spire(0.7, foot * 1.5, roof + Vector3(x * (top.x * 0.5 - 0.6), foot * 0.75, z * (top.y * 0.5 - 0.6)), wall.darkened(0.25))
			brush.mast(roof + Vector3(0, foot * 4.4, 0), foot * 1.2)
			return
		"gazette": # a torre do relógio na quina da porta
			var side := minf(maxf(minf(size.x, size.y) * Urban.Gazette.TOWER, 2.0), minf(size.x, size.y) * 0.6)
			var hand := 1.0 if posmod(int(one.id), 2) == 0 else -1.0
			var along := Vector3.UP.cross(out)
			var at := middle + out * ((size.x if out.x != 0.0 else size.y) / 2.0 - side / 2.0 + 0.14) + along * hand * ((size.y if out.x != 0.0 else size.x) / 2.0 - side / 2.0 + 0.14)
			var neck := height + foot * Urban.Gazette.NECK
			var head := foot * 1.9
			brush.box(Vector3(side, neck, side), at + Vector3(0, neck / 2.0, 0), wall, FRONT)
			brush.box(Vector3(side * 1.02, head, side * 1.02), at + Vector3(0, neck + head / 2.0, 0), wall.lightened(0.08))
			for turn in 4:
				var look := Vector3(sin(turn * PI / 2.0), 0, cos(turn * PI / 2.0))
				brush.drum(side * 0.38, 0.1, at + Vector3(0, neck + head * 0.52, 0) + look * (side * 0.51), look, Color("f4e6bd"), 10, PANE)
			brush.spire(side * 0.64, foot * 4.2, at + Vector3(0, neck + head + foot * 2.1, 0), Color("20262b"))
			_hip(brush, Transform3D(Basis() if top.x >= top.y else Basis(Vector3.UP, -PI / 2.0), roof), maxf(top.x, top.y) * 0.68, small * 0.68, foot * 2.4, 0.0, Color("20262b"))
			return
		"cathedral":
			var deep: float = top.x if out.x != 0.0 else top.y
			var broad: float = top.y if out.x != 0.0 else top.x
			var across := Vector3(out.z, 0, out.x).abs()
			var turn := Basis(Vector3.UP, atan2(out.x, out.z)) * Basis(Vector3.UP, PI / 2.0)
			_sheet(brush, Transform3D(turn, roof), {"profile": PackedVector2Array([Vector2(-broad / 2.0, 0), Vector2(0, foot * 2.2), Vector2(broad / 2.0, 0)]), "along": deep, "eave": 0.0, "thick": 0.05}, Color("2f3538"), wall)
			for hand: float in [-1.0, 1.0]:
				var bell := roof + out * (deep * 0.5 - broad * 0.13) + across * hand * broad * 0.37
				brush.box(Vector3(broad * 0.26, foot * 3.0, broad * 0.26), bell + Vector3(0, foot * 1.5, 0), wall)
				brush.spire(broad * 0.19, foot * 3.4, bell + Vector3(0, foot * 4.7, 0), Color("2f3538"))
			brush.drum(broad * 0.15, 0.4, roof + out * (deep * 0.5) + Vector3(0, -foot * 1.2, 0), out, Color("5a3f6e"), 10, PANE)
			return
		"corp": # a cunha de vidro e as arestas acesas
			var peak := foot * 5.0
			var xf := Transform3D(Basis(Vector3.UP, atan2(out.x, out.z)), roof)
			var half := small / 2.0
			var green := Color("1b3a33")
			brush.quad(xf * Vector3(-half, peak, -half), xf * Vector3(-half, peak, half), xf * Vector3(half, 0, half), xf * Vector3(half, 0, -half), xf.basis * Vector3(1, 1, 0), green)
			brush.quad(xf * Vector3(-half, 0, -half), xf * Vector3(-half, 0, half), xf * Vector3(-half, peak, half), xf * Vector3(-half, peak, -half), xf.basis * Vector3(-1, 0, 0), green)
			for s: float in [-1.0, 1.0]:
				brush.tri(xf * Vector3(-half, 0, s * half), xf * Vector3(half, 0, s * half), xf * Vector3(-half, peak, s * half), xf.basis * Vector3(0, 0, s), green)
				brush.drum(half * 0.84, 0.3, xf * Vector3(0, -small * 0.62, s * half), xf.basis * Vector3(0, 0, s), Color("3fae76"), 6, LAMP)
			for x: float in [-1.0, 1.0]:
				for z: float in [-1.0, 1.0]:
					brush.box(Vector3(0.18, height * 0.27, 0.18), middle + Vector3(x * top.x * 0.5, height * 0.865, z * top.y * 0.5), Color("3fae76"), LAMP)
			brush.mast(xf * Vector3(-half * 0.9, peak, 0), 5.0)
			return
		"hospital":
			for side: Vector3 in [out, -out]:
				var at := roof + side * (top.y if side.x == 0.0 else top.x) * 0.5 + Vector3(0, -foot * 0.9, 0)
				for bar: Vector3 in [Vector3(1.9, 0.6, 1.9), Vector3(0.6, 1.9, 0.6)]:
					brush.box(side.abs() * 0.16 + (Vector3.ONE - side.abs()) * bar, at, Color("c4261f"))
			brush.drum(small * 0.36, 0.1, roof + Vector3(0, 0.12, 0), Vector3.UP, Color("3d4347"))
			brush.drum(small * 0.3, 0.12, roof + Vector3(0, 0.12, 0), Vector3.UP, Color("e8e6df"))
			brush.drum(small * 0.27, 0.14, roof + Vector3(0, 0.12, 0), Vector3.UP, Color("3d4347"))
			return
		"civic", "bank" when floors <= 6:
			brush.drum(small * 0.26, foot * 0.8, roof + Vector3(0, foot * 0.4, 0), Vector3.UP, Color("d9d2c2"))
			brush.ball(small * 0.26, roof + Vector3(0, foot * 0.8, 0), Color("4f7f73"), Color("4f7f73"), true)
			brush.mast(roof + Vector3(0, foot * 0.8 + small * 0.26, 0), 1.4, false)
			return
		"marquee":
			brush.drum(top.y * 0.5, top.x * 0.98, roof + Vector3(0, -top.y * 0.22, 0), Vector3.RIGHT, Color("5b6a66"), 16)
			return
		"hotel" when floors > 1:
			var long := minf(height * 0.4, 14.0)
			var low := maxf(height - long * 1.05, Urban.sign_low(floors, one.kind) + 0.5)
			var sign := roof + out * (top.y if out.x == 0.0 else top.x) * 0.5 + Vector3(out.z, 0, out.x) * top.x * 0.36
			brush.box(Vector3(0.5, long, 0.5), Vector3(sign.x, low + long / 2.0, sign.z) + out * 0.3, Color("ff5a7a").darkened(0.3), LAMP)
	if floors >= 20 and luck < 0.35:
		brush.box(Vector3(small * 0.7, foot, small * 0.7), roof + Vector3(0, foot * 0.5, 0), wall)
		brush.spire(small * 0.5, foot * 4.0, roof + Vector3(0, foot * 3.0, 0), wall.lerp(Color("5a7f86"), 0.6))
		brush.mast(roof + Vector3(0, foot * 5.0, 0), floors * 0.1)
	elif floors >= 20 and luck < 0.6:
		for side: float in [-1.0, 1.0]:
			brush.box(Vector3(0.5, foot * 3.0, top.y), roof + Vector3(side * (top.x * 0.5 - 0.25), foot * 1.5, 0), wall.lightened(0.1))
		brush.mast(roof, floors * 0.16)
	elif floors >= 3:
		var house := Vector3(top.x * 0.42, foot * 1.1, top.y * 0.36)
		brush.box(house, roof + Vector3((luck - 0.5) * top.x * 0.3, house.y / 2.0, 0), wall.darkened(0.15))
		if floors >= 16:
			brush.mast(roof + Vector3((luck - 0.5) * top.x * 0.3, house.y, 0), floors * 0.16)
		elif luck > 0.55:
			var tank := roof + Vector3(-top.x * 0.28, 0, top.y * 0.24)
			brush.drum(0.75, 1.3, tank + Vector3(0, 1.6, 0), Vector3.UP, Color("7a5a3f"), 8)
			brush.spire(0.85, 0.5, tank + Vector3(0, 2.5, 0), Color("4a4038"), 8)


## O pincel de um quadrado da cidade: triângulos soltos, com a cor e a coluna do prédio em cada vértice.
class Brush:
	var ids := PackedInt64Array()
	var _from: Vector3
	var _v := PackedVector3Array()
	var _n := PackedVector3Array()
	var _c := PackedColorArray()
	var _uv := PackedVector2Array()
	var _off := Vector3.ZERO
	var _index := Vector2.ZERO
	var _soot := 0.0
	var _dark := 0.0

	func _init(from: Vector3) -> void:
		_from = from

	func start(index: int, one: Dictionary) -> void:
		ids.append(int(one.id))
		_index = Vector2(index, 0)
		_off = Vector3(0, one.level, 0) - _from
		_soot = float(one.burnt) * 0.8
		_dark = float(one.hurt) * 0.35

	func face(a: Vector3, b: Vector3, c: Vector3, normal: Vector3, color: Color, kind := PLAIN) -> void:
		if _soot > 0.0:
			color = color.lerp(SOOT, _soot)
		if _dark > 0.0:
			color = color.darkened(_dark)
		color.a = kind
		_v.append_array([a + _off, b + _off, c + _off])
		_n.append_array([normal, normal, normal])
		_c.append_array([color, color, color])
		_uv.append_array([_index, _index, _index])

	## Face para o lado `out` (o Godot desenha a face horária vista de fora).
	func tri(a: Vector3, b: Vector3, c: Vector3, out: Vector3, color: Color, kind := PLAIN) -> void:
		var normal := (c - a).cross(b - a)
		if normal.length_squared() < 1e-10:
			return
		normal = normal.normalized()
		if normal.dot(out) < 0.0:
			face(a, c, b, -normal, color, kind)
		else:
			face(a, b, c, normal, color, kind)

	func quad(a: Vector3, b: Vector3, c: Vector3, d: Vector3, out: Vector3, color: Color, kind := PLAIN) -> void:
		tri(a, b, c, out, color, kind)
		tri(a, c, d, out, color, kind)

	## Caixa sem a face de baixo; `lid` = a cor do tampo.
	func box(size: Vector3, at: Vector3, color: Color, kind := PLAIN, lid: Variant = null) -> void:
		var h := size / 2.0
		for side: Vector3 in [Vector3(1, 0, 0), Vector3(-1, 0, 0), Vector3(0, 0, 1), Vector3(0, 0, -1)]:
			var u := Vector3(side.z, 0, side.x).abs() * h
			var m := at + side * h
			var up := Vector3(0, h.y, 0)
			quad(m - u - up, m + u - up, m + u + up, m - u + up, side, color, kind)
		var top := at + Vector3(0, h.y, 0)
		quad(top + Vector3(-h.x, 0, -h.z), top + Vector3(h.x, 0, -h.z), top + Vector3(h.x, 0, h.z), top + Vector3(-h.x, 0, h.z), Vector3.UP, color if lid == null else lid)

	func spire(wide: float, tall: float, at: Vector3, color: Color, sides := 4) -> void:
		var spin := PI / 4.0 if sides == 4 else 0.0
		var peak := at + Vector3(0, tall / 2.0, 0)
		var base := at - Vector3(0, tall / 2.0, 0)
		for i in sides:
			var p := Vector3(sin(TAU * i / sides + spin), 0, cos(TAU * i / sides + spin))
			var q := Vector3(sin(TAU * (i + 1) / sides + spin), 0, cos(TAU * (i + 1) / sides + spin))
			tri(base + p * wide, base + q * wide, peak, p + q, color)

	## Cilindro de eixo `axis`, com a tampa do lado dele (e a outra, se está deitado).
	func drum(radius: float, deep: float, at: Vector3, axis: Vector3, color: Color, sides := 12, kind := PLAIN) -> void:
		var x := axis.cross(Vector3.UP if absf(axis.y) < 0.5 else Vector3.RIGHT).normalized()
		var z := x.cross(axis)
		var half := axis * deep / 2.0
		for i in sides:
			var p := (x * cos(TAU * i / sides) + z * sin(TAU * i / sides)) * radius
			var q := (x * cos(TAU * (i + 1) / sides) + z * sin(TAU * (i + 1) / sides)) * radius
			quad(at + p - half, at + q - half, at + q + half, at + p + half, p + q, color)
			tri(at + half, at + p + half, at + q + half, axis, color, kind)
			if absf(axis.y) < 0.5:
				tri(at - half, at + p - half, at + q - half, -axis, color, kind)

	## Bola de gomos de duas cores (`band`), ou só a metade de cima.
	func ball(radius: float, at: Vector3, color: Color, band: Color, half := false) -> void:
		var rings := 3 if half else 6
		for ring in rings:
			var a := PI / 2.0 - PI * ring / 6.0
			var b := PI / 2.0 - PI * (ring + 1) / 6.0
			for i in 12:
				var p := Vector3(cos(TAU * i / 12.0), 0, sin(TAU * i / 12.0))
				var q := Vector3(cos(TAU * (i + 1) / 12.0), 0, sin(TAU * (i + 1) / 12.0))
				var up := Vector3(0, radius, 0)
				quad(at + p * radius * cos(b) + up * sin(b), at + q * radius * cos(b) + up * sin(b), at + q * radius * cos(a) + up * sin(a), at + p * radius * cos(a) + up * sin(a),
					(p + q) * cos((a + b) / 2.0) + Vector3(0, sin((a + b) / 2.0) * 2.0, 0), band if (i / 2 + ring / 2) % 3 == 0 else color)

	func mast(at: Vector3, tall: float, lamp := true) -> void:
		box(Vector3(0.2, tall, 0.2), at + Vector3(0, tall / 2.0, 0), Color("6b7276"))
		if lamp:
			box(Vector3(0.34, 0.34, 0.34), at + Vector3(0, tall, 0), Color("ff3b2e").darkened(0.3), LAMP)

	## As peças prontas de um marco (já na posição do mundo), sem as miúdas nem as viradas para o chão.
	func take(v: PackedVector3Array, n: PackedVector3Array, color: Color) -> void:
		for i in range(0, v.size(), 3):
			if n[i].y > -0.9 and (v[i + 1] - v[i]).cross(v[i + 2] - v[i]).length() > TINY * 2.0:
				face(v[i], v[i + 1], v[i + 2], n[i], color)

	func arrays() -> Array:
		var out := []
		out.resize(Mesh.ARRAY_MAX)
		out[Mesh.ARRAY_VERTEX] = _v
		out[Mesh.ARRAY_NORMAL] = _n
		out[Mesh.ARRAY_COLOR] = _c
		out[Mesh.ARRAY_TEX_UV] = _uv
		return out
