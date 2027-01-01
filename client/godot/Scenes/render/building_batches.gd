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
## #536: no jogo, o lote do `flush` é montado numa tarefa em segundo plano (juntar os vértices e empacotar a malha custava 20–40 ms
## num quadro ao entrar na cidade) e entra num quadro seguinte; refazer já (`_rebuild`, sair do lote) deixa velho o que estava montando.
var _smoky: Dictionary = {} ## #189: quadrados em que um fogo acendeu ou apagou: só a fumaça muda
var _jobs: Dictionary = {} ## quadrado -> {task, box, what, used, gen}
var _gen: Dictionary = {} ## quadrado -> geração do lote (cada refação conta uma)
var _orphans: Array = [] ## tarefas cujo resultado não serve mais (só esperam terminar)


static func key_of(box: AABB) -> Vector2i:
	var center := box.get_center()
	return Vector2i(floori(center.x / CHUNK), floori(center.z / CHUNK))


## Inscreve o prédio no quadrado dele; até o lote ser refeito ele aparece sozinho. `parts` = grupos mesclados (`Merge.collapse`).
func put(id: int, node: Node3D, parts: Dictionary, chimneys: PackedVector3Array, lit: bool) -> void:
	drop(id)
	var key := key_of(node.get_meta("box", AABB()))
	_entries[id] = {"key": key, "parts": parts, "chimneys": chimneys, "smoking": true, "lit": lit, "alone": false, "piecewise": false,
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
	for job in _jobs.values():
		_orphans.append(job.task)
	_jobs.clear()
	_gen.clear()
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


## #189: a casa com o fogo apagado sai da fumaça do quadrado; nenhuma malha é refeita.
func set_smoking(id: int, smoking: bool) -> void:
	var entry: Dictionary = _entries.get(id, {})
	if entry.is_empty() or entry.smoking == smoking:
		return
	entry.smoking = smoking
	if not entry.chimneys.is_empty():
		_smoky[entry.key] = true


## As chaminés acesas do quadrado, em ordem de inscrição.
func _smoking(key: Vector2i) -> PackedVector3Array:
	var chimneys := PackedVector3Array()
	for id in _members.get(key, {}):
		if not _entries[id].hidden and _entries[id].smoking:
			chimneys.append_array(_entries[id].chimneys)
	return chimneys


## Refaz só a fumaça dos quadrados em que um fogo acendeu ou apagou (o quadrado que vai ser refeito inteiro já a troca).
func _flush_smoke() -> void:
	for key in _smoky:
		if _chunks.has(key) and _dirty.get(key, "") != "all" and not (_jobs.has(key) and String(_jobs[key].what) == "all"):
			_smoke(_chunks[key], _smoking(key))
	_smoky.clear()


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
## No jogo (com limite), cada quadrado é montado em segundo plano (#536) e entra quando a tarefa termina; nos testes, na hora.
func flush(budget_ms: float = -1.0) -> void:
	var started := Time.get_ticks_usec()
	_flush_smoke()
	if budget_ms < 0.0 or FrameCost.unbounded_slices or not is_inside_tree():
		while not _dirty.is_empty():
			var key: Vector2i = _dirty.keys()[0]
			_rebuild(key, _dirty[key])
			if budget_ms >= 0.0 and (Time.get_ticks_usec() - started) / 1000.0 >= budget_ms:
				break
		return
	_reap_orphans()
	for key in _jobs.keys():
		if WorkerThreadPool.is_task_completed(_jobs[key].task):
			_finish(key)
			if (Time.get_ticks_usec() - started) / 1000.0 >= budget_ms:
				return
	for key in _dirty.keys():
		if _jobs.has(key):
			continue # o que está montando termina antes (o resultado dele pode servir; senão volta a ser sujo)
		_start(key, _dirty[key])
		if (Time.get_ticks_usec() - started) / 1000.0 >= budget_ms:
			return


func pending() -> int:
	return _dirty.size() + _jobs.size()


## Junta (no fio principal, barato) as peças que o lote vai desenhar e manda montar as malhas numa tarefa.
func _start(key: Vector2i, what: String) -> void:
	var started := Time.get_ticks_usec()
	_dirty.erase(key)
	var gen := int(_gen.get(key, 0)) + 1
	_gen[key] = gen
	var solid: Array = []
	var lit: Array = []
	var dark: Array = []
	var lamps: Array = []
	var own := {}
	var used := {}
	for id in _members.get(key, {}):
		var entry: Dictionary = _entries[id]
		var inside: bool = not entry.hidden and not entry.alone
		used[id] = inside
		if not inside:
			continue
		if what == "all":
			solid.append(entry.parts.get(Merge.BODY))
			solid.append(entry.parts.get(Merge.ROOF))
			Merge.gather_own(own, entry.parts)
		(lit if entry.lit else dark).append(entry.parts.get(Merge.WINDOWS))
		lamps.append(entry.parts.get(Merge.LAMPS))
	var box: Array = [null, null]
	var body := Merge.body_material()
	var glass := [window_material, dark_window_material, lamp_material]
	var meshes := FrameCost.render_off_thread() # sem placa (testes, CI) a tarefa só junta os dados; a malha nasce em `_finish`
	var task := WorkerThreadPool.add_task(func() -> void:
		if what == "all":
			box[0] = [[_joined(solid), body]]
			for material in own:
				box[0].append([_joined(own[material]), material])
		box[1] = [[_joined(lit), glass[0]], [_joined(dark), glass[1]], [_joined(lamps), glass[2]]]
		if meshes:
			box[0] = _mesh(box[0]) if box[0] != null else null
			box[1] = _mesh(box[1]))
	_jobs[key] = {"task": task, "box": box, "what": what, "used": used, "gen": gen}
	FrameCost.add("batch_start", started)


## O lote montado entra, se ainda vale: ninguém saiu do quadrado nem mudou de modo desde que foi juntado (senão é refeito).
func _finish(key: Vector2i) -> void:
	var started := Time.get_ticks_usec()
	var job: Dictionary = _jobs[key]
	_jobs.erase(key)
	WorkerThreadPool.wait_for_task_completion(job.task)
	if int(job.gen) != int(_gen.get(key, -1)):
		return
	for id in job.used:
		var entry: Dictionary = _entries.get(id, {})
		if entry.is_empty() or (not entry.hidden and not entry.alone) != bool(job.used[id]):
			_dirty[key] = "all"
			return
	rebuilds += 1
	var solid_mesh = job.box[0]
	var glass_mesh = job.box[1]
	if solid_mesh is Array:
		solid_mesh = _mesh(solid_mesh)
	if glass_mesh is Array:
		glass_mesh = _mesh(glass_mesh)
	_apply(key, String(job.what), solid_mesh, glass_mesh, job.used)
	FrameCost.add("batch_place", started)


func _reap_orphans() -> void:
	for task in _orphans.duplicate():
		if WorkerThreadPool.is_task_completed(task):
			WorkerThreadPool.wait_for_task_completion(task)
			_orphans.erase(task)


func _exit_tree() -> void:
	for job in _jobs.values():
		_orphans.append(job.task)
	_jobs.clear()
	for task in _orphans:
		WorkerThreadPool.wait_for_task_completion(task)
	_orphans.clear()


static func _joined(parts: Array) -> Dictionary:
	var out := _arrays()
	for part in parts:
		_add(out, part)
	return out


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
	for group: String in Merge.GROUPS + Merge.own_groups(entry.parts):
		var part := node.get_node_or_null(NodePath(group)) as Node3D
		if part != null:
			part.visible = not entry.batched and not entry.piecewise
	var detail := node.get_node_or_null(DETAIL) as Node3D
	if detail != null:
		detail.visible = entry.piecewise


func _rebuild(key: Vector2i, what: String) -> void:
	_dirty.erase(key)
	_gen[key] = int(_gen.get(key, 0)) + 1 # o que estava montando em segundo plano para este quadrado ficou velho
	rebuilds += 1
	var started := Time.get_ticks_usec()
	var solid := _arrays()
	var lit := _arrays()
	var dark := _arrays()
	var lamps := _arrays()
	var own := {}
	var used := {}
	for id in _members.get(key, {}):
		var entry: Dictionary = _entries[id]
		var inside: bool = not entry.hidden and not entry.alone
		used[id] = inside
		if not inside:
			continue
		if what == "all":
			_add(solid, entry.parts.get(Merge.BODY))
			_add(solid, entry.parts.get(Merge.ROOF))
			Merge.gather_own(own, entry.parts)
		_add(lit if entry.lit else dark, entry.parts.get(Merge.WINDOWS))
		_add(lamps, entry.parts.get(Merge.LAMPS))
	var surfaces := [[solid, Merge.body_material()]]
	for material in own:
		surfaces.append([_joined(own[material]), material])
	var solid_mesh := _mesh(surfaces) if what == "all" else null
	var glass_mesh := _mesh([[lit, window_material], [dark, dark_window_material], [lamps, lamp_material]])
	_apply(key, what, solid_mesh, glass_mesh, used)
	FrameCost.add("batch_" + what, started)


## Põe as malhas do quadrado e, no mesmo quadro, troca as malhas próprias de quem entrou ou saiu do lote.
func _apply(key: Vector2i, what: String, solid_mesh: ArrayMesh, glass_mesh: ArrayMesh, used: Dictionary) -> void:
	var members: Dictionary = _members.get(key, {})
	var chunk: Node3D = _chunks.get(key)
	if chunk == null and not members.is_empty():
		chunk = Node3D.new()
		chunk.name = "Chunk_%d_%d" % [key.x, key.y]
		add_child(chunk)
		_chunks[key] = chunk
	if chunk != null:
		if what == "all":
			_place(chunk, "Solid", solid_mesh, true)
			_smoke(chunk, _smoking(key)) # a de agora: um fogo pode ter acendido enquanto a malha era montada
		_place(chunk, "Glass", glass_mesh, false)
	for id in used: # no mesmo quadro em que o lote passa a desenhar o prédio (ou deixa de), as malhas próprias trocam
		var entry: Dictionary = _entries.get(id, {})
		if not entry.is_empty() and bool(entry.batched) != bool(used[id]):
			entry.batched = used[id]
			_show_own(entry)
	if members.is_empty():
		_members.erase(key)
		if chunk != null:
			_chunks.erase(key)
			chunk.queue_free()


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


## #926: os materiais de partícula das fumaças dos lotes (o vento muda neles).
func smoke_processes() -> Array:
	var out := []
	for chunk: Node3D in _chunks.values():
		var smoke := chunk.get_node_or_null("Smoke") as GPUParticles3D
		if smoke != null:
			out.append(smoke.process_material)
	return out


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
