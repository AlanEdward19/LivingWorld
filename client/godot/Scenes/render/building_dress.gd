extends RefCounted
## Forma e placa do prédio pela função (ADR-0047 etapa 3): o estado do prédio (`buildingStates`: função, tipo de local,
## fechado) vira enfeite gerado por código — chaminé de casa, toldo de mercado, bigorna de ferraria, forno de padaria,
## cerca de fazenda, barris de taverna, lanterna de hospedaria — e uma placa com o nome do tipo. Malhas e materiais
## compartilhados; nada projeta sombra além do que o prédio já projeta.

const Looks := preload("res://Scenes/home_build/home_looks.gd")
const Props := preload("res://Scenes/npc_props.gd")
const Palette := preload("res://Scenes/render/palette.gd")

## Palavras do nome do tipo de local -> estilo. Sem casar, "shop" (caixotes) para oficina.
const STYLE_WORDS := [
	[["fazend", "farm", "sítio", "sitio", "lavour", "campo", "pomar", "horta"], "farm"],
	[["ferr", "smith", "forja"], "smithy"],
	[["padar", "baker", "moinho", "mill", "forno"], "bakery"],
	[["merc", "market", "loja", "shop", "feira", "armaz", "store"], "market"],
	[["tavern", "estalag", "bar", "inn"], "tavern"],
	[["mina", "mine", "pedreir", "quarr"], "quarry"],
	[["templo", "igreja", "temple", "church", "capela"], "temple"],
]
const SIGN_COLORS := {"dwelling": Color("6b8f5a"), "lodging": Color("4a6a9a"), "farm": Color("a08f3a"), "smithy": Color("5a5a66"),
	"bakery": Color("b0703a"), "market": Color("9a4a3a"), "tavern": Color("7a4a2a"), "quarry": Color("8a8f98"),
	"temple": Color("e0d6b8"), "shop": Color("8a6a43"), "structure": Color("777777")}


## Estilo pelo estado: casa, hospedaria, um dos estilos de oficina ou estrutura.
static func style_of(state: Dictionary) -> String:
	var function := String(state.get("function", ""))
	if "workplace" in function:
		var name := (String(state.get("location_type_name", "")) + " " + String(state.get("type_name", ""))).to_lower()
		for entry in STYLE_WORDS:
			for word in entry[0]:
				if word in name:
					return entry[1]
		return "shop"
	if "lodging" in function:
		return "lodging"
	if "dwelling" in function:
		return "dwelling"
	return "structure" if function != "" else ""


## AD-188: o CORPO do prédio pela função que o motor diz (não só o enfeite): cor da parede (misturada ao material da planta,
## que continua mandando pedra ou madeira), cor e inclinação do telhado. Celeiro alto e vermelho, ferraria escura e de
## telhado baixo, templo claro e de telhado alto; casa e hospedaria com a cor de sempre.
const Grid := preload("res://Scenes/grid.gd")


## AD-197s4: medida de enfeite em "unidades de hoje" (célula de 1,5 m) passada por metros do motor: na escala de hoje é o mesmo número.
static func u(today_units: float) -> float:
	return Grid.units(today_units * 1.5)


const BODIES := {
	"dwelling": {"wall": null, "roof": null, "pitch": 0.75}, "lodging": {"wall": Color("c9b48a"), "roof": null, "pitch": 0.85},
	"farm": {"wall": Color("8a4632"), "roof": Color("5e4a32"), "pitch": 1.05}, "smithy": {"wall": Color("4f4c4a"), "roof": Color("3d3a38"), "pitch": 0.5},
	"bakery": {"wall": Color("e6dccb"), "roof": Color("a85a3a"), "pitch": 0.7}, "market": {"wall": Color("b48a5a"), "roof": Color("9a4a3a"), "pitch": 0.45},
	"tavern": {"wall": Color("6e5034"), "roof": Color("5a3a2a"), "pitch": 0.85}, "quarry": {"wall": Color("8a8f98"), "roof": Color("6a6e74"), "pitch": 0.4},
	"temple": {"wall": Color("ece4cc"), "roof": Color("8a8a96"), "pitch": 1.4}, "shop": {"wall": Color("a07c52"), "roof": null, "pitch": 0.65},
	"structure": {"wall": Color("9a968e"), "roof": Color("77736c"), "pitch": 0.5},
}


