extends RefCounted
## #237: a troca cidade ↔ mundo enquanto o jogador anda com o corpo. O cliente sabe onde o corpo está (a posição fina que o motor
## confirma) e onde ficam os limites das cidades, então pede o escopo certo assim que o corpo cruza a borda, em vez de esperar o
## corpo sumir do desenho (600 ms) e perguntar à ficha. E, enquanto o boneco não está no escopo desenhado, a câmera segue um
## ponto de apoio na posição fina do corpo (sem subir "aguardando corpo" nem congelar).

const Grid := preload("res://Scenes/grid.gd")

const ENTER_MARGIN := 1 ## células para dentro da borda para entrar na cidade (a saída é na própria borda: histerese de uma célula)
const HANDOVER_CELLS := 0.35 ## o boneco novo só recebe a câmera quando está a menos disto do ponto de apoio
const ASK_EVERY_MS := 1500 ## o mesmo pedido de escopo não se repete antes disto

var _asked_ms := -10000
var _sample_at := -1
var _sample_fine := Vector2.INF
var anchor: Node3D = null ## o ponto de apoio da câmera (nulo enquanto o boneco do corpo existe)


## O escopo que a posição fina do corpo pede agora: ["City", id], ["World", ""] ou [] (o atual serve). `kind` é o escopo desenhado,
## `city` o snapshot da cidade em foco, `cities` os marcadores do mundo ({id: {bounds: Rect2i}}). `reach` (#956) é até quantas células além
## da borda o motor ainda manda o corpo no retrato da cidade: até lá a vila segue desenhada; dentro de outra cidade, ou além do alcance e perto de outra, vale a outra.
static func wanted(kind: String, fine: Vector2, city: Dictionary, cities: Dictionary, reach: int = 0) -> Array:
	if fine == Vector2.INF:
		return []
	var cell := Vector2i(floori(fine.x), floori(fine.y))
	if kind == "City":
		var bounds = city.get("bounds")
		if bounds is Rect2i and bounds.size != Vector2i.ZERO and not bounds.has_point(cell):
			var other := _city_at(cell, cities, 0) if reach > 0 else ""
			if other != "" and other != String(city.get("id", "")):
				return ["City", other]
			if not bounds.grow(reach).has_point(cell):
				var next := _city_at(cell, cities, reach) if reach > 0 else "" # entre duas cidades próximas, passa direto de uma à outra
				return ["City", next] if next != "" else ["World", ""]
	elif kind == "World":
		var inside := _city_at(cell, cities, 0)
		var near := inside if inside != "" or reach == 0 else _city_at(cell, cities, reach)
		if near != "":
			return ["City", near]
	return []


## A cidade cujo limite, alargado em `grow` e recuado da margem de entrada, contém a célula ("" = nenhuma).
static func _city_at(cell: Vector2i, cities: Dictionary, grow: int) -> String:
	var first := ""
	for id in cities:
		var bounds = cities[id].get("bounds")
		if bounds is Rect2i and bounds.size != Vector2i.ZERO and bounds.grow(grow - ENTER_MARGIN).has_point(cell):
			if first == "" or String(id) < first:
				first = String(id)
	return first


## Amostra a posição realmente desenhada. Assim também prevê no voo e quando outro corpo transporta o jogador.
func preview(now: int, kind: String, fine: Vector2, city: Dictionary, cities: Dictionary, reach: int) -> Array:
	if fine == Vector2.INF:
		_sample_at = -1
		_sample_fine = Vector2.INF
		return []
	if _sample_at >= 0 and now - _sample_at < 250:
		return []
	var elapsed := now - _sample_at
	var move := fine - _sample_fine
	_sample_at = now
	_sample_fine = fine
	if elapsed > 1000 or not move.is_finite() or move.length_squared() < 0.0025:
		return []
	return ahead(kind, fine, (move * (1250.0 / elapsed)).limit_length(64.0), city, cities, reach)


static func ahead(kind: String, fine: Vector2, motion: Vector2, city: Dictionary, cities: Dictionary, reach: int) -> Array:
	if motion == Vector2.ZERO:
		return []
	# No máximo oito pontos. Amostrar em ordem evita pedir o mundo além de uma cidade já no caminho.
	var steps := clampi(ceili(motion.length() / 8.0), 1, 8)
	for step in range(1, steps + 1):
		var next := wanted(kind, fine + motion * (float(step) / steps), city, cities, reach)
		if not next.is_empty():
			return next
	return []


## Já pode pedir o escopo? (um pedido por ASK_EVERY_MS; marca o instante quando devolve true)
func may_ask(now_ms: int) -> bool:
	if now_ms - _asked_ms < ASK_EVERY_MS:
		return false
	_asked_ms = now_ms
	return true


## O ponto de apoio, posto na posição fina do corpo (células) à altura `height`, com a escala `body_scale` do último boneco; criado sob `parent` na primeira vez.
func hold_at(parent: Node, fine: Vector2, height: float, body_scale: Vector3 = Vector3.ONE) -> Node3D:
	if anchor == null or not is_instance_valid(anchor):
		anchor = Node3D.new()
		anchor.name = "BodyAnchor"
		parent.add_child(anchor)
	anchor.position = Vector3(fine.x * Grid.CELL, height, fine.y * Grid.CELL)
	anchor.scale = body_scale # a câmera mede o olho pela escala do corpo (criança, adulto): o ponto de apoio tem a do último boneco
	return anchor


## O boneco voltou (ou a posse acabou): o ponto de apoio sai.
func release() -> void:
	if anchor != null and is_instance_valid(anchor):
		anchor.queue_free()
	anchor = null
