extends Control
## #227/#249: foco no interior. A casa é desenhada no próprio mundo, no lugar do prédio e na escala do mundo (mesma câmera, mesmo
## sol, mesmas unidades): não há SubViewport nem outra escala. O mundo NÃO some: a cidade segue desenhada, atualizada e com os deltas
## chegando (a rua continua visível e viva em volta da casa). Só o prédio em foco sai do desenho (a casa o substitui: telhado e
## andares acima do corpo ficam de fora, paredes do lado da câmera baixas ou translúcidas) e quem está dentro é desenhado pela casa.

const InteriorView := preload("res://Scenes/interior_view.gd")
const HouseFire := preload("res://Scenes/render/house_fire.gd")
const PartyWalls := preload("res://Scenes/render/party_walls.gd")

var interior_view
var active := false
var floor_label: Label
var floor_buttons := {} ## #1308: ▼ (-1) e ▲ (1) ao lado do rótulo, para quem observa trocar de andar com o mouse
var world: Node3D ## o mundo desenhado (WorldView): segue visível e vivo; só o prédio em foco sai do desenho
var covered_building := -1 ## #249: prédio do mundo que a casa em foco substitui (some do desenho enquanto ela está)
var eye_in_body: Callable = Callable() ## #598: verdadeiro com o olho no corpo (1ª pessoa assentada): a casa não esmaece nem corta nada perto dele

var slot_sources: Array = [] ## #595: quem empilha a base da tela (o HUD do jogador, o modo comprar): o primeiro visível diz onde o rótulo do andar fica (`floor_slot()`), acima do que ele ocupa

var popup_open: Callable = Callable() ## #658: verdadeiro com um popup aberto (a conversa): o rótulo do andar sai, como a faixa de teclas que ele acompanha

const HELP_BAND := 40.0 ## #595: px da base ocupados pela linha de ajuda do observador (o rótulo do andar fica acima, nunca sobre ela)

var house_fire: HouseFire = null ## #869: o incêndio da casa aberta, visto por dentro; só existe enquanto ela queima
var _source: Camera3D
var _daylight := 1.0


func _init() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	set_anchors_preset(Control.PRESET_FULL_RECT)
	interior_view = InteriorView.new()
	interior_view.beside_of = func(id: int) -> Dictionary: # #913: da store, que já tem a cidade quando o desenho dela ainda está chegando
		return PartyWalls.blind_in(id, world.store) if world != null and is_instance_valid(world) and "store" in world and world.store != null else {}
	add_child(interior_view)
	floor_label = Label.new()
	floor_label.visible = false
	floor_label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	floor_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	floor_label.add_theme_font_size_override("font_size", 22)
	floor_label.add_theme_constant_override("outline_size", 6) # #595: legível sobre o chão claro, como as outras dicas
	floor_label.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.85))
	add_child(floor_label)
	for step in [-1, 1]:
		var button := Button.new()
		button.text = "▲" if step > 0 else "▼"
		button.tooltip_text = "Andar de cima" if step > 0 else "Andar de baixo"
		button.focus_mode = Control.FOCUS_NONE
		button.set_anchors_preset(Control.PRESET_CENTER_RIGHT if step > 0 else Control.PRESET_CENTER_LEFT)
		button.grow_horizontal = Control.GROW_DIRECTION_BEGIN if step > 0 else Control.GROW_DIRECTION_END
		button.grow_vertical = Control.GROW_DIRECTION_BOTH
		button.pressed.connect(func() -> void: set_floor(interior_view.current_floor + step))
		floor_label.add_child(button)
		floor_buttons[step] = button
	dock_floor_label(null)


func enter(info: Dictionary, origin: Vector2i, labels, source_camera: Camera3D, building_type: int = -1, lodging_units: int = 0, building_id: int = -1) -> void:
	_source = source_camera
	interior_view.show_interior(info, origin, labels, building_type, lodging_units)
	covered_building = building_id
	active = true
	_cover_building()
	_update_floor_label()
	_sync_camera()


