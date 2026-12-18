extends Node3D
## #527: lotes da cidade. Os prédios opacos de um quadrado de CHUNK x CHUNK células são desenhados juntos: uma malha sólida (corpo e
## telhado, com sombra), uma de vidro (janelas acesas, apagadas e lâmpadas dos postes, sem sombra) e uma só fumaça para todas as
## chaminés do quadrado. 150 prédios viram dezenas de draw calls em vez de milhares. O prédio que precisa de translucidez própria
## (coberto pelo foco, raio-x, telhado aberto) sai do lote e é desenhado sozinho pelo seu nó (poucas malhas, ou peça a peça na 3ª
## pessoa); o escondido (a casa em foco toma o lugar dele) também sai. Enquanto o lote do quadrado não foi refeito, o prédio novo
## aparece sozinho: a cidade surge enquanto carrega e os lotes se refazem aos poucos (FLUSH_MS por quadro), sem quadro longo.

const Merge := preload("res://Scenes/render/building_mesh.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")

const CHUNK := 16 ## lado do quadrado em células: refazer um lote custa pouco e a vista de perto ainda corta os de fora
const FLUSH_MS := 3.0 ## refazer lotes por quadro até este tempo (ao menos um)
const DETAIL := "Detail"

var window_material: Material
var dark_window_material: Material
var lamp_material: Material
var smoke_factory: Callable ## (posições) -> GPUParticles3D com a fumaça de todas as chaminés

var _entries: Dictionary = {} ## id -> {key, parts, chimneys, lit, alone, piecewise, hidden, batched, node}
var _members: Dictionary = {} ## quadrado -> {id: true}
var _chunks: Dictionary = {} ## quadrado -> Node3D com Solid, Glass e Smoke
var _dirty: Dictionary = {} ## quadrado -> "all" (refazer tudo) ou "glass" (só o vidro)
var rebuilds := 0 ## quantos quadrados foram refeitos (medida)


static func key_of(box: AABB) -> Vector2i:
	var center := box.get_center()
	return Vector2i(floori(center.x / CHUNK), floori(center.z / CHUNK))


## Inscreve o prédio no quadrado dele; até o lote ser refeito ele aparece sozinho. `parts` = grupos mesclados (`Merge.collapse`).
func put(id: int, node: Node3D, parts: Dictionary, chimneys: PackedVector3Array, lit: bool) -> void:
	drop(id)
	var key := key_of(node.get_meta("box", AABB()))
	_entries[id] = {"key": key, "parts": parts, "chimneys": chimneys, "lit": lit, "alone": false, "piecewise": false,
		"hidden": not node.visible, "batched": false, "node": node}
	if not _members.has(key):
		_members[key] = {}
	_members[key][id] = true
	_dirty[key] = "all"
	node.visibility_changed.connect(_on_visibility.bind(id))


func drop(id: int) -> void:
	var entry: Dictionary = _entries.get(id, {})
	if entry.is_empty():
		return
	_entries.erase(id)
	(_members[entry.key] as Dictionary).erase(id)
	_dirty[entry.key] = "all" # sai do sólido e da fumaça do quadrado


func clear() -> void:
	_entries.clear()
	_members.clear()
	_dirty.clear()
	for chunk in _chunks.values():
		chunk.queue_free()
	_chunks.clear()


func has(id: int) -> bool:
	return _entries.has(id)


## Sozinho (`alone`: translucidez própria) ou no lote; `piecewise` = sozinho e peça a peça (o `Detail`). Sair do lote refaz o quadrado
## já (o prédio não pode aparecer opaco por baixo da translucidez); voltar fica para o `flush` (ele segue sozinho até o lote ser refeito).
func set_mode(id: int, alone: bool, piecewise: bool, now := true) -> void:
	var entry: Dictionary = _entries.get(id, {})
	if entry.is_empty():
		return
	var changed: bool = entry.alone != alone
	entry.alone = alone
	entry.piecewise = piecewise
	if alone and not piecewise and is_instance_valid(entry.node): # as malhas próprias existem antes de quem chamou pintar a translucidez
		Merge.attach(entry.node, entry.parts, window_material if entry.lit else dark_window_material)
	if changed:
		if alone and entry.batched and now:
			_rebuild(entry.key, "all")
		else:
			_dirty[entry.key] = "all"
	_show_own(entry)


func is_alone(id: int) -> bool:
	return not bool(_entries.get(id, {}).get("batched", false))


func set_lit(id: int, lit: bool) -> void:
	var entry: Dictionary = _entries.get(id, {})
	if entry.is_empty() or entry.lit == lit:
		return
	entry.lit = lit
	if entry.batched and _dirty.get(entry.key, "") != "all":
		_dirty[entry.key] = "glass"


func _on_visibility(id: int) -> void:
	var entry: Dictionary = _entries.get(id, {})
	if entry.is_empty() or not is_instance_valid(entry.node):
		return
	var hidden := not (entry.node as Node3D).visible
	if hidden != entry.hidden:
		entry.hidden = hidden
		if hidden and entry.batched:
			_rebuild(entry.key, "all") # a casa em foco tomou o lugar: o prédio some já
		else:
			_dirty[entry.key] = "all"


