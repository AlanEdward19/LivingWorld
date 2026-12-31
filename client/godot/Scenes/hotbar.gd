extends Node
## #1452: a barra de atalhos de quem conduz um corpo: 9 espaços com poder, forma ou coisa que se leva, e um deles na mão. Os números, a roda do
## mouse e o direcional escolhem; o clique usa o que está escolhido (`shortcuts.gd`). Guardada com o personagem, no mundo salvo; quem diz o que
## ele tem é o motor. Poder de movimento (voo, corrida) tem a tecla dele e não entra sozinho. Quem desenha é `hotbar_view.gd`.

signal changed() ## os espaços, o escolhido ou o que cada um mostra

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const PackView := preload("res://Scenes/pack_view.gd")
const PowerHud := preload("res://Scenes/power/power_hud.gd")
const POWER := "power:"
const FORM := "form:"
const ITEM := "item:"
const WAIT_READS := 3 ## leituras da ficha até valer que o corpo não tem poder nenhum (a lista deles chega depois da ficha)

var hud ## player_hud.gd
var slots: Array[String] = [] ## "" = vazio
var chosen := -1 ## o espaço escolhido; -1 = mãos livres
var loose := "" ## o que está na mão sem estar na barra (escolhido na roda dos poderes)
var ready_for := -1 ## o personagem de quem é esta barra; -1 = ainda lendo
var pack: Array = [] ## as linhas da mochila (`PackView.contents`)
var _of := -1
var _arranged := false ## a barra é a guardada (ou já foi montada): só entra coisa nova em espaço vazio
var _known := {} ## o que ele já tinha: uma coisa tirada da barra não volta sozinha
var _seeded := {} ## "power" / "item": já se sabe o que ele tem disso
var _reads := 0
var _hand := "" ## o que o motor já pôs na mão por esta barra
var _handing := false
var _saving := false
var _save_again := false


static func attach(app) -> void:
	var bar = new()
	bar.name = "Hotbar"
	bar.hud = app.player_hud
	app.player_hud.hotbar = bar
	app.player_hud.add_child(bar)
	app.player_frame.set_hotbar(bar)


func _init() -> void:
	clear()


func clear() -> void:
	slots.assign(range(PlayPrefs.SLOTS).map(func(_i: int) -> String: return ""))
	chosen = -1
	loose = ""
	ready_for = -1
	pack = []
	_arranged = false
	_known = {}
	_seeded = {}
	_reads = 0
	_hand = ""
	_save_again = false # o que faltava gravar era do personagem de antes


## --- o que o motor diz ----------------------------------------------------------------------------------------------------------------------------

## A ficha do corpo chegou: a primeira de um personagem lê a barra dele.
func body_read(body: Dictionary) -> void:
	if hud.npc_id != _of:
		_of = hud.npc_id
		clear()
		var mine := _of
		var response: Dictionary = await hud.api.player_hotbar(hud.player_id)
		if mine != _of:
			return
		if not response.ok:
			_of = -1 # sem resposta não se sabe se há barra guardada: montar outra apagaria a dele. A próxima ficha tenta de novo
			return
		var kept: Variant = response.body.get("slots") if response.body is Dictionary else null
		if kept is Array:
			for i in mini(kept.size(), slots.size()):
				slots[i] = String(kept[i]) if kept[i] is String else ""
				if slots[i] != "":
					_known[slots[i]] = true
			_arranged = true
		ready_for = _of
	if ready_for != hud.npc_id:
		return
	pack = PackView.contents(body.get("pack"))
	if pack.is_empty() and not body.get("pack") is Dictionary and body.get("carrying") is Dictionary:
		pack = PackView.contents({"contents": [(body.carrying as Dictionary).merged({"inHands": true})]})
	_reads += 1
	_seeded["item"] = _seeded.get("item", false) or _arranged and _note(carried())
	sync()


## A lista de poderes foi lida.
func powers_read() -> void:
	if ready_for == hud.npc_id:
		sync()


func _view():
	var play = hud.power_play
	return play.view if play != null and is_instance_valid(play) and play.view != null and play.list_of == hud.npc_id and not (play.view.body as Dictionary).is_empty() else null


## Os poderes que cabem na barra por conta própria: os que não têm tecla de movimento. As formas vêm depois das coisas.
func powers() -> Array[String]:
	var out: Array[String] = []
	var view = _view()
	for power in view.powers if view != null else []:
		if not power.moves:
			out.append(POWER + power.id)
	return out


func forms() -> Array[String]:
	var out: Array[String] = []
	var view = _view()
	for form in view.forms if view != null else []:
		if form.id != "" and form.known:
			out.append(FORM + form.id)
	return out


func carried() -> Array[String]:
	var out: Array[String] = []
	for item in pack:
		var slot := ITEM + str(int(item.get("resourceId", 0)))
		if not out.has(slot):
			out.append(slot)
	return out


func _note(list: Array[String]) -> bool:
	for slot in list:
		_known[slot] = true
	return true


