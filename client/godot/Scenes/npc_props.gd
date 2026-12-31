extends RefCounted
## Peças geradas por código para o corpo do NPC (ADR-0047 etapa 3, sem pacote de assets): chapéu, ferramenta na mão, barriga
## de gravidez, saco/jarro da carga, recipiente levado, rosto (olhos, boca, sobrancelha, lágrima) e esteira de quem está de
## cama. Malhas e materiais são compartilhados entre todos os NPCs (chave por forma e cor); nenhuma peça projeta sombra.

const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const Pose := preload("res://Scenes/body_pose.gd")
const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")

static var _meshes: Dictionary = {}
static var _materials: Dictionary = {}


static func material(color: Color, unshaded: bool = false) -> StandardMaterial3D:
	var key := "%s|%s" % [color.to_html(), unshaded]
	if not _materials.has(key):
		var m := StandardMaterial3D.new()
		m.albedo_color = color
		m.roughness = 0.85
		if unshaded:
			m.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		_materials[key] = m
	return _materials[key]


static func _box(size: Vector3) -> Mesh:
	var key := "box%s" % size
	if not _meshes.has(key):
		var m := BoxMesh.new()
		m.size = size
		_meshes[key] = m
	return _meshes[key]


static func _cylinder(top: float, bottom: float, height: float, segments: int = 10) -> Mesh:
	var key := "cyl%s|%s|%s|%d" % [top, bottom, height, segments]
	if not _meshes.has(key):
		var m := CylinderMesh.new()
		m.top_radius = top
		m.bottom_radius = bottom
		m.height = height
		m.radial_segments = segments
		m.rings = 1
		_meshes[key] = m
	return _meshes[key]


static func _sphere(radius: float, height: float = -1.0) -> Mesh:
	var key := "sph%s|%s" % [radius, height]
	if not _meshes.has(key):
		var m := SphereMesh.new()
		m.radius = radius
		m.height = radius * 2.0 if height < 0.0 else height
		m.radial_segments = 10
		m.rings = 5
		_meshes[key] = m
	return _meshes[key]


static func _capsule(radius: float, height: float) -> Mesh:
	var key := "cap%s|%s" % [radius, height]
	if not _meshes.has(key):
		var m := CapsuleMesh.new()
		m.radius = radius
		m.height = height
		m.radial_segments = 10
		m.rings = 3
		_meshes[key] = m
	return _meshes[key]


static func part(parent: Node3D, mesh: Mesh, color: Color, at: Vector3, rotation: Vector3 = Vector3.ZERO) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.mesh = mesh
	node.material_override = material(color)
	node.position = at
	node.rotation = rotation
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(node)
	return node


## Malha da forma da peça de um design (vocabulário de `/designs`: box, cylinder, sphere, capsule), no tamanho dado.
static func shape_mesh(shape: String, size: float) -> Mesh:
	match shape:
		"cylinder":
			return _cylinder(size * 0.45, size * 0.5, size)
		"sphere":
			return _sphere(size * 0.5)
		"capsule":
			return _capsule(size * 0.3, size)
	return _box(Vector3.ONE * size)


## Malha única feita de várias (mesma cor): um nó só por peça do corpo em 500 NPCs, em vez de um por parte.
static func _merged(key: String, parts: Array) -> Mesh:
	if not _meshes.has(key):
		_meshes[key] = MeshArrays.merge(parts) # #561: pelas listas (caixa do molde; cilindro e esfera lidos uma vez por forma)
	return _meshes[key]


static func _at(position: Vector3) -> Transform3D:
	return Transform3D(Basis(), position)


## Chapéu por tipo (palha, boné, pano, elmo, capuz); "none" = nada. Fica na cabeça (filho de `head`); um nó só. O tipo fica em
## `meta("kind")`: o corpo achata o cabelo sob ele (#650, `NpcMesh.hair_under`).
static func hat(head: Node3D, kind: String) -> Node3D:
	if kind == "none" or kind == "":
		return null
	var look := hat_mesh(kind)
	var node := part(head, look[0], look[1], Vector3.ZERO)
	node.name = "Hat"
	node.set_meta("kind", kind)
	return node


