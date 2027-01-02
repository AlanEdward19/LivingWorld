extends Control
## #692: o painel dos poderes do corpo do jogador: o medidor de energia com a forma atual, o fôlego de quem corre, os poderes com a recarga e a
## roda única de poderes e formas (#1361). Só desenha o que o motor disse (`GET /players/{id}/powers`, ADR-0073) com as cores do bloco `Presentation`; não decide nada.
## Só nasce quando o corpo conduzido porta poder. Redesenha quando algo muda ou uma recarga corre; parado não custa quadro.

signal form_chosen(id: String) ## "" = o corpo de sempre
signal said(text: String) ## a recusa ou o aviso, com a barra de atalhos na tela
signal form_picked(id: String) ## a forma, a mesma coisa: o clique veste e tira
signal power_picked(id: String) ## #1452: escolhido na roda: vai para a mão, sem disparar

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const Icons := preload("res://Scenes/power/power_icons.gd")

const SLOT := 48.0
const GAP := 6.0
const PER_ROW := 4
const PAGE := 8 ## poderes à vista e lugares da roda (teclas 1–8); o 9 passa a página
const BAR := 20.0 ## a linha do fôlego
const AIR := Color("8fe0c0")
const SHORT := 0.2 ## dali para baixo a corrida falha (o motor, `PowerBreath.Winded`)
const RING := 44.0 ## raio do medidor
const NARROW := 180.0 ## o painel nunca é mais estreito: a recusa do motor precisa caber
const WIDEST := 300.0 ## nem o rodapé o alarga além disto
const PAD := 10.0
const BACK := Color(0.05, 0.06, 0.09, 0.78)
const INK := Color("eef2f7")
const DIM := Color(1, 1, 1, 0.62)
const WARN := Color("ffb46b")
const REST := Color("8fb7d9") ## a cor de quem não tem forma nem dado
const WHEEL_R := 176.0
const WHEEL_HOLE := 74.0
const WHEEL_AIM := 26.0 ## px de mouse até a roda escolher um setor
const CONFIRM_MS := 6000 ## #1158: por quanto tempo o aviso do preço vale como lido; cada uso renova
const CAN_RATE := 6.0 ## 1/s: o ponteiro do medidor chega ao valor do motor

var catalog = null ## `presentation.gd`; nulo = só os textos do motor
var body: Dictionary = {} ## a última lista do motor
var powers: Array = [] ## {id, name, kind, colors, ready_ms, total_ms, usable, why}
var forms: Array = [] ## a primeira é o corpo de sempre
var entries: Array = [] ## #1361: o que a roda mostra: {power: poder} ou {form: forma}; o corpo de sempre só entra com uma forma vestida
var wheel_page := 0
var slowing: Variant = null ## #1369: a câmera lenta está ligada? nulo = o corpo não tem esse poder
var charges := false ## o corpo sabe concentrar energia (o motor diz)
var breath := -1.0 ## o fôlego (0..1); -1 = nenhum poder dele gasta fôlego
var gauged := false: ## correndo por poder, o fôlego está no medidor do centro (`speed_gauge.gd`): aqui ele sai
	set(value):
		if value != gauged:
			gauged = value
			queue_redraw()
var sprints := false ## algum poder dá uma corrida: o rodapé ensina os dois toques
var energy := 0.0
var energy_max := 0.0
var charging := false
var form_id := ""
var form_left_ms := -1.0
var weak := "" ## o que enfraquece o corpo agora, como ele o sente (#1155)
var sun := "" ## por que o sol rende assim agora (#1156); "" = o poder não vive dele
var hurt := "" ## o que os poderes já deixaram no corpo e o que portá-los tira por dia (#1158)
var warning := "" ## o preço e o risco do uso que espera a confirmação, no alto do painel
var _warning_left := 0.0
const FORM_KEY := "forma:"
var _armed := {} ## id do poder ou "forma:<id>" -> {until: ms da máquina, death: %}: o preço já foi mostrado
var selected := 0
var page := 0
var barred := false: ## #1452: a barra de atalhos mostra os poderes e a recarga: aqui ficam só a energia, o fôlego e os avisos
	set(value):
		if value != barred:
			barred = value
			queue_redraw()
var flying := false: ## o corpo está em voo: o rodapé diz como subir e descer
	set(value):
		if value != flying:
			flying = value
			queue_redraw()
var rate := 1.0 ## segundos de mundo por segundo
signal wheel_shown(open: bool) ## #1361: a roda abriu ou fechou: a mira e os nomes do mundo saem de baixo dela
var wheel_open := false:
	set(on):
		if on != wheel_open:
			wheel_open = on
			wheel_shown.emit(on)
var wheel_pick := -1
var hint := "" ## recusa do motor, por pouco tempo
var _hint_left := 0.0
var _shown_energy := -1.0
var _clock := 0.0
var _aim := Vector2.ZERO
var _totals := {} ## id do poder -> a recarga inteira, para a fração do véu
var _flash := {} ## id do poder -> 0..1: acabou de sair


func _init() -> void:
	name = "PowerHud"
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	set_process(false)


