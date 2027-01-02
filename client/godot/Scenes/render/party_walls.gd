extends RefCounted
## #845: a casa geminada. De quem é cada célula da cidade desenhada, as células de vizinho em volta de um prédio e o corte do que sairia
## por cima delas: o telhado acaba na parede (`flush`, lido por `house_forms.gd`) e a viga, o rodapé ou a veneziana também (`trim`).
## Só na hora de desenhar: nada por quadro. Quem encosta num prédio que nasce, muda de planta ou sai é devolvido por `put` e `drop`.

const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const Forms := preload("res://Scenes/render/house_forms.gd")
const Dress := preload("res://Scenes/render/building_dress.gd")
const NpcLook := preload("res://Scenes/npc_look.gd")
const Country := preload("res://Scenes/render/country_front.gd") ## #1369
const Tower := preload("res://Scenes/render/tower_front.gd") ## #1369
const Grid := preload("res://Scenes/grid.gd")

const SIDES: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]

const INSET := 0.002 ## a peça cortada para um fio antes da linha: por trás da face da parede, sem brigar com ela na tela
const SLACK := 0.001
const WHOLE := "whole_front" ## #1369: meta da fachada feita numa malha só (`country_kit.gd`): cortar a caixa dela encolheria a frente inteira
const PANEL := 0.3 ## peça comprida que sobrou com menos que isto de fundo: o friso do painel geminado, todo dentro da parede

var _owner: Dictionary = {} ## célula -> id do prédio
var _plans: Dictionary = {} ## id -> {cell, footprint, cells, box: Rect2i}


## Guarda a planta do prédio. Devolve {id: true} dos vizinhos de antes e de agora; vazio se a planta é a mesma.
func put(id: int, info: Dictionary) -> Dictionary:
	var known: Dictionary = _plans.get(id, {})
	if not known.is_empty() and known.cell == info.cell and (is_same(known.footprint, info.footprint) or known.footprint == info.footprint):
		return {}
	var touched := drop(id)
	if info.footprint.is_empty(): # sem planta ainda (canteiro no lugar): não corta ninguém
		return touched
	var cells := {}
	var lo: Vector2i = info.cell + info.footprint[0].cell
	var hi := lo
	for entry in info.footprint:
		var at: Vector2i = info.cell + entry.cell
		cells[at] = true
		_owner[at] = id
		lo = lo.min(at)
		hi = hi.max(at)
	_plans[id] = {"cell": info.cell, "footprint": info.footprint, "cells": cells, "box": Rect2i(lo, hi - lo + Vector2i.ONE)}
	touched.merge(_ids(id))
	return touched


func drop(id: int) -> Dictionary:
	if not _plans.has(id):
		return {}
	var touched := _ids(id)
	for cell in _plans[id].cells:
		if _owner.get(cell) == id:
			_owner.erase(cell)
	_plans.erase(id)
	return touched


func owner_of(cell: Vector2i) -> int:
	return _owner.get(cell, -1)


func clear() -> void:
	_owner.clear()
	_plans.clear()


func _ids(id: int) -> Dictionary:
	var out := {}
	for other in around(id).values():
		out[other] = true
	return out


## As células de outros prédios encostadas neste, de lado ou pela quina: célula -> id. Vazio = casa isolada.
func around(id: int) -> Dictionary:
	var out := {}
	if not _plans.has(id):
		return out
	var cells: Dictionary = _plans[id].cells
	var box: Rect2i = _plans[id].box
	if cells.size() == box.get_area(): # planta retangular (quase todas): só a volta dela
		for x in range(box.position.x - 1, box.end.x + 1):
			for y: int in [box.position.y - 1, box.end.y]:
				if _owner.has(Vector2i(x, y)):
					out[Vector2i(x, y)] = _owner[Vector2i(x, y)]
		for y in range(box.position.y, box.end.y):
			for x: int in [box.position.x - 1, box.end.x]:
				if _owner.has(Vector2i(x, y)):
					out[Vector2i(x, y)] = _owner[Vector2i(x, y)]
		return out
	for cell: Vector2i in cells:
		for x in range(-1, 2):
			for y in range(-1, 2):
				var next := cell + Vector2i(x, y)
				if not cells.has(next) and _owner.has(next):
					out[next] = _owner[next]
	return out


