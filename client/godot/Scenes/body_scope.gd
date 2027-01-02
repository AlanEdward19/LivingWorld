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
	var ids: Array = cities.keys()
	ids.sort()
	for id in ids:
		var bounds = cities[id].get("bounds")
		if bounds is Rect2i and bounds.size != Vector2i.ZERO and bounds.grow(grow - ENTER_MARGIN).has_point(cell):
			return String(id)
	return ""


# --- #1616: a cidade à frente entra antes do limite ------------------------------------------------------------------------------------------

const LEAD_S := 4.0 ## a quantos segundos da borda, no passo de agora, a cidade à frente vira a desenhada
const SENT_EXTRA := 8 ## células além de `reach` a que o motor ainda manda o corpo no retrato dela (o servidor dá 16)
const PEEK_S := 7.0 ## e a quantos se pede o retrato dela, se o motor não o mandou junto com o de cá
const PEEK_CELLS := 180.0
const PEEK_EVERY_MS := 12000
const JUMP := 500.0 ## células por segundo: acima disto foi salto (entrou noutro corpo, acordou em casa), não passo

var way := Vector2.ZERO ## para onde o corpo vai NA TELA, em células por segundo (a pé, no carro, correndo ou voando)
var _at := Vector2.INF
var _peeked: Dictionary = {} ## cidade -> quando se pediu


## O corpo foi visto em `at` (células) depois de `delta` segundos.
func moved(at: Vector2, delta: float) -> void:
	if delta <= 0.0:
		return
	var step := (at - _at) / delta if _at != Vector2.INF and at != Vector2.INF else Vector2.INF
	_at = at
	if step == Vector2.INF or step.length() > JUMP:
		way = Vector2.ZERO
	else:
		way = way.lerp(step, 1.0 - exp(-delta / 0.25))


## A primeira cidade que não é a de onde o corpo está, no caminho de `seconds` à frente e até `most` células ("" = nenhuma).
static func ahead(fine: Vector2, going: Vector2, cities: Dictionary, seconds: float, most: float) -> String:
	var far := minf(going.length() * seconds, most)
	if fine == Vector2.INF or far < 0.5:
		return ""
	var here := _city_at(Vector2i(fine.floor()), cities, 0)
	var dir := going.normalized()
	var walked := 0.0
	while walked < far:
		walked = minf(walked + 4.0, far)
		var city := _city_at(Vector2i((fine + dir * walked).floor()), cities, 0)
		if city != "" and city != here:
			return city
	return ""


## O escopo de quem anda: como `wanted`, mas a cidade à frente entra antes de ele chegar, e não se volta à de trás enquanto o rumo é o dela.
static func wanted_going(kind: String, fine: Vector2, going: Vector2, city: Dictionary, cities: Dictionary, reach: int) -> Array:
	var next := ahead(fine, going, cities, LEAD_S, float(reach + SENT_EXTRA)) if reach > 0 else ""
	if next == "":
		return wanted(kind, fine, city, cities, reach)
	return [] if kind == "City" and next == String(city.get("id", "")) else ["City", next]


## A cidade a pedir já, por quem vai para ela e ainda não a tem (`known` = as que vieram com o retrato); "" = nenhuma.
func peek(fine: Vector2, current: String, cities: Dictionary, known: Dictionary, now_ms: int) -> String:
	var next := ahead(fine, way, cities, PEEK_S, PEEK_CELLS)
	if next == "" or next == current or known.has(next) or now_ms - int(_peeked.get(next, -PEEK_EVERY_MS)) < PEEK_EVERY_MS:
		return ""
	_peeked[next] = now_ms
	return next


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