## [malha no espaço da cabeça, cor] do chapéu `kind` (compartilhadas entre todos os NPCs).
static func hat_mesh(kind: String) -> Array:
	match kind:
		"straw":
			return [_merged("hat-straw", [[_cylinder(0.24, 0.25, 0.025, 12), _at(Vector3(0, 0.1, 0))],
				[_cylinder(0.1, 0.13, 0.1, 10), _at(Vector3(0, 0.16, 0))]]), Color("c9a85a")]
		"helmet":
			return [_merged("hat-helmet", [[_sphere(0.15, 0.16), _at(Vector3(0, 0.08, 0))]]), Color("8a9098")]
		"hood": # #646: aberto na frente (antes uma esfera fechada em volta da cabeça: virava uma faixa roxa sobre os olhos)
			return [NpcMesh.hood(), Color("5a4a6a")]
		"cloth": # #650: touca de pano fechada no alto (antes uma faixa até y 0,135: o alto da cabeça, a 0,15, passava por ela)
			return [NpcMesh.coif(), Color("e8e0cc")]
	return [_merged("hat-cap", [[_cylinder(0.13, 0.15, 0.09, 10), _at(Vector3(0, 0.12, 0))],
		[_box(Vector3(0.16, 0.015, 0.1)), _at(Vector3(0, 0.08, 0.14))]]), Color("3b3f46")]


static var _shells: Dictionary = {}


## #650: o contorno de fora do chapéu `kind` (`NpcMesh.shell_of`, lido da malha dele), em cache por tipo; vazio sem chapéu.
static func hat_shell(kind: String) -> Dictionary:
	if kind == "none" or kind == "":
		return {}
	if not _shells.has(kind):
		_shells[kind] = NpcMesh.shell_of(hat_mesh(kind)[0])
	return _shells[kind]


const BALLOON_AT := Vector3(0, 1.3, 0) ## #642: a base do balão de conversa (no ator), logo acima do alto do chapéu mais alto
const BALLOON_CENTER := Vector2(0.2, 0.17) ## o miolo do balão, na tela (à direita e acima da cabeça); a ponta desce até a cabeça
const BALLOON_SIZE := Vector2(0.17, 0.1) ## meia largura e meia altura do balão (m)
const BALLOON_PAPER := Color("f6f3ea")
const BALLOON_INK := Color("2a2a33")
static var _balloon_material: StandardMaterial3D


## #642 (AD-417): o balão de conversa de quem conversa: balão branco com contorno e ponta, e 1–3 pontos escuros dentro (animam).
## Antes eram só os pontos brancos de contorno escuro na altura da cabeça: vistos de cima, sobre o chapéu escuro, viravam "dois olhos
## brancos num rosto preto". Uma malha por número de pontos (cor no vértice), sempre de frente para a câmera; um nó só, sem luz nem sombra.
static func talk_balloon(dots: int) -> Mesh:
	var key := "balloon%d" % dots
	if not _meshes.has(key):
		var verts := PackedVector3Array()
		var colors := PackedColorArray()
		var c := BALLOON_CENTER
		_disc(verts, colors, c, BALLOON_SIZE + Vector2(0.012, 0.012), -0.002, BALLOON_INK, 20)
		_tail(verts, colors, c, 0.016, -0.002, BALLOON_INK)
		_disc(verts, colors, c, BALLOON_SIZE, 0.0, BALLOON_PAPER, 20)
		_tail(verts, colors, c, 0.0, 0.0, BALLOON_PAPER)
		for i in dots:
			_disc(verts, colors, c + Vector2((i - (dots - 1) * 0.5) * 0.06, 0.0), Vector2(0.018, 0.018), 0.002, BALLOON_INK, 8)
		var arrays := []
		arrays.resize(Mesh.ARRAY_MAX)
		arrays[Mesh.ARRAY_VERTEX] = verts
		arrays[Mesh.ARRAY_COLOR] = colors
		_meshes[key] = MeshArrays.mesh_from(arrays)
	return _meshes[key]


