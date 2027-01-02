extends Node
## #1371: o estúdio das fotos que se mexem. Filma cada pessoa uma vez (16 quadros numa folha, no próprio cartão de vídeo, sem voltar à memória) com o mesmo corpo, rosto e
## veste que ela tem na rua, e para. Depois a foto é só um desenho plano com a folha: o custo não cresce com quantas vezes ela aparece.

const Actor := preload("res://Scenes/npc_actor.gd")
const Body := preload("res://Scenes/people/person_skin.gd")
const Garb := preload("res://Scenes/people/mage_garb.gd")
const Grid := preload("res://Scenes/grid.gd")
const SHOT := Vector2i(160, 200)
const SIDE := 4
const STEP_S := 1.0 / 7.0 ## o tempo entre dois quadros: o mesmo do shader
const SETTLE := 3 ## quadros do jogo até o corpo se assentar
const ROOM := Color("8d8676")

var sheets: Dictionary = {} ## chave -> SubViewport com a folha pronta
var _queue: Array = [] ## {key, person, sought, done: Array[Callable]}
var _job: Dictionary = {}
var _stage: SubViewport
var _camera: Camera3D
var _actor
var _print: TextureRect
var _shot := -1
var _wait := 0


func _init() -> void:
	name = "PictureStudio"
	process_mode = Node.PROCESS_MODE_ALWAYS


## Pede a folha de uma pessoa ({id, look, obs, garb}); `done(textura)` na hora, se já existe, ou quando ficar pronta.
func film(key: String, person: Dictionary, sought: bool, done: Callable) -> void:
	if sheets.has(key):
		done.call(sheets[key].get_texture())
		return
	for job: Dictionary in _queue + ([_job] if not _job.is_empty() else []):
		if job.key == key:
			job.done.append(done)
			return
	_queue.append({"key": key, "person": person, "sought": sought, "done": [done]})
	set_process(true)


func busy() -> bool:
	return not _job.is_empty() or not _queue.is_empty()


## Solta as folhas que ninguém mais usa.
func keep(keys: Array) -> void:
	for key: String in sheets.keys():
		if key not in keys:
			sheets[key].queue_free()
			sheets.erase(key)


func _open() -> void:
	_stage = SubViewport.new()
	_stage.size = SHOT
	_stage.own_world_3d = true
	_stage.msaa_3d = Viewport.MSAA_2X
	_stage.render_target_update_mode = SubViewport.UPDATE_DISABLED
	var air := WorldEnvironment.new()
	air.environment = Environment.new()
	air.environment.background_mode = Environment.BG_COLOR
	air.environment.background_color = ROOM
	air.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	air.environment.ambient_light_color = Color("d9d2c2")
	air.environment.ambient_light_energy = 0.7
	_stage.add_child(air)
	var lamp := DirectionalLight3D.new()
	lamp.rotation_degrees = Vector3(-32, -38, 0)
	lamp.light_energy = 1.1
	_stage.add_child(lamp)
	_camera = Camera3D.new()
	_camera.fov = 24.0
	_stage.add_child(_camera)
	add_child(_stage)


func _process(_delta: float) -> void:
	if _job.is_empty():
		if _queue.is_empty():
			_rest()
			return
		_begin(_queue.pop_front())
		return
	if _wait > 0:
		_wait -= 1
		return
	if _shot >= SIDE * SIDE:
		_finish()
		return
	_pose(_shot)
	_print.position = Vector2(_shot % SIDE, _shot / SIDE) * Vector2(SHOT)
	_stage.render_target_update_mode = SubViewport.UPDATE_ONCE
	(sheets[_job.key] as SubViewport).render_target_update_mode = SubViewport.UPDATE_ONCE
	_shot += 1
	_wait = 1 # um quadro de folga: o filme nunca pesa dois seguidos


func _begin(job: Dictionary) -> void:
	_job = job
	if _stage == null:
		_open()
	var person: Dictionary = job.person
	_actor = Actor.new()
	_stage.add_child(_actor)
	_actor.setup(int(person.get("id", 0)), Vector2i.ZERO, -1, null, person.get("look", {}))
	_actor.position = Vector3.ZERO
	_actor.full_rig = true
	_actor.apply_observable(person.get("obs", {}))
	if person.get("obs", {}).get("outfit") != null:
		_actor.apply_outfit(person.obs.outfit)
	_actor.set_detail(true)
	Garb.tell(_actor, {"garb": person.get("garb", {})})
	if Body.on:
		Body.put_on(_actor)
		_actor.skin.refit(1, true)
		_actor.skin.pinned = true
	var tall := clampf(float(person.get("obs", {}).get("height_cm", 170)) / 100.0, 0.6, 2.2)
	tall = Grid.units(tall)
	_camera.position = Vector3(0, tall * 0.92, tall * 1.5)
	_camera.look_at_from_position(_camera.position, Vector3(0, tall * 0.87, 0))
	var sheet := SubViewport.new()
	sheet.size = SHOT * SIDE
	sheet.disable_3d = true
	sheet.render_target_clear_mode = SubViewport.CLEAR_MODE_ONCE
	sheet.render_target_update_mode = SubViewport.UPDATE_DISABLED
	_print = TextureRect.new()
	_print.texture = _stage.get_texture()
	_print.size = Vector2(SHOT)
	sheet.add_child(_print)
	add_child(sheet)
	sheets[job.key] = sheet
	_shot = 0
	_wait = SETTLE


## O que se faz diante da câmera: quem posa olha de um lado ao outro e se ajeita; o procurado mostra os dois perfis e avança para a lente.
func _pose(n: int) -> void:
	var t := float(n) / (SIDE * SIDE - 1)
	_actor.animate(STEP_S)
	if _job.person.get("masked", false): # de costas: olha por cima do ombro e o rosto nunca sai
		_actor.rotation.y = PI + 0.75 * sin(t * PI * 1.5 - 0.6)
	elif _job.sought:
		_actor.rotation.y = lerpf(-1.1, 1.1, smoothstep(0.1, 0.9, t))
		_actor.position.z = Grid.units(0.10) * sin(t * PI)
	else:
		_actor.rotation.y = 0.42 * sin(t * PI * 1.5 - 0.6)
		_actor.position.y = Grid.units(0.012) * sin(t * TAU)
		_actor.rotation.z = 0.03 * sin(t * PI)


func _finish() -> void:
	_print.queue_free() # a folha não se desenha mais: fica como está
	_actor.queue_free()
	_actor = null
	var texture: Texture2D = sheets[_job.key].get_texture()
	for done: Callable in _job.done:
		if done.is_valid():
			done.call(texture)
	_job = {}
	_shot = -1


## Sem serviço, o palco se desmonta.
func _rest() -> void:
	set_process(false)
	if _stage != null:
		_stage.queue_free()
		_stage = null