## #913: o mesmo que `around`, tirado só das plantas da store (`buildings`), sem depender do que já foi desenhado: a casa vista de dentro
## pergunta uma vez, ao abrir. A planta é uma peça só (retângulo ou L do motor): com `n` células, nenhuma fica a `n` ou mais da primeira;
## só as plantas de quem pode alcançar a casa são lidas.
static func near(id: int, buildings: Dictionary) -> Dictionary:
	var out := {}
	var info: Dictionary = buildings.get(id, {})
	if info.get("footprint", []).is_empty():
		return out
	var cells := {}
	var box := Rect2i(info.cell + info.footprint[0].cell, Vector2i.ONE)
	for entry in info.footprint:
		cells[info.cell + entry.cell] = true
		box = box.merge(Rect2i(info.cell + entry.cell, Vector2i.ONE))
	for other in buildings:
		var plan: Array = buildings[other].footprint
		if int(other) == id or plan.is_empty() or not box.grow(plan.size()).has_point(buildings[other].cell + plan[0].cell):
			continue
		for entry in plan:
			var at: Vector2i = buildings[other].cell + entry.cell
			if box.grow(1).has_point(at) and not cells.has(at) and touches(at, cells):
				out[at] = int(other)
	return out


## A forma (`house_forms.gd`) do prédio de planta retangular, com `form` = `Dress.body_of` do estado dele.
static func made_of(info: Dictionary, form: Dictionary, span: Vector2i) -> Dictionary:
	if not form.has("country"):
		Country.fit(info, form)
	var country: Dictionary = form.country
	if not country.is_empty(): # #1369: o telhado é o da peça da cidade pequena
		return Forms.shape(country.roof if country.roof != "" else "flat", span, info.floors, Grid.floor_height(), float(country.pitch) * minf(span.x, span.y), Grid.units(1.0), int(info.id))
	var home: bool = form.style == "dwelling" or (form.style == "" and info.type == -1) # #540: casa varia de forma; o resto, a altura da função
	var shape_name := "flat" if Tower.takes(info, form) else Forms.pick(int(info.id), String(form.style), info.type == -1, span.x * span.y, info.floors, NpcLook.era)
	if home and form.roof != null and shape_name == "thatched": # #218: quem refez o telhado com técnica largou a palha
		shape_name = "cottage"
	if home and String(form.get("roof_form", "")) in Forms.FORMS: # #1365: o telhado que o morador escolheu
		shape_name = form.roof_form
	return Forms.shape(shape_name, span, info.floors, Grid.floor_height(), 0.0 if home else float(form.pitch), Grid.units(1.0), int(info.id), Dress.Looks.full_top(form, info.floors))


## A planta guardada do prédio ({cell, footprint, cells, box}); vazio se ainda não veio.
func plan_of(id: int) -> Dictionary:
	return _plans.get(id, {})


## #308: a altura do patamar do prédio (a célula é a mesma com que o desenho o sobe); 0 no mundo plano.
static func level_of(info: Dictionary) -> float:
	return Grid.lift_of(info.cell + (info.footprint[0].cell if not info.footprint.is_empty() else Vector2i.ZERO))