## O prédio do mundo some do desenho (a casa tomou o lugar dele); volta igual ao sair. O desenho do prédio pode ser refeito por delta
## com a casa em foco: a cada quadro garante que o novo nó também fica de fora.
func _cover_building() -> void:
	if covered_building < 0 or world == null or not is_instance_valid(world) or not ("buildings" in world):
		return
	var node = world.buildings.nodes.get(covered_building)
	if node != null and node.visible:
		node.visible = false
	_dim_lamps(covered_building, node)
	_show_fire()


## #869: a casa aberta em chamas mostra o fogo por dentro, e o desenho de fora dela sai. Sem fogo nela, nenhum nó.
func _show_fire() -> void:
	if not ("fires" in world) or world.fires == null:
		return
	world.fires.cover(covered_building)
	var burning: Dictionary = {}
	if active and world.store != null and not world.store.fires.is_empty():
		for fire in world.store.fires.values():
			if int(fire.building_id) == covered_building:
				burning = fire
				break
	if burning.is_empty():
		_drop_fire()
		return
	if house_fire == null:
		house_fire = HouseFire.new(interior_view)
		interior_view.add_child(house_fire)
		house_fire.set_daylight(_daylight)
	house_fire.set_inside(interior_view.immersive or (eye_in_body.is_valid() and bool(eye_in_body.call())))
	house_fire.show_fire(burning)


func _drop_fire() -> void:
	if house_fire != null:
		house_fire.queue_free()
		house_fire = null


func set_daylight(light: float) -> void:
	_daylight = light
	if house_fire != null:
		house_fire.set_daylight(light)


## #540: a luz do lampião da rua não entra na casa aberta.
func _dim_lamps(id: int, node) -> void:
	if not ("glow" in world.buildings):
		return
	var box: AABB = node.get_meta("box", AABB()) if node != null else AABB()
	world.buildings.glow.cover(id, Rect2(box.position.x, box.position.z, box.size.x, box.size.z))


func _uncover_building() -> void:
	_drop_fire()
	if world != null and is_instance_valid(world) and "fires" in world and world.fires != null:
		world.fires.cover(-1)
	if covered_building >= 0 and world != null and is_instance_valid(world) and "buildings" in world:
		var node = world.buildings.nodes.get(covered_building)
		if node != null:
			node.visible = true
		_dim_lamps(-1, null)
	covered_building = -1
	if world != null and is_instance_valid(world) and "npcs" in world:
		world.npcs.set_interior_hidden({})


## Ocupantes da casa (e seus nomes): o interior os desenha, o mundo deixa de desenhar o boneco da mesma pessoa (exceto o do corpo do
## jogador, que é a mesma figura nos dois e fica sempre à vista).
func sync_occupants(occupants: Array, names: Dictionary) -> void:
	interior_view.set_occupants(occupants)
	interior_view.apply_names(names)
	if world == null or not is_instance_valid(world) or not ("npcs" in world):
		return
	var hidden := {}
	for occupant in occupants:
		var id: int = int(occupant.npc.value) if occupant.npc is Dictionary else int(occupant.npc)
		if id != interior_view.guided_id:
			hidden[id] = true
	for id: int in interior_view.left_at:
		if not hidden.has(id):
			world.npcs.step_out(id, interior_view.left_at[id])
	world.npcs.set_interior_hidden(hidden)


## A câmera é a do mundo (a seleção projeta ocupantes e objetos com ela).
func camera() -> Camera3D:
	return _source


func leave() -> void:
	interior_view.immersive = false
	floor_label.visible = false
	_hidden_by_popup = false
	active = false
	interior_view.close() # #237: a casa sai do desenho de vez (antes ficava no lugar, escura, por cima do mundo)
	_uncover_building()


