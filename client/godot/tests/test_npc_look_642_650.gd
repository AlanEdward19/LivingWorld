extends "res://tests/test_base.gd"
## #642 e #650 (AD-417, auditoria AAA): o rosto preto só com dois olhos brancos da praça eram os pontos brancos do "conversando"
## (três pontos de contorno escuro na altura da cabeça) vistos de cima sobre o chapéu escuro; agora é um balão claro com pontos
## escuros, acima de qualquer chapéu. A etiqueta do nome e o cartão (dica do mouse) não aparecem juntos para a mesma pessoa. O
## cabelo volumoso não atravessa o chapéu: acima da linha da testa nenhum vértice do cabelo fica fora do chapéu, em todo estilo e
## chapéu, no mundo e na prévia do criador.

const App := preload("res://Scenes/app.gd")
const Fx := preload("res://tests/fixtures.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const Props := preload("res://Scenes/npc_props.gd")
const Look := preload("res://Scenes/npc_look.gd")
const Preview := preload("res://Scenes/character_preview.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")

const FOREHEAD_Y := 0.075 ## a linha da testa no espaço da cabeça: logo acima das sobrancelhas (y 0,067 no rosto)
const SAMPLES := 160 ## alturas do corte do chapéu no teste (independente do corte do jogo)
const EPS := 0.0015
const TRADES := {"straw": "lavrador", "cap": "ferreiro", "cloth": "padeiro", "helmet": "guarda", "hood": "sacerdote"}
## Os cortes de quem usa chapéu (adultos e idosos; criança e bebê vão sem chapéu): [estágio, mulher].
const STAGES := [["Adult", true], ["Adult", false], ["Elder", true], ["Elder", false]]
const CURLS := [0, 50, 100]


## Um id de pessoa por corte de cabelo: {estilo: [id, estágio, mulher]}.
func _ids_by_style() -> Dictionary:
	var out := {}
	for stage in STAGES:
		for id in range(1, 400):
			var hair := String(Look.style_of(id, String(stage[0]).to_lower(), bool(stage[1])).hair)
			if not out.has(hair):
				out[hair] = [id, stage[0], stage[1]]
	return out


func _actor(id: int, stage: String, female: bool, trade: String, curl: int) -> Node3D:
	var actor := NpcActor.new()
	actor.setup(id, Vector2i(1, 1), -1, ActionLabels.new(), {"skin_tone": 50, "hair_tone": 40, "hair_curl": curl, "build": 50})
	actor.apply_observable({"stage": stage, "age": 70 if stage == "Elder" else 30, "sex": "Female" if female else "Male",
		"profession_name": trade})
	return actor


## O maior raio (distância ao eixo Y) em que os triângulos de `mesh` cortam o plano y (0 se não cortam).
func _cut(mesh: Mesh, y: float) -> float:
	var lists := MeshArrays.indexed(mesh)
	var vertices: PackedVector3Array = lists[0]
	var indices: PackedInt32Array = lists[2]
	var count := indices.size() if not indices.is_empty() else vertices.size()
	var best := 0.0
	for t in range(0, count - 2, 3):
		for e in 3:
			var a: Vector3 = vertices[indices[t + e] if not indices.is_empty() else t + e]
			var b: Vector3 = vertices[indices[t + (e + 1) % 3] if not indices.is_empty() else t + (e + 1) % 3]
			if (a.y - y) * (b.y - y) > 0.0:
				continue
			for at in ([a, b] if absf(a.y - b.y) < 1e-6 else [a.lerp(b, (y - a.y) / (b.y - a.y))]):
				best = maxf(best, Vector2(at.x, at.z).length())
	return best


## O chapéu como o jogo o desenha, cortado em SAMPLES alturas: {low (a 1ª altura em que ele fica por fora da cabeça), top, radii}.
func _envelope(hat: MeshInstance3D, skull: Mesh) -> Dictionary:
	var bottom := INF
	var top := -INF
	for p in MeshArrays.indexed(hat.mesh)[0] as PackedVector3Array:
		bottom = minf(bottom, p.y)
		top = maxf(top, p.y)
	var low := top
	for k in SAMPLES + 1:
		var y := lerpf(bottom, top, float(k) / SAMPLES)
		if _cut(hat.mesh, y) >= _cut(skull, y):
			low = y
			break
	var radii: Array = []
	for k in SAMPLES + 1:
		radii.append(_cut(hat.mesh, lerpf(low, top, float(k) / SAMPLES)))
	return {"low": low, "top": top, "radii": radii}


## Os vértices do cabelo (espaço do chapéu) acima da linha da testa e da linha do chapéu que ficam fora dele; e quantos foram vistos.
func _outside(actor: Node3D) -> Array:
	var hat := actor._hat as MeshInstance3D
	var hair: MeshInstance3D = actor._hair_mesh
	var env := _envelope(hat, actor._skin_mesh.mesh)
	var to_hat: Transform3D = hat.transform.affine_inverse() * hair.transform
	var out := []
	var seen := 0
	for v in MeshArrays.indexed(hair.mesh)[0] as PackedVector3Array:
		var p: Vector3 = to_hat * v
		if p.y <= maxf(FOREHEAD_Y, float(env.low)):
			continue
		seen += 1
		var at := clampf((p.y - float(env.low)) / (float(env.top) - float(env.low)), 0.0, 1.0) * SAMPLES
		var reach := maxf(float(env.radii[floori(at)]), float(env.radii[ceili(at)]))
		if p.y > float(env.top) + EPS or Vector2(p.x, p.z).length() > reach + EPS:
			out.append(p)
	return [out, seen]


func test_no_hair_above_the_forehead_line_is_outside_the_hat_for_every_style_hat_and_volume() -> void:
	var ids := _ids_by_style()
	eq(ids.keys().size(), 8, "os oito cortes de quem usa chapéu: %s" % [ids.keys()])
	var bad := []
	var checked := 0
	for style in ids:
		for kind in TRADES:
			for curl in CURLS:
				var actor := _actor(int(ids[style][0]), String(ids[style][1]), bool(ids[style][2]), String(TRADES[kind]), curl)
				if actor._hat == null:
					bad.append("%s/%s: sem chapéu" % [style, kind])
				else:
					var result := _outside(actor)
					checked += int(result[1])
					if not (result[0] as Array).is_empty():
						bad.append("%s + %s, volume %d: %d vértices fora (ex.: %s)" % [style, kind, curl, result[0].size(), result[0][0]])
				actor.free()
	eq(bad, [], "o cabelo fica sob o chapéu")
	check(checked > 1000, "o teste viu o cabelo sob o chapéu (%d vértices)" % checked)


func test_the_creator_preview_keeps_voluminous_hair_under_the_whole_hat() -> void:
	var preview := Preview.new()
	tree.root.add_child(preview)
	for outfit in 6:
		for female in [true, false]:
			preview.show_character({"sex": "Female" if female else "Male", "ageYears": 27, "lifeStage": "Adult", "look": {"skinTone": 30,
				"hairTone": 60, "hairCurl": 100, "build": 50, "eyeTone": 40, "faceShape": 50, "outfit": outfit, "heightM": 1.6, "weightKg": 55.0}})
			var hat = preview.actor._hat
			if hat is MeshInstance3D:
				eq(_outside(preview.actor)[0], [], "traje %d (%s): o cabelo volumoso não atravessa o chapéu" % [outfit, "mulher" if female else "homem"])
	preview.queue_free()
	await tree.process_frame


func test_pajamas_take_the_hat_off_and_the_hair_comes_back_whole() -> void:
	var ids := _ids_by_style()
	var actor := _actor(int(ids.curly[0]), String(ids.curly[1]), bool(ids.curly[2]), "ferreiro", 100)
	var whole := NpcMesh.hair("curly")
	check(actor._hair_mesh.mesh != whole, "de boné, os cachos ficam achatados sob ele")
	actor.apply_outfit({"kind": "sleep", "dirt": 0, "condition": 100})
	eq([actor._hat.visible, actor._hair_mesh.mesh == whole], [false, true], "de pijama, sem boné: o cabelo inteiro")
	actor.apply_outfit({"kind": "work", "dirt": 0, "condition": 100})
	eq([actor._hat.visible, actor._hair_mesh.mesh == whole], [true, false], "vestido de novo: o boné volta por cima")
	actor.free()


func test_the_talk_balloon_is_a_light_balloon_with_dark_dots_above_every_hat() -> void:
	for kind in TRADES:
		var actor := _actor(5, "Adult", false, String(TRADES[kind]), 100)
		var balloon = actor._get_bubble()
		check(balloon is MeshInstance3D, "o balão de conversa é um balão desenhado (não pontos soltos)")
		if balloon is MeshInstance3D:
			var top: float = actor._head.position.y + float(_props().hat_shell(kind).top) * actor._head.scale.y
			check(balloon.position.y > top + 0.05, "%s: a base do balão (%.2f) fica acima do alto do chapéu (%.2f)" % [kind, balloon.position.y, top])
			var lists := MeshArrays.indexed(balloon.mesh)
			var lowest := INF
			for v in lists[0] as PackedVector3Array:
				lowest = minf(lowest, v.y)
			check(lowest >= 0.0, "%s: nada do balão desce abaixo da base (%.3f)" % [kind, lowest])
		actor.free()
	var colors: PackedColorArray = (_props().talk_balloon(2) as Mesh).surface_get_arrays(0)[Mesh.ARRAY_COLOR]
	var light := 0
	var dark := 0
	for c in colors:
		light += int(c.get_luminance() > 0.8)
		dark += int(c.get_luminance() < 0.25)
	check(light > 0 and dark > 0 and light + dark == colors.size(), "papel claro, contorno e pontos escuros (o contrário de olhos brancos)")
	eq((_props().balloon_material() as BaseMaterial3D).billboard_mode, BaseMaterial3D.BILLBOARD_ENABLED, "sempre de frente para a câmera")


func test_the_name_tag_and_the_card_never_show_together_for_the_same_person() -> void:
	var app := App.new()
	tree.root.add_child(app)
	var fake := FakeTransport.new()
	fake.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	await app.start(fake, false)
	var actor := NpcActor.new()
	app.world_view.add_child(actor)
	actor.setup(7, Vector2i(2, 2), 5, app.labels)
	actor.set_display_name("Elor Alsilane")
	app.world_view.npc_nodes[7] = actor
	app.rig.camera.current = true
	actor.set_selected(true) # a pessoa seguida
	check(actor.label_visible(), "seguida e sem cartão: a etiqueta sobre a cabeça")
	var point: Vector2 = app.rig.camera.unproject_position(actor.global_position + Vector3(0, 0.6, 0))

	app.selection.hover_at(point)
	eq([app.tooltip.visible, actor.label_visible()], [true, false], "o cartão à vista: a etiqueta da mesma pessoa some")
	app.hold_hover() # uma janela abriu: o cartão sai
	eq([app.tooltip.visible, actor.label_visible()], [false, true], "o cartão fechou: a etiqueta volta")
	app.selection.hover_at(point + Vector2(300, 300))
	app.selection.hover_at(point)
	eq([app.tooltip.visible, actor.label_visible()], [true, false], "o mouse voltou à pessoa: só o cartão")
	app.selection.hover_at(point + Vector2(300, 300))
	eq(actor.label_visible(), true, "o mouse saiu: a etiqueta da seguida volta")
	app.free()


## `Props` sem tipo: as funções do balão e do contorno do chapéu são chamadas na hora (na `main`, sem elas, o teste falha em vez de
## o arquivo não carregar).
func _props() -> Variant:
	return Props
