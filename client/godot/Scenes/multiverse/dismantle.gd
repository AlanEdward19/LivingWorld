extends RefCounted
## #695: o desmonte do mundo de onde se saiu, sob a passagem.

const SLICE_MS := 6 ## por quadro


## Tira o mundo antigo aos poucos: soltar milhares de nós num quadro só travava a passagem. Primeiro as figuras 3D sem script, das
## folhas para a raiz, SLICE_MS por quadro; o resto, já pequeno, de uma vez (as janelas inteiras: fechar uma ainda chama o App).
static func run(old: Node, slice_ms := SLICE_MS) -> void:
	var tree := old.get_tree()
	old.process_mode = Node.PROCESS_MODE_DISABLED
	var nodes: Array[Node] = [old]
	var i := 0
	var until := Time.get_ticks_msec() + slice_ms
	while i < nodes.size():
		if is_instance_valid(nodes[i]): # entre dois quadros o mundo antigo ainda solta coisa sozinho (uma fala, um efeito que acabou)
			nodes.append_array(nodes[i].get_children())
		i += 1
		if Time.get_ticks_msec() >= until:
			await tree.process_frame
			until = Time.get_ticks_msec() + slice_ms
	for n in range(nodes.size() - 1, 0, -1):
		if is_instance_valid(nodes[n]) and nodes[n] is Node3D and nodes[n].get_script() == null and nodes[n].get_child_count() == 0:
			nodes[n].free()
		if Time.get_ticks_msec() >= until:
			await tree.process_frame
			until = Time.get_ticks_msec() + slice_ms
	old.queue_free()
	await tree.process_frame
