extends RefCounted
## #1440: monta e mexe num poder a partir dos cartões que o motor manda (`GET /creator/power-maker`). Só contas sobre o bloco do poder: nenhum número daqui é regra do jogo.
## Mexer numa coisa troca só o pedaço dela; o resto do bloco fica como veio.

const MATTER := "materia"
const TRAIL := "rastro"
const ENERGY := "energy.spend"
const RUN_LOOKS := {"arc": {"jag": 0.55, "discharge": 0.75, "lastsS": 0.75, "light": 2.4, "bands": 6}, "veil": {"jag": 0.6, "discharge": 0.12, "lastsS": 1.0, "light": 1.6, "bands": 5},
	"shard": {"jag": 0.4, "discharge": 0.3, "lastsS": 0.9, "light": 1.8, "bands": 5}}


static func by_id(list: Variant, id: String) -> Dictionary:
	for item in list if list is Array else []:
		if String(item.id) == id:
			return item
	return {}


static func number(value: float) -> String:
	return String.num(snappedf(value, 0.001)).trim_suffix(".0")


## Um poder novo do cartão, com os números de partida e a aparência da matéria dele.
static func make(maker: Dictionary, card: Dictionary, name: String) -> Dictionary:
	var power := {"Id": name, "Source": String(maker.sources[0]), "Effects": tokens(maker, card), "Mode": String(card.mode), "Costs": [], "Reliability": "Guaranteed"}
	if card.get("with") is Dictionary:
		power.merge(card.with.duplicate(true))
	if card.get("cast") is Dictionary:
		power["Cast"] = card.cast.duplicate(true)
		for control in card.controls:
			if String(control.field) != "":
				power.Cast[control.field] = roundi(control.start * control.scale)
	var shapes: Variant = card.get("shapes")
	if shapes is Array and not shapes.is_empty():
		dress(maker, power, card, {"matter": String(card.matter), "shape": String(shapes[0].id), "tone": "normal", "from": "hands", "color": ""})
	return power


static func tokens(maker: Dictionary, card: Dictionary) -> Array:
	var matter := matter_named(maker, String(card.get("matter") if card.get("matter") != null else ""))
	return card.effects.map(func(effect):
		var token := String(effect).replace("{%s}" % MATTER, String(matter.type)).replace("{%s}" % TRAIL, TRAIL)
		for control in card.controls:
			token = token.replace("{%s}" % control.id, number(control.start * control.scale))
		return token)


static func matter_named(maker: Dictionary, id: String) -> Dictionary:
	var found := by_id(maker.matters, id)
	return found if not found.is_empty() else maker.any


## Os pedaços do poder que algum cartão conhece: [{at, card, type, values: {deslizante: número da tela}}]. O mesmo que o motor lê (`PowerMaker.PartsOf`).
static func parts(maker: Dictionary, power: Dictionary) -> Array:
	var out: Array = []
	var cards: Array = maker.cards.duplicate()
	var order := {} # o maior primeiro, depois o que fixa mais números; no empate, a ordem do dado (`sort_custom` não a guarda)
	for i in cards.size():
		order[cards[i].id] = [-cards[i].effects.size(), -_fixed(cards[i]), i]
	cards.sort_custom(func(a, b): return order[a.id] < order[b.id])
	var effects: Array = power.get("Effects", [])
	var at := 0
	while at < effects.size():
		var step := 1
		for card in cards:
			var found := _match(card, power, at)
			if not found.is_empty():
				out.append(found)
				step = card.effects.size()
				break
		at += step
	return out


static func _fixed(card: Dictionary) -> int:
	var count := 0
	for effect in card.effects:
		for field in String(effect).split(":"):
			count += int(not "{" in field)
	return count


static func _match(card: Dictionary, power: Dictionary, at: int) -> Dictionary:
	var effects: Array = power.Effects
	if at + card.effects.size() > effects.size():
		return {}
	var out := {"at": at, "card": card, "type": "", "values": {}}
	for i in card.effects.size():
		var want := String(card.effects[i]).split(":")
		var have := String(effects[at + i]).split(":")
		if want.size() != have.size():
			return {}
		for k in want.size():
			var slot := want[k].trim_prefix("+")
			if not slot.begins_with("{"):
				if want[k] != have[k]:
					return {}
				continue
			slot = slot.trim_prefix("{").trim_suffix("}")
			if slot == MATTER:
				out.type = have[k]
			elif slot != TRAIL:
				if not have[k].is_valid_float() or have[k].to_float() < 0.0:
					return {}
				out.values[slot] = have[k].to_float() / by_id(card.controls, slot).scale
	var cast: Dictionary = power.Cast if power.get("Cast") is Dictionary else {}
	for control in card.controls:
		if String(control.field) != "":
			out.values[control.id] = float(cast.get(control.field, 0.0)) / control.scale
	return out


