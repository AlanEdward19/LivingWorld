extends RefCounted
## Ilustração de cada lugar no Novo mundo, desenhada por código (sem arquivo de imagem): céu, morros e tantas casinhas
## quanto o lugar costuma ter. Nome, época, descrição e números vêm do cartão que o servidor manda em `GET /periods`
## (AD-175); sem cartão (API antiga), só o nome do cadastro e o tamanho do mapa.
const NAME_START: Array[String] = ["Al", "Bel", "Cor", "Dra", "El", "Fen", "Gar", "Hel", "Is", "Kor", "Lum", "Mor", "Nor", "Or", "Tar", "Val"]
const NAME_END: Array[String] = ["dor", "ia", "heim", "mar", "ria", "thal", "vik", "wen", "land", "gard", "mere", "ton"]
const Grid := preload("res://Scenes/grid.gd")


static func random_name(rng: RandomNumberGenerator) -> String:
	return NAME_START[rng.randi() % NAME_START.size()] + NAME_END[rng.randi() % NAME_END.size()]


## Texto do cartão: a descrição do servidor e, embaixo, pessoas e o tamanho real do mapa (o do período, em metros).
static func line_for(period: Dictionary) -> String:
	var card: Dictionary = period.get("card", {}) if period.get("card") is Dictionary else {}
	var description := String(card.get("description", ""))
	var area := map_text(int(period.get("width", 0)), int(period.get("height", 0)))
	if description == "":
		description = "Um lugar pronto para ganhar vida."
	if not card.has("initialPopulation"):
		return "%s\nMapa de %s" % [description, area]
	var people := int(card.initialPopulation)
	return "%s\n%d %s · mapa de %s" % [description, people, "pessoa" if people == 1 else "pessoas", area]


## #225: o tamanho do mapa numa unidade só, a de gente (metros), pela escala do motor (`Grid.cell_meters`, 1,5 m por célula).
## Antes o assistente dizia "mapa 20×20" (tabela do cliente), "70 por 70 terras" (servidor) e "64" (teto do editor) ao mesmo tempo.
static func meters(cells: int) -> int:
	return roundi(cells * Grid.cell_meters)


static func map_text(width: int, height: int) -> String:
	return "%d m × %d m" % [meters(width), meters(height)]


static func name_for(period: Dictionary) -> String:
	var card: Dictionary = period.get("card", {}) if period.get("card") is Dictionary else {}
	if String(card.get("name", "")) != "":
		return String(card.name)
	var source := String(period.get("source", ""))
	return source if source != "" else String(period.get("periodId", "Mundo")).replace("-", " ").capitalize()


static func era_for(period: Dictionary) -> String:
	var card: Dictionary = period.get("card", {}) if period.get("card") is Dictionary else {}
	return String(card.get("era", ""))


## A época, quando todos os lugares oferecidos são da mesma (hoje: os três tamanhos de aldeia); "" se variam ou faltam.
static func shared_era(periods: Array) -> String:
	var eras := {}
	for period in periods:
		eras[era_for(period)] = true
	return String(eras.keys()[0]) if eras.size() == 1 else ""


## Rótulo humano para uma quantidade de pessoas (o número aparece ao lado).
static func crowd_label(population: int) -> String:
	if population <= 60:
		return "Vila pequena"
	if population <= 250:
		return "Vila"
	return "Cidade"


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
