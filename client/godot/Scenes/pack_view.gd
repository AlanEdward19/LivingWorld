extends RefCounted
## #456 (AD-341): a mochila de verdade, como a ficha do motor diz (`pack`): o recipiente ou as mãos, a capacidade e o uso, uma linha
## por conteúdo. Nada inventado aqui: sem `pack` (servidor antigo) quem chama cai no `carrying` de antes. Funções puras de texto.

const CONTAINERS := {"hands": "Mãos", "carrier": "Recipiente", "jar": "Cântaro", "hauler": "Veículo"}


## "1,5 L de água" (o que escorre, pelo volume) ou "2 comida" (o resto, pela quantidade); o nome vem da ficha ou do catálogo.
static func amount_text(item: Dictionary, name_of: Callable) -> String:
	var id := int(item.get("resourceId", 0))
	var name := String(item.get("name", "")) if item.get("name") != null else ""
	if name == "" and name_of.is_valid():
		name = String(name_of.call(id))
	name = name.to_lower()
	var ml := int(item.get("ml", 0))
	if bool(item.get("liquid", false)) and ml > 0:
		return "%s de %s" % [volume_text(ml), name]
	return "%d %s" % [int(item.get("quantity", 0)), name]


## "500 ml", "1 L", "1,5 L" (vírgula decimal, como o jogador lê).
static func volume_text(ml: int) -> String:
	if ml < 1000:
		return "%d ml" % ml
	return _decimal(ml / 1000.0) + " L"


static func weight_text(grams: int) -> String:
	if grams < 1000:
		return "%d g" % grams
	return _decimal(grams / 1000.0) + " kg"


static func _decimal(value: float) -> String:
	return preload("res://Scenes/num_text.gd").decimal(value) # #534: o helper único


## O que vai na lista (só quantidade > 0).
static func contents(pack: Variant) -> Array:
	var out: Array = []
	if pack is Dictionary and pack.get("contents") is Array:
		for item in pack.contents:
			if item is Dictionary and int(item.get("quantity", 0)) > 0:
				out.append(item)
	return out


## O cartão do HUD: "Leva: 2 comida, 1,5 L de água"; vazio quando não leva nada.
static func card_line(pack: Variant, name_of: Callable) -> String:
	var parts: Array[String] = []
	for item in contents(pack):
		parts.append(amount_text(item, name_of))
	return "" if parts.is_empty() else "Leva: " + ", ".join(parts)


## "Recipiente preso ao corpo", "Recipiente nas mãos", "Mãos", "Veículo".
static func container_text(pack: Dictionary) -> String:
	var kind := String(pack.get("container", "hands"))
	var label := String(CONTAINERS.get(kind, kind))
	if kind == "carrier":
		label += " preso ao corpo" if bool(pack.get("worn", false)) else " nas mãos"
	return label


## A barra: o uso sobre a capacidade (o maior entre peso e volume, o que acaba antes), de 0 a 1; -1 sem medida.
static func fill(pack: Dictionary) -> float:
	var weight := float(pack.get("capacityG", 0))
	var volume := float(pack.get("volumeMl", 0))
	if weight <= 0.0 and volume <= 0.0:
		return -1.0
	var by_weight := float(pack.get("loadG", 0)) / weight if weight > 0.0 else 0.0
	var by_volume := float(pack.get("filledMl", 0)) / volume if volume > 0.0 else 0.0
	return clampf(maxf(by_weight, by_volume), 0.0, 1.0)


## "3,4 kg de 8,5 kg · 4 L de 8,5 L" (sem a parte que o motor não mede).
static func capacity_text(pack: Dictionary) -> String:
	var parts: Array[String] = []
	if int(pack.get("capacityG", 0)) > 0:
		parts.append("%s de %s" % [weight_text(int(pack.get("loadG", 0))), weight_text(int(pack.capacityG))])
	if int(pack.get("volumeMl", 0)) > 0:
		parts.append("%s de %s" % [volume_text(int(pack.get("filledMl", 0))), volume_text(int(pack.volumeMl))])
	return " · ".join(parts)


## O ícone da linha (os desenhos de `need_icon.gd`): gota para o que escorre, comida para a carga da saída, ponto para o resto.
static func icon_of(item: Dictionary) -> String:
	if bool(item.get("liquid", false)):
		return "drop"
	return "dot" if bool(item.get("inHands", false)) else "food"


## A dica do corpo sem o "carrega N recurso" (o que a ficha já diz inteiro com `card_line`): "Lavrador · carrega 10 Água" -> "Lavrador".
static func without_carry_hint(hint: String) -> String:
	var kept: Array[String] = []
	for part in hint.split(" · ", false):
		if not part.begins_with("carrega "):
			kept.append(part)
	return " · ".join(kept)