## A lista do motor. Vazia (sem poder, forma nem energia) = nada na tela.
func set_view(view: Dictionary) -> void:
	body = view
	powers = []
	for raw in view.get("powers", []):
		if String(raw.get("mode", "")).to_lower() in ["passive", "triggered"]:
			continue # age sozinho: não tem o que apertar
		var fx: Dictionary = _effect(raw)
		var wait := float(raw.get("readyInMs", 0))
		if wait > 0.0:
			_totals[String(raw.id)] = maxf(wait, _totals.get(String(raw.id), 0.0)) # a recarga inteira é o maior resto já visto
		else:
			_totals.erase(String(raw.id))
		powers.append({"id": String(raw.id), "name": label_of(raw), "kind": Icons.kind_of(raw.get("effects"), String(fx.get("kind", ""))), "colors": fx.get("colors", [REST, REST, Color.WHITE]),
			"ready_ms": wait, "total_ms": float(_totals.get(String(raw.id), 0.0)), "usable": bool(raw.get("usable", true)),
			"why": reason(raw.get("refusal")), "aim": (raw.aim if raw.get("aim") is String else "") if raw.has("needsTarget") else "?",
			"range_m": float(raw.get("rangeM", 0.0)), "needs_target": bool(raw.get("needsTarget", true)), "aims_pitch": bool(raw.get("aimsPitch", false)), "max_height_m": ceiling(raw.get("effects")), "price": price_of(raw.get("price")),
			"manner": String(raw.get("manner", "tap")), "windup_ms": float(raw.get("windupMs", 0)), "moves": leads(raw, "movement.sprint") or ceiling(raw.get("effects")) > 0.0,
			"jump": leads(raw, "multiverse.jump"), "cross": leads(raw, "multiverse.cross")}) # o que o motor aceita como alvo, para a mira não pedir o que ele recusa
	forms = []
	var listed: Array = view.get("forms", [])
	if not listed.is_empty():
		forms.append({"id": "", "name": "Corpo de sempre", "color": REST, "known": true, "active": view.get("formId") == null, "usable": view.get("formId") != null,
			"ready_ms": 0.0, "why": "", "note": "", "price": {}})
	for raw in listed:
		var look: Dictionary = catalog.forms.get(String(raw.id), {}) if catalog != null else {}
		forms.append({"id": String(raw.id), "name": label_of(raw, String(look.get("name", ""))), "color": form_color(look), "known": bool(raw.get("known", true)),
			"active": bool(raw.get("active", false)), "usable": bool(raw.get("usable", true)), "ready_ms": float(raw.get("readyInMs", 0)), "why": reason(raw.get("refusal")),
			"note": _form_note(raw), "price": price_of(raw.get("price"))})
	entries = []
	for power in powers:
		entries.append({"power": power})
	for form in forms:
		if form.id != "" or not form.active:
			entries.append({"form": form})
	slowing = view.get("focus")
	charges = bool(view.get("charges", float(view.get("energyMax", 0.0)) > 0.0)) # motor antigo: toda reserva se carregava
	sprints = view.get("powers", []).any(func(raw: Dictionary) -> bool: return leads(raw, "movement.sprint"))
	if view.get("breath") != null:
		set_breath(float(view.breath))
	elif view.has("charges"):
		set_breath(-1.0)
	weak = weakness(view.get("weakened"))
	sun = sunlight(view.get("sun"))
	hurt = toll_of(view)
	energy_max = float(view.get("energyMax", 0.0))
	form_left_ms = float(view.formEndsInMs) if view.get("formEndsInMs") != null else -1.0
	selected = clampi(selected, 0, maxi(powers.size() - 1, 0))
	page = clampi(page, 0, pages() - 1)
	set_live(float(view.get("energy", 0.0)), energy_max, bool(view.get("charging", false)), String(view.formId) if view.get("formId") != null else "")


## O que muda a toda hora chega pela projeção visível (`NpcVisual.power`).
func set_live(now: float, most: float, is_charging: bool, form: String) -> void:
	energy = now
	energy_max = most
	charging = is_charging
	form_id = form
	if _shown_energy < 0.0:
		_shown_energy = now
	_show()
	_wake()


func _show() -> void:
	visible = not powers.is_empty() or forms.size() > 1 or energy_max > 0.0 or breath >= 0.0


## #1361: o fôlego, da pose do motor.
func set_breath(share: float) -> void:
	if absf(share - breath) < 0.004 and (share >= 1.0) == (breath >= 1.0):
		return
	breath = share
	_show()
	queue_redraw()


func say(text: String) -> void:
	hint = text
	if barred:
		said.emit(text) # #1452: quem diz é a barra, no meio da tela, onde o jogador olha
	else:
		_hint_left = 2.6
	_wake()


## #1158: o risco de morrer (%) que o jogador leu deste item, para o motor recusar se já subiu; -1 = não cobra do corpo.
func risk_read(key: String, item: Dictionary) -> float:
	var price: Dictionary = item.get("price", {})
	return -1.0 if price.is_empty() else float(_armed.get(key, price).death)


## #1158: o uso perigoso mostra o preço e o risco e só sai no segundo pedido. Verdadeiro = pode sair. Se o risco de morrer sobe, avisa de novo.
func confirm(key: String, item: Dictionary) -> bool:
	var price: Dictionary = item.get("price", {})
	if not price.get("dangerous", false):
		_armed.erase(key)
		return true
	var now := Time.get_ticks_msec()
	var seen: Dictionary = _armed.get(key, {})
	warning = ""
	if not seen.is_empty() and now <= seen.until and price.death <= seen.death:
		seen.until = now + CONFIRM_MS
		return true
	_armed[key] = {"until": now + CONFIRM_MS, "death": price.death}
	warning = "%s: %s. De novo para confirmar." % [item.name, price.text]
	_warning_left = CONFIRM_MS / 1000.0
	if barred:
		said.emit("%s tem preço: leia o aviso ao lado e clique de novo." % item.name)
	_wake()
	return false


