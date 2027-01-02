extends RefCounted
## #46: monta e lê os tokens de um poder (`npc.health:+8`) a partir do formato que o servidor diz (`npc.health:<±n>`): campos entre `<>`,
## trecho opcional entre `[]`. Nada de lista própria de mecânicas: primitiva nova do motor aparece no editor sem mexer aqui (só fica sem nome bonito).

const LABEL := {
	"npc.health:": "Muda a saúde", "npc.hunger:": "Muda a fome", "npc.thirst:": "Muda a sede", "npc.sleep:": "Muda o sono", "npc.social:": "Muda a vontade de companhia",
	"carrier.health:": "Gasta saúde", "carrier.hunger:": "Dá fome", "carrier.thirst:": "Dá sede", "carrier.sleep:": "Dá sono", "carrier.social:": "Cansa de gente",
	"transfer.health:": "Passa saúde", "transfer.hunger:": "Passa fome", "transfer.thirst:": "Passa sede", "transfer.sleep:": "Passa sono", "transfer.social:": "Passa companhia",
	"transfer.lifespan-years:": "Passa anos de vida", "area:radius:": "Alcança quem está em volta", "area:region:": "Alcança uma região",
	"appearance.impersonate:": "Toma a aparência de alguém", "attribute.perception:": "Aguça os sentidos", "bond.oath:": "Sela um juramento", "bond.share:": "Divide o que sente",
	"combat.engage:": "Entra em luta", "combat.strike:": "Golpeia", "construct.create:": "Ergue uma construção", "control.possess": "Controla outra pessoa",
	"dimension.pocket-store": "Guarda coisas fora do mundo", "dimension.portal:": "Abre um portal", "environment.temperature:": "Muda a temperatura",
	"fauna.dominate:": "Domina animais", "fauna.infect-vector:": "Espalha doença por animais", "flora.growth-rate:": "Faz as plantas crescerem",
	"foresight.preview:": "Prevê um acontecimento", "luck.capacity-bonus:": "Dá sorte", "luck.curse:": "Roga azar", "matter.transmute:": "Transforma matéria",
	"mind.alter-trait:": "Muda o jeito de alguém", "mind.erase-memory:": "Apaga uma lembrança", "mind.implant-memory:": "Planta uma lembrança",
	"movement.flight:": "Voa", "movement.speed-multiplier:": "Anda mais depressa", "npc.force-action:": "Obriga alguém a agir", "npc.teleport:": "Leva para outro lugar",
	"skill.copy:": "Copia uma habilidade", "skill.learn-rate:": "Aprende mais depressa", "household.resource.": "Gasta coisas da casa",
	"attribute.fertility:": "Muda a fertilidade", "attribute.reaction-speed:": "Reage mais depressa", "attribute.strength:": "Dá força", "attribute.lift:": "Ergue mais peso", "body.native:": "Corpo de outro mundo",
	"bond.share:health:": "Divide a saúde", "bond.share:hunger:": "Divide a fome", "bond.share:sleep:": "Divide o sono", "bond.share:social:": "Divide a companhia", "bond.share:thirst:": "Divide a sede",
	"combat.beam:": "Dispara um raio", "combat.burst:": "Causa uma explosão", "combat.danger-sense:": "Pressente o perigo", "combat.grab:": "Agarra alguém",
	"combat.projectile:": "Lança um projétil", "combat.resist:": "Resiste a dano", "combat.weak:": "Sofre mais com um dano", "control.body-swap:": "Troca de corpo", "energy.restore:": "Devolve energia", "energy.spend:": "Gasta energia",
	"gravity.self:": "Muda o próprio peso", "gravity.target:": "Muda o peso de alguém", "mind.commune:": "Conversa em pensamento", "mind.read:": "Lê a mente", "mind.read-memory:": "Lê uma lembrança",
	"movement.ascend:": "Sobe pelo ar", "movement.leap:": "Salta longe", "movement.sprint:": "Corre muito", "movement.trail:": "Deixa rastro ao correr", "time.scale:": "Vê o mundo devagar", "time.focus:": "Segura o mundo em câmera lenta", "movement.tether:": "Balança entre os prédios", "movement.glide:": "Plana do alto", "stealth.shadow:": "Some na sombra", "stealth.smoke:": "Solta fumaça", "npc.clone:": "Faz cópias de si",
	"npc.reincarnate:": "Volta em outra vida", "npc.split-on-death:": "Divide-se ao morrer", "soul.persist-as-ghost:": "Fica como fantasma"}