## #965: o que a altura de um prédio deve à forma dele, para saber que janela do vizinho ele cobre: {lo, span, height, made} (`made` vazio =
## planta recortada, de parede inteira) e de que ela saiu (`still`). O canteiro vale pela casa pronta: a janela que ela vai tapar não some a
## cada décimo da obra. `plan` = `plan_of`, se já há: poupa medir a planta de novo.
static func stand(info: Dictionary, state: Dictionary, plan: Dictionary = {}) -> Dictionary:
	if info.footprint.is_empty():
		return {}
	var box: Rect2i
	if not plan.is_empty() and plan.cell == info.cell and is_same(plan.footprint, info.footprint):
		box = plan.box
	else:
		box = Rect2i(info.cell + info.footprint[0].cell, Vector2i.ONE)
		for entry in info.footprint:
			box = box.merge(Rect2i(info.cell + entry.cell, Vector2i.ONE))
	var form := Dress.body_of(state)
	var full: bool = info.footprint.size() == box.get_area()
	return {"lo": box.position, "span": box.size, "height": info.floors * Grid.floor_height(), "plain": info.get("walls", []).is_empty(),
		"made": made_of(info, form, box.size) if full else {}, "lift": level_of(info), "cell": info.cell, "footprint": info.footprint, "type": info.type, "style": form.style, "roof": Dress.roof_craft(state), "look": Dress.Looks.key(state), "era": NpcLook.era}


## A forma guardada (`stand`) ainda é a deste prédio? Poupa refazê-la a cada desenho.
static func still(known: Dictionary, info: Dictionary, style: String, roof := 0, look := "") -> bool:
	return not known.is_empty() and known.cell == info.cell and is_same(known.footprint, info.footprint) and known.type == info.type and known.style == style and known.roof == roof and String(known.get("look", "")) == look \
		and known.height == info.floors * Grid.floor_height() and known.plain == info.get("walls", []).is_empty() and known.era == NpcLook.era and known.lift == level_of(info)


## Até onde o prédio `other` (`stand`) sobe no trecho da divisa em frente à janela: a parede, a empena e a espessura do telhado. Beiral
## não há: o telhado dele acaba na parede do lado colado (`flush`). `cell` = a célula dele na divisa; `out` = o lado que dá para a janela.
static func top_at(other: Dictionary, cell: Vector2i, out: Vector2i) -> float:
	var made: Dictionary = other.made
	if made.is_empty():
		return other.height
	var at := Vector2(cell - other.lo) + Vector2(0.5, 0.5) + Vector2(out) * 0.5 - Vector2(other.span) / 2.0
	var u := at.x if made.axis_x else at.y
	var v := at.y if made.axis_x else -at.x # a malha gira: x -> z, z -> -x
	var reach := Grid.units(Grid.window_meters) / 2.0 if (out.x != 0) == bool(made.axis_x) else 0.0 # na empena, a largura da janela
	var rise := 0.0
	for point: Vector2 in made.profile:
		rise = maxf(rise, Forms.roof_at(made, u, clampf(point.x, v - reach, v + reach)))
	var top: float = made.wall_top + rise + made.thick * (2.4 if made.form == "flat" else 1.0)
	return maxf(top, other.height) if other.plain else top


## As janelas que o vizinho tapa, por fora e por dentro da casa: (célula, lado) da divisa, num `Vector4i` -> o primeiro andar com a janela
## livre (o peitoril acima do vizinho). `beside` = `around` ou `near`; `stand_of` = id -> `stand` ({} = não se sabe: tapa todos); `cells` =
## as células da casa, se já há (`plan_of`). O telhado só é medido célula a célula na empena em que o andar depende do ponto.
static func blind(info: Dictionary, beside: Dictionary, stand_of: Callable, cells: Dictionary = {}) -> Dictionary:
	var out := {}
	if beside.is_empty():
		return out
	if cells.is_empty():
		cells = {}
		for entry in info.footprint:
			cells[info.cell + entry.cell] = true
	var floors: int = info.floors
	var level := level_of(info)
	var whole := {} # (dono, lado) -> o primeiro andar livre naquele lado inteiro; -1 = muda de célula para célula
	var rises := {} # dono -> quanto o patamar dele está acima do desta casa
	for cell: Vector2i in beside:
		for side in SIDES:
			if not cells.has(cell + side):
				continue
			var face := Vector3i(beside[cell], side.x, side.y)
			if not rises.has(face.x): # lido agora, não o guardado em `stand`: o motor pode ter nivelado um lote desde então
				var other: Dictionary = stand_of.call(face.x)
				rises[face.x] = 0.0 if other.is_empty() else level_of(other) - level
			if not whole.has(face):
				whole[face] = _free_side(stand_of.call(face.x), side, floors, rises[face.x])
			var free: int = whole[face]
			if free < 0:
				free = _free_level(top_at(stand_of.call(face.x), cell, side) + rises[face.x], floors)
			out[Vector4i(cell.x + side.x, cell.y + side.y, -side.x, -side.y)] = free
	return out


