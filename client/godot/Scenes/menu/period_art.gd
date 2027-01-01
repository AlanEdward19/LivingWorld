extends RefCounted
## Cada lugar no menu: a foto dele (`places/<id do período>.webp`) ou, sem ela, um desenho por código: céu, morros e tantas casinhas
## quanto o lugar costuma ter. Nome, época, descrição e números vêm do cartão que o servidor manda em `GET /periods`
## (AD-175); sem cartão (API antiga), só o nome do cadastro e o tamanho do mapa.
const NAME_START: Array[String] = ["Al", "Bel", "Cor", "Dra", "El", "Fen", "Gar", "Hel", "Is", "Kor", "Lum", "Mor", "Nor", "Or", "Tar", "Val"]
const NAME_END: Array[String] = ["dor", "ia", "heim", "mar", "ria", "thal", "vik", "wen", "land", "gard", "mere", "ton"]
const Grid := preload("res://Scenes/grid.gd")


static func random_name(rng: RandomNumberGenerator) -> String:
	return NAME_START[rng.randi() % NAME_START.size()] + NAME_END[rng.randi() % NAME_END.size()]


const PHOTOS := "res://Scenes/menu/places/%s.webp"


static func _card(period: Dictionary) -> Dictionary:
	return period.get("card", {}) if period.get("card") is Dictionary else {}


## #1435: onde o período entra no menu, dito pelo servidor (`card.menu`): "career" = Modo carreira, "hidden" = em lugar nenhum, sem nada = Mundo
## livre. O de início rápido sem lugar declarado (o servidor que ainda não o diz) também é uma vida pronta: carreira.
static func is_career(period: Dictionary) -> bool:
	var at := String(_card(period).get("menu", "") if _card(period).get("menu") != null else "")
	return at == "career" or at == "" and bool(_card(period).get("quickStart", false))


static func is_free(period: Dictionary) -> bool:
	return not is_career(period) and String(_card(period).get("menu", "") if _card(period).get("menu") != null else "") == ""


static func description_for(period: Dictionary) -> String:
	var description := String(_card(period).get("description", ""))
	return description if description != "" else "Um lugar pronto para ganhar vida."


## Os dados do lugar, separados do texto: pessoas, tamanho real do mapa (o do período, em metros) e, com `with_era`, a época.
static func data_for(period: Dictionary, with_era := false) -> String:
	var parts: PackedStringArray = []
	if _card(period).has("initialPopulation"):
		var people := int(_card(period).initialPopulation)
		parts.append("%d %s" % [people, "pessoa" if people == 1 else "pessoas"])
	parts.append("mapa de " + map_text(int(period.get("width", 0)), int(period.get("height", 0))))
	if with_era and era_for(period) != "":
		parts.append(era_for(period))
	return " · ".join(parts)


static func starts_with(period: Dictionary) -> String:
	var known := String(_card(period).get("startingTechnology", ""))
	return "" if known == "" else "Começa com: " + known


## A foto do lugar; sem arquivo (um período novo, um do jogador), o desenho.
static func photo(period: Dictionary) -> Texture2D:
	var path := PHOTOS % String(period.get("periodId", ""))
	if ResourceLoader.exists(path):
		return load(path)
	return picture(clampi(int(period.get("width", 10)) / 6, 2, 14), 3)


## #225: o tamanho do mapa numa unidade só, a de gente (metros), pela escala do motor (`Grid.cell_meters`, 1,5 m por célula).
## Antes o assistente dizia "mapa 20×20" (tabela do cliente), "70 por 70 terras" (servidor) e "64" (teto do editor) ao mesmo tempo.
static func meters(cells: int) -> int:
	return roundi(cells * Grid.cell_meters)


static func map_text(width: int, height: int) -> String:
	return "%d m × %d m" % [meters(width), meters(height)]


static func name_for(period: Dictionary) -> String:
	var card := _card(period)
	if String(card.get("name", "")) != "":
		return String(card.name)
	var source := String(period.get("source", ""))
	return source if source != "" else String(period.get("periodId", "Mundo")).replace("-", " ").capitalize()


static func era_for(period: Dictionary) -> String:
	var card := _card(period)
	return String(card.get("era", ""))


## Rótulo humano para uma quantidade de pessoas (o número aparece ao lado).
static func crowd_label(population: int) -> String:
	if population <= 60:
		return "Vila"
	if population <= 250:
		return "Cidade"
	return "Metrópole"


## Desenho 160x90: céu em degradê, dois morros, chão e `houses` casinhas com telhado (mais casas = lugar maior).
static func picture(houses: int, seed_value: int) -> ImageTexture:
	var w := 160
	var h := 90
	var image := Image.create(w, h, false, Image.FORMAT_RGBA8)
	var rng := RandomNumberGenerator.new()
	rng.seed = seed_value
	for y in h:
		var sky := Color("f3b77a").lerp(Color("3a4f86"), 1.0 - float(y) / h)
		for x in w:
			image.set_pixel(x, y, sky)
	for hill in 2:
		var cx := rng.randi_range(20, 140)
		var top := rng.randi_range(36, 52)
		var color := Color("4e7a4a") if hill == 0 else Color("5f8f4e")
		for x in w:
			var crest := top + int(pow(abs(x - cx) / 40.0, 2) * 14)
			for y in range(clampi(crest, 0, h), h):
				image.set_pixel(x, y, color)
	image.fill_rect(Rect2i(0, 70, w, 20), Color("6f9b52"))
	var count := clampi(houses, 1, 14)
	for i in count:
		var x := 8 + int(float(i) / count * 140) + rng.randi_range(-3, 3)
		var y := 58 + (i % 2) * 8 + rng.randi_range(0, 3)
		image.fill_rect(Rect2i(x, y, 10, 8), Color("e8dcc4"))
		image.fill_rect(Rect2i(x + 4, y + 4, 2, 4), Color("6b4a32"))
		for r in 5:
			image.fill_rect(Rect2i(x - 1 + r, y - 1 - r, 12 - r * 2, 1), Color("a4553a"))
	return ImageTexture.create_from_image(image)