func note_used(id: String, cooldown_ms: float) -> void:
	_flash[id] = 1.0
	for power in powers:
		if power.id == id and cooldown_ms > 0.0:
			power.ready_ms = cooldown_ms
			power.total_ms = cooldown_ms
	_wake()


func pages() -> int:
	return maxi(1, ceili(float(powers.size()) / PAGE))


func find(id: String) -> Dictionary:
	for power in powers:
		if power.id == id:
			return power
	return {}


func find_form(id: String) -> Dictionary:
	for form in forms:
		if form.id == id:
			return form
	return {}


## O poder do atalho `n` (1..8) na página à vista, ou "".
func power_at(n: int) -> String:
	var i := page * PAGE + n - 1
	return powers[i].id if n >= 1 and n <= PAGE and i < powers.size() else ""


func select(id: String) -> void:
	for i in powers.size():
		if powers[i].id == id:
			selected = i
			page = i / PAGE
	_wake()


## --- a roda: um toque na tecla abre; empurra o mouse para o setor e clica (ou 1–8); o mouse preso serve igual ---------------------

func open_wheel() -> void:
	if entries.is_empty():
		return
	wheel_open = true
	wheel_pick = -1
	wheel_page = clampi(wheel_page, 0, wheel_pages() - 1)
	_aim = Vector2.ZERO
	_wake()


func wheel_pages() -> int:
	return maxi(1, ceili(float(entries.size()) / PAGE))


func wheel_entries() -> Array:
	return entries.slice(wheel_page * PAGE, (wheel_page + 1) * PAGE)


func turn_page(way: int) -> void:
	wheel_page = posmod(wheel_page + way, wheel_pages())
	wheel_pick = -1
	_aim = Vector2.ZERO
	queue_redraw()


func aim_wheel(relative: Vector2) -> void:
	_aim = (_aim + relative).limit_length(WHEEL_AIM * 3.0)
	wheel_pick = sector_at(_aim, wheel_entries().size()) if _aim.length() >= WHEEL_AIM else -1
	queue_redraw()


func close_wheel(take: bool) -> void:
	if not wheel_open:
		return
	wheel_open = false
	queue_redraw()
	if take and wheel_pick >= 0:
		pick_entry(wheel_pick)


## #1361: o lugar `i` da página: o poder vai para a mão (o clique o usa); a forma também (sem a barra, é vestida já).
func pick_entry(i: int) -> void:
	wheel_open = false
	queue_redraw()
	var shown := wheel_entries()
	if i < 0 or i >= shown.size():
		return
	if shown[i].has("form"):
		if barred and shown[i].form.id != "" and shown[i].form.known:
			form_picked.emit(shown[i].form.id)
			return
		pick_form(forms.find(shown[i].form))
		return
	select(shown[i].power.id)
	power_picked.emit(shown[i].power.id) # #1452: vai para a mão; quem o usa é o clique


func pick_form(i: int) -> void:
	wheel_open = false
	queue_redraw()
	if i < 0 or i >= forms.size() or forms[i].active:
		return
	if not forms[i].usable:
		say(forms[i].why if forms[i].why != "" else "Esta forma não está pronta.")
		return
	if confirm(FORM_KEY + forms[i].id, forms[i]):
		form_chosen.emit(forms[i].id)


## O setor (0 em cima, no sentido do relógio) para onde o vetor aponta.
static func sector_at(aim: Vector2, count: int) -> int:
	return posmod(roundi((aim.angle() + PI / 2.0) / TAU * count), count) if count > 0 else -1


## --- textos -------------------------------------------------------------------------------------------------------------------

## #1167: o poder leva a outro tempo ou a outra linha?
static func leads(raw: Dictionary, way: String) -> bool:
	return raw.get("effects") is Array and raw.effects.any(func(token) -> bool: return String(token).get_slice(":", 0) == way)


## Até onde o poder sobe (m): o que ele declara em `movement.ascend:<m>:<m/s>`; 0 = não voa em altura.
static func ceiling(effects: Variant) -> float:
	var top := 0.0
	for token in effects if effects is Array else []:
		if String(token).begins_with("movement.ascend:"):
			top = maxf(top, String(token).get_slice(":", 1).to_float())
	return top


## O que o enfraquece mais agora: "Fraco 60%", com o tipo quando ele já descobriu o que é; "" = nada.
static func weakness(raw: Variant) -> String:
	var most := {}
	for item in raw if raw is Array else []:
		if most.is_empty() or float(item.get("strength", 0.0)) > float(most.get("strength", 0.0)):
			most = item
	if most.is_empty():
		return ""
	var what := ""
	if most.get("type") is String: # #1435: o nome que o catálogo dá ao tipo; sem nome, o id por extenso
		what = " (%s)" % (most.name if most.get("name") is String else label_of({"id": most.type}).to_lower())
	return "Fraco %d%%%s" % [roundi(float(most.get("strength", 0.0))), what]


const SKY := {"indoors": "dentro de casa", "night": "noite", "low": "sol baixo", "eclipse": "eclipse", "rain": "chuva", "snow": "neve", "storm": "tempestade"}


## Quanto o sol rende e por quê: "Sol 40% (sol baixo, chuva)", "Sol −50% (estrela vermelha)"; "" = nada a dizer.
static func sunlight(raw: Variant) -> String:
	if not raw is Dictionary:
		return ""
	var why: Array[String] = []
	for code in raw.get("why", []):
		why.append("estrela %s" % String(code).trim_prefix("star:") if String(code).begins_with("star:") else String(SKY.get(code, code)))
	var out := "Sol %s%%" % str(roundi(float(raw.get("percent", 0.0)))).replace("-", "−")
	if not why.is_empty():
		out += " (%s)" % ", ".join(why)
	return out if raw.get("stored") == null else "%s · guardado %d" % [out, roundi(float(raw.stored))]


