extends RefCounted
## #1371: a roupa do mundo mágico que o motor diz (`power.garb`: nome, pano, enfeite, chapéu, capa, cachecol da casa) no corpo de quem a veste.
## Nada aqui conhece escola, casa ou pessoa: só cores e peças. `veiled` = quem ninguém vê; o próprio jogador se vê de leve.

const Sewing := preload("res://Scenes/people/garb_sewing.gd")
const HATS := {"pointed": "pointed", "wide": "wide", "hood": "hood"}
const FAINT := 0.62


## O dado do motor, conferido: {} se não há veste.
static func read(raw: Variant) -> Dictionary:
	if not raw is Dictionary or not raw.get("cloth") is String or not Color.html_is_valid(raw.cloth):
		return {}
	var trim: String = raw.trim if raw.get("trim") is String and Color.html_is_valid(raw.trim) else raw.cloth
	var scarf: String = raw.scarf if raw.get("scarf") is String and Color.html_is_valid(raw.scarf) else ""
	return {"name": String(raw.get("name", "")), "cloth": Color(raw.cloth), "trim": Color(trim), "hat": String(HATS.get(raw.get("hat"), "")), "cape": raw.get("cape") == true, "scarf": scarf}


## Chegou o que o motor diz da pessoa: troca a roupa só se mudou.
static func tell(actor, power: Dictionary) -> void:
	var garb: Dictionary = power.get("garb", {})
	if garb != actor.get_meta("garb", {}):
		actor.set_meta("garb", garb)
		actor.apply_garb()
		if actor.skin != null:
			actor.skin.due = true
	var veiled := bool(power.get("veiled", false))
	if veiled != actor.get_meta("veiled", false):
		actor.set_meta("veiled", veiled)
		if actor.driven:
			if actor.skin != null:
				actor.skin.fade(FAINT if veiled else 0.0)
		else:
			actor.blurred = veiled


## Por cima da roupa da pessoa (`person_from_npc`): túnica comprida, manga larga, cinto, chapéu, capa e cachecol, nas cores do dado. Quem dorme
## tira a veste, e o chapéu some com o do jogo (o vento, a cama).
static func dress(wear: Dictionary, garb: Dictionary, abed := false, hatted := true) -> void:
	if garb.is_empty() or abed:
		return
	var extra := ["bell"]
	if garb.cape:
		extra.append("cape")
	if garb.scarf != "":
		extra.append_array(["scarf", "scarf_end"])
	wear.merge({"top": "dress", "sleeve": 2.0, "belt": true, "apron": false, "hat": garb.hat if hatted else "", "extra": extra}, true)
	wear.colors.merge({"top": garb.cloth, "hat": (garb.cloth as Color).darkened(0.22), "linen": garb.trim,
		"leather": Color(garb.scarf) if garb.scarf != "" else (garb.trim as Color).darkened(0.12)}, true)
	wear["dirt"] = minf(float(wear.get("dirt", 0.0)), 0.08)