## {style, wall (Color|null), roof (Color|null), pitch, people}: `people` = moradores (casa, hospedaria) ou trabalhadores
## (oficina) que o motor diz; -1 sem estado (servidor antigo: todas as janelas acendem à noite, como antes).
static func body_of(state: Dictionary) -> Dictionary:
	var style := style_of(state)
	var body: Dictionary = BODIES.get(style, {"wall": null, "roof": null, "pitch": 0.75}).duplicate()
	body.style = style
	var people := -1
	if not state.is_empty():
		people = (state.get("workers", []) as Array).size() if style not in ["dwelling", "lodging", ""] else (state.get("residents", []) as Array).size()
	body.people = people
	body.name = sign_text(state) # #1369: o que o prédio é, para a fachada da cidade asfaltada
	return Looks.over(crafted(body, state.get("fabric", {})), state) # #1365: o telhado que o morador escolheu


## #218: a técnica muda o corpo do prédio pelo que ela é (parede, telhado, janela, chaminé, calha), nunca por época: a parede vai do barro
## ao rebocado claro, o telhado da palha à telha e à lousa (mais deitado: telha não precisa da água íngreme da palha), a janela cresce.
const WALL_CRAFT := [Color("b99a72"), Color("a8624a"), Color("d8d2c4")]
const ROOF_CRAFT := [Color("8d6b45"), Color("a8502f"), Color("4c5563")]
static func roof_craft(state: Dictionary) -> int: ## a forma do telhado depende dela (`PartyWalls.still`)
	return int(state.get("fabric", {}).get("roof", 0))


static func crafted(body: Dictionary, fabric: Dictionary) -> Dictionary:
	var wall := clampi(int(fabric.get("wall", 0)), 0, WALL_CRAFT.size())
	if wall > 0:
		body.wall = WALL_CRAFT[wall - 1]
	var roof := clampi(int(fabric.get("roof", 0)), 0, ROOF_CRAFT.size())
	if roof > 0:
		body.roof = ROOF_CRAFT[roof - 1]
		body.pitch = float(body.pitch) * (1.0 - 0.12 * roof)
	body.wall_craft = wall # #1320: a matéria da parede (`building_renderer.wall_kind`)
	body.pane = 1.0 + 0.12 * int(fabric.get("window", 0))
	body.hearth = int(fabric.get("hearth", 0))
	body.drain = int(fabric.get("drain", 0))
	return body


## #218: a assinatura da técnica desenhada (um dígito por parte): muda só quando a obra acaba.
static func craft_key(state: Dictionary) -> String:
	var fabric: Dictionary = state.get("fabric", {})
	var key := ""
	for look in ["wall", "roof", "window", "hearth", "drain"]:
		key += str(clampi(int(fabric.get(look, 0)), 0, 9))
	return key


## AD-189: janelas acesas só quando o motor diz que o prédio está iluminado (`lit`: gente acordada dentro depois do pôr do
## sol); casa com todos dormindo, vazia ou sem estado fica escura. Nenhuma conta de janela por pessoa.
static func lit_windows(state: Dictionary, windows: int) -> int:
	return windows if bool(state.get("lit", false)) else 0


## #186: o que se vê de fora do uso do prédio: mesa para quem vem (banco na fachada e lanterna) e cama de aluguel (lanterna). Pelo que
## ele tem, nunca pelo nome.
static func use_key(state: Dictionary) -> String:
	var use: Dictionary = state.get("use", {})
	return "%d%d" % [int(int(use.get("seats", 0)) > 0), int(int(use.get("beds", 0)) > 0)]


## Texto da placa: nome do tipo de local (oficina) ou do tipo de prédio; "Fechado" quando fechado.
static func sign_text(state: Dictionary) -> String:
	var given := String(state.get("use", {}).get("name", ""))
	if given != "": # #186: a placa da casa aberta traz o nome que o povo lhe deu
		return given
	var name := String(state.get("location_type_name", ""))
	if name == "":
		name = String(state.get("type_name", ""))
	if bool(state.get("closed", false)) and name != "":
		name += " (fechado)"
	return name


const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const DEPTH := LampPosts.PROP_DEPTH_M


static func _size(width: float, tall: float, depth: float) -> Vector3:
	return Vector3(Grid.units(width), Grid.units(tall), Grid.units(depth))


static func _middle(run: Vector2) -> float:
	return (run.x + run.y) / 2.0


## #669: uma peça encostada na fachada (medidas em metros): o centro a `along` do eixo da porta e a `up` do chão, a frente a `front` da
## parede. `lying` = o cilindro deitado, com a tampa para a rua. Sem lugar na fachada (`along` infinito), nada.
static func _stand(parent: Node3D, mesh: Mesh, color: Color, door: Vector3, outward: Vector3, along: float, up: float, front: float, lying := false) -> MeshInstance3D:
	if not is_finite(along):
		return null
	var depth := mesh.get_aabb().size.y if lying else mesh.get_aabb().size.z
	var out := Grid.units(front) - depth / 2.0 if front > 0.0 else 0.0
	return Props.part(parent, mesh, color, door + LampPosts.side_of(outward) * Grid.units(along) + outward * out + Vector3(0, Grid.units(up), 0),
		Vector3(PI / 2.0 if lying else 0.0, atan2(outward.x, outward.z), 0))