## #1158: o preço de um uso agora, do motor: {dangerous, death, text}; vazio = o poder não cobra do corpo.
static func price_of(raw: Variant) -> Dictionary:
	if not raw is Dictionary:
		return {}
	var out: Array[String] = []
	var death := float(raw.get("deathPercent", 0.0))
	if death > 0.0:
		out.append("%s de chance de morrer" % percent(death))
	if int(raw.get("health", 0)) > 0:
		out.append("tira %d de saúde" % int(raw.health))
	for item in raw.get("harms", []):
		var parts := String(item.get("harm", "")).split(":")
		var amount := parts[1].to_int() if parts.size() > 1 else 0
		var what: String = {"wound": "ferir (%d)", "health": "perder %d de saúde máxima", "sight": "perder %d%% da visão", "hearing": "perder %d%% da audição",
			"age": "envelhecer %d anos"}.get(parts[0], "")
		if what != "":
			out.append("%s de %s" % [percent(float(item.get("percent", 0.0))), what % amount])
	if float(raw.get("strain", 0.0)) > 0.0:
		out.append("cansaço %d" % roundi(float(raw.strain)))
	return {"dangerous": bool(raw.get("dangerous", false)), "death": death, "text": ", ".join(out)}


static func percent(value: float) -> String:
	return ("%.1f%%" % value).replace(".", ",") if value < 10.0 and absf(value - roundf(value)) > 0.04 else "%d%%" % roundi(value)


## #1158: o que já ficou no corpo ("Saúde máxima −12, visão −30%") e o que só portar os poderes tira por dia.
static func toll_of(view: Dictionary) -> String:
	var out: Array[String] = []
	for kind in [["health", "saúde máxima −%s", ""], ["sight", "visão −%s", "%"], ["hearing", "audição −%s", "%"]]:
		var lost := 0.0
		var raws: Variant = view.get("harms")
		for item in raws if raws is Array else []:
			if item.get("kind") == kind[0]:
				lost += float(item.get("lost", 0.0))
		if lost > 0.0:
			out.append(kind[1] % (("%d" % maxi(1, roundi(lost))) + kind[2]))
	for limb in [["arm", "sem um braço", "sem os dois braços"], ["leg", "sem uma perna", "sem as duas pernas"]]: # #1369: cada um vale 50
		var gone := 0.0
		var found: Variant = view.get("harms")
		for item in found if found is Array else []:
			if item.get("kind") == limb[0]:
				gone += float(item.get("lost", 0.0))
		if gone > 0.0:
			out.append(limb[2] if gone > 75.0 else limb[1])
	var wear := 0.0
	for raw in view.get("powers", []):
		if raw.get("price") is Dictionary:
			wear += float(raw.price.get("wearPerDay", 0.0))
	if wear > 0.0:
		out.append("o poder tira %s de saúde máxima por dia" % ("%.1f" % wear).replace(".", ",").trim_suffix(",0"))
	var text := ", ".join(out)
	return text.left(1).to_upper() + text.substr(1)


## O nome que o motor diz (`name`, campo opcional), o do bloco `Presentation` (`known`) ou, na falta dos dois, o id escrito como gente
## ("feixe-aurora" -> "Feixe aurora").
static func label_of(raw: Dictionary, known: String = "") -> String:
	if raw.get("name") is String and raw.name != "":
		return raw.name
	if known != "":
		return known
	var text := String(raw.get("id", "")).replace("-", " ").replace("_", " ").replace(".", " ").strip_edges()
	return text.left(1).to_upper() + text.substr(1)


## A recusa do motor sem o prefixo de protocolo ("conflict: powerId: o poder ainda se recupera…" -> "O poder ainda se recupera…").
static func reason(raw: Variant) -> String:
	if not raw is String:
		return ""
	var text: String = raw
	while true:
		var cut := text.find(": ")
		if cut < 0 or text.left(cut).contains(" "):
			break
		text = text.substr(cut + 2)
	return text.left(1).to_upper() + text.substr(1)


static func seconds(ms: float) -> String:
	if ms >= 3600000.0:
		return "%d h" % ceili(ms / 3600000.0)
	if ms >= 60000.0:
		return "%d:%02d" % [int(ms / 60000.0), int(ms / 1000.0) % 60]
	return ("%.1f" % (ms / 1000.0)).replace(".", ",") if ms < 3000.0 else "%d" % ceili(ms / 1000.0)


static func form_color(look: Dictionary) -> Color:
	if look.is_empty():
		return REST
	for candidate in [look.glow.color, look.hair.color, look.outfit.color, look.eyes, look.tint]:
		if candidate is Color:
			return candidate
	return REST


func _form_note(raw: Dictionary) -> String:
	var out: Array[String] = []
	if float(raw.get("drainPerSecond", 0.0)) > 0.0:
		out.append("gasta %s de energia por segundo" % ("%.1f" % float(raw.drainPerSecond)).replace(".", ","))
	if float(raw.get("durationMs", 0)) > 0.0:
		out.append("dura %s%s" % [seconds(float(raw.durationMs)), " s" if float(raw.durationMs) < 60000.0 else " min"])
	var price := price_of(raw.get("price"))
	if price.get("text", "") != "":
		out.append(price.text)
	return " · ".join(out)