## O que ele ganhou entra no primeiro espaço vazio. A primeira barra se monta sozinha: os poderes, o que leva e as formas, nesta ordem.
func sync() -> void:
	var view = _view()
	if not _arranged:
		if view == null and _reads < WAIT_READS:
			return
		var i := 0
		for slot in powers() + carried() + forms():
			if i < slots.size():
				slots[i] = slot
				i += 1
		_note(powers() + forms() + carried())
		_seeded = {"item": true, "power": view != null}
		_arranged = true
		save()
	else:
		var fresh: Array[String] = []
		if view != null:
			if _seeded.get("power", false):
				fresh.append_array(powers())
			elif _reads >= WAIT_READS:
				fresh.append_array(powers()) # não tinha poder nenhum e ganhou agora
			else:
				_note(powers() + forms())
			_seeded["power"] = true
		if _seeded.get("item", false):
			fresh.append_array(carried())
		var grew := false
		for slot in fresh:
			if _known.has(slot):
				continue
			_known[slot] = true
			var free := slots.find("")
			if free >= 0 and not slots.has(slot):
				slots[free] = slot
				grew = true
		if grew:
			save()
	if _hand != "" and int(entry_of(_hand).get("count", 0)) == 0:
		_hand = "" # acabou o que se levava
	changed.emit()


## --- o que cada espaço mostra ---------------------------------------------------------------------------------------------------------------------

func current() -> String:
	return loose if loose != "" else (slots[chosen] if chosen >= 0 else "")


func entry(i: int) -> Dictionary:
	return entry_of(slots[i])


## O tipo da coisa, que escolhe o desenho: o papel que ela tem nas regras do mundo (`kind`); sem papel, o que escorre é gota e o resto, embrulho.
static func thing_of(line: Dictionary) -> String:
	if line.get("kind") is String:
		return line.kind
	return "drink" if bool(line.get("liquid", false)) else ""


## {slot, title, dim, why, count, kind, colors, ready_ms, total_ms}: `dim` = ele não tem (ou não pode) isso agora.
func entry_of(slot: String) -> Dictionary:
	if slot == "":
		return {}
	if slot.begins_with(ITEM):
		var resource := slot.trim_prefix(ITEM).to_int()
		var lines := pack.filter(func(item: Dictionary) -> bool: return int(item.get("resourceId", -1)) == resource)
		var count := 0
		for line in lines:
			count += int(line.get("quantity", 0))
		var title := String(hud.resource_name_of.call(resource))
		if not lines.is_empty() and lines[0].get("name") is String and lines[0].name != "":
			title = lines[0].name
		return {"slot": slot, "title": title.left(1).to_upper() + title.substr(1), "dim": count == 0, "why": "Acabou" if count == 0 else "", "count": count,
			"kind": "item", "thing": thing_of(lines[0] if not lines.is_empty() else {}), "colors": [Color("e0a43a")],
			"ready_ms": 0.0, "total_ms": 0.0}
	var id := slot.substr(slot.find(":") + 1)
	var view = _view()
	var found: Dictionary = {}
	if view != null:
		found = view.find(id) if slot.begins_with(POWER) else view.find_form(id)
	if found.is_empty():
		return {"slot": slot, "title": PowerHud.label_of({"id": id}), "dim": true, "why": "Não está com você agora", "count": -1, "kind": "", "colors": [PowerHud.REST], "ready_ms": 0.0, "total_ms": 0.0}
	return {"slot": slot, "title": found.name, "dim": not found.usable, "why": found.why, "count": -1, "kind": found.get("kind", "form"), "colors": found.get("colors", [found.get("color", PowerHud.REST)]),
		"ready_ms": found.ready_ms, "total_ms": float(found.get("total_ms", 0.0)), "active": bool(found.get("active", false))}


const SIGHT_S := 0.2 ## de quanto em quanto a mira mede a distância
var said := "" ## a recusa ou o aviso, por pouco tempo, no lugar do nome do que está na mão
var _said_until := 0
var _sight_clock := 0.0


func say(text: String) -> void:
	said = text
	_said_until = Time.get_ticks_msec() + 3000
	changed.emit()


## O poder de alcance que está na mão agora; {} = nenhum.
func shooting() -> Dictionary:
	var view = _view()
	if view == null or not current().begins_with(POWER) or not hud.is_active or hud.body_keys_off():
		return {}
	var power: Dictionary = view.find(current().trim_prefix(POWER))
	return power if not power.is_empty() and power.range_m > 0.0 and not power.aim in ["", "?"] else {}


func _process(delta: float) -> void:
	if said != "" and Time.get_ticks_msec() >= _said_until:
		said = ""
		changed.emit()
	_sight_clock += delta
	if _sight_clock < SIGHT_S:
		return
	_sight_clock = 0.0
	var view = _view()
	if view == null:
		return
	var power := shooting()
	view.sight = {} if power.is_empty() else {"color": power.colors[0], "range_m": power.range_m, "m": snappedf(hud.power_play.sight.call(power), 1.0)}


