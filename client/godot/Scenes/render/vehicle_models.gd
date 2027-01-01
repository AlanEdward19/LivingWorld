extends RefCounted
## #276: o carro da casa em escala real, procedural (sem assets), no padrão de `furniture_models.gd` (#266). O motor diz o veículo (`GET /players/{id}/home` -> `haul.car`: `color`, `sizeM`
## [comprimento, largura, altura] em METROS e `style` com a cor de cada material: vidro, pneu, aro, friso, farol, lanterna, placa); o cliente só desenha isso. O modelo nasce em metros, com a
## frente para +x e a origem no chão, no centro da pegada, e é reduzido pela escala da célula (1,5 m) como a mobília. Malhas e materiais vêm do cache de `FurnitureModels`: carros iguais
## repartem tudo e nada é criado por quadro. As peças pequenas (maçaneta, espelho, placa) somem de longe (LOD, `DETAIL_RANGE`); o corpo fica.

const Grid := preload("res://Scenes/grid.gd")
const FurnitureModels := preload("res://Scenes/render/furniture_models.gd")
const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")
const VehicleShape := preload("res://Scenes/render/vehicle_shape.gd")

const FALLBACK_SIZE_M := [4.2, 1.8, 1.5] ## só para catálogo antigo sem `sizeM`: um sedã de verdade
const WHEEL_R := 0.31 ## m: pneu de passeio
const WHEEL_W := 0.22 ## m: largura do pneu
const GROUND_GAP := 0.2 ## m: vão do chão à soleira da lataria
const DRIVER_SEAT_M := Vector3(0.12, -0.24, -0.38) ## #296: onde fica quem dirige (m, no referencial do carro): à esquerda, atrás do para-brisa e baixo o bastante para o chapéu caber sob o teto

static var catalog: Dictionary = {} ## #1426: os modelos do mundo (id -> forma, tamanho e lugares), do retrato do lugar
static var _merged: Dictionary = {} ## #296: desenho do veículo -> malha única (uma por aparência na sessão)


## #1426: o modelo deste veículo, se ele tem forma no dado; senão vazio (o sedã de sempre, pelo tamanho).
static func model_of(data: Dictionary) -> Dictionary:
	if VehicleShape.has_shape(data):
		return data
	var known: Variant = catalog.get(data.get("model", ""))
	return known if VehicleShape.has_shape(known) else {}


## O veículo do motor traz o que precisamos desenhar: pelo menos a cor.
static func supports(data: Variant) -> bool:
	return data is Dictionary and String(data.get("color", "")).length() == 6


## [comprimento, largura, altura] em metros, do dado (ou do sedã de reserva).
static func size_m(data: Dictionary) -> Vector3:
	var raw: Variant = data.get("sizeM")
	if raw is Array and raw.size() >= 3 and float(raw[0]) > 0.0 and float(raw[1]) > 0.0 and float(raw[2]) > 0.0:
		return Vector3(float(raw[0]), float(raw[2]), float(raw[1])) # x comprimento, y altura, z largura
	return Vector3(FALLBACK_SIZE_M[0], FALLBACK_SIZE_M[2], FALLBACK_SIZE_M[1])


## O giro de um carro PARADO: o rumo vem do motor (`heading` {x, y}, o eixo do comprimento do carro, paralelo à fachada onde ele estaciona); o cliente só o desenha. Frente para +x é giro 0.
static func heading_from_engine(data: Dictionary, current: float) -> float:
	var h: Variant = data.get("heading")
	if not h is Dictionary:
		return current
	var hx := float(h.get("x", 0))
	var hy := float(h.get("y", 0))
	if hx == 0.0 and hy == 0.0:
		return current
	return atan2(-hy, hx)


## #306: o giro de um carro ANDANDO: o rumo vem do motor (`course` {x, y}, milésimos por eixo: para onde o corpo ao volante anda agora); sem ele (parado
## no sinal, esperando) fica como está. O cliente não tira o rumo do próprio movimento.
static func course_from_engine(data: Dictionary, current: float) -> float:
	var c: Variant = data.get("course")
	if not c is Dictionary:
		return current
	var cx := float(c.get("x", 0))
	var cy := float(c.get("y", 0))
	if cx == 0.0 and cy == 0.0:
		return current
	return atan2(-cy, cx)


static func _dent(data: Dictionary) -> float: # #1433: nulo é lataria inteira
	return float(data.dent) if data.get("dent") != null else 0.0