static func _free_level(top: float, floors: int) -> int:
	return clampi(ceili((top - Grid.units(Grid.window_sill_meters)) / Grid.floor_height() - SLACK), 0, floors)


## O primeiro andar livre do lado `out` inteiro do prédio `other`, ou -1 se a empena o cobre mais num ponto que noutro.
## `rise` = o patamar dele menos o desta casa (#308).
static func _free_side(other: Dictionary, out: Vector2i, floors: int, rise: float) -> int:
	if other.is_empty():
		return floors
	var made: Dictionary = other.made
	if made.is_empty():
		return _free_level(other.height + rise, floors)
	var low := 0.0
	var high := 0.0
	if made.form != "hipped": # de quatro quedas: o telhado desce até a parede em todos os lados
		if (out.x != 0) == bool(made.axis_x):
			high = made.rise
		else: # o beiral: a altura é a da ponta do perfil (a malha gira: x -> z, z -> -x)
			var before: bool = (out.y if made.axis_x else -out.x) < 0
			low = made.profile[0 if before else made.profile.size() - 1].y
			high = low
	var base: float = made.wall_top + made.thick * (2.4 if made.form == "flat" else 1.0)
	var least: float = other.height if other.plain else 0.0
	var free := _free_level(maxf(base + low, least) + rise, floors)
	return free if free == _free_level(maxf(base + high, least) + rise, floors) else -1


## `blind` direto da store, para a casa vista de dentro.
static func blind_in(id: int, store) -> Dictionary:
	if not store.buildings.has(id):
		return {}
	return blind(store.buildings[id], near(id, store.buildings), func(other: int) -> Dictionary:
		return stand(store.buildings[other], store.building_states.get(other, {})))


## A célula encosta num vizinho (`beside` = `around`)?
static func touches(cell: Vector2i, beside: Dictionary) -> bool:
	for x in range(-1, 2):
		for y in range(-1, 2):
			if beside.has(cell + Vector2i(x, y)):
				return true
	return false


## Os lados sem beiral do telhado retangular (`lo` e `span` em células), em bits do eixo da malha de `house_forms.gd`: 1 = -x (cumeeira),
## 2 = +x, 4 = -z (vão), 8 = +z. Quem só toca a quina tira os dois lados dela (os beirais se cruzariam na rua). A casa de quatro águas
## que perde um lado pela quina, ou sem arestas de parede do motor (`plain`), perde os quatro: o recorte lhe custaria triângulos a mais.
static func flush(made: Dictionary, lo: Vector2i, span: Vector2i, beside: Dictionary, plain: bool) -> int:
	if beside.is_empty():
		return 0
	var east := false
	var west := false
	var south := false
	var north := false
	for cell: Vector2i in beside:
		var in_x := cell.x >= lo.x and cell.x < lo.x + span.x
		var in_y := cell.y >= lo.y and cell.y < lo.y + span.y
		east = east or (in_y and cell.x >= lo.x + span.x)
		west = west or (in_y and cell.x < lo.x)
		south = south or (in_x and cell.y >= lo.y + span.y)
		north = north or (in_x and cell.y < lo.y)
	var corner := false
	for sx: int in [-1, 1]:
		for sy: int in [-1, 1]:
			var at := Vector2i(lo.x + span.x if sx > 0 else lo.x - 1, lo.y + span.y if sy > 0 else lo.y - 1)
			var owner: int = beside.get(at, -1)
			if owner < 0 or owner == beside.get(at - Vector2i(sx, 0), -1) or owner == beside.get(at - Vector2i(0, sy), -1):
				continue # o dono da quina também está ao lado: a parede dele junto da nossa já não tem beiral
			corner = corner or not ((east if sx > 0 else west) and (south if sy > 0 else north))
			east = east or sx > 0
			west = west or sx < 0
			south = south or sy > 0
			north = north or sy < 0
	if made.form == "hipped" and (corner or plain):
		return 15
	if made.axis_x:
		return (1 if west else 0) | (2 if east else 0) | (4 if north else 0) | (8 if south else 0)
	return (1 if north else 0) | (2 if south else 0) | (4 if east else 0) | (8 if west else 0) # a malha gira: x -> z, z -> -x