## --- escolher -------------------------------------------------------------------------------------------------------------------------------------

## O número do espaço: escolhe; de novo, solta (mãos livres).
func choose(i: int) -> void:
	if i < 0 or i >= slots.size():
		return
	_drop_grip()
	chosen = -1 if i == chosen and loose == "" else i
	loose = ""
	_take()


## A roda do mouse e o direcional: o espaço ao lado, dando a volta.
func step(way: int) -> void:
	_drop_grip()
	chosen = posmod((chosen if chosen >= 0 else (-1 if way > 0 else 0)) + way, slots.size())
	loose = ""
	_take()


## Escolhido na roda dos poderes: se está na barra, é aquele espaço; senão fica na mão até outra escolha.
func take(slot: String) -> void:
	_drop_grip()
	var at := slots.find(slot)
	loose = slot if at < 0 else ""
	chosen = at
	_take()


func _take() -> void:
	var slot := current()
	var view = _view()
	if slot.begins_with(POWER) and view != null:
		view.select(slot.trim_prefix(POWER))
	changed.emit()
	_fill_hand()


## Escolher outra coisa desiste do que o clique segurava: só soltar o botão dispara o que se carrega.
func _drop_grip() -> void:
	if hud.power_play != null and is_instance_valid(hud.power_play):
		hud.power_play.cancel()


## A coisa escolhida vai para a mão do corpo; escolhido outro espaço, volta para a mochila. Só o último pedido vale: girar a roda depressa não enfileira.
func _fill_hand() -> void:
	if _handing:
		return
	_handing = true
	while is_inside_tree() and hud.is_active:
		var want := current() if current().begins_with(ITEM) and not entry_of(current()).dim else ""
		if want == _hand:
			break
		var response: Dictionary
		if want != "":
			response = await hud.api.player_hand(hud.player_id, "hold", want.trim_prefix(ITEM).to_int())
		else:
			response = await hud.api.player_hand(hud.player_id, "stow")
		if not response.ok:
			say(_why(response))
			break
		_hand = want
		hud.reread_body()
	_handing = false


static func _why(response: Dictionary) -> String:
	var why: Variant = response.body.get("error") if response.body is Dictionary else null
	return PowerHud.reason(why) if why is String else "O motor não respondeu (erro %d)." % int(response.get("status", 0))


## --- usar -----------------------------------------------------------------------------------------------------------------------------------------

## O clique desceu com algo escolhido. Verdadeiro = era da barra. Toda recusa é dita.
func press() -> bool:
	var slot := current()
	if slot == "":
		return false
	var shown := entry_of(slot)
	if slot.begins_with(ITEM):
		_use_item(shown)
		return true
	var play = hud.power_play
	if play == null or not is_instance_valid(play) or _view() == null:
		say("%s: %s." % [shown.title, String(shown.why).to_lower()])
	elif slot.begins_with(POWER):
		play.press(slot.trim_prefix(POWER))
	else:
		play.press_form(slot.trim_prefix(FORM))
	return true


## O botão do clique subiu.
func let_go() -> void:
	if hud.power_play != null and is_instance_valid(hud.power_play):
		hud.power_play.let_go()


func _use_item(shown: Dictionary) -> void:
	if shown.dim:
		say("%s: acabou." % shown.title)
		return
	if hud.use_in_hand(true):
		return # o motor já diz para o que ela serve aqui
	while _handing and is_inside_tree():
		await get_tree().process_frame
	var response: Dictionary = await hud.api.player_hand(hud.player_id, "use")
	if not response.ok:
		say(_why(response))
		return
	hud.reread_body()


## --- arrumar --------------------------------------------------------------------------------------------------------------------------------------

func put(i: int, slot: String) -> void:
	if i < 0 or i >= slots.size() or slots[i] == slot:
		return
	slots[i] = slot
	_known[slot] = true
	_arranged = true
	_after_edit()


func remove(i: int) -> void:
	put(i, "")


func swap(a: int, b: int) -> void:
	if a == b:
		return
	var kept := slots[a]
	slots[a] = slots[b]
	slots[b] = kept
	_after_edit()


func _after_edit() -> void:
	_known.erase("")
	changed.emit()
	_fill_hand()
	save()


## Grava no mundo. Um pedido por vez; o último estado é o que fica.
func save() -> void:
	_save_again = true
	if _saving:
		return
	_saving = true
	while _save_again and is_inside_tree() and ready_for == hud.npc_id:
		_save_again = false
		var list: Array = slots.map(func(slot: String) -> Variant: return slot if slot != "" else null)
		var response: Dictionary = await hud.api.player_set_hotbar(hud.player_id, list)
		if not response.ok and hud.is_active:
			hud.warning.emit("A barra não foi guardada: %s" % _why(response))
	_saving = false
	_save_again = false


## A tecla é de um espaço? -1 = não.
static func slot_of(event: InputEvent) -> int:
	for i in PlayPrefs.SLOTS:
		if PlayPrefs.is_key(event, "slot_%d" % (i + 1)):
			return i
	return -1