## O nó do carro: origem no chão, no centro; frente para +x; em unidades da grade (uma célula = 1).
static func build(data: Dictionary) -> Node3D:
	var size := size_m(data)
	var style: Dictionary = data.get("style", {}) if data.get("style") is Dictionary else {}
	var root := Node3D.new()
	root.name = "HomeCar"
	var body := Node3D.new()
	body.name = "Body"
	body.scale = Vector3.ONE / Grid.cell_meters # os geradores trabalham em metros
	root.add_child(body)
	if not model_of(data).is_empty():
		var shaped := MeshInstance3D.new()
		shaped.name = "Shape"
		shaped.mesh = VehicleShape.mesh_of(model_of(data))
		VehicleShape.dress(shaped, String(data.get("color", "5b7fa6")), float(data.get("wear", 0)) * 0.01, _dent(data) * 0.01)
		body.add_child(shaped)
		return root
	_sedan(body, size, Color(String(data.get("color", "5b7fa6"))), style)
	return root


## #296: o mesmo carro numa malha só, em metros: a superfície 0 é a lataria (as cores no vértice) e a 1 os vidros, translúcidos, com os bancos à vista: quem
## dirige aparece lá dentro. Os carros da rua são desenhados assim (dois desenhos cada, em vez de um por peça).
static func merged(data: Dictionary) -> ArrayMesh:
	if not model_of(data).is_empty():
		return VehicleShape.mesh_of(model_of(data))
	var key := JSON.stringify([data.get("color"), data.get("sizeM"), data.get("style")])
	if _merged.has(key):
		return _merged[key]
	var style: Dictionary = data.get("style", {}) if data.get("style") is Dictionary else {}
	var holder := Node3D.new()
	_sedan(holder, size_m(data), Color(String(data.get("color", "5b7fa6"))), style, true)
	var solid: Array = []
	var glass: Array = []
	var colors := PackedColorArray()
	for part: MeshInstance3D in holder.find_children("*", "MeshInstance3D", true, false):
		var paint: StandardMaterial3D = part.material_override if part.material_override != null else part.mesh.surface_get_material(0)
		if paint.transparency != BaseMaterial3D.TRANSPARENCY_DISABLED:
			glass.append([part.mesh, part.transform])
			continue
		solid.append([part.mesh, part.transform])
		var tint := PackedColorArray()
		tint.resize((MeshArrays.indexed(part.mesh)[0] as PackedVector3Array).size())
		tint.fill(paint.albedo_color)
		colors.append_array(tint)
	holder.free()
	var arrays := MeshArrays.merged_arrays(solid)
	arrays[Mesh.ARRAY_COLOR] = colors
	var mesh := MeshArrays.mesh_from(arrays)
	var body := StandardMaterial3D.new()
	body.vertex_color_use_as_albedo = true
	body.vertex_color_is_srgb = true
	body.metallic = 0.25
	body.roughness = 0.42
	mesh.surface_set_material(0, body)
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, MeshArrays.merged_arrays(glass))
	mesh.surface_set_material(1, FurnitureModels._mat("glass", FurnitureModels._color(style, "glass", "34495c")))
	_merged[key] = mesh
	return mesh


static func _box(parent: Node3D, size: Vector3, pos: Vector3, material: Material, bevel: float = 0.02, rot_deg: Vector3 = Vector3.ZERO, detail: bool = false) -> void:
	FurnitureModels._box(parent, size, pos, material, bevel, rot_deg, detail)


static func _paint(color: Color) -> Material:
	return FurnitureModels._mat("metal", color)


