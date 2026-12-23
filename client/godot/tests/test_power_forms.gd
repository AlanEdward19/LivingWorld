extends "res://tests/test_base.gd"
## #692 (ADR-0075): a forma vem inteira do dado (tamanho, pele, cabelo, olhos, roupa, brilho e peças), aguenta o que o motor muda no meio
## dela, volta sem resíduo e não existe para quem não a tem.

const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")

const IDLE := 5
## Uma forma que não existe no repositório.
const COPPER := {"id": "cobre-do-teste", "scale": 1.4, "tint": "#40c080", "hair": {"color": "#ff00aa", "style": "crest", "lift": 0.6, "glow": 1.0}, "eyes": "#00ffee",
	"glow": {"color": "#11ddaa", "strength": 0.5}, "outfit": {"color": "#224466"}, "parts": [
		{"shape": "cone", "anchor": "head", "at": [0.1, 0.12, 0.0], "size": [0.05, 0.2, 0.05], "color": "#ffffff", "mirror": true},
		{"shape": "ring", "anchor": "handL", "size": [0.1, 0.06, 0.1], "mirror": true}, {"shape": "cape", "anchor": "back", "size": [0.4, 0.6, 0.1]}]}


func _actor(detail: bool, id: int = 3) -> Node3D:
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(id, Vector2i(0, 0), IDLE, ActionLabels.new(), {})
	actor.apply_observable({"stage": "Adult", "age": 30, "sex": "Female", "height_cm": 168, "profession_name": "Lavrador"})
	actor.set_detail(detail)
	actor.advance(0.05)
	return actor


func _wear(actor: Node3D, form: Dictionary, now: bool = false):
	var body = PowerBody.new(actor)
	actor.power = body
	body.wear(form, now)
	return body


func _tick(actor: Node3D, frames: int) -> void:
	for _i in frames:
		actor.power.step(1.0 / 60.0)
		actor.advance(1.0 / 60.0)


## O que se vê do corpo: tamanho, materiais, malhas do cabelo e quantas malhas há.
func _look(actor: Node3D) -> Dictionary:
	return {"scale": actor.scale, "skin": actor._skin_mesh.material_override.albedo_color, "shirt": actor._shirt.albedo_color, "glow": actor._shirt.emission,
		"hair": actor._hair_mesh.mesh, "hair_scale": actor._hair_mesh.scale, "hair_color": actor._hair_mesh.material_override.albedo_color, "eye": actor._eye_color,
		"hat": actor._hat != null and actor._hat.visible, "nodes": actor.find_children("*", "MeshInstance3D", true, false).size()}


func test_a_form_that_only_exists_in_data_changes_the_whole_body() -> void:
	var catalog = Presentation.parse({"forms": [COPPER]})
	eq(catalog.errors, [] as Array[String], "o dado é válido")
	for detail in [true, false]:
		var actor := _actor(detail)
		var before := _look(actor)
		var body = _wear(actor, catalog.forms["cobre-do-teste"])
		_tick(actor, 90)
		var after := _look(actor)
		check(absf(after.scale.y / before.scale.y - 1.4) < 0.01, "rig=%s: cresceu 1,4× (%.2f)" % [detail, after.scale.y / before.scale.y])
		eq(after.shirt, Color("#224466"), "a roupa é a do dado")
		eq(after.hair_color, Color("#ff00aa"), "o cabelo é o do dado")
		eq(after.eye, Color("#00ffee"), "o olho é o do dado")
		check(after.hair != before.hair, "o corte de cabelo mudou")
		check(after.skin != before.skin, "a pele tomou o tom")
		check(after.glow.g > 0.05, "a roupa acende na cor do brilho")
		check(not after.hat, "o chapéu sai para o cabelo erguido")
		eq(body._parts.size(), 5, "chifre e pulseira espelhados e a capa")
		eq(after.nodes, before.nodes + 5, "nenhuma malha além das peças")
		actor.free()


func test_leaving_the_form_gives_the_body_back_without_a_trace() -> void:
	var form: Dictionary = Presentation.parse({"forms": [COPPER]}).forms["cobre-do-teste"]
	for detail in [true, false]:
		var actor := _actor(detail)
		var before := _look(actor)
		var body = _wear(actor, form)
		_tick(actor, 40)
		body.wear({})
		_tick(actor, 90)
		check(body.idle(), "rig=%s: nada mais a mostrar" % detail)
		actor.power = null
		actor.advance(1.0 / 60.0)
		eq(_look(actor), before, "rig=%s: o corpo é o de antes" % detail)
		for mesh in actor.find_children("*", "MeshInstance3D", true, false):
			check(mesh.material_overlay == null, "nenhum clarão ficou em %s" % mesh.name)
		_wear(actor, form)
		actor.power.remove() # saiu de cena no meio da troca
		actor.power = null
		actor.advance(1.0 / 60.0)
		eq(_look(actor), before, "rig=%s: solto no meio, também" % detail)
		actor.free()