## O material do balão: cor do vértice, sem luz (legível de dia e de noite), sempre de frente para a câmera.
static func balloon_material() -> StandardMaterial3D:
	if _balloon_material == null:
		_balloon_material = StandardMaterial3D.new()
		_balloon_material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		_balloon_material.vertex_color_use_as_albedo = true
		_balloon_material.vertex_color_is_srgb = true
		_balloon_material.billboard_mode = BaseMaterial3D.BILLBOARD_ENABLED
		_balloon_material.cull_mode = BaseMaterial3D.CULL_DISABLED
	return _balloon_material


## Elipse cheia (leque de triângulos) no plano da tela do balão.
static func _disc(verts: PackedVector3Array, colors: PackedColorArray, at: Vector2, half: Vector2, z: float, color: Color, sides: int) -> void:
	for k in sides:
		var a := TAU * k / sides
		var b := TAU * (k + 1) / sides
		verts.append_array([Vector3(at.x, at.y, z), Vector3(at.x + cos(a) * half.x, at.y + sin(a) * half.y, z),
			Vector3(at.x + cos(b) * half.x, at.y + sin(b) * half.y, z)])
		for n in 3:
			colors.append(color)


## A ponta do balão, do lado de baixo à esquerda até perto da cabeça; `grow` engrossa (o contorno).
static func _tail(verts: PackedVector3Array, colors: PackedColorArray, at: Vector2, grow: float, z: float, color: Color) -> void:
	verts.append_array([Vector3(at.x - 0.09 - grow, at.y - 0.05, z), Vector3(at.x - 0.02 + grow, at.y - 0.07, z),
		Vector3(at.x - 0.17 - grow, at.y - 0.15 - grow, z)])
	for n in 3:
		colors.append(color)