func _effect(raw: Dictionary) -> Dictionary:
	return catalog.effects.get(String(raw.effectId), {}) if catalog != null and raw.get("effectId") is String else {}


## --- tempo --------------------------------------------------------------------------------------------------------------------

func _wake() -> void:
	queue_redraw()
	if visible:
		set_process(true)


func _process(delta: float) -> void:
	_clock += delta
	var alive := wheel_open or charging
	var world_ms := delta * 1000.0 * rate
	for list in [powers, forms]:
		for item in list:
			if item.ready_ms > 0.0:
				item.ready_ms = maxf(0.0, item.ready_ms - world_ms)
				alive = true
				if item.ready_ms == 0.0 and item.has("total_ms"):
					_totals.erase(item.id)
					item.usable = item.usable or item.why.contains("recupera") # a recarga era a recusa: acabou
	for id in _flash.keys():
		_flash[id] -= delta * 2.4
		alive = true
		if _flash[id] <= 0.0:
			_flash.erase(id)
	if form_left_ms > 0.0:
		form_left_ms = maxf(0.0, form_left_ms - world_ms)
		alive = true
	if _hint_left > 0.0:
		_hint_left -= delta
		alive = true
	if warning != "":
		_warning_left -= delta
		alive = true
		if _warning_left <= 0.0:
			warning = ""
	if absf(_shown_energy - energy) > 0.05:
		_shown_energy = lerpf(_shown_energy, energy, 1.0 - exp(-CAN_RATE * delta))
		alive = true
	else:
		_shown_energy = energy
	if alive:
		queue_redraw()
	else:
		set_process(false)


## --- desenho -----------------------------------------------------------------------------------------------------------------

## O retângulo do painel para a base dada (a moldura põe em cima da faixa de teclas).
func panel_size() -> Vector2:
	var shown := 0 if barred else mini(powers.size() - page * PAGE, PAGE)
	var rows := ceili(float(shown) / PER_ROW)
	var wide := mini(shown, PER_ROW)
	var slots := Vector2(wide * (SLOT + GAP), maxf(0.0, rows * (SLOT + GAP) - GAP))
	var ring := RING * 2.0 if _has_ring() else 0.0
	var inner := maxf(slots.x + ring, clampf(_keys_width() + 4.0, NARROW, WIDEST))
	return Vector2(inner + PAD * 2.0, maxf(ring, slots.y) + PAD * 2.0 + 18.0 + (BAR if _has_bar() else 0.0) + _warning_height(inner) + _foot_extra(inner))


## O medidor é de quem tem uma reserva de energia, ou de quem veste uma forma; quem só tem fôlego não tem arco nenhum.
func _has_ring() -> bool:
	return energy_max > 0.0 or form_id != ""


func _has_bar() -> bool:
	return breath >= 0.0 and not gauged


## #1308: as teclas que não cabem numa linha vão para a de baixo, e o painel cresce para cima; nada delas se corta.
func _foot_extra(width: float) -> float:
	_keys_width()
	if width != _extra_for:
		_extra_for = width
		var font := get_theme_default_font()
		_extra = font.get_multiline_string_size(tr(_measured), HORIZONTAL_ALIGNMENT_LEFT, width, 12).y - font.get_height(12)
	return _extra


func _notification(what: int) -> void:
	if what == NOTIFICATION_TRANSLATION_CHANGED:
		_measured = "" # #1373


## A moldura pergunta o tamanho do painel a cada quadro: o texto só é medido quando muda.
func _keys_width() -> float:
	var keys := _keys()
	if keys != _measured:
		_measured = keys
		_measured_width = get_theme_default_font().get_string_size(tr(keys), HORIZONTAL_ALIGNMENT_LEFT, -1, 12).x
		_extra_for = -1.0
	return _measured_width


var _measured := ""
var _measured_width := 0.0
var _extra_for := -1.0
var _extra := 0.0


## O aviso do preço faz o painel crescer para cima, com o texto quebrado em linhas: nada dele se corta.
func _warning_height(width: float) -> float:
	return 0.0 if warning == "" else get_theme_default_font().get_multiline_string_size(tr(warning), HORIZONTAL_ALIGNMENT_LEFT, width, 12).y + GAP


var bottom_right := Vector2.ZERO: ## onde o painel acaba (a moldura diz)
	set(value):
		if value != bottom_right:
			bottom_right = value
			queue_redraw()


func panel_rect() -> Rect2:
	var s := panel_size()
	return Rect2(bottom_right - s, s)