## Os nomes do motor (traços e ações) e os campos, na língua de quem joga; o que falta aqui aparece como o servidor mandou.
const VALUE := {"extroversion": "Expansividade", "agreeableness": "Amabilidade", "conscientiousness": "Cuidado", "emotionalStability": "Serenidade", "openness": "Curiosidade",
	"ambition": "Ambição", "loyalty": "Lealdade", "altruism": "Altruísmo", "impulsivity": "Impulsividade", "riskAversion": "Prudência",
	"Eat": "Comer", "Sleep": "Dormir", "Work": "Trabalhar", "Socialize": "Conversar", "Travel": "Viajar", "Idle": "Descansar", "Buy": "Comprar", "UsePower": "Usar um poder",
	"Steal": "Furtar", "Cry": "Chorar", "ActionType": "ação", "±n": "quanto (+ ou −)", "n": "quanto"}


static func value_text(name: String) -> String:
	return String(VALUE.get(name, name))


static func label(primitive: Dictionary) -> String:
	var prefix := String(primitive.prefix)
	return String(LABEL.get(prefix, LABEL.get(prefix + ":", prefix.trim_suffix(":"))))


## O formato em pedaços: {text} literal, {field, values} campo; `optional` diz o grupo opcional (0 = obrigatório).
static func parts(primitive: Dictionary) -> Array:
	var format := String(primitive.format).replace("...", "")
	var out: Array = []
	var group := 0
	var groups := 0
	var literal := ""
	var i := 0
	while i < format.length():
		var mark := format[i]
		if mark in ["<", "[", "]"]:
			if literal != "":
				out.append({"text": literal, "optional": group})
				literal = ""
			if mark == "[":
				groups += 1
				group = groups
			elif mark == "]":
				group = 0
			else:
				var end := format.find(">", i)
				var field := format.substr(i + 1, end - i - 1)
				out.append({"field": field, "optional": group, "values": primitive.get("keys", {}).get(field, [])})
				i = end
		else:
			literal += mark
		i += 1
	if literal != "":
		out.append({"text": literal, "optional": group})
	return out


## Os campos que a pessoa preenche: os `<…>` e, para o trecho opcional sem campo (`[:from-target]`), uma chave de ligar.
static func fields(primitive: Dictionary) -> Array:
	var out: Array = []
	var list := parts(primitive)
	for part in list:
		if part.has("field"):
			out.append(part)
		elif part.optional > 0 and not list.any(func(p): return p.has("field") and p.optional == part.optional):
			out.append({"field": part.text, "optional": part.optional, "switch": true, "values": []})
	return out


## `values`: um texto por campo de `fields` ("" num opcional = sem ele). A vírgula decimal da pessoa vira ponto.
static func build(primitive: Dictionary, values: Array) -> String:
	var list := fields(primitive)
	var by_field := {}
	var off := {}
	for i in list.size():
		var value := String(values[i]).strip_edges() if i < values.size() else ""
		if value.replace(",", ".").is_valid_float():
			value = value.replace(",", ".")
		by_field["%s/%d" % [list[i].field, list[i].optional]] = value
		if value == "" and list[i].optional > 0:
			off[list[i].optional] = true
	var out := ""
	for part in parts(primitive):
		if part.optional > 0 and off.has(part.optional):
			continue
		out += part.text if part.has("text") else String(by_field["%s/%d" % [part.field, part.optional]])
	return out


## A primitiva e os valores de um token; vazio se nenhuma da lista o reconhece.
static func read(token: String, primitives: Array, kind: String) -> Dictionary:
	var best := {}
	for primitive in primitives:
		if String(primitive.kind) != kind or not token.begins_with(String(primitive.prefix)):
			continue
		if not best.is_empty() and String(primitive.prefix).length() <= String(best.primitive.prefix).length():
			continue
		var regex := RegEx.create_from_string(_pattern(primitive))
		var found := regex.search(token)
		if found == null:
			continue
		var values: Array = []
		var list := fields(primitive)
		for i in list.size():
			var text := found.get_string(i + 1)
			values.append(text)
		best = {"primitive": primitive, "values": values}
	return best


static func _pattern(primitive: Dictionary) -> String:
	var out := "^"
	var open := 0
	var list := parts(primitive)
	for part in list:
		if part.optional != open:
			if open > 0:
				out += ")?"
			if part.optional > 0:
				out += "(" if part.has("text") and not list.any(func(p): return p.has("field") and p.optional == part.optional) else "(?:"
			open = part.optional
		out += _escape(part.text) if part.has("text") else "(.+?)"
	return out + (")?" if open > 0 else "") + "$"


static func _escape(text: String) -> String:
	var out := ""
	for mark in text:
		out += ("\\" + mark) if mark in [".", "+", "*", "?", "(", ")", "|", "$", "^", "\\", "{", "}"] else mark
	return out