func test_what_the_engine_changes_during_the_form_does_not_undo_it_and_shows_after() -> void:
	var actor := _actor(true)
	var body = _wear(actor, Presentation.parse({"forms": [COPPER]}).forms["cobre-do-teste"], true)
	_tick(actor, 5)
	actor.apply_outfit({"kind": "work", "name": "Macacão", "color": "#aa5500", "dirt": 0, "condition": 100})
	actor.apply_observable({"stage": "Adult", "age": 31, "sex": "Female", "height_cm": 168, "profession_name": "Ferreiro"})
	_tick(actor, 5)
	eq(actor._shirt.albedo_color, Color("#224466"), "a roupa do motor não apaga a da forma")
	eq(actor._hair_mesh.material_override.albedo_color, Color("#ff00aa"), "nem o cabelo")
	eq(body._parts.size(), 5, "as peças não se repetem")
	check(absf(actor.scale.y / float(actor.spec.scale) - 1.4) < 0.01, "nem o tamanho")
	actor.set_detail(false) # longe: as peças da mão mudam de nó
	_tick(actor, 3)
	eq(body._parts.size(), 5, "longe, as mesmas peças")
	for entry in body._parts:
		check(entry[0].is_inside_tree() and entry[0].is_visible_in_tree(), "a peça %s está à vista" % entry[1].shape)
	body.wear({}, true)
	_tick(actor, 3)
	check(actor._shirt.albedo_color.is_equal_approx(Color("#aa5500")) or actor._shirt.albedo_color.r > actor._shirt.albedo_color.b, "ao voltar, a roupa é a que o motor pôs no meio")
	actor.free()


func test_forms_share_meshes_and_materials_between_people() -> void:
	var form: Dictionary = Presentation.parse({"forms": [COPPER]}).forms["cobre-do-teste"]
	var a := _actor(true, 3)
	var b := _actor(true, 3)
	_wear(a, form, true)
	_wear(b, form, true)
	eq(a._hair_mesh.mesh, b._hair_mesh.mesh, "o mesmo cabelo")
	for i in a.power._parts.size():
		eq(a.power._parts[i][0].mesh, b.power._parts[i][0].mesh, "a mesma malha da peça %d" % i)
		eq(a.power._parts[i][0].material_override, b.power._parts[i][0].material_override, "o mesmo material da peça %d" % i)
	a.free()
	b.free()


func test_bad_form_data_names_the_field_and_never_breaks() -> void:
	var catalog = Presentation.parse({"forms": [{"id": "x", "hair": {"style": "inexistente"}, "scale": 90, "auraId": "sumiu", "parts": [{"shape": "roda"}, {"anchor": "asa"}]}]})
	var text := "\n".join(catalog.errors)
	for field in ["forms[0].hair.style", "forms[0].scale", "forms.x.auraId", "forms[0].parts[0].shape", "forms[0].parts[1].anchor"]:
		check(field in text, "o erro cita %s em: %s" % [field, text])
	var actor := _actor(true)
	_wear(actor, catalog.forms.x, true)
	_tick(actor, 3)
	check(actor.scale.y > 0.0, "o que sobrou veste")
	actor.free()


## O que o validador do motor manda (#106): nulo onde nada foi escrito, cor sem `#`, brilho por força.
func test_the_block_as_the_engine_sends_it_is_read_without_complaint() -> void:
	var catalog = Presentation.parse({"effects": [{"id": "lume", "kind": "aura", "colors": ["ffb648"], "width": 0.5, "scale": 1, "intensity": 4, "noise": 0.4,
		"light": 8, "durationMs": 0, "sound": null, "camera": null}, {"id": "nao-aura", "kind": "beam", "colors": ["ffffff"]}], "forms": [
		{"id": "simples", "name": "Simples", "scale": 1.05, "tint": null, "hair": {"color": "ffe0a0", "style": null, "lift": 0, "glow": 0}, "eyes": "ffd27a",
			"glow": {"color": "ffb648", "strength": 0.4}, "outfit": {"color": "2f3a4a", "glow": 0}, "auraId": "lume", "parts": [
				{"shape": "sphere", "anchor": "torso", "size": [0.09, 0.09, 0.05], "at": [0, 0.08, 0.13], "rot": [0, 0, 0], "color": "ffd27a", "glow": 1.5, "mirror": false}]},
		{"id": "nua", "name": "Nua", "scale": 1, "tint": null, "hair": null, "eyes": null, "glow": null, "outfit": null, "parts": [], "auraId": null}]})
	eq(catalog.errors, [] as Array[String], "nada a reclamar")
	check(catalog.effects.lume.light <= 4.0 and catalog.effects.lume.intensity <= 1.6, "luz e brilho fortes saturam em vez de lavar a tela")
	eq(Presentation.parse({"effects": [{"id": "x", "kind": "beam"}], "forms": [{"id": "f", "auraId": "x"}]}).errors.size(), 1, "a aura da forma tem de ser do tipo aura")
	for detail in [true, false]:
		var actor := _actor(detail)
		var body = _wear(actor, catalog.forms.simples)
		_tick(actor, 60)
		eq(actor._shirt.albedo_color, Color("2f3a4a"), "a roupa da forma")
		eq(body._parts.size(), 1, "a peça da forma")
		body.wear(catalog.forms.nua)
		_tick(actor, 60)
		eq(body._parts.size(), 0, "a forma sem nada escrito deixa a pessoa como é")
		actor.free()