func _draw() -> void:
	if powers.is_empty() and forms.size() < 2 and energy_max <= 0.0 and breath < 0.0:
		return
	var rect := panel_rect()
	draw_style_box(_box(BACK, 12), rect)
	var top := _warning_height(rect.size.x - PAD * 2.0)
	if warning != "":
		var font := get_theme_default_font()
		draw_multiline_string(font, rect.position + Vector2(PAD, PAD + font.get_ascent(12)), tr(warning), HORIZONTAL_ALIGNMENT_LEFT, rect.size.x - PAD * 2.0, 12, -1, WARN)
	var center := Vector2(rect.end.x - PAD - RING, rect.position.y + PAD + RING + top)
	if _has_ring():
		_draw_ring(center)
	var first := page * PAGE
	for i in range(first, first if barred else mini(powers.size(), first + PAGE)):
		var n := i - first
		var at := rect.position + Vector2(PAD + (n % PER_ROW) * (SLOT + GAP), PAD + top + (n / PER_ROW) * (SLOT + GAP))
		_draw_slot(powers[i], Rect2(at, Vector2.ONE * SLOT), n + 1, i == selected)
	var foot_extra := _foot_extra(rect.size.x - PAD * 2.0)
	if _has_bar():
		_draw_breath(Rect2(rect.position.x + PAD, rect.end.y - foot_extra - 18.0 - PAD - BAR + 8.0, rect.size.x - PAD * 2.0, BAR))
	var foot := _foot()
	var foot_at := Vector2(rect.position.x + PAD, rect.end.y - 8.0 - foot_extra)
	var foot_ink := INK if hint != "" and _hint_left > 0.0 else DIM
	draw_multiline_string_outline(get_theme_default_font(), foot_at, tr(foot), HORIZONTAL_ALIGNMENT_LEFT, rect.size.x - PAD * 2.0, 12, -1, 4, Color(0, 0, 0, 0.7))
	draw_multiline_string(get_theme_default_font(), foot_at, tr(foot), HORIZONTAL_ALIGNMENT_LEFT, rect.size.x - PAD * 2.0, 12, -1, foot_ink)
	if wheel_open:
		_draw_wheel(size / 2.0)
	elif not sight.is_empty():
		_draw_sight(size / 2.0)


var sight: Dictionary = {}: ## #1452: {color, range_m, m}: a mira do poder de alcance que está na mão; `m` = a quantos metros está o que se mira (-1: nada)
	set(value):
		if value != sight:
			sight = value
			queue_redraw()


## Quatro cantos na cor do poder em volta da mira, e o alcance; longe demais, apagados e com a distância.
func _draw_sight(center: Vector2) -> void:
	var far: bool = sight.m > sight.range_m
	var color: Color = Color(1, 1, 1, 0.45) if far else (sight.color as Color).lightened(0.25)
	for turn in 4:
		var way := Vector2.from_angle(PI / 4.0 + turn * PI / 2.0)
		var corner := center + way * 24.0
		for line in [[corner, corner - Vector2(way.x, 0) * 11.0], [corner, corner - Vector2(0, way.y) * 11.0]]:
			draw_line(line[0], line[1], Color(0, 0, 0, 0.6), 5.0, true)
			draw_line(line[0], line[1], color, 2.5, true)
	var text := "%d m" % roundi(sight.range_m)
	if sight.m >= 0.0:
		text = "%d m: longe, alcança %d m" % [roundi(sight.m), roundi(sight.range_m)] if far else "%d de %d m" % [roundi(sight.m), roundi(sight.range_m)]
	_text(text, center + Vector2(30, -14), 13, color, 260.0)


## #1361: o fôlego da corrida: cheio e claro; perto do fim, laranja.
func _draw_breath(rect: Rect2) -> void:
	_text("Fôlego", Vector2(rect.position.x, rect.position.y + 12.0), 12, DIM, 50.0)
	var bar := Rect2(rect.position.x + 52.0, rect.position.y + 4.0, rect.size.x - 52.0, 9.0)
	draw_style_box(_box(Color(0, 0, 0, 0.5), 4), bar)
	if breath > 0.01:
		draw_style_box(_box(WARN if breath < SHORT else AIR, 4), Rect2(bar.position, Vector2(maxf(8.0, bar.size.x * breath), bar.size.y)))


func _foot() -> String:
	return hint if _hint_left > 0.0 and hint != "" else _keys()


func _keys() -> String:
	var out: Array[String] = []
	for state in [weak, hurt, sun]:
		if state != "":
			out.append(state)
	if not entries.is_empty():
		out.append("%s roda de poderes" % PlayPrefs.label("power"))
	if charges:
		out.append("%s concentrar" % PlayPrefs.label("charge"))
	if sprints:
		out.append("%s 2×: super" % PlayPrefs.label("run"))
	if not flying and powers.any(func(power: Dictionary) -> bool: return power.max_height_m > 0.0):
		out.append("%s 2×: voar" % PlayPrefs.label("jump"))
	if flying:
		out = ["%s subir   %s descer (segure)" % [PlayPrefs.label("jump"), PlayPrefs.label("descend")]]
		for state in [sun, hurt, weak]:
			if state != "":
				out.push_front(state)
	if slowing != null:
		out.append("%s %s" % [PlayPrefs.label(PlayPrefs.slow_key()), "volta o tempo" if slowing else "câmera lenta"])
	return "   ".join(out)


func _current_form() -> Dictionary:
	for form in forms:
		if form.id == form_id:
			return form
	return {"name": "", "color": REST}


## O medidor: um arco de energia com brasa na ponta, pulsando enquanto carrega; no meio, a energia; embaixo dela, a forma.
func _draw_ring(center: Vector2) -> void:
	var form := _current_form()
	var tint: Color = (form.color as Color).lightened(0.12)
	var from := PI * 0.75
	var sweep := PI * 1.5
	var r := RING - 6.0
	draw_arc(center, r, from, from + sweep, 48, Color(1, 1, 1, 0.13), 8.0, true)
	var k := clampf(_shown_energy / energy_max, 0.0, 1.0) if energy_max > 0.0 else 0.0
	var pulse := 0.5 + 0.5 * sin(_clock * 11.0) if charging else 0.0
	if k > 0.0:
		var tip := from + sweep * k
		draw_arc(center, r, from, tip, 48, Color(tint, 0.24 + 0.2 * pulse), 14.0, true)
		draw_arc(center, r, from, tip, 48, tint, 7.0, true)
		draw_arc(center, r - 1.0, from, tip, 48, Color(tint.lightened(0.6), 0.75), 2.0, true)
		var ember := center + Vector2.from_angle(tip) * r
		draw_circle(ember, 6.0 + 3.0 * pulse, Color(tint, 0.35))
		draw_circle(ember, 3.2, Color.WHITE)
	if form_id != "":
		draw_circle(center, r - 9.0, Color(tint, 0.12))
	if energy_max > 0.0:
		_centered("%d" % roundi(_shown_energy), center + Vector2(0, 4), 20, INK, RING * 1.5)
		_centered("de %d" % roundi(energy_max), center + Vector2(0, 17), 10, DIM, RING * 1.5)
	var label: String = form.name if form_id != "" else ""
	if label != "":
		if form_left_ms > 0.0:
			label += " · %s" % seconds(form_left_ms)
		_centered(label, center + Vector2(0, RING - 1.0), 11, tint.lightened(0.35), RING * 2.0)