## O deslizante andou: troca só o número dele, no token ou no tempo do uso.
static func set_value(power: Dictionary, part: Dictionary, control: Dictionary, value: float) -> void:
	part.values[control.id] = value
	if String(control.field) != "":
		if not power.get("Cast") is Dictionary:
			power["Cast"] = {}
		power.Cast[control.field] = roundi(value * control.scale)
	else:
		_put(power, part, String(control.id), number(value * control.scale))
	var effect := effect_of(power)
	var shape := shape_of(part.card, effect)
	if not effect.is_empty() and String(shape.get("scaleBy") if shape.get("scaleBy") != null else "") == String(control.id):
		effect.scale = _scale(shape, part)
		_sign(power)


static func _put(power: Dictionary, part: Dictionary, slot: String, text: String) -> void:
	for i in part.card.effects.size():
		var want := String(part.card.effects[i]).split(":")
		var have := String(power.Effects[part.at + i]).split(":")
		for k in want.size():
			if want[k].trim_prefix("+") == "{%s}" % slot:
				have[k] = ("+" if have[k].begins_with("+") else "") + text
		power.Effects[part.at + i] = ":".join(have)


static func set_type(power: Dictionary, part: Dictionary, type: String) -> void:
	part.type = type
	_put(power, part, MATTER, type)


# --- a aparência -------------------------------------------------------------------

## O efeito que o poder desenha, do próprio `Look`; vazio = nenhum. A corrida guarda o rastro em `runs`.
static func effect_of(power: Dictionary) -> Dictionary:
	var look: Variant = power.get("Look")
	if not look is Dictionary:
		return {}
	var id := String(power.Cast.get("EffectId", "")) if power.get("Cast") is Dictionary and power.Cast.get("EffectId") != null else ""
	for effect in look.get("effects", []):
		if String(effect.id) == id:
			return effect
	var runs: Array = look.get("runs", [])
	return runs[0] if not runs.is_empty() else {}


static func shape_of(card: Dictionary, effect: Dictionary) -> Dictionary:
	var shapes: Array = card.shapes if card.get("shapes") is Array else []
	var best := {}
	for shape in shapes:
		var kind := String(shape.kind)
		if effect.has("form") and shape.get("run") == effect.form or effect.has("kind") and (kind == effect.kind or kind == "beam" and effect.kind == "eyes"):
			if best.is_empty() or absf(shape.width - effect.get("width", 0.5)) < absf(best.width - effect.get("width", 0.5)):
				best = shape
	return best


## O que está escolhido na aparência: {matter, shape, tone, from, color}; "" = um desenho que não saiu daqui.
static func chosen(maker: Dictionary, power: Dictionary, part: Dictionary) -> Dictionary:
	var effect := effect_of(power)
	var out := {"matter": "", "shape": String(shape_of(part.card, effect).get("id", "")), "tone": "normal", "from": String(effect.get("socket", "")), "color": ""}
	for matter in maker.matters:
		var same: bool = matter.type == part.type if part.type != "" else true
		if same and (effect.is_empty() or effect.has("form") and effect.colors == matter.colors or effect.has("kind") and is_equal_approx(effect.get("noise", -1.0), matter.noise) and is_equal_approx(effect.get("light", -1.0), matter.light)):
			out.matter = String(matter.id)
			break
	if out.matter == "" and part.type != "":
		out.matter = String(maker.any.id) if part.type == maker.any.type else String((maker.matters.filter(func(m): return m.type == part.type) + [{"id": ""}])[0].id)
	if out.from == "":
		out.from = "eyes" if effect.get("kind") == "eyes" else "hands"
	var matter := by_id(maker.matters, out.matter)
	if not effect.is_empty() and not matter.is_empty():
		if effect.colors != matter.colors:
			out.color = String(effect.colors[0])
		if effect.has("kind"):
			var sound: Variant = effect.get("sound")
			out.tone = "mudo"
			for tone in maker.tones:
				if sound is Dictionary and tone.times > 0.0 and is_equal_approx(float(sound.get("baseHz", 0.0)), matter.sound.baseHz * tone.times):
					out.tone = String(tone.id)
	return out