func set_floor(level: int) -> void:
	interior_view.set_floor(level)
	_update_floor_label()


## #595: o lugar do rótulo do andar. Sem `slot` (observador): centrado, logo acima da linha de ajuda. Com `slot` (`left`, `right`, `bottom`:
## offsets do HUD do jogador): na pilha dele, acima da faixa de teclas. A mesma regra para qualquer tamanho de janela: nada de número solto.
func dock_floor_label(slot) -> void:
	var left := -140.0
	var right := 140.0
	var anchor := 0.5
	var anchor_right := 0.5
	var bottom := -HELP_BAND
	if slot is Dictionary and not slot.is_empty():
		anchor = 0.0
		anchor_right = 1.0
		left = slot.left
		right = slot.right
		bottom = slot.bottom
	for step: int in floor_buttons:
		floor_buttons[step].visible = anchor == 0.5 # quem joga troca de andar pela escada
	floor_label.anchor_left = anchor
	floor_label.anchor_right = anchor_right
	floor_label.anchor_top = 1.0
	floor_label.anchor_bottom = 1.0
	floor_label.offset_left = left
	floor_label.offset_right = right
	floor_label.offset_bottom = bottom
	floor_label.offset_top = bottom
	floor_label.grow_vertical = Control.GROW_DIRECTION_BEGIN


func _slot() -> Dictionary:
	for source in slot_sources:
		if is_instance_valid(source) and source.visible:
			return source.floor_slot()
	return {}


func _update_floor_label() -> void:
	floor_label.visible = floor_label_wanted()
	floor_label.text = "Andar %d de %d" % [interior_view.current_floor + 1, interior_view.floor_count]
	floor_buttons[-1].disabled = interior_view.current_floor <= 0
	floor_buttons[1].disabled = interior_view.current_floor >= interior_view.floor_count - 1


## #246: casa de um andar não ganha "Andar 1 de 1" (cobria as dicas de teclas). #658: com um popup aberto (a conversa) também não: o rótulo
## ficava desenhado por cima da caixa da conversa, entre as respostas e o campo de escrever.
func floor_label_wanted() -> bool:
	return active and interior_view.floor_count > 1 and not _popup()


func _popup() -> bool:
	return popup_open.is_valid() and bool(popup_open.call())


var _hidden_by_popup := false ## #658: o rótulo saiu por causa do popup (volta quando ele fecha)


## #658: o popup abriu ou fechou com a casa em foco: o rótulo sai e volta com ele (o resto do tempo quem manda é `_update_floor_label`).
func _follow_popup() -> void:
	var popup := _popup()
	if popup and floor_label.visible:
		floor_label.visible = false
		_hidden_by_popup = true
	elif not popup and _hidden_by_popup:
		_hidden_by_popup = false
		_update_floor_label()


func _process(_delta: float) -> void:
	if active:
		_follow_popup()
		dock_floor_label(_slot())
		_cover_building()
		_sync_camera()


func _sync_camera() -> void:
	if not is_inside_tree() or _source == null or not is_instance_valid(_source) or not _source.is_inside_tree():
		return
	interior_view.set_view_direction(_source.global_transform.basis.z)
	interior_view.update_ceiling(_source.global_position.y)
	if eye_in_body.is_valid() and bool(eye_in_body.call()) and interior_view.immersive:
		# #598: o esmaecer de perto (parede a menos de 0,75 m some, a da frente fica 88% translúcida) e o corte são da câmera de fora; no olho
		# do corpo a parede e o móvel são de verdade (o olho fica fora deles: `CameraRig.clear_of_walls`). O ramo não imersivo do
		# `update_near` deixa tudo opaco e inteiro uma vez (depois não faz nada); a imersão volta no mesmo quadro (forro e paredes altas seguem).
		interior_view.immersive = false
		interior_view.update_near(_source.global_position)
		interior_view.immersive = true
		return
	interior_view.update_near(_source.global_position)