func _draw_slot(power: Dictionary, rect: Rect2, key: int, is_selected: bool) -> void:
	var color: Color = power.colors[0]
	var ready: bool = power.usable and power.ready_ms <= 0.0
	var flash: float = _flash.get(power.id, 0.0)
	draw_style_box(_box(Color(color.darkened(0.72), 0.92) if ready else Color(0.11, 0.12, 0.15, 0.92), 9), rect)
	Icons.draw(self, power.kind, rect.get_center(), SLOT * 0.31, power.colors, 1.0 if ready else 0.34)
	if power.ready_ms > 0.0: # a recarga: o véu gira e o número diz quanto falta
		var part := clampf(power.ready_ms / maxf(power.total_ms, 1.0), 0.0, 1.0)
		_veil(rect, part)
		_centered(seconds(power.ready_ms), rect.get_center() + Vector2(0, 6), 16, INK, SLOT)
	if flash > 0.0:
		draw_style_box(_box(Color(color.lightened(0.5), flash * 0.7), 9), rect.grow(flash * 3.0))
	var edge := Color(1, 1, 1, 0.16)
	if is_selected:
		edge = Color(1, 1, 1, 0.55)
	draw_style_box(_outline(edge, 2 if is_selected else 1), rect)
	var badge := Rect2(rect.position + Vector2(2, 2), Vector2(15, 15))
	draw_style_box(_box(Color(0.03, 0.04, 0.06, 0.88), 5), badge)
	_centered(str(key), badge.get_center() + Vector2(0, 4.5), 12, INK if ready else DIM, 15.0)


## O véu da recarga: a parte que falta, em setor, do alto no sentido do relógio.
func _veil(rect: Rect2, part: float) -> void:
	var points := PackedVector2Array([rect.get_center()])
	var half := rect.size.x / 2.0 - 1.0
	for i in 25:
		var dir := Vector2.from_angle(-PI / 2.0 - TAU * part * i / 24.0)
		points.append(rect.get_center() + dir * half / maxf(absf(dir.x), absf(dir.y)))
	if part > 0.01:
		draw_colored_polygon(points, Color(0, 0, 0, 0.55))


func _draw_wheel(center: Vector2) -> void:
	var shown := wheel_entries()
	var n := shown.size()
	var step := TAU / n
	draw_circle(center, WHEEL_R + 10.0, Color(0.03, 0.04, 0.07, 0.66))
	for i in n:
		var form: Dictionary = shown[i].get("form", {})
		var power: Dictionary = shown[i].get("power", {})
		var item: Dictionary = power if form.is_empty() else form
		var known: bool = form.get("known", true)
		var on: bool = form.active if not form.is_empty() else power.id == powers[selected].id
		var mid := -PI / 2.0 + step * i
		var picked := i == wheel_pick
		var open: bool = item.usable or on
		var color: Color = (form.color if known else Color(0.45, 0.47, 0.52)) if not form.is_empty() else power.colors[0]
		var outer := WHEEL_R + (8.0 if picked else 0.0)
		if n > 1:
			draw_colored_polygon(_wedge(center, mid - step / 2.0 + 0.025, mid + step / 2.0 - 0.025, WHEEL_HOLE + 8.0, outer),
				Color(color.darkened(0.35 if picked else 0.66), 0.95 if open else 0.6))
		draw_arc(center, outer - 3.0, mid - step / 2.0 + 0.03, mid + step / 2.0 - 0.03, 32, Color(color.lightened(0.25), 1.0 if picked or on else 0.4), 5.0, true)
		var at := center + Vector2.from_angle(mid) * (WHEEL_HOLE + outer) * 0.52
		var title: String = item.name if known else "???"
		var room := _room(at + Vector2(0, 26) - center, step)
		var lines := split_name(tr(title), get_theme_default_font(), 13, room)
		at.y -= 7.0 * (lines.size() - 1)
		if form.is_empty():
			Icons.draw(self, power.kind, at - Vector2(0, 12), 15.0, power.colors, 1.0 if open else 0.4)
		else:
			Icons.figure(self, at - Vector2(0, 12), 17.0, color, 1.0 if open else 0.4, known)
		for l in lines.size():
			_centered_as_is(lines[l], at + Vector2(0, 23 + 14 * l), 13, INK if open else DIM, room)
		at.y += 14.0 * (lines.size() - 1)
		var state := seconds(item.ready_ms) if item.ready_ms > 0.0 else ("ativa" if not form.is_empty() else "escolhido") if on else ""
		_centered("%d%s" % [i + 1, " · " + state if state != "" else ""], at + Vector2(0, 38), 12, color.lightened(0.45), 90.0)
	draw_circle(center, WHEEL_HOLE, Color(0.05, 0.06, 0.09, 0.95))
	if wheel_pick >= 0 and wheel_pick < n:
		draw_line(center + _aim.normalized() * (WHEEL_HOLE - 12.0), center + _aim.normalized() * (WHEEL_HOLE - 2.0), Color.WHITE, 3.0, true)
		var item: Dictionary = shown[wheel_pick].get("form", shown[wheel_pick].get("power", {}))
		_centered(item.name if item.get("known", true) else "Desconhecida", center + Vector2(0, -12), 15, INK, WHEEL_HOLE * 1.8)
		var note: String = item.why if item.why != "" and not item.get("active", false) else item.get("note", "clique para escolher")
		_paragraph(note, center + Vector2(0, 6), 11, DIM, WHEEL_HOLE * 1.6)
	else:
		_centered("Poderes", center + Vector2(0, -4), 16, INK, WHEEL_HOLE * 1.8)
		_centered("mova o mouse e clique", center + Vector2(0, 14), 11, DIM, WHEEL_HOLE * 1.8)
	if wheel_pages() > 1:
		var where := Rect2(center + Vector2(-140, WHEEL_R + 18.0), Vector2(280, 24)) # fora do círculo, longe do ponteiro
		draw_style_box(_box(BACK, 12), where)
		_centered("Página %d de %d · roda do mouse ou 9" % [wheel_page + 1, wheel_pages()], where.get_center() + Vector2(0, 5), 15, INK, where.size.x - 16.0)