## Acrescenta os enfeites ao nó do prédio. `door` = ponto da porta no chão, na face de fora da parede; `outward` = direção para fora.
## #669: nada no caminho de quem passa ou entra. Enfeite de chão fica num trecho livre da fachada (`runs`, LampPosts.free_runs: fora da
## porta e do poste) e sai no máximo PROP_DEPTH_M da parede, por isso é raso: tonel e fardo de frente, caixote e pedra de lado. O que
## fica no ar (placa, toldo, lanterna) vai acima da porta; as tábuas de fechado, pregadas nela.
static func dress(root: Node3D, state: Dictionary, top: Vector3, door: Vector3, outward: Vector3, height: float, runs: Array[Vector2] = []) -> void:
	var style := style_of(state)
	if style == "":
		return
	var dressing := Node3D.new()
	dressing.name = "Dress"
	root.add_child(dressing)
	var yaw := atan2(outward.x, outward.z)
	var closed := bool(state.get("closed", false))
	var lintel := Grid.units(Grid.door_meters)
	var sign_y := lintel + 0.16
	match style:
		"dwelling":
			Props.part(dressing, Props._box(Vector3(u(0.22), u(0.6), u(0.22))), Color("7a6a5c"), top + Vector3(u(0.2), u(0.25), u(0.2)))
		"lodging":
			Props.part(dressing, Props._sphere(0.09), Color("ffd27a"), door + outward * 0.1 + LampPosts.side_of(outward) * -0.45 + Vector3(0, lintel + 0.1, 0))
		"farm": # o fardo de feno de frente e a cerca (varas e duas travessas) encostados na parede
			var hay := LampPosts.take(runs, 0.5, 0.54)
			_stand(dressing, Props._cylinder(Grid.units(0.27), Grid.units(0.27), Grid.units(DEPTH), 14), Color("d9b44a"), door, outward, _middle(hay), 0.27, DEPTH, true)
			_stand(dressing, Props._cylinder(Grid.units(0.09), Grid.units(0.09), Grid.units(DEPTH + 0.004), 10), Color("b08a34"), door, outward, _middle(hay), 0.27, DEPTH + 0.004, true)
			var fence := LampPosts.take(runs, 0.6, 2.4, true)
			if fence != Vector2.INF:
				var length := fence.y - fence.x
				var stakes := maxi(3, int(length / 0.42) + 1)
				for i in stakes:
					_stand(dressing, Props._box(_size(0.07, 0.55, 0.07)), Color("8a6a43"), door, outward, lerpf(fence.x + 0.035, fence.y - 0.035, float(i) / (stakes - 1)), 0.275, 0.1)
				for rail in [0.12, 0.42]:
					_stand(dressing, Props._box(_size(length, 0.06, 0.04)), Color("8a6a43"), door, outward, _middle(fence), rail, DEPTH)
		"smithy": # a bigorna: base estreita e corpo comprido ao longo da parede
			var anvil := _middle(LampPosts.take(runs, 0.4, 0.46))
			_stand(dressing, Props._box(_size(0.22, 0.24, 0.12)), Color("3c4047"), door, outward, anvil, 0.12, 0.13)
			_stand(dressing, Props._box(_size(0.46, 0.14, DEPTH)), Color("4a4f57"), door, outward, anvil, 0.31, DEPTH)
			Props.part(dressing, Props._box(Vector3(u(0.28), u(0.9), u(0.28))), Color("5a4a40"), top + Vector3(-u(0.2), u(0.4), -u(0.2)))
		"bakery": # o forno: a barriga de barro que sai da parede, com a boca escura
			var oven := _middle(LampPosts.take(runs, 0.6, 0.92))
			var dome := _stand(dressing, Props._sphere(Grid.units(0.46), Grid.units(0.92)), Color("b8865a"), door, outward, oven, 0.22, 0.0)
			if dome != null:
				dome.scale = Vector3(1, 1, (DEPTH - 0.01) / 0.46)
			_stand(dressing, Props._box(_size(0.26, 0.2, 0.02)), Color("2a1d16"), door, outward, oven, 0.2, DEPTH)
			Props.part(dressing, Props._box(Vector3(u(0.2), u(0.7), u(0.2))), Color("8a6a5c"), top + Vector3(u(0.2), u(0.3), -u(0.2)))
		"market": # caixotes rasos encostados na parede, com a mercadoria à vista
			var awning := Props.part(dressing, Props._box(Vector3(u(1.2), u(0.04), u(0.6))), Color("c84a3a"), door + outward * u(0.3) + Vector3(0, lintel + u(0.14), 0),
				Vector3(0.25, yaw, 0))
			awning.name = "Awning"
			sign_y += u(0.24)
			var crates := LampPosts.take(runs, 0.6, 0.94)
			for i in 2:
				var at := _middle(crates) + (i - 0.5) * 0.48
				_stand(dressing, Props._box(_size(0.45, 0.34, DEPTH)), Color("a27b52"), door, outward, at, 0.17, DEPTH)
				for fruit in 3:
					_stand(dressing, Props._sphere(Grid.units(0.06)), Color("b5482f") if i == 0 else Color("7f9a3f"), door, outward, at + (fruit - 1) * 0.13, 0.36, 0.13)
		"tavern": # dois tonéis deitados, de frente para a rua
			var casks := LampPosts.take(runs, 0.6, 0.94)
			for i in 2:
				var at := _middle(casks) + (i - 0.5) * 0.48
				_stand(dressing, Props._cylinder(Grid.units(0.23), Grid.units(0.23), Grid.units(DEPTH - 0.02), 14), Color("6b4a2b"), door, outward, at, 0.23, DEPTH - 0.02, true)
				_stand(dressing, Props._cylinder(Grid.units(0.18), Grid.units(0.18), Grid.units(DEPTH), 14), Color("9a7248"), door, outward, at, 0.23, DEPTH, true)
		"quarry": # pedra cortada: duas no chão e uma em cima
			var stones := LampPosts.take(runs, 0.6, 0.92)
			for i in 3:
				_stand(dressing, Props._box(_size(0.44, 0.28, DEPTH - 0.01 * i)), Color("9a9ea6"), door, outward, _middle(stones) + [-0.235, 0.235, 0.0][i], 0.14 if i < 2 else 0.42, DEPTH - 0.01 * i)
		"temple":
			Props.part(dressing, Props._cylinder(0.0, u(0.3), u(0.8), 4), Color("e0d6b8"), top + Vector3(0, u(0.6), 0))
		"shop":
			_stand(dressing, Props._box(_size(0.5, 0.42, DEPTH)), Color("a27b52"), door, outward, _middle(LampPosts.take(runs, 0.4, 0.5)), 0.21, DEPTH)
	var use := use_key(state)
	if use != "00" and style != "lodging":
		Props.part(dressing, Props._sphere(0.09), Color("ffd27a"), door + outward * 0.1 + LampPosts.side_of(outward) * -0.45 + Vector3(0, lintel + 0.1, 0)).name = "UseLamp"
	if use.begins_with("1"): # o banco comprido encostado na parede: assento e dois pés
		var bench := LampPosts.take(runs, 0.7, 1.2)
		var seat := _stand(dressing, Props._box(_size(1.1, 0.06, DEPTH)), Color("8a6a43"), door, outward, _middle(bench), 0.42, DEPTH)
		if seat != null:
			seat.name = "UseBench"
			for side in [-0.45, 0.45]:
				_stand(dressing, Props._box(_size(0.08, 0.4, DEPTH - 0.04)), Color("6e5034"), door, outward, _middle(bench) + side, 0.2, DEPTH - 0.02)
	if closed:
		for angle in [0.7, -0.7]:
			Props.part(dressing, Props._box(Vector3(0.62, 0.05, 0.03)), Color("2a1d16"), door + outward * 0.07 + Vector3(0, 0.4, 0),
				Vector3(0, yaw, angle))
	var text := sign_text(state)
	if text == "" or style == "structure":
		return
	var board := Props.part(dressing, Props._box(Vector3(0.5, 0.22, 0.04)), SIGN_COLORS.get(style, Color("8a6a43")),
		door + outward * 0.04 + Vector3(0, minf(sign_y, height - 0.11), 0), Vector3(0, yaw, 0))
	board.name = "Sign"
	var label := Label3D.new()
	label.name = "SignText"
	label.text = text
	label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
	label.pixel_size = 0.006
	label.font_size = 22
	label.outline_size = 8
	Palette.legible(label)
	label.position = board.position + outward * 0.45 + Vector3(0, 0.3, 0) # virado para a câmera: rente à parede, metade do nome entraria nela
	label.visibility_range_end = 26.0
	label.add_to_group("building_signs") # #267: placas que se sobrepõem na tela escondem a mais longe (building_labels.declutter)
	dressing.add_child(label)