## Refaz os quadrados que mudaram, até FLUSH_MS por quadro (o renderizador chama no fim do quadro); `budget_ms` < 0 refaz todos.
func flush(budget_ms: float = -1.0) -> void:
	var started := Time.get_ticks_usec()
	while not _dirty.is_empty():
		var key: Vector2i = _dirty.keys()[0]
		_rebuild(key, _dirty[key])
		if budget_ms >= 0.0 and (Time.get_ticks_usec() - started) / 1000.0 >= budget_ms:
			break


func pending() -> int:
	return _dirty.size()


func chunk_count() -> int:
	return _chunks.size()


## Quantos prédios o lote desenha agora (testável).
func batched_count() -> int:
	var count := 0
	for entry in _entries.values():
		count += 1 if entry.batched else 0
	return count


## As malhas próprias do prédio aparecem quando o lote não o desenha (nascem na 1ª vez); peça a peça, só o `Detail`.
func _show_own(entry: Dictionary) -> void:
	var node: Node3D = entry.node
	if not is_instance_valid(node):
		return
	if not entry.batched and not entry.piecewise:
		Merge.attach(node, entry.parts, window_material if entry.lit else dark_window_material)
	for group in Merge.GROUPS:
		var part := node.get_node_or_null(NodePath(group)) as Node3D
		if part != null:
			part.visible = not entry.batched and not entry.piecewise
	var detail := node.get_node_or_null(DETAIL) as Node3D
	if detail != null:
		detail.visible = entry.piecewise


func _rebuild(key: Vector2i, what: String) -> void:
	_dirty.erase(key)
	rebuilds += 1
	var started := Time.get_ticks_usec()
	var solid := _arrays()
	var lit := _arrays()
	var dark := _arrays()
	var lamps := _arrays()
	var chimneys := PackedVector3Array()
	var members: Dictionary = _members.get(key, {})
	var changed: Array = []
	for id in members:
		var entry: Dictionary = _entries[id]
		var inside: bool = not entry.hidden and not entry.alone
		if not entry.hidden:
			chimneys.append_array(entry.chimneys)
		if inside != entry.batched:
			entry.batched = inside
			changed.append(entry)
		if not inside:
			continue
		if what == "all":
			_add(solid, entry.parts.get(Merge.BODY))
			_add(solid, entry.parts.get(Merge.ROOF))
		_add(lit if entry.lit else dark, entry.parts.get(Merge.WINDOWS))
		_add(lamps, entry.parts.get(Merge.LAMPS))
	var chunk: Node3D = _chunks.get(key)
	if chunk == null and not members.is_empty():
		chunk = Node3D.new()
		chunk.name = "Chunk_%d_%d" % [key.x, key.y]
		add_child(chunk)
		_chunks[key] = chunk
	if chunk != null:
		if what == "all":
			_place(chunk, "Solid", _mesh([[solid, Merge.body_material()]]), true)
			_smoke(chunk, chimneys)
		_place(chunk, "Glass", _mesh([[lit, window_material], [dark, dark_window_material], [lamps, lamp_material]]), false)
	for entry in changed: # no mesmo quadro em que o lote passa a desenhar o prédio (ou deixa de), as malhas próprias trocam
		_show_own(entry)
	if members.is_empty():
		_members.erase(key)
		if chunk != null:
			_chunks.erase(key)
			chunk.queue_free()
	FrameCost.add("batch_" + what, started)


static func _arrays() -> Dictionary:
	return {"v": PackedVector3Array(), "n": PackedVector3Array(), "c": PackedColorArray()}


static func _add(into: Dictionary, part) -> void:
	if part == null:
		return
	into.v.append_array(part.v)
	into.n.append_array(part.n)
	into.c.append_array(part.c)


## Uma superfície por material que tem vértices; nulo se nada a desenhar.
static func _mesh(surfaces: Array) -> ArrayMesh:
	var mesh: ArrayMesh = null
	for surface in surfaces:
		var data: Dictionary = surface[0]
		if data.v.is_empty():
			continue
		if mesh == null:
			mesh = ArrayMesh.new()
		var arrays := []
		arrays.resize(Mesh.ARRAY_MAX)
		arrays[Mesh.ARRAY_VERTEX] = data.v
		arrays[Mesh.ARRAY_NORMAL] = data.n
		arrays[Mesh.ARRAY_COLOR] = data.c
		mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
		mesh.surface_set_material(mesh.get_surface_count() - 1, surface[1])
	return mesh


static func _place(chunk: Node3D, name: String, mesh: ArrayMesh, shadow: bool) -> void:
	var instance := chunk.get_node_or_null(name) as MeshInstance3D
	if mesh == null:
		if instance != null:
			chunk.remove_child(instance)
			instance.queue_free()
		return
	if instance == null:
		instance = MeshInstance3D.new()
		instance.name = name
		instance.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if shadow else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		chunk.add_child(instance)
	instance.mesh = mesh


## Uma fumaça para todas as chaminés do quadrado; só é refeita quando as chaminés mudam (refazer reinicia as partículas).
func _smoke(chunk: Node3D, chimneys: PackedVector3Array) -> void:
	var smoke := chunk.get_node_or_null("Smoke") as GPUParticles3D
	if smoke != null and smoke.get_meta("chimneys", PackedVector3Array()) == chimneys:
		return
	if smoke != null:
		chunk.remove_child(smoke)
		smoke.queue_free()
	if chimneys.is_empty() or not smoke_factory.is_valid():
		return
	smoke = smoke_factory.call(chimneys)
	smoke.set_meta("chimneys", chimneys)
	chunk.add_child(smoke)