## Quanto texto cabe (px) neste ponto da roda, medido do centro dela: até a borda de fora e o furo, e sem entrar no setor vizinho.
static func _room(at: Vector2, step: float) -> float:
	var free := sqrt(maxf(0.0, WHEEL_R * WHEEL_R - at.y * at.y)) - absf(at.x)
	if absf(at.y) < WHEEL_HOLE:
		free = minf(free, absf(at.x) - sqrt(WHEEL_HOLE * WHEEL_HOLE - at.y * at.y))
	return clampf((free - 7.0) * 2.0, 58.0, clampf(WHEEL_R * step * 0.72, 62.0, 112.0))


## Um nome que não cabe numa linha, partido no espaço que deixa as duas mais parecidas.
static func split_name(title: String, font: Font, font_size: int, width: float) -> Array[String]:
	var best: Array[String] = [title]
	var wide := func(text: String) -> float: return font.get_string_size(text, HORIZONTAL_ALIGNMENT_LEFT, -1, font_size).x
	var least: float = wide.call(title)
	if least <= width:
		return best
	for i in title.length():
		if title[i] == " ":
			var pair: Array[String] = [title.left(i), title.substr(i + 1)]
			var most := maxf(wide.call(pair[0]), wide.call(pair[1]))
			if most < least:
				least = most
				best = pair
	return best


static func _wedge(center: Vector2, a: float, b: float, inner: float, outer: float) -> PackedVector2Array:
	var out := PackedVector2Array()
	var parts := maxi(4, ceili((b - a) / 0.09))
	for i in parts + 1:
		out.append(center + Vector2.from_angle(lerpf(a, b, float(i) / parts)) * outer)
	for i in parts + 1:
		out.append(center + Vector2.from_angle(lerpf(b, a, float(i) / parts)) * inner)
	return out


static var _boxes: Dictionary = {}


static func _box(color: Color, radius: int) -> StyleBoxFlat:
	var key := "%s|%d" % [color.to_html(), radius]
	if not _boxes.has(key):
		if _boxes.size() > 96: # as cores do clarão passam por muitos tons: não acumula
			_boxes.clear()
		var box := StyleBoxFlat.new()
		box.bg_color = color
		box.set_corner_radius_all(radius)
		_boxes[key] = box
	return _boxes[key]


static func _outline(color: Color, width: int) -> StyleBoxFlat:
	var key := "o%s|%d" % [color.to_html(), width]
	if not _boxes.has(key):
		var box := StyleBoxFlat.new()
		box.draw_center = false
		box.border_color = color
		box.set_border_width_all(width)
		box.set_corner_radius_all(9)
		_boxes[key] = box
	return _boxes[key]


func _text(text: String, at: Vector2, font_size: int, color: Color, width: float) -> void:
	var font := get_theme_default_font()
	draw_string_outline(font, at, tr(text), HORIZONTAL_ALIGNMENT_LEFT, width, font_size, 4, Color(0, 0, 0, 0.7))
	draw_string(font, at, tr(text), HORIZONTAL_ALIGNMENT_LEFT, width, font_size, color)


func _centered(text: String, at: Vector2, font_size: int, color: Color, width: float) -> void:
	_centered_as_is(tr(text), at, font_size, color, width)


func _centered_as_is(text: String, at: Vector2, font_size: int, color: Color, width: float) -> void:
	var font := get_theme_default_font()
	while font_size > 9 and font.get_string_size(text, HORIZONTAL_ALIGNMENT_LEFT, -1, font_size).x > width:
		font_size -= 1
	var from := at - Vector2(width / 2.0, 0)
	draw_string_outline(font, from, text, HORIZONTAL_ALIGNMENT_CENTER, width, font_size, 4, Color(0, 0, 0, 0.75))
	draw_string(font, from, text, HORIZONTAL_ALIGNMENT_CENTER, width, font_size, color)


func _paragraph(text: String, at: Vector2, font_size: int, color: Color, width: float) -> void:
	if text != "":
		draw_multiline_string(get_theme_default_font(), at - Vector2(width / 2.0, 0), tr(text), HORIZONTAL_ALIGNMENT_CENTER, width, font_size, 4, color)
