extends "res://tests/test_base.gd"
## #1371: as fotos que se mexem: o que o motor manda lido com cuidado, os cartazes do mural, as molduras, a chave de portal e a folha do jornal.

const Moving := preload("res://Scenes/pictures/moving_pictures.gd")
const Studio := preload("res://Scenes/pictures/picture_studio.gd")
const Street := preload("res://Scenes/pictures/street_pictures.gd")
const Sheet := preload("res://Scenes/pictures/news_sheet.gd")
const Furniture := preload("res://Scenes/render/arcane_furniture.gd")
const Store := preload("res://Store/world_store.gd")
const PERSON := {"id": 17, "look": null, "observable": {"name": "Hélio", "sex": "Male", "ageYears": 70, "lifeStage": "Elder", "heightCm": 170}, "garb": {"name": "x", "cloth": "4b3f8f", "trim": "e6c25a", "hat": "pointed", "cape": true}}
const RAW := {"people": [PERSON], "mask": {"name": "y", "cloth": "0d0d12", "trim": "5c6470", "hat": "hood", "cape": true},
	"shown": {"paper": "A Coruja de Lata", "stories": [{"title": "", "text": "Hélio é grão-mestre.", "who": 17, "masked": false, "daysAgo": 0}, {"title": "", "text": "Choveu sapo.", "who": null, "masked": false, "daysAgo": 2}],
		"wanted": [{"title": "Procura-se", "text": "Dom Sem-Rosto.", "who": null, "masked": true, "daysAgo": 0}], "walls": [{"x": 3, "y": 4, "turnX": 0, "turnY": 1}], "portraits": [17],
		"keys": [{"id": "chave-1", "name": "chave de longe", "thing": "uma bota sem par", "x": 9, "y": 9, "to": "Escola", "form": "boot"}, {"id": "chave-2", "name": "chave de longe", "thing": "um sino", "x": 9, "y": 9, "to": "Vila", "form": null}], "keyHours": [7, 13]}}


func _read() -> Dictionary:
	return Moving.read(RAW, Store.look_of)


func test_what_the_engine_says_is_read_and_nothing_is_nothing() -> void:
	eq(Moving.read(null, Store.look_of), {}, "204")
	eq(Moving.read({"shown": null}, Store.look_of), {}, "sem fotos")
	var seen := _read()
	eq([seen.people[17].obs.name, seen.people[17].garb.hat], ["Hélio", "pointed"], "a pessoa e a veste dela")
	eq([seen.stories[1].who, seen.wanted[0].masked, seen.keys[1].form, seen.hours], [-1, true, "", [7, 13]], "quem não tem rosto, e a chave sem desenho")


func test_the_wanted_come_first_on_the_wall_and_the_paper_fills_the_rest() -> void:
	var sheets := Street.sheets(_read(), 0)
	eq(sheets.map(func(s: Array) -> Array: return [s[0].title, s[1]]), [["Procura-se", true], ["A Coruja de Lata", false], ["A Coruja de Lata", false]], "a ordem")
	var many := _read()
	for i in 5:
		many.wanted.append({"title": "Procura-se", "text": str(i), "who": -1, "masked": false, "days": 0})
	check(Street.sheets(many, 0)[0][0].text != Street.sheets(many, 1)[0][0].text, "cada mural começa por outro")
	eq(Street.sheets({}, 0), [], "nada a pregar")


func test_the_street_has_the_board_and_both_keys_and_they_glow_on_the_hour() -> void:
	var hour := [13.5]
	var street: Node3D = Street.build(_read(), Callable(), func() -> float: return hour[0] * 3600000.0)
	tree.root.add_child(street)
	eq(street.get_child_count(), 3, "um mural e duas chaves")
	street._process(2.0)
	check(street._lights.all(func(l: Node3D) -> bool: return l.visible), "acordadas às 13 h")
	hour[0] = 14.0
	street._process(2.0)
	check(not street._lights.any(func(l: Node3D) -> bool: return l.visible), "só um objeto velho às 14 h")
	for form: String in Street.Keys.FORMS + [""]:
		check((Street._mesh(form) as ArrayMesh).get_surface_count() == 1, "o desenho de '%s'" % form)
	street.queue_free()


func test_a_picture_starts_as_a_view_and_becomes_the_person_when_filmed() -> void:
	Moving.learn(_read())
	var alone: ShaderMaterial = Moving.material({"who": 17})
	eq(alone.get_shader_parameter("ready"), 0.0, "sem estúdio, a vista que se mexe")
	Moving.studio = Studio.new()
	tree.root.add_child(Moving.studio)
	var photo: ShaderMaterial = Moving.material({"who": 17})
	var again: ShaderMaterial = Moving.material({"who": 17}, false, true)
	eq([Moving.studio._queue.size(), Moving.studio._queue[0].done.size()], [1, 2], "a pessoa é filmada uma vez para todas as fotos dela")
	for _i in 200:
		if not Moving.studio.busy():
			break
		Moving.studio._process(0.016)
	check(not Moving.studio.busy(), "o filme acaba")
	eq([photo.get_shader_parameter("ready"), again.get_shader_parameter("ready")], [1.0, 1.0], "as duas viram a pessoa")
	eq(Moving.material({"who": 17}).get_shader_parameter("ready"), 1.0, "a folha guardada serve na hora")
	Moving.studio._process(0.016)
	check(Moving.studio._stage == null and not Moving.studio.is_processing(), "sem serviço o estúdio não gasta nada")
	Moving.learn({})
	eq(Moving.studio.sheets.size(), 0, "quem não aparece mais solta a folha")
	Moving.forget()


func test_the_frames_on_the_walls_hold_who_the_engine_says() -> void:
	var root := Node3D.new()
	Furniture.add(root, "arcana-portrait", Vector3(0.9, 1.95, 0.12), {}, 4)
	var photo: MeshInstance3D = root.get_child(root.get_child_count() - 1)
	check(photo.material_override == Moving.frame(4), "a foto usa a moldura de número igual")
	eq(Moving.frame(4).get_meta("who"), -1, "ainda sem ninguém")
	Moving.learn(_read())
	eq(Moving.frame(4).get_meta("who"), 17, "passa a ter gente sem refazer o móvel")
	for kind in ["larder", "nest", "cases"]:
		check(Furniture.has("arcana-" + kind), kind)
	root.free()
	Moving.forget()


func test_the_paper_opens_over_the_screen_and_a_key_puts_it_away() -> void:
	var host := Node.new()
	tree.root.add_child(host)
	eq(Sheet.open(host, {}), null, "sem jornal não abre nada")
	var sheet: Control = Sheet.open(host, _read())
	var said := sheet.find_children("*", "Label", true, false).map(func(l: Label) -> String: return l.text)
	check("A Coruja de Lata" in said and "Hélio é grão-mestre." in said and "há 2 dias" in said, str(said))
	eq(sheet.find_children("*", "ColorRect", true, false).filter(func(c: ColorRect) -> bool: return c.material is ShaderMaterial).size(), 2, "toda foto se mexe")
	var key := InputEventKey.new()
	key.keycode = KEY_ESCAPE
	key.pressed = true
	sheet._input(key)
	check(sheet.get_parent().is_queued_for_deletion(), "Esc guarda")
	host.queue_free()