static func _sedan(b: Node3D, s: Vector3, color: Color, st: Dictionary, open_cabin := false) -> void:
	var length := s.x - 0.13 # o para-choque e a placa saem 6,5 cm de cada ponta: com eles, o carro tem o comprimento do dado
	var height := s.y
	var width := s.z
	var hx := length / 2.0
	var hz := width / 2.0
	var paint := _paint(color)
	var roof_paint := _paint(color.darkened(0.04))
	var glass := FurnitureModels._mat("glass" if open_cabin else "screen", FurnitureModels._color(st, "glass", "34495c"))
	var tire := FurnitureModels._mat("rubber", FurnitureModels._color(st, "tire", "17181a"))
	var rim := FurnitureModels._mat("metal", FurnitureModels._color(st, "rim", "b9bfc7"))
	var trim := FurnitureModels._mat("plastic", FurnitureModels._color(st, "trim", "2a2d31"))
	var head := FurnitureModels._mat("screen", FurnitureModels._color(st, "headlight", "fff3c4"), 0.5)
	var tail := FurnitureModels._mat("screen", FurnitureModels._color(st, "taillight", "c0262d"), 0.35)
	var plate := FurnitureModels._mat("plastic", FurnitureModels._color(st, "plate", "e9e4d0"))
	# --- lataria: soleira, capô, porta-malas -------------------------------------------------------------------------------------------------------------
	var sill_top := 0.84
	var body_h := sill_top - GROUND_GAP
	_box(b, Vector3(length, body_h, width), Vector3(0, GROUND_GAP + body_h / 2.0, 0), paint, 0.07)
	var hood_len := length * 0.29
	var trunk_len := length * 0.2
	_box(b, Vector3(hood_len, 0.1, width - 0.06), Vector3(hx - hood_len / 2.0 - 0.1, sill_top + 0.04, 0), paint, 0.04) # capô: um degrau acima da soleira
	_box(b, Vector3(trunk_len, 0.1, width - 0.06), Vector3(-hx + trunk_len / 2.0 + 0.1, sill_top + 0.04, 0), paint, 0.04) # tampa do porta-malas
	_box(b, Vector3(length * 0.62, 0.05, width + 0.02), Vector3(0, GROUND_GAP + 0.1, 0), trim, 0.02) # saia lateral e fundo escuro
	# --- cabine: vidros em volta, colunas e teto ------------------------------------------------------------------------------------------------------
	var cabin_h := height - sill_top - 0.03
	var cabin_len := length * 0.4
	var cabin_x := -length * 0.04 # um pouco para trás do meio
	var cabin_w := width - 0.22
	var mid_y := sill_top + cabin_h / 2.0 + 0.045
	if open_cabin: # #296: vidros de verdade: o assoalho escuro, os bancos e quem dirige aparecem
		_box(b, Vector3(cabin_len + 0.3, 0.02, cabin_w - 0.06), Vector3(cabin_x, sill_top + 0.012, 0), trim, 0.004)
		for sz in [-1.0, 1.0]:
			_box(b, Vector3(cabin_len, cabin_h, 0.015), Vector3(cabin_x, mid_y, sz * (cabin_w / 2.0 - 0.03)), glass, 0.004)
			_box(b, Vector3(0.12, 0.42, 0.46), Vector3(cabin_x - 0.02, sill_top + 0.2, sz * 0.38), trim, 0.04) # encosto do banco da frente
		_box(b, Vector3(0.12, 0.34, cabin_w - 0.2), Vector3(cabin_x - cabin_len / 2.0 + 0.04, sill_top + 0.17, 0), trim, 0.04) # banco de trás
	else:
		_box(b, Vector3(cabin_len, cabin_h, cabin_w - 0.04), Vector3(cabin_x, mid_y, 0), glass, 0.03) # o miolo escuro dos vidros
	var slope := atan2(0.4 * cabin_h, cabin_h) # quanto o para-brisa inclina
	var glass_len := cabin_h / cos(slope)
	var front_x := cabin_x + cabin_len / 2.0 + 0.2 * cabin_h
	var rear_x := cabin_x - cabin_len / 2.0 - 0.2 * cabin_h
	var tilt := rad_to_deg(slope)
	_box(b, Vector3(0.04, glass_len, cabin_w - 0.02), Vector3(front_x, mid_y, 0), glass, 0.01, Vector3(0, 0, tilt)) # para-brisa (o topo vai para trás)
	_box(b, Vector3(0.04, glass_len, cabin_w - 0.02), Vector3(rear_x, mid_y, 0), glass, 0.01, Vector3(0, 0, -tilt)) # vidro traseiro
	var roof_len := cabin_len + 0.1
	_box(b, Vector3(roof_len, 0.06, cabin_w), Vector3(cabin_x, height - 0.03, 0), roof_paint, 0.03) # teto
	for sz in [-1.0, 1.0]:
		var side_z: float = sz * (cabin_w / 2.0 - 0.01)
		_box(b, Vector3(0.05, glass_len, 0.05), Vector3(front_x, mid_y, side_z), paint, 0.01, Vector3(0, 0, tilt)) # coluna A
		_box(b, Vector3(0.06, glass_len, 0.05), Vector3(rear_x, mid_y, side_z), paint, 0.01, Vector3(0, 0, -tilt)) # coluna C
		_box(b, Vector3(0.07, cabin_h, 0.05), Vector3(cabin_x - 0.05, mid_y, side_z), paint, 0.01) # coluna B
		_box(b, Vector3(cabin_len + 0.1, 0.04, 0.05), Vector3(cabin_x, sill_top + 0.06, side_z), paint, 0.01) # peitoril sob os vidros
	# --- rodas: pneu, aro e calota; caixa de roda escura ---------------------------------------------------------------------------------------------
	var axle := length * 0.31
	var track := hz - WHEEL_W / 2.0 - 0.02
	for sx in [-1.0, 1.0]:
		for sz in [-1.0, 1.0]:
			var wx: float = sx * axle
			var wz: float = sz * track
			FurnitureModels._cyl(b, WHEEL_R + 0.05, WHEEL_R + 0.05, 0.04, Vector3(wx, WHEEL_R + 0.05, sz * (hz + 0.002)), trim, Vector3(90, 0, 0)) # arco escuro
			FurnitureModels._cyl(b, WHEEL_R, WHEEL_R, WHEEL_W, Vector3(wx, WHEEL_R, wz), tire, Vector3(90, 0, 0))
			FurnitureModels._cyl(b, WHEEL_R * 0.62, WHEEL_R * 0.62, WHEEL_W + 0.012, Vector3(wx, WHEEL_R, wz), rim, Vector3(90, 0, 0))
			FurnitureModels._cyl(b, WHEEL_R * 0.2, WHEEL_R * 0.2, WHEEL_W + 0.02, Vector3(wx, WHEEL_R, wz), trim, Vector3(90, 0, 0), Vector3.ONE, true)
	# --- para-choques, grade, faróis, lanternas, placas -----------------------------------------------------------------------------------------------
	for end in [-1.0, 1.0]:
		var ex: float = end * (hx - 0.04)
		_box(b, Vector3(0.2, 0.3, width + 0.02), Vector3(ex, GROUND_GAP + 0.17, 0), trim, 0.06) # para-choque
		_box(b, Vector3(0.05, 0.1, width * 0.52), Vector3(end * (hx + 0.02), GROUND_GAP + 0.1, 0), trim, 0.02, Vector3.ZERO, true) # difusor ou entrada de ar
		_box(b, Vector3(0.03, 0.11, 0.36), Vector3(end * (hx + 0.05), 0.55, 0), plate, 0.01, Vector3.ZERO, true) # placa
	_box(b, Vector3(0.05, 0.16, width * 0.5), Vector3(hx + 0.01, 0.66, 0), trim, 0.02) # grade
	for sz in [-1.0, 1.0]:
		_box(b, Vector3(0.07, 0.13, 0.36), Vector3(hx - 0.02, 0.73, sz * (hz - 0.27)), head, 0.03) # farol
		_box(b, Vector3(0.07, 0.13, 0.4), Vector3(-hx + 0.02, 0.74, sz * (hz - 0.27)), tail, 0.03) # lanterna
		_box(b, Vector3(0.13, 0.09, 0.16), Vector3(cabin_x + cabin_len / 2.0 - 0.02, sill_top + 0.12, sz * (hz + 0.1)), paint, 0.03, Vector3.ZERO, true) # retrovisor
		_box(b, Vector3(0.05, 0.05, 0.1), Vector3(cabin_x + cabin_len / 2.0 - 0.02, sill_top + 0.08, sz * (hz - 0.02)), trim, 0.01, Vector3.ZERO, true) # haste do retrovisor
		for door_x in [cabin_x + cabin_len * 0.5 + 0.05, cabin_x - cabin_len * 0.5 - 0.05]:
			_box(b, Vector3(0.02, body_h * 0.78, 0.01), Vector3(door_x, GROUND_GAP + body_h * 0.5 + 0.02, sz * (hz + 0.003)), trim, 0.004, Vector3.ZERO, true) # vinco da porta
		for handle_x in [cabin_x + 0.2, cabin_x - cabin_len * 0.5 + 0.1]:
			_box(b, Vector3(0.14, 0.03, 0.025), Vector3(handle_x, sill_top - 0.03, sz * (hz + 0.012)), trim, 0.008, Vector3.ZERO, true) # maçaneta