## Ferramenta do ofício: a pega na origem, o cabo em +Y até a cabeça dela, o gume em +Z (`npc_grips.gd` diz onde ela passa e quem a segura).
static func tool(parent: Node3D, kind: String) -> Node3D:
	var root := Node3D.new()
	root.name = "Tool"
	parent.add_child(root)
	var wood := Color("6b4a2b")
	var iron := Color("7d838c")
	var flat := Basis(Vector3.RIGHT, PI * 0.5)
	match kind:
		"hoe":
			part(root, _cylinder(0.011, 0.013, 0.65, 8), wood, Vector3(0, 0.175, 0))
			part(root, _merged("tool-hoe", [[_box(Vector3(0.13, 0.012, 0.11)), _at(Vector3(0, 0.492, 0.06))], [_cylinder(0.018, 0.018, 0.04, 8), _at(Vector3(0, 0.49, 0))]]), iron, Vector3.ZERO)
		"axe":
			part(root, _cylinder(0.012, 0.014, 0.50, 8), wood, Vector3(0, 0.10, 0))
			part(root, _merged("tool-axe", [[_box(Vector3(0.026, 0.055, 0.06)), _at(Vector3(0, 0.32, 0.0))], [_box(Vector3(0.012, 0.085, 0.05)), _at(Vector3(0, 0.32, 0.05))],
				[_box(Vector3(0.005, 0.105, 0.02)), _at(Vector3(0, 0.32, 0.082))]]), iron, Vector3.ZERO)
		"pick":
			part(root, _cylinder(0.012, 0.014, 0.54, 8), wood, Vector3(0, 0.12, 0))
			part(root, _merged("tool-pick", [[_cylinder(0.004, 0.015, 0.15, 6), Transform3D(Basis(Vector3.RIGHT, PI * 0.5 + 0.22), Vector3(0, 0.352, 0.075))],
				[_cylinder(0.015, 0.006, 0.13, 6), Transform3D(Basis(Vector3.RIGHT, PI * 0.5 - 0.22), Vector3(0, 0.354, -0.065))], [_box(Vector3(0.034, 0.05, 0.04)), _at(Vector3(0, 0.37, 0))]]), iron, Vector3.ZERO)
		"rod":
			part(root, _cylinder(0.003, 0.011, 0.90, 7), wood, Vector3(0, 0.285, 0))
		"peel":
			part(root, _cylinder(0.011, 0.012, 0.54, 8), wood, Vector3(0, 0.11, 0))
			part(root, _box(Vector3(0.15, 0.17, 0.010)), Color("a07a4a"), Vector3(0, 0.455, 0))
		"spear":
			part(root, _cylinder(0.010, 0.011, 1.20, 8), wood, Vector3(0, 0.60, 0))
			part(root, _merged("tool-spear", [[_cylinder(0.0, 0.022, 0.10, 6), _at(Vector3(0, 1.27, 0))], [_cylinder(0.022, 0.010, 0.025, 6), _at(Vector3(0, 1.208, 0))]]), iron, Vector3.ZERO)
		"staff":
			part(root, _cylinder(0.014, 0.011, 1.08, 8), wood, Vector3(0, 0.54, 0))
		"scale": # segura pelo cabo curto; o braço da balança e os pratos pendem
			var brass := Color("b8963a")
			part(root, _cylinder(0.006, 0.006, 0.07, 6), wood, Vector3.ZERO)
			part(root, _merged("tool-scale", [[_cylinder(0.003, 0.003, 0.07, 5), Transform3D(flat, Vector3(0, 0, 0.035))],
				[_box(Vector3(0.22, 0.008, 0.008)), _at(Vector3(0, 0, 0.07))], [_cylinder(0.0015, 0.0015, 0.08, 4), Transform3D(flat, Vector3(0.1, 0, 0.11))],
				[_cylinder(0.0015, 0.0015, 0.08, 4), Transform3D(flat, Vector3(-0.1, 0, 0.11))], [_cylinder(0.04, 0.03, 0.012, 10), Transform3D(flat, Vector3(0.1, 0, 0.15))],
				[_cylinder(0.04, 0.03, 0.012, 10), Transform3D(flat, Vector3(-0.1, 0, 0.15))]]), brass, Vector3.ZERO)
		"needle": # a agulha numa mão e o pano na outra
			part(root, _cylinder(0.001, 0.002, 0.09, 5), iron, Vector3(0, 0.0, 0))
			part(root, _box(Vector3(0.10, 0.09, 0.006)), Color("c8b8a0"), Vector3(0, -0.075, 0.0))
		_: # martelo
			part(root, _cylinder(0.010, 0.012, 0.25, 8), wood, Vector3(0, 0.075, 0))
			part(root, _box(Vector3(0.045, 0.05, 0.10)), iron, Vector3(0, 0.205, 0.01))
	return root


## Barriga de gravidez (filho do tronco do corpo); a escala acompanha a fração da gestação.
static func belly(body: Node3D, cloth: Color) -> MeshInstance3D:
	var node := part(body, _sphere(0.14), cloth, Vector3(0, Pose.fit_y(0.56), 0.11))
	node.name = "Belly"
	return node


## Carga pessoal nas costas: saco de pano (cor do recurso) ou jarro (água); um nó só, na escala da quantidade.
static func sack(body: Node3D, spec: Dictionary) -> Node3D:
	var water := bool(spec.get("water", false))
	var mesh: Mesh
	if water:
		mesh = _merged("sack-jar", [[_cylinder(0.06, 0.09, 0.2, 10), _at(Vector3(0, 0.7, -0.2))],
			[_cylinder(0.05, 0.05, 0.02, 10), _at(Vector3(0, 0.81, -0.2))]])
	else:
		mesh = _merged("sack-cloth", [[_sphere(0.13, 0.22), _at(Vector3(0, 0.72, -0.2))],
			[_cylinder(0.03, 0.05, 0.06, 8), _at(Vector3(0, 0.85, -0.2))]])
	var node := part(body, mesh, Color("9a6a43") if water else spec.color, Vector3.ZERO)
	node.name = "Sack"
	node.scale = Vector3.ONE * float(spec.get("size", 1.0))
	return node


