extends RefCounted
## #1365: a cara que o morador deu à casa, como o motor a diz: o telhado escolhido e as janelas que ele abriu ou fechou, por dentro e por fora.
## Uma casa sem obra traz `{}` e nada muda no desenho.

const WallPanels := preload("res://Scenes/wall_panels.gd")


## `buildingStates[].look` -> {form, color, windows}; {} sem mudança.
static func parse(raw: Variant) -> Dictionary:
	if not raw is Dictionary:
		return {}
	return {"form": _text(raw.get("form")), "color": _text(raw.get("color")), "windows": marks(raw.get("windows"))}


## [{floor, a, b, open}] -> {"andar|ax,ay,bx,by": aberta}.
static func marks(raw: Variant) -> Dictionary:
	var out := {}
	for mark in raw if raw is Array else []:
		out["%d|%s" % [int(mark.floor), WallPanels.edge_key(mark.a, mark.b)]] = bool(mark.open)
	return out


## Há janela nesta parede de fora? A escolha do morador vale mais que o sorteio da casa (`usual`).
static func wants(windows: Dictionary, level: int, edge: String, usual: bool) -> bool:
	return bool(windows.get("%d|%s" % [level, edge], usual))


## O corpo do prédio (`building_dress.body_of`) com o telhado que o morador escolheu.
static func over(body: Dictionary, state: Dictionary) -> Dictionary:
	var look: Dictionary = state.get("look", {})
	if look.is_empty():
		return body
	if look.color != "":
		body.roof = Color(look.color)
	body.roof_form = look.form
	body.windows = look.windows
	return body


## O último andar tem de ficar de pé, e não sob o telhado: o morador trocou o telhado ou abriu uma janela lá em cima.
static func full_top(form: Dictionary, floors: int) -> bool:
	if String(form.get("roof_form", "")) != "":
		return true
	for key: String in form.get("windows", {}):
		if form.windows[key] and int(key.get_slice("|", 0)) == floors - 1:
			return true
	return false


## A assinatura do que se desenha: muda só quando a obra muda a casa.
static func key(state: Dictionary) -> String:
	return "" if state.get("look", {}).is_empty() else str(state.look.hash())


static func _text(value: Variant) -> String:
	return "" if value == null else String(value)