## Revisão do #698, item 2: vestir de novo (perto e longe, roupa nova) parte sempre da medida original: o cabelo não cresce.
func test_dressing_again_never_makes_the_hair_grow() -> void:
	var data: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://tests/fixtures/power_presentation.json"))
	data.forms = [{"id": "erguido", "hair": {"lift": 1.0, "color": "#ffcc00"}}]
	var form: Dictionary = preload("res://Scenes/power/presentation.gd").parse(data).forms["erguido"]
	var actor := preload("res://Scenes/npc_actor.gd").new()
	tree.root.add_child(actor)
	actor.setup(1, Vector2i(0, 0), 5, preload("res://Store/action_labels.gd").new(), {})
	actor.apply_observable({"stage": "Adult", "age": 30, "sex": "Female", "height_cm": 165})
	actor.set_detail(true)
	actor.power = preload("res://Scenes/power/power_body.gd").new(actor)
	var plain: float = actor._hair_mesh.scale.y
	actor.power.wear(form, true)
	var tall: float = actor._hair_mesh.scale.y
	check(tall > plain * 1.2, "a forma ergue o cabelo (%.2f de %.2f)" % [tall, plain])
	for i in 12:
		actor.set_detail(i % 2 == 0)
		actor.advance(0.05)
		actor.power.dress()
	check(is_equal_approx(actor._hair_mesh.scale.y, tall), "doze trocas de detalhe depois, o mesmo cabelo (%.3f de %.3f)" % [actor._hair_mesh.scale.y, tall])
	actor.power.wear({}, true)
	check(is_equal_approx(actor._hair_mesh.scale.y, plain), "e a forma sai sem deixar resto")
	actor.free()


## Revisão do #698, D1: com "Reduzir clarões" a troca de forma acende só o contorno, sem chegar ao branco, e a opção vale no meio da troca.
func test_calm_keeps_the_change_of_form_from_flashing_white() -> void:
	const Director := preload("res://Scenes/power/power_director.gd")
	const Layer := preload("res://Scenes/power/power_layer.gd")
	for midway in [false, true]:
		var layer := Layer.new()
		layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string("res://tests/fixtures/power_presentation.json")))
		var on := [not midway]
		layer.calm_of = func() -> bool: return on[0]
		tree.root.add_child(layer)
		layer.process_mode = Node.PROCESS_MODE_DISABLED
		var director := Director.new(layer)
		var actor := _actor(true)
		director.observe(1, actor, {"manifested": true, "form": "", "charge": 0.0, "energy": 1.0, "energy_max": 1.0, "casts": [], "air": {}}, 0.0)
		director.observe(1, actor, {"manifested": true, "form": "solar", "charge": 0.0, "energy": 1.0, "energy_max": 1.0, "casts": [], "air": {}}, 0.0)
		var peak := 0.0
		for i in 60:
			director.step(1.0 / 60.0)
			actor.advance(1.0 / 60.0)
			var heat: float = actor.power._overlay.get_shader_parameter("heat") if actor.power._overlay != null and not actor.power._covered.is_empty() else 0.0
			if i == 2 and midway:
				check(heat > 0.5 and heat < 1.0, "sem a opção, a troca acende o corpo sem chegar ao branco (%.2f)" % heat)
				on[0] = true
			elif i > 2 or not midway:
				peak = maxf(peak, heat)
		check(peak > 0.0 and peak <= 0.35, "%s: só o contorno (%.2f)" % ["ligada no meio" if midway else "ligada antes", peak])
		director.clear()
		actor.free()
		layer.free()