## #1273: a carga nas mãos (a madeira da obra, o insumo do frete): o feixe, o jarro ou o saco, com o meio na origem.
static func load_in_hands(body: Node3D, spec: Dictionary) -> MeshInstance3D:
	var name := String(spec.get("name", "")).to_lower()
	var wood := "madeira" in name or "lenha" in name or "wood" in name
	var mesh: Mesh
	if wood:
		var logs: Array = []
		for at in [Vector3(0, -0.035, -0.04), Vector3(0, -0.035, 0.04), Vector3(0, 0.035, 0.0)]:
			logs.append([_cylinder(0.036, 0.04, 0.34, 8), Transform3D(Basis(Vector3.BACK, PI / 2.0), at)])
		mesh = _merged("load-wood", logs)
	elif bool(spec.get("water", false)):
		mesh = _merged("load-jar", [[_cylinder(0.06, 0.09, 0.2, 10), _at(Vector3.ZERO)], [_cylinder(0.05, 0.05, 0.02, 10), _at(Vector3(0, 0.11, 0))]])
	else:
		mesh = _merged("load-cloth", [[_sphere(0.13, 0.22), _at(Vector3.ZERO)], [_cylinder(0.03, 0.05, 0.06, 8), _at(Vector3(0, 0.13, 0))]])
	var node := part(body, mesh, Color("8a6238") if wood else Color("9a6a43") if bool(spec.get("water", false)) else spec.color, Vector3.ZERO)
	node.name = "Load"
	node.scale = Vector3.ONE * float(spec.get("size", 1.0))
	node.set_meta("turn", node.basis)
	return node


## Recipiente que a pessoa leva (peça de um design): forma da peça raiz e cor do material; na mão esquerda.
static func held(arm: Node3D, shape: String, color: Color) -> MeshInstance3D:
	var node := part(arm, shape_mesh(shape, 0.14), color, Vector3(0, -0.4, 0.06))
	node.name = "Held"
	return node


## Rosto simples e amigável (só de perto): olhos com branco, íris e pupila (piscam), sobrancelhas, nariz, orelhas e boca. A expressão
## vem da emoção dominante que o motor manda: alegria (sorriso, sobrancelhas altas), medo (olhos grandes, boca em O), raiva (sobrancelhas
## caídas para dentro), luto/solidão/vergonha (sobrancelhas tristes, boca para baixo, lágrima no luto). Sem emoção: sorriso leve.
## `skin` pinta nariz e orelhas; `stage` deixa os olhos maiores em criança e bebê. Os olhos ficam em `meta("eyes")` (o ator pisca por eles).
static func face(head: Node3D, expression: String, iris: Color = Color("3b2a1e"), brow: Color = Color("2b1b12"), stage: String = "adult",
		skin: Material = null, age: float = 30.0) -> Node3D:
	var root := Node3D.new()
	root.name = "Face"
	head.add_child(root)
	var big := 1.25 if (stage == "baby" or stage == "child") else 1.0
	var wide := 1.0 + (0.18 if expression == "fear" else 0.0)
	var eyes: Array = []
	for side in [-1, 1]:
		var pivot := Node3D.new()
		pivot.position = Vector3(side * 0.047, 0.026, 0.111)
		pivot.scale = Vector3(big, big * wide, big)
		pivot.set_meta("open", big * wide)
		root.add_child(pivot)
		part(pivot, NpcMesh.eye_white(), Color("f4f1ea"), Vector3(0, 0, 0))
		part(pivot, NpcMesh.iris(), iris, Vector3(0, 0, 0.0085))
		part(pivot, NpcMesh.pupil(), Color("120d0a"), Vector3(0, 0, 0.0115))
		eyes.append(pivot)
		var tilt := 0.0
		var lift := 0.0
		match expression:
			"anger":
				tilt = -0.42
				lift = -0.006
			"grief", "loneliness", "shame":
				tilt = 0.4
			"fear":
				tilt = 0.3
				lift = 0.012
			"joy":
				lift = 0.008
		part(root, NpcMesh.arc(0.027, 0.004 if expression != "anger" else -0.003, 0.0048), brow,
			Vector3(side * 0.049, 0.067 + lift, 0.112), Vector3(0, 0, -side * tilt))
	root.set_meta("eyes", eyes)
	var nose := part(root, NpcMesh.nose(), Color.WHITE, Vector3(0, -0.012, 0.114))
	var ear_mesh := NpcMesh.ear()
	var ears: Array = [nose]
	for side in [-1, 1]:
		ears.append(part(root, ear_mesh, Color.WHITE, Vector3(side * 0.126, 0.0, -0.005)))
	if skin != null:
		for node in ears:
			node.material_override = skin
	var mouth_color := Color("8a3b3b")
	match expression:
		"joy":
			part(root, NpcMesh.arc(0.034, 0.022, 0.0055), mouth_color, Vector3(0, -0.052, 0.107))
		"fear":
			part(root, NpcMesh.open_mouth(0.011), Color("5a1f1f"), Vector3(0, -0.056, 0.108))
		"anger":
			part(root, NpcMesh.arc(0.024, -0.004, 0.0055), mouth_color, Vector3(0, -0.056, 0.108))
		"grief", "loneliness", "shame":
			part(root, NpcMesh.arc(0.022, -0.011, 0.0055), mouth_color, Vector3(0, -0.058, 0.108))
		_:
			part(root, NpcMesh.arc(0.026, 0.011, 0.005), mouth_color, Vector3(0, -0.054, 0.108))
	if expression == "grief":
		part(root, NpcMesh.arc(0.01, 0.0, 0.0035), Color("8fc8ff"), Vector3(0.05, -0.012, 0.107), Vector3(0, 0, PI * 0.5))
	if skin is BaseMaterial3D:
		age_lines(root, (skin as BaseMaterial3D).albedo_color, age)
	return root