## Veste o poder com estas escolhas: um `Look` só dele e o uso apontando para ele.
static func dress(maker: Dictionary, power: Dictionary, card: Dictionary, look: Dictionary) -> void:
	var shape := by_id(card.shapes, look.shape)
	if shape.is_empty():
		shape = card.shapes[0]
	var matter := matter_named(maker, look.matter)
	if matter.get("colors") == null:
		matter = maker.matters[0]
	var colors: Array = matter.colors.duplicate() if look.color == "" else shades(look.color)
	if shape.get("run") != null:
		var run := {"id": "", "form": String(shape.run), "colors": colors, "width": shape.width}
		run.merge(RUN_LOOKS[run.form])
		power["Look"] = {"runs": [run]}
		_sign(power)
		return
	var kind := String(shape.kind)
	if kind == "beam" and look.from == "eyes":
		kind = "eyes"
	var part: Dictionary = (parts(maker, power).filter(func(p): return p.card.id == card.id) + [{"values": {}}])[0]
	var effect := {"id": "", "kind": kind, "colors": colors, "width": shape.width, "scale": _scale(shape, part), "intensity": matter.intensity, "noise": matter.noise, "light": matter.light,
		"durationMs": int(power.get("Cast", {}).get("DurationMs", 0))}
	if kind == "eyes":
		effect.width = minf(effect.width, 0.14)
	var tone := by_id(maker.tones, look.tone)
	if tone.get("times", 1.0) > 0.0:
		effect["sound"] = matter.sound.duplicate()
		effect.sound.baseHz = clampf(matter.sound.baseHz * tone.get("times", 1.0), 20.0, 4000.0)
	if card.get("camera") is Dictionary:
		effect["camera"] = card.camera.duplicate()
	if card.get("from") is Array and kind != "eyes" and look.from != "hands":
		effect["socket"] = look.from
	power["Look"] = {"effects": [effect]}
	if not power.get("Cast") is Dictionary:
		power["Cast"] = {}
	_sign(power, true)


static func _scale(shape: Dictionary, part: Dictionary) -> float:
	var by: Variant = shape.get("scaleBy")
	return clampf(part.values[by] * shape.scaleTimes, 0.3, 12.0) if by != null and part.values.has(by) else float(shape.scale)


## A cor escolhida em três tons: ela, a sombra e o brilho.
static func shades(hex: String) -> Array:
	var color := Color(hex)
	return [color.to_html(false), color.darkened(0.45).to_html(false), color.lightened(0.7).to_html(false)]


## O nome do desenho sai do que ele é: dois iguais têm o mesmo, e mudar um não muda o do outro poder.
static func _sign(power: Dictionary, fresh := false) -> void:
	var effect: Dictionary = effect_of(power) if not fresh else power.Look.effects[0]
	if effect.is_empty():
		return
	var bare := effect.duplicate(true)
	bare.erase("id")
	effect.id = "criado-" + JSON.stringify(bare, "", true).md5_text().left(12)
	if effect.has("form"):
		for i in power.Effects.size():
			if String(power.Effects[i]).begins_with("movement.trail:"):
				power.Effects[i] = "movement.trail:" + effect.id
	else:
		power.Cast["EffectId"] = effect.id


# --- o preço -----------------------------------------------------------------------

## Em que moeda ele cobra: o id de uma das do criador, "nada", ou "" quando são várias (ou outra) e quem mexe é o "Avançado".
static func pay_of(maker: Dictionary, power: Dictionary) -> String:
	var costs: Array = power.get("Costs", []) if power.get("Costs") != null else []
	if costs.is_empty():
		return "nada"
	if costs.size() == 1:
		for pay in maker.pays:
			if String(pay.token) != "" and String(costs[0]).get_slice(":", 0) == pay.token:
				return String(pay.id)
	return ""


static func set_price(maker: Dictionary, power: Dictionary, pay_id: String, amount: int) -> void:
	var pay := by_id(maker.pays, pay_id)
	power["Costs"] = [] if pay.is_empty() or String(pay.token) == "" or amount <= 0 else ["%s:%d" % [pay.token, amount]]
	if not power.Costs.is_empty() and String(pay.token) == ENERGY:
		var usual: Dictionary = maker.energy.duplicate(true)
		if power.get("Energy") is Dictionary:
			usual.Max = power.Energy.get("Max", usual.Max)
			if power.Energy == usual: # a reserva daqui encolhe junto; a que veio com o poder só cresce
				usual.Max = maker.energy.Max
			else:
				usual = power.Energy
		usual.Max = maxf(usual.get("Max", 100.0), ceilf(amount / 100.0) * 100.0)
		power["Energy"] = usual


## Um nome de partida: "Bola de gelo", "Raio elétrico".
static func name_for(maker: Dictionary, card: Dictionary, matter_id: String) -> String:
	var matter := by_id(maker.matters + [maker.any], matter_id)
	return String(card.call) if matter.is_empty() else "%s %s" % [card.call, matter.of]
