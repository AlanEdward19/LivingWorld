extends "res://tests/test_base.gd"
## #646 (AD-414, auditoria AAA): a tela "Criar a minha pessoa". Com ela aberta a barra do topo e a ajuda do rodapé saem de trás do modal
## (apareciam cortadas na margem de cima e por cima da borda de baixo); nenhum chapéu/capuz de traje passa na frente dos olhos da prévia
## (o capuz era uma esfera fechada: faixa roxa sobre os olhos); o "Tudo aleatório" deixa a roupa com o motor, que veste a do ofício; a
## caixa de marcar vazia ("Dinheiro inicial") tem contraste >= 3:1 sobre o painel do criador.

const App := preload("res://Scenes/app.gd")
const Fx := preload("res://tests/fixtures.gd")
const Props := preload("res://Scenes/npc_props.gd")
const Preview := preload("res://Scenes/character_preview.gd")
const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")
const UiTheme := preload("res://Scenes/ui_theme.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const DesignerTest := preload("res://tests/test_character_designer.gd")
const Designer := preload("res://Scenes/character_designer.gd")

const HAT_KINDS := ["straw", "helmet", "hood", "cloth", "cap"] ## todos os chapéus de `npc_props.gd`
const VIEW_YAWS := [-35.0, 0.0, 35.0] ## a prévia gira: de frente e um pouco de lado


func _app() -> Node:
	var transport := FakeTransport.new()
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 0, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	var app := App.new()
	app.player_id = "p-1"
	tree.root.add_child(app)
	await app.start(transport, false)
	for i in 2:
		await tree.process_frame
	return app


func test_the_top_bar_and_the_help_line_hide_behind_the_open_creator_and_come_back_when_it_closes() -> void:
	var app := await _app()
	var before := [app.top_bar.is_visible_in_tree(), app.help_label.is_visible_in_tree()]

	app.creator.reveal() # o que `open_creator` mostra antes de perguntar ao motor
	var open := [app.top_bar.is_visible_in_tree(), app.help_label.is_visible_in_tree()]
	app.creator.close()
	var closed := [app.top_bar.is_visible_in_tree(), app.help_label.is_visible_in_tree()]

	eq([before, open, closed], [[true, true], [false, false], [true, true]], "barra e ajuda: antes, com o criador aberto, depois")
	app.queue_free()
	await tree.process_frame


## Os triângulos do chapéu no espaço da cabeça (o chapéu é filho direto dela).
func _triangles(hat: MeshInstance3D) -> Array:
	var lists := MeshArrays.indexed(hat.mesh)
	var vertices: PackedVector3Array = lists[0]
	var indices: PackedInt32Array = lists[2]
	var out := []
	var count := indices.size() if not indices.is_empty() else vertices.size()
	for i in range(0, count, 3):
		var at := func(k: int) -> Vector3: return hat.transform * vertices[indices[k] if not indices.is_empty() else k]
		out.append([at.call(i), at.call(i + 1), at.call(i + 2)])
	return out


## Olhos tapados: algum raio de quem olha (de frente e girando) acerta o chapéu antes de chegar ao olho. Devolve as vistas tapadas.
func _covered_eyes(hat: MeshInstance3D, eyes: Array) -> Array:
	var tris := _triangles(hat)
	var covered := []
	for eye in eyes:
		for yaw in VIEW_YAWS:
			var toward := Vector3(sin(deg_to_rad(yaw)), 0.0, cos(deg_to_rad(yaw)))
			var origin: Vector3 = eye + toward
			for t in tris:
				var hit = Geometry3D.ray_intersects_triangle(origin, -toward, t[0], t[1], t[2])
				if hit != null and origin.distance_to(hit) < 0.995:
					covered.append("olho %s a %d°" % [eye, int(yaw)])
					break
	return covered


## Onde ficam os olhos na cabeça: os do rosto de verdade (`npc_props.gd` face).
func _eyes() -> Array:
	var head := Node3D.new()
	var face := Props.face(head, "")
	var eyes := []
	for pivot in face.get_meta("eyes"):
		eyes.append((pivot as Node3D).position)
	head.free()
	return eyes


func test_no_hat_kind_covers_the_eyes() -> void:
	var eyes := _eyes()
	for kind in HAT_KINDS:
		var head := Node3D.new()
		var hat := Props.hat(head, kind) as MeshInstance3D
		eq(_covered_eyes(hat, eyes), [], "o chapéu '%s' não passa na frente dos olhos" % kind)
		head.free()


func test_the_creator_preview_shows_the_eyes_with_every_outfit() -> void:
	var preview := Preview.new()
	tree.root.add_child(preview)
	var eyes := _eyes()
	for outfit in 6:
		preview.show_character({"sex": "Female", "ageYears": 27, "lifeStage": "Adult", "look": {"skinTone": 30, "hairTone": 60, "hairCurl": 20,
			"build": 50, "eyeTone": 40, "faceShape": 50, "outfit": outfit, "heightM": 1.6, "weightKg": 55.0}})
		var hat = preview.actor._hat
		if hat is MeshInstance3D:
			eq(_covered_eyes(hat, eyes), [], "traje %d: a prévia mostra os olhos" % outfit)
	preview.queue_free()
	await tree.process_frame


func test_random_everything_leaves_the_outfit_to_the_trade() -> void:
	var maker := DesignerTest.new()
	maker.tree = tree
	var transport = maker._transport()
	var creator = maker._creator(transport)
	await creator.open()
	var designer = creator.designer

	for button in designer.find_children("*", "Button", true, false):
		if (button as Button).text == "Tudo aleatório":
			(button as Button).pressed.emit()
	await designer.refresh()

	var look: Dictionary = transport.bodies[DesignerTest.PREVIEW].back().get("look", {})
	eq([look.size() > 3, look.has("outfit"), designer.outfit_select.get_item_text(0)], [true, false, "O do ofício"],
		"o corpo sorteado vai ao motor; a roupa fica a do ofício")
	maker._free(creator)
	await tree.process_frame


## Pixels da caixa de marcar que se destacam do fundo com contraste >= 3:1 (WCAG, objeto gráfico).
func _visible_pixels(icon: Texture2D, ground: Color) -> int:
	var image: Image = icon.get_meta("image") if icon.has_meta("image") else icon.get_image()
	if image == null or image.is_empty():
		return 0
	var count := 0
	for y in image.get_height():
		for x in image.get_width():
			var px := image.get_pixel(x, y)
			var shown := ground.lerp(Color(px, 1.0), px.a)
			if _contrast(shown, ground) >= 3.0:
				count += 1
	return count


static func _lum(c: Color) -> float:
	var lin := func(v: float) -> float: return v / 12.92 if v <= 0.04045 else pow((v + 0.055) / 1.055, 2.4)
	return 0.2126 * lin.call(c.r) + 0.7152 * lin.call(c.g) + 0.0722 * lin.call(c.b)


static func _contrast(a: Color, b: Color) -> float:
	return (maxf(_lum(a), _lum(b)) + 0.05) / (minf(_lum(a), _lum(b)) + 0.05)


func test_the_empty_and_the_marked_check_boxes_stand_out_on_the_creator_panel() -> void:
	var maker := DesignerTest.new()
	maker.tree = tree
	var ui := Control.new()
	ui.theme = UiTheme.build() # o tema do jogo, como o criador o recebe dentro do app
	tree.root.add_child(ui)
	var creator = maker._creator(maker._transport())
	creator.reparent(ui)
	var box: CheckBox = creator.designer.fields["money"].check
	var ground: Color = (creator.frame.get_theme_stylebox("panel") as StyleBoxFlat).bg_color
	var side := box.get_theme_icon("unchecked").get_width()

	var empty := _visible_pixels(box.get_theme_icon("unchecked"), Color(ground, 1.0))
	var marked := _visible_pixels(box.get_theme_icon("checked"), Color(ground, 1.0))

	check(empty >= 2 * side, "a caixa vazia do Dinheiro inicial se vê (%d pixels >= 3:1, precisa de %d)" % [empty, 2 * side])
	check(marked >= 2 * side, "a caixa marcada se vê (%d pixels >= 3:1)" % marked)
	maker._free(creator)
	ui.queue_free()
	await tree.process_frame


func test_the_sheet_names_the_outfit_as_clothing_not_as_a_second_trade() -> void:
	eq([Designer.outfit_text({"outfitName": "Artesã"}), Designer.outfit_text({})], ["Roupa de artesã", "Roupa"], "a roupa na ficha")