## #454: a idade no rosto, só de perto (o rosto só existe no LOD perto): sulco do nariz à boca (45+), pés de galinha (55+) e o queixo
## marcado (dobra sob o lábio e sulcos dos cantos da boca, 62+). Linhas finas um tom de pele abaixo, malhas e cores compartilhadas.
static func age_lines(root: Node3D, skin: Color, age: float) -> void:
	if age < 45.0:
		return
	var line := skin.darkened(0.2 if age < 62.0 else 0.26)
	var fold := NpcMesh.arc(0.017, 0.003, 0.0026)
	for side in [-1, 1]:
		part(root, fold, line, Vector3(side * 0.034, -0.037, 0.108), Vector3(0, side * 0.3, side * 1.15))
		if age >= 55.0:
			for k in 2:
				part(root, NpcMesh.arc(0.009, 0.0, 0.0022), line, Vector3(side * 0.084, 0.034 - 0.011 * k, 0.094),
					Vector3(0, side * 0.75, side * (0.25 - 0.5 * k)))
		if age >= 62.0:
			part(root, NpcMesh.arc(0.012, 0.0, 0.0024), line, Vector3(side * 0.034, -0.078, 0.094), Vector3(0, side * 0.3, side * 1.35))
	if age >= 62.0:
		part(root, NpcMesh.arc(0.016, -0.003, 0.0028), line, Vector3(0, -0.077, 0.1))


## Esteira e coberta de quem está de cama (doença que derruba).
static func sickbed(owner: Node3D) -> Node3D:
	var root := Node3D.new()
	root.name = "Sickbed"
	owner.add_child(root)
	part(root, _box(Vector3(0.6, 0.05, 1.1)), Color("cbbf9e"), Vector3(0, 0.025, -0.2)).set_meta("kind", "fabric") # #589: a esteira cede
	var cover := part(root, _box(Vector3(0.56, 0.06, 0.6)), Color("8a6a9a"), Vector3(0, 0.33, -0.05))
	cover.set_meta("kind", "fabric") # a coberta por cima do corpo: tecido, e não é onde ele deita
	cover.set_meta("cover", true)
	return root
