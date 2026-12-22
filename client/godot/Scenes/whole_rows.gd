extends Container
## #643: a lista que rola termina numa linha inteira. Guarda um ScrollContainer (o filho) cuja lista são as linhas; a altura dele é
## cortada no fim da última linha que cabe inteira na área (do topo da lista), em vez de deixar a linha de baixo cortada ao meio.
## Com mais linhas que a área, a barra de rolagem segue normal; sem linha (ou com todas cabendo), ele ocupa a área toda.

var scroll: ScrollContainer


## O ScrollContainer e a lista dentro dele (as linhas): a lista que se rearranja (linha nova, quebra pela largura) pede o recorte de novo.
func hold(p_scroll: ScrollContainer, list: Container) -> void:
	scroll = p_scroll
	add_child(scroll)
	list.sort_children.connect(queue_sort)


func _notification(what: int) -> void:
	if what == NOTIFICATION_SORT_CHILDREN and scroll != null:
		fit_child_in_rect(scroll, Rect2(Vector2.ZERO, Vector2(size.x, whole_height(scroll, size.y))))


func _get_minimum_size() -> Vector2:
	return scroll.get_combined_minimum_size() if scroll != null else Vector2.ZERO


## A altura que termina numa linha inteira: o fim da última linha que cabe em `room`, do topo da lista; `room` se todas cabem.
static func whole_height(p_scroll: ScrollContainer, room: float) -> float:
	if p_scroll.get_child_count() == 0:
		return room
	var best := 0.0
	for row in p_scroll.get_child(0).get_children():
		if not row is Control or not (row as Control).visible:
			continue
		var end: float = (row as Control).position.y + (row as Control).size.y
		if end > room + 0.5:
			return best if best > 0.0 else room
		best = end
	return room
