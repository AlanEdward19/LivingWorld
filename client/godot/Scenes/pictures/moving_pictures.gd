extends RefCounted
## #1371: as fotos que se mexem (jornal, cartaz de procurado e moldura) e quem aparece nelas, como o motor diz (`GET /extraordinary/pictures`). Uma peça só para tudo que seria
## foto parada: pede-se o material e ele começa como uma vista desenhada, e vira a pessoa quando o estúdio a filma.

const Studio := preload("res://Scenes/pictures/picture_studio.gd")
const Garb := preload("res://Scenes/people/mage_garb.gd")
const Parse := preload("res://Store/observable_parse.gd")
const SOLID := preload("res://shaders/pictures/moving_picture.gdshader")
const PRINT := preload("res://shaders/pictures/moving_print.gdshader")
const FRAMES := 12 ## molduras diferentes ao mesmo tempo
const MASKED := "mascarado"

static var people: Dictionary = {} ## id -> {id, look, obs, garb}
static var refresh := Callable() ## pergunta de novo ao motor quem aparece; só existe enquanto a ligação das fotos vive
static var shown: Dictionary = {}
static var studio: Node
static var _frames: Dictionary = {} ## número da moldura -> material


## O que o motor mandou, conferido. {} = nada a mostrar a este corpo.
static func read(raw: Variant, look_of: Callable) -> Dictionary:
	if not raw is Dictionary or not raw.get("shown") is Dictionary:
		return {}
	var found := {}
	for entry: Variant in _list(raw, "people"):
		if entry is Dictionary and entry.get("observable") is Dictionary:
			found[int(entry.id)] = {"id": int(entry.id), "look": look_of.call(entry.look) if entry.get("look") is Dictionary else {}, "obs": Parse.observable(entry.observable), "garb": Garb.read(entry.get("garb"))}
	var s: Dictionary = raw.shown
	var out := {"people": found, "mask": Garb.read(raw.get("mask")), "paper": String(s.paper) if s.get("paper") is String else "", "stories": _pictures(s, "stories"), "wanted": _pictures(s, "wanted"),
		"walls": [], "portraits": _list(s, "portraits").map(func(id: Variant) -> int: return int(id)), "keys": [], "hours": _list(s, "keyHours").map(func(h: Variant) -> int: return int(h))}
	for wall: Variant in _list(s, "walls"):
		out.walls.append({"at": Vector2i(int(wall.x), int(wall.y)), "turn": Vector2i(int(wall.turnX), int(wall.turnY))})
	for key: Variant in _list(s, "keys"):
		out.keys.append({"id": String(key.id), "name": String(key.name), "thing": String(key.thing), "form": String(key.get("form", "") if key.get("form") is String else ""), "at": Vector2i(int(key.x), int(key.y)), "to": String(key.to)})
	return out


static func _list(raw: Dictionary, key: String) -> Array:
	return raw[key] if raw.get(key) is Array else []


static func _pictures(raw: Dictionary, key: String) -> Array:
	return _list(raw, key).map(func(p: Dictionary) -> Dictionary:
		return {"title": String(p.get("title", "")), "text": String(p.get("text", "")), "who": int(p.who) if p.get("who") != null else -1, "masked": p.get("masked") == true, "days": int(p.get("daysAgo", 0))})


## Troca o que se mostra; as molduras já penduradas passam a ter gente.
static func learn(next: Dictionary) -> void:
	shown = next
	people = next.get("people", {})
	for slot: int in _frames:
		_fill(slot)
	if studio != null and is_instance_valid(studio) and not studio.busy():
		studio.keep(_used())


static func forget() -> void:
	shown = {}
	people = {}
	_frames = {}
	if studio != null and is_instance_valid(studio):
		studio.queue_free()
	studio = null


static func _used() -> Array:
	var keys: Array = [_key(-1, true)]
	for id: int in people:
		keys.append(_key(id, true))
		keys.append(_key(id, false))
	return keys


static func _key(id: int, sought: bool) -> String:
	return "%s%s" % [MASKED if id < 0 else str(id), "!" if sought else ""]


## O material de uma foto: `flat` para a tela, sólido para o mundo. `picture` = {who, masked}; sem ninguém, a vista.
static func material(picture: Dictionary, sought := false, flat := false) -> ShaderMaterial:
	var made := ShaderMaterial.new()
	made.shader = PRINT if flat else SOLID
	aim(made, picture, sought)
	return made


static func aim(made: ShaderMaterial, picture: Dictionary, sought := false) -> void:
	var who := int(picture.get("who", -1))
	var masked := bool(picture.get("masked", false))
	made.set_shader_parameter("phase", float(posmod(who * 7 + 3, 23)))
	made.set_shader_parameter("storm", 1.0 if masked else 0.0)
	made.set_shader_parameter("ready", 0.0)
	var person: Dictionary = {"id": 4, "look": {}, "obs": {"stage": "Adult", "age": 45, "sex": "Male", "height_cm": 182}, "garb": shown.get("mask", {}), "masked": true} if masked else people.get(who, {})
	if person.is_empty() or studio == null or not is_instance_valid(studio):
		return
	studio.film(_key(-1 if masked else who, sought), person, sought, func(texture: Texture2D) -> void:
		made.set_shader_parameter("sheet", texture)
		made.set_shader_parameter("ready", 1.0))


## A foto de uma moldura na parede: a mesma para todas as de número igual.
static func frame(number: int) -> ShaderMaterial:
	var slot := posmod(number, FRAMES)
	if not _frames.has(slot):
		_frames[slot] = ShaderMaterial.new()
		_frames[slot].shader = SOLID
		_fill(slot)
	return _frames[slot]


static func _fill(slot: int) -> void:
	var portraits: Array = shown.get("portraits", [])
	var who: int = portraits[slot % portraits.size()] if not portraits.is_empty() else -1
	if _frames[slot].has_meta("who") and _frames[slot].get_meta("who") == who and who >= 0:
		return
	_frames[slot].set_meta("who", who)
	_frames[slot].set_shader_parameter("sepia", 0.25)
	aim(_frames[slot], {"who": who})
