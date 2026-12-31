extends RefCounted
## #1190: a lista de ações que abre de um botão só (o ☰ da barra e o "Mais" da ficha). Cada item é um dicionário:
##   {id, text, run: Callable}  e, quando servir: key (tecla que faz o mesmo), on (bool: item de ligar e desligar),
##   off (texto do motivo: item apagado), items (submenu) ou {line: true} (um traço).
## A lista nasce ao abrir e some ao fechar: fechada, não há nó nem conta por quadro. Setas, Enter e Esc andam nela, e no controle o
## direcional, A e B (as ações `ui_*` do próprio Godot).


## Abre a lista colada ao botão `from` (abaixo dele, dentro da tela). Devolve o PopupMenu aberto.
static func open(from: Control, entries: Array) -> PopupMenu:
	var popup := build(entries)
	popup.name = "ActionMenu"
	from.add_child(popup)
	popup.popup_hide.connect(popup.queue_free)
	popup.reset_size()
	var rect := from.get_global_rect()
	var view := from.get_viewport_rect().size
	var size := Vector2(popup.get_contents_minimum_size()).max(Vector2(popup.size))
	var at := Vector2(clampf(rect.end.x - size.x, 8.0, maxf(view.x - size.x - 8.0, 8.0)), rect.end.y + 4.0)
	if at.y + size.y > view.y - 8.0:
		at.y = maxf(rect.position.y - size.y - 4.0, 8.0) if rect.position.y > view.y * 0.5 else maxf(view.y - size.y - 8.0, 8.0)
	popup.popup(Rect2i(Vector2i(at), Vector2i(size)))
	popup.set_focused_item(first(entries))
	return popup


## O primeiro item que dá para escolher: quem abre pela tecla ou pelo controle já está nele.
static func first(entries: Array) -> int:
	for i in entries.size():
		if not entries[i].has("line") and String(entries[i].get("off", "")) == "":
			return i
	return -1


static func build(entries: Array) -> PopupMenu:
	var popup := PopupMenu.new()
	for i in entries.size():
		var entry: Dictionary = entries[i]
		if entry.has("line"):
			popup.add_separator()
			continue
		if entry.has("items"):
			popup.add_submenu_node_item(entry.text, build(entry.items))
		elif entry.has("on"):
			popup.add_check_item(entry.text)
			popup.set_item_checked(i, bool(entry.on))
		else:
			popup.add_item(entry.text)
		if int(entry.get("key", 0)) != KEY_NONE and int(entry.key) < 1 << 28: # do teclado; botão do mouse não é atalho de menu
			popup.set_item_accelerator(i, entry.key)
		var off := String(entry.get("off", ""))
		if off != "":
			popup.set_item_disabled(i, true)
		var tip := off if off != "" else String(entry.get("tip", ""))
		if tip != "":
			popup.set_item_tooltip(i, tip)
	popup.index_pressed.connect(func(index: int): _run(entries[index]))
	return popup


static func _run(entry: Dictionary) -> void:
	if entry.has("run"):
		entry.run.call()


## O item `id`, também dentro dos submenus; {} se a lista não o tem agora.
static func find(entries: Array, id: String) -> Dictionary:
	for entry in entries:
		if String(entry.get("id", "")) == id:
			return entry
		if entry.has("items"):
			var inner := find(entry.items, id)
			if not inner.is_empty():
				return inner
	return {}


## Escolhe o item `id` como quem o aperta; false se ele não está na lista ou está apagado.
static func choose(entries: Array, id: String) -> bool:
	var entry := find(entries, id)
	if entry.is_empty() or String(entry.get("off", "")) != "":
		return false
	await entry.run.call()
	return true


## Todos os ids escolhíveis, na ordem em que se leem (os testes conferem que nada sumiu).
static func ids(entries: Array) -> Array:
	var out: Array = []
	for entry in entries:
		if entry.has("items"):
			out.append_array(ids(entry.items))
		elif entry.has("id"):
			out.append(String(entry.id))
	return out