## Corta as peças já postas em `root` na linha de cada vizinho: a que fica do lado de lá sai, a que só passa um pouco encolhe (caixa)
## ou chega para dentro (redonda, inclinada para lá). O telhado já nasce cortado. Sem peça nova; o que some são triângulos a menos.
static func trim(root: Node3D, beside: Dictionary) -> void:
	if beside.is_empty():
		return
	var moved := false
	for piece: MeshInstance3D in root.find_children("*", "MeshInstance3D", true, false):
		var name := String(piece.name).trim_prefix("@")
		if piece.has_meta(WHOLE) or name.begins_with("Roof") and not name.begins_with("RoofBeam"):
			continue
		moved = _trim_piece(piece, beside) or moved
	if not moved:
		return
	if root.has_meta("windows"):
		root.set_meta("windows", (root.get_meta("windows") as Array).filter(func(w) -> bool: return is_instance_valid(w)))
	var dress := root.get_node_or_null("Dress") as Node3D
	if dress != null and root.has_meta("props"):
		root.set_meta("props", LampPosts.ground_rects(dress))
	if root.has_meta("lamp_posts"):
		root.set_meta("lamp_posts", PackedVector2Array(Array(root.get_meta("lamp_posts")).filter(func(at: Vector2) -> bool: return not beside.has(Vector2i(at.floor())))))


static func _trim_piece(piece: MeshInstance3D, beside: Dictionary) -> bool:
	var boxy: bool = piece.mesh is BoxMesh or piece.mesh is ArrayMesh
	var shape := piece.mesh.get_aabb()
	var box := piece.transform * shape
	var moved := false
	for x in range(floori(box.position.x + SLACK), floori(box.end.x - SLACK) + 1):
		for z in range(floori(box.position.z + SLACK), floori(box.end.z - SLACK) + 1):
			if not beside.has(Vector2i(x, z)):
				continue
			# quanto a peça entra na célula por cada lado; o menor diz de que parede ela sai
			var cuts := [box.end.x - x, x + 1.0 - box.position.x, box.end.z - z, z + 1.0 - box.position.z]
			var least: float = cuts.min()
			if least <= SLACK:
				continue # já saiu com o corte de uma célula ao lado
			var side: int = cuts.find(least)
			var axis: int = Vector3.AXIS_X if side < 2 else Vector3.AXIS_Z
			var other: int = Vector3.AXIS_Z if side < 2 else Vector3.AXIS_X
			var left: float = box.size[axis] - least - INSET
			var own := _own_axis(piece, axis) if boxy else -1
			if least > box.size[axis] / 2.0 + SLACK or left <= INSET or (boxy and left < PANEL and box.size[other] > 0.9):
				piece.get_parent().remove_child(piece)
				piece.free()
				return true
			var inward := -1.0 if side % 2 == 0 else 1.0
			if own >= 0:
				piece.scale[own] *= left / box.size[axis]
				piece.position[axis] += inward * (least + INSET) / 2.0
			else:
				piece.position[axis] += inward * (least + INSET)
			box = piece.transform * shape
			moved = true
	return moved


## O eixo da própria peça que está sobre o eixo `axis` do mundo (o toldo gira e se inclina, mas continua reto ao longo da fachada); -1 = nenhum.
static func _own_axis(piece: MeshInstance3D, axis: int) -> int:
	for own in 3:
		if absf(piece.basis[own].normalized()[axis]) > 0.9999:
			return own
	return -1
