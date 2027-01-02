extends Node3D
## #1188: veste um NpcActor com a pessoa nova. A pose continua sendo a do jogo (andar, trabalhar, sentar, deitar, gestos, mão no objeto): aqui
## só se lê onde ela pôs tronco, mãos e pés e se leva o corpo desta pessoa até lá, com o comprimento de braço e perna que ela tem.

const FarMerge := preload("res://Scenes/render/npc_far_merge.gd")
const Mold := preload("res://Scenes/people/person_mold.gd")
const Figure := preload("res://Scenes/people/person_figure.gd")
const PersonMesh := preload("res://Scenes/people/person_mesh.gd")
const Form := preload("res://Scenes/people/person_form.gd")
const From := preload("res://Scenes/people/person_from_npc.gd")
const Poses := preload("res://Scenes/people/person_poses.gd")
const Echo := preload("res://Scenes/people/person_echo.gd")
const Rig := preload("res://Scenes/people/person_rig.gd")
const Pose := preload("res://Scenes/body_pose.gd")
const Holding := preload("res://Scenes/npc_holding.gd")
const Grips := preload("res://Scenes/npc_grips.gd")
const PoseLod := preload("res://Scenes/render/pose_lod.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const NONE := [null, null]
const UNIT := 1.5 ## metros por unidade do jogo

## A malha pelo quanto a pessoa ocupa da altura da tela, em qualquer câmera: [entra, sai] da cheia, da média e da leve; abaixo, a mínima (na
## placa: a cheia perto de 0,8 MB, a média 0,2, a leve 0,06 e a mínima 0,03). A folga na saída evita trocar a cada passo na divisa.
const SIZES := [[0.50, 0.44], [0.18, 0.145], [0.09, 0.076]]

## [entra, sai]: menor que isto na tela (uns 45 pontos de altura em 1080p) o corpo novo não se distingue do boneco, que a multidão distante já usa:
## fica ele, e a malha da pessoa sai da placa.
const TINY := [0.045, 0.036]

static var on := true ## #1188: o corpo novo; falso só nos testes que medem o boneco por baixo
static var paused := false ## só na medida pareada: o boneco volta e nada daqui roda

var a ## o NpcActor
var fig: Figure
var level := -1
var pinned := false ## no estúdio a câmera fica longe com lente de perto: a malha não segue a distância
var _key := 0
var _shape := 0 ## o que decide a malha (o resto são cores, que só se reenviam)
var _job := -1
var _next := {}
var _u := UNIT
var _open := 0.1
var _held: Array = NONE ## o que cada mão segura (`npc_holding.held_by`)
var _hidden: Array = [] ## peças do boneco antigo que não se desenham: [nó, camadas, sombra]


static func put_on(actor, now := true) -> Node3D:
	var node: Node3D = actor.skin # uma pele por pessoa
	if node == null:
		node = load("res://Scenes/people/person_skin.gd").new()
		node.a = actor
		node.set_process(false)
		actor.add_child(node)
	if now:
		node.refit(0, true)
	return node


## Refaz o corpo se o que se sabe da pessoa mudou. Fora do quadro; `now` monta na hora (fotos).
func refit(p_level: int, now := false) -> void:
	if now and _job >= 0:
		WorkerThreadPool.wait_for_task_completion(_job)
		_job = -1
		_free_line()
		_key = 0 # o que estava em montagem não serve mais: monta agora
		_shape = 0
	if _job >= 0:
		return
	if not now and not _may_build(p_level): # antes da conta: numa praça cheia, quem espera a vez não a refaz em todo quadro
		due = true
		set_process(true) # com o mundo parado ninguém volta a perguntar
		return
	var data := From.of(a)
	var key := hash(data) * 4 + p_level
	if key == _key:
		return
	var form := Form.of(data)
	var shape := shape_of(form) * 4 + p_level
	if shape == _shape and fig != null: # só a cor mudou (sujeira, desgaste, palidez): a malha é a mesma
		_key = key
		fig.paint(form)
		return
	_key = key
	_shape = shape
	level = p_level
	if now:
		var built := {} # não em `_next`: a pose que `_wear` dá já pode pedir outra montagem
		_work(form, level, built)
		_wear(built)
	else:
		_next = {}
		_building = self
		_lines.append(self)
		for list in ["wounds", "missing"]: # as da pessoa são da linha principal: a de trabalho leva a sua cópia
			form[list] = form[list].duplicate(true)
		Figure.body_material() # o material nasce aqui, não na linha de trabalho
		_job = WorkerThreadPool.add_task(_work.bind(form, level, _next))
		set_process(true)


## O que decide a malha e os ossos: a pessoa sem as cores.
static func shape_of(form: Dictionary) -> int:
	var bones := form.duplicate()
	bones.erase("paint")
	return hash(bones)


## Fora do quadro: a malha inteira, já no formato da placa, e as medidas que saem dela.
static func _work(form: Dictionary, p_level: int, out: Dictionary) -> void:
	Mold.begin()
	var built := PersonMesh.build(form, p_level)
	out["girth"] = _measure(built)
	out["mesh"] = PersonMesh.to_mesh(built, Figure.body_material())
	out["joints"] = built.joints
	out["coarse"] = built.coarse
	out["form"] = form
	Mold.end()


func _wear(built: Dictionary) -> void:
	var began := Time.get_ticks_usec()
	if fig == null:
		fig = Figure.new()
		a.embodied = true
		add_child(fig)
	var form: Dictionary = built.form
	fig.form = form
	fig.wear(built)
	fig.mesh_node.material_overlay = a._skin_mesh.material_overlay
	for part: GeometryInstance3D in fig.find_children("*", "GeometryInstance3D", true, false): # o corpo e o que o apoia (muleta, perna de pau)
		part.visibility_range_end = a.seen_u
	fade(a._skin_mesh.transparency)
	_come_in()
	_aura = Color(-1, 0, 0)
	var r: Rig = fig.rig
	var size := r._scale[Rig.CHEST].get_scale()
	_front = built.girth.x * size.z; _back = built.girth.y * size.z; _wide = built.girth.z * size.x
	_u = UNIT * float(a.spec.get("scale", a.scale.x)) # a forma de poder cresce por cima desta medida, com o corpo dentro
	scale = Vector3.ONE / _u
	Poses.arms_down(fig.rig, form)
	_open = absf(fig.rig.rot[Rig.ARM_L].get_euler().z)
	_state = []
	if is_inside_tree(): # sem mais ninguém para montar, o molde sai da memória; por tempo, que numa praça parada ninguém pergunta
		get_tree().create_timer(Mold.IDLE_MS / 1000.0 + 0.5).timeout.connect(Mold.rest_if_idle)
	follow()
	FrameCost.add("skin_wear", began)


## Quem se desenha: a pessoa nova; a multidão de longe, a bolha e a primeira pessoa ficam com as peças do jogo.
func sync() -> void:
	if fig == null:
		return
	bare()
	if not stands():
		_near_ones.erase(self)
	visible = stands() and not a.blurred
	if visible:
		fig.mesh_node.cast_shadow = a._torso.cast_shadow
		for root in [a._body, a._rig._pelvis if a._rig != null else null] + a._legs:
			if root != null:
				_mute(root)
	elif a._first_person: # as peças voltaram às camadas de antes: a própria cabeça continua fora da vista
		a._own_head_layers()
	_rehang()


## É este o corpo que se desenha da pessoa (ou se desenharia, se ela não corresse rápido demais para a vista)?
func stands() -> bool:
	return fig != null and not paused and not (a.far_lod or a.bubble or a._first_person)


## As peças da forma de poder vão com quem se desenha.
func _rehang() -> void:
	if a.power != null and not a.power.form.is_empty() and a.power.on_skin != stands():
		a.power.dress()


## Tira o corpo novo: volta o boneco, com o que estiver preso nele.
func _undress() -> void:
	var old := fig
	fig = null
	_near_ones.erase(self)
	a.embodied = false
	step_back(true)
	for anchor in _anchors:
		_anchors[anchor].queue_free()
	_anchors.clear()
	_crest = null
	_key = 0
	_shape = 0
	level = -1
	old.queue_free()


## Esmaecer (o véu do pulo do tempo, a vista do fantasma): 0 inteira, 1 sumida.
func fade(value: float) -> void:
	if fig != null:
		for part in find_children("*", "GeometryInstance3D", true, false):
			part.transparency = value


## O boneco do jogo volta a se desenhar (o LOD dele mexe nas mesmas peças).
func bare() -> void:
	for h in _hidden:
		if is_instance_valid(h[0]):
			_set_layers(h[0], h[1])
			h[0].cast_shadow = h[2]
			h[0].set_notify_transform(true)
			if h[0].is_inside_tree():
				RenderingServer.instance_set_transform(h[0].get_instance(), h[0].global_transform)
			RenderingServer.instance_set_visible(h[0].get_instance(), h[0].is_visible_in_tree())
	_hidden.clear()


## O LOD do jogo vai trocar as peças: devolve as dele antes, e some se a pessoa passa a ser a figura de longe.
func step_back(away: bool) -> void:
	_bare_again()
	bare()
	if away:
		_near_ones.erase(self)
	visible = not away and stands() and not a.blurred
	_state = []
	_rehang()


## #1379: a luz não se desliga da peça que muda de `layers` à vista, e o jogo caía ao soltá-la: sai de cena antes (como `draw_piece`, da malha de longe).
static func _set_layers(piece: MeshInstance3D, value: int) -> void:
	RenderingServer.instance_set_visible(piece.get_instance(), false)
	piece.layers = value


func _mute(node: Node) -> void:
	if node == a._tool or node == a._held or node == a._load or node == a._sack or node == a._zzz or node is Label3D:
		return
	if node is MeshInstance3D:
		_hidden.append([node, node.layers, node.cast_shadow])
		FarMerge.draw_piece(node, false)
		RenderingServer.instance_set_visible(node.get_instance(), false) # e fica fora da lista de quem se desenha, sem mexer no `visible` do jogo
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		node.set_notify_transform(false) # nem avisa a placa a cada pose
	for child in node.get_children():
		_mute(child)


func _process(_dt: float) -> void:
	if _shy or _coming > 0:
		_appear()
	if _job >= 0 and Engine.get_process_frames() != _sent_at and WorkerThreadPool.is_task_completed(_job): # uma pessoa vestida por quadro
		WorkerThreadPool.wait_for_task_completion(_job)
		_job = -1
		_free_line()
		_sent_at = Engine.get_process_frames()
		var ready := _next
		_next = {}
		_wear(ready)
	if _late:
		follow()
	var asks: bool = due and a.is_visible_in_tree() and not (a.far_lod or a.bubble)
	if asks and _job < 0:
		check()
	if _job < 0 and not _late and not (due and asks) and not _shy and _coming == 0:
		set_process(false)


## Uma pessoa montada por vez no jogo inteiro, com folga para o envio à placa terminar: uma rua que entra na tela não toma todas as linhas de
## trabalho nem envia tudo num quadro só (e a memória de envio, que não encolhe, fica a de uma). A maior na tela passa na frente.
const REST := 4 ## quadros
const BID_FRAMES := 20 ## quem pediu a vez e não voltou a pedir neste tempo a perde
static var _sent_at := -REST
static var _building: Object = null
static var _bid := 0.0
static var _bid_at := -BID_FRAMES
func _may_build(p_level := 0) -> bool:
	var frame := Engine.get_process_frames()
	if fig == null and p_level > 0 and _is_close(): # #1399: ninguém a vê ainda, e está a poucos passos
		return _may_rush(frame)
	if _seen_frac < _bid and frame - _bid_at < BID_FRAMES:
		return false
	if is_instance_valid(_building) or frame - _sent_at < REST:
		_bid = _seen_frac
		_bid_at = frame
		return false
	_bid = 0.0
	return true


## #1399: logo depois de um salto da câmera (ou de uma porta que se abre) há gente perto sem corpo: várias montagens de uma vez, uma começada por
## quadro, e a maior e mais ao centro da tela primeiro. A média basta para surgir; a cheia vem depois, na fila de sempre.
const LINES := 3
static var _lines: Array = [] ## quem está em montagem
static var _rush: Object = null ## quem está na frente da fila dos sem corpo
static var _rush_bid := 0.0
static var _rush_at := -REST
static var _rush_said := -REST ## o quadro em que quem está na frente se pôs lá
func _may_rush(frame: int) -> bool:
	var stale := not is_instance_valid(_rush) or frame - _rush_at > 2
	if _rush == self and not stale:
		_rush_at = frame
		_rush_bid = _merit
		if frame == _rush_said or _lines.size() >= LINES: # um quadro para todos pedirem: o primeiro a perguntar não é o mais perto
			return false
		_rush = null
		_rush_bid = 0.0
		return true
	if stale or _merit > _rush_bid:
		_rush = self
		_rush_bid = _merit
		_rush_at = frame
		_rush_said = frame
	return false


func _free_line() -> void:
	_lines.erase(self)
	for i in range(_lines.size() - 1, -1, -1):
		if not is_instance_valid(_lines[i]):
			_lines.remove_at(i)
	if _building == self:
		_building = _lines[-1] if not _lines.is_empty() else null


## A que distância (metros) ninguém aparece como boneco, e, na isométrica, o tamanho na tela que corresponde a isso.
const CLOSE_M := 15.0
const CLOSE_FRAC := 0.1
var _merit := 0.0 ## a vez na fila: o tamanho na tela, menos na beira dela e quase nada fora
var _close := false
func _is_close() -> bool:
	return _close


## Onde ela é desenhada: quem voa está acima do nó, que fica no chão (#1368: medida do chão, de perto ficava com a malha de longe, ou sem corpo).
func _drawn_at() -> Vector3:
	return a.global_position if a.power == null else a.global_position + a.power.drawn_at() - a.position


func _weigh(cam: Camera3D) -> void:
	var to: Vector3 = cam.global_transform.affine_inverse() * (_drawn_at() + Vector3.UP * 0.6 * a.scale.y)
	var iso := cam.projection == Camera3D.PROJECTION_ORTHOGONAL
	_close = to.z < 0.0 and (_seen_frac >= CLOSE_FRAC * a.scale.y if iso else to.length() <= CLOSE_M / UNIT)
	var off := Vector2(to.x, to.y).length() / (maxf(cam.size, 0.01) if iso else maxf(-to.z, 0.01))
	_merit = _seen_frac * (0.05 if to.z >= 0.0 else 1.0 / (1.0 + off * off * 4.0))


## #1399: enquanto o corpo não fica pronto, quem entrou na vista de um salto não se mostra com o boneco: surge já com o corpo, num esmaecer curto. Tudo cabe
## em `SHY_MS`; passou disso, o boneco volta, que ninguém fica sem corpo. Quem se controla ou se escolheu nunca some.
const SHY_MS := 300
const COME_MS := 120
const AWAY_MS := 250 ## fora da tela há mais que isto, volta como quem chega
var _shy := false
var _shy_at := -100000
var _coming := 0 ## o instante (ms) em que ela tem de estar inteira; 0: não está surgindo
var _came := 0
var seen_at := -100000 ## a última vez em que o boneco dela esteve à vista (`npc_renderer`)


## Chamada por quadro para quem está à vista, a pé e ainda sem corpo; `cut`: a câmera acabou de saltar.
func awaits(cam: Camera3D, now: int, cut: bool) -> void:
	var fresh := cut or now - seen_at > AWAY_MS
	seen_at = now
	if not fresh or _shy or not is_inside_tree() or not on or paused or a.veil != null or a.bubble or a._first_person or _is_watched():
		return
	var view := get_viewport().get_visible_rect().size
	_seen_frac = PoseLod.size_frac(cam, _drawn_at(), a.scale.y, view.x / maxf(view.y, 1.0))
	_weigh(cam)
	if not _close or _seen_frac < TINY[0]:
		return
	_shy = true
	_shy_at = now
	due = true
	_cover(false)
	set_process(true)


## As peças do boneco (e o que ele carrega) fora do desenho, ou de volta, sem mexer no `visible` do jogo: para ele a pessoa está ali.
func _cover(back: bool) -> void:
	for part: GeometryInstance3D in a.find_children("*", "GeometryInstance3D", true, false):
		RenderingServer.instance_set_visible(part.get_instance(), back and part.is_visible_in_tree())


func _bare_again() -> void:
	if _shy:
		_shy = false
		_cover(true)


## O corpo ficou pronto a tempo: surge no que resta do prazo.
func _come_in() -> void:
	if not _shy:
		return
	_bare_again()
	_came = Time.get_ticks_msec()
	_coming = mini(_came + COME_MS, _shy_at + SHY_MS)
	if _coming <= _came:
		_coming = 0
	else:
		_dim(1.0)


func _appear() -> void:
	var now := Time.get_ticks_msec()
	if _shy:
		if now - _shy_at >= SHY_MS or _is_watched() or a.veil != null:
			_bare_again()
		elif fig == null: # uma peça pode ter nascido neste meio tempo (ferramenta, chapéu)
			_cover(false)
	elif _coming > 0:
		var left := 0.0 if now >= _coming or _is_watched() or a.veil != null else float(_coming - now) / maxf(_coming - _came, 1.0)
		if a.veil == null:
			_dim(left)
		if left == 0.0:
			_coming = 0


func _dim(value: float) -> void:
	fade(value)
	for thing in [a._tool, a._held, a._load, a._sack]:
		if thing != null and is_instance_valid(thing):
			for part in [thing] + thing.find_children("*", "GeometryInstance3D", true, false):
				if part is GeometryInstance3D:
					part.transparency = value


## Dentro de casa fechada ninguém vê a pessoa: passado um tempo ela fica sem a malha cheia, que volta quando ela sai.
const HIDDEN_S := 2.0
const HIDDEN_LEVEL := 1 ## a média: ao abrir a porta ninguém aparece com a de longe
func _notification(what: int) -> void:
	if what == NOTIFICATION_VISIBILITY_CHANGED and is_inside_tree() and not a.is_visible_in_tree():
		_near_ones.erase(self)
		_rest_later()


func _rest_later() -> void:
	if fig != null and level < HIDDEN_LEVEL and not pinned and not _resting:
		_resting = true
		get_tree().create_timer(HIDDEN_S).timeout.connect(rest_hidden)


var _resting := false
func rest_hidden() -> void:
	_resting = false
	if not is_inside_tree() or fig == null or level >= HIDDEN_LEVEL or a.is_visible_in_tree() and not _is_stale():
		return
	var idle := _job < 0
	refit(HIDDEN_LEVEL)
	if idle and _job >= 0: # a montagem que começou agora já leva a roupa nova; sem começar, o pedido fica para quando ela for vista
		due = false
	if level < HIDDEN_LEVEL: # não era a vez dela: tenta depois
		_rest_later()


func _exit_tree() -> void:
	_near_ones.erase(self)
	_shy = false # de volta à árvore, cada peça se mostra como o jogo mandar
	if _coming > 0:
		_coming = 0
		_dim(0.0)
	if _job >= 0:
		WorkerThreadPool.wait_for_task_completion(_job)
		_job = -1
		_free_line()
		_key = 0
		_shape = 0
		due = true # a montagem foi jogada fora: pede outra ao voltar
		level = -1


## Maior na tela a malha cheia, menor a média; quem muda (roupa, idade, ferida) é refeito na primeira pose.
func check() -> void:
	var cam := get_viewport().get_camera_3d() if is_inside_tree() else null
	if cam == null or pinned:
		return
	var view := get_viewport().get_visible_rect().size
	_checked = Time.get_ticks_msec()
	_checked_frame = Engine.get_process_frames()
	_seen_frac = PoseLod.size_frac(cam, _drawn_at(), a.scale.y, view.x / maxf(view.y, 1.0))
	_pace = pace_for(_seen_frac)
	if fig == null:
		_weigh(cam)
	if _job >= 0:
		return
	if _seen_frac < TINY[0 if fig == null else 1] and not _is_watched():
		due = false # `level` fica em -1: chegando perto, é montado
		if fig != null:
			_undress()
		return
	var want := maxi(level_for(_seen_frac, level), 0 if _is_among_the_closest() else 1)
	if fig == null and want == 0 and not _is_watched(): # #1399: primeiro um corpo
		want = 1
	if want != level or due:
		due = false
		refit(want)


## A malha cheia pesa quatro médias e fica com as `CLOSEST` pessoas maiores na tela entre as que a pedem; quem já a tem só a perde para alguém bem maior.
const CLOSEST := 2
static var _near_ones := {} ## pele -> o tamanho dela na tela
func _is_among_the_closest() -> bool:
	if level_for(_seen_frac, level) > 0:
		_near_ones.erase(self)
		return false
	_near_ones[self] = _seen_frac * (1.15 if level == 0 else 1.0)
	var bigger := 0
	for other in _near_ones.keys():
		if other != self and other._is_stale(): # saiu da tela: ninguém a posa nem a mede; deixa a vaga e, se não voltar logo, a malha cheia
			_near_ones.erase(other)
			other._rest_later()
	for other in _near_ones:
		bigger += int(other != self and _near_ones[other] > _near_ones[self])
	return bigger < CLOSEST or a.driven or a.is_self or a._selected


## Faz tempo que ninguém mede o tamanho dela na tela (em tempo e em quadros: um quadro longo não envelhece ninguém)?
const STALE_MS := 200
const STALE_FRAMES := 6
func _is_stale() -> bool:
	return not pinned and Time.get_ticks_msec() - _checked > STALE_MS and Engine.get_process_frames() - _checked_frame > STALE_FRAMES


static func level_for(frac: float, now: int) -> int:
	for i in SIZES.size():
		if frac >= SIZES[i][1 if now >= 0 and now <= i else 0]:
			return i
	return 3


## Milissegundos entre uma pose e a outra: quem ocupa a tela posa em todo quadro (`PoseLod` já revezou os de perto acima de 125 FPS).
static func pace_for(frac: float) -> int:
	return 0 if frac >= PoseLod.FULL_FRAC else 33 if frac >= PoseLod.HALF_FRAC else 66 if frac >= PoseLod.QUARTER_FRAC else 120


func _is_watched() -> bool:
	return a.driven or a.is_self or a._selected or a.loose != null


## O corpo do jogador e o escolhido não esperam a vez, de qualquer tamanho; o corpo solto também não: ninguém o repõe depois.
## Quem corre mais que gente também não: entre uma pose e outra ele anda muito.
func pace() -> int:
	if _is_watched() or a.sprints and a.is_moving():
		return 0
	return STILL_PACE if _pace == 0 and a.power == null and (_seen_frac < STRIDE_FRAC or not a.is_moving()) else _pace


## Quem ocupa a tela: 62 poses por segundo, contadas pelo relógio e não por quadros (a 60 FPS ou menos, todo quadro). De perto, quem anda posa em
## todo quadro: entre uma pose e outra o pé no chão corre com o corpo, 1 a 2 cm, que abaixo de `STRIDE_FRAC` não chegam a 2 pixels em 1080p.
const STRIDE_FRAC := 0.2
const STILL_PACE := 16

## De quando se conta a próxima vez de quem posou em `tick`: a sobra desta espera vale para a outra.
func next_turn(last: int, tick: int) -> int:
	return mini(last + STILL_PACE, tick) if pace() == STILL_PACE and tick - last < STILL_PACE * 2 else tick


var due := false
var _pace := 0
var _seen_frac := 0.0
var _posed := -1000
var _late := false
var _state: Array = []


## O corpo ainda não desenharia uma pose nova agora? Então nem o boneco precisa dela. Peça trocada ou LOD novo não esperam.
func waits(now: int) -> bool:
	if now - _posed >= SLOWEST or now - _posed >= pace(): # é chamada por pessoa e por quadro: o barato primeiro
		return false
	return fig != null and not _late and visible and not changed()


## Alguma peça do boneco mudou desde a última pose? A nova não fica um quadro no ar.
func changed() -> bool:
	return _state.is_empty() or a._face != _was_face or a._beard != _was_beard or a._hat != _was_hat or a._rig != _was_rig \
			or a._tool_kind != _was_kind or a._held != _was_held or a._load != _was_load


const SLOWEST := 120 ## o maior intervalo de `pace_for`
var _was_face: Variant
var _was_beard: Variant
var _was_hat: Variant
var _was_rig: Variant
var _was_held: Variant
var _was_load: Variant
var _was_kind := ""


const CHECK_MS := 50 ## de quanto em quanto tempo o tamanho na tela é medido
var _checked := -1000
var _checked_frame := -1000


## O boneco acabou de ser desenhado deitado?
var _lies_key := ""
var _lies_so := false
func _lies() -> bool:
	if a._last_effective == "": # ainda sem pose
		return a.lies_down()
	if a._last_effective != _lies_key:
		_lies_key = a._last_effective
		_lies_so = a._lies(_lies_key)
	return _lies_so


## Depois de cada pose do jogo.
func follow() -> void:
	if paused:
		return
	if fig == null:
		if on and (due or Time.get_ticks_msec() - _checked >= CHECK_MS):
			check()
		return
	var now := [a.far_lod, a.bubble, a._first_person, a.near_detail, a._rig, a._face, a._beard, a._hat, a.blurred, a._tool_kind, a._held, a._load]
	if now != _state: # o LOD do jogo mudou de peças: esconde as de agora
		_state = now
		_was_rig = a._rig; _was_face = a._face; _was_beard = a._beard; _was_hat = a._hat; _was_kind = a._tool_kind; _was_held = a._held; _was_load = a._load
		_posed = -1000
		sync()
	if not stands(): # quem corre borrado continua posando: o rastro sai da pose dele
		return
	var tick := Time.get_ticks_msec()
	var wait := pace()
	if wait != STILL_PACE and tick - _posed < wait: # (quem ocupa a tela só chega aqui na vez dele: `waits`) mais longe, menos poses por segundo; a que ficou para trás sai no `_process`
		_props_back() # o que se segura fica com o corpo desenhado, não com a pose nova do boneco
		_late = true
		set_process(true)
		return
	_posed = next_turn(_posed, tick)
	_late = false
	if on and (due or tick - _checked >= CHECK_MS):
		check()
		if fig == null: # ficou um ponto na distância
			return
	var r: Rig = fig.rig
	var body: Transform3D = a._body.transform
	var rig = a._rig
	var on: bool = rig != null and rig.active
	var loose: bool = a.loose != null and a.loose.weight >= 1.0
	var lying: bool = loose or on and not rig._pelvis.visible or _lies()
	var lean: Basis = body.basis.orthonormalized()
	var flown := 0.0 # o tronco inteiro inclina no ar: a bacia vai com ele e as pernas atrás
	if a.power != null and not lying:
		flown = smoothstep(0.95, 0.7, lean.y.y) if a.power.pose in AIRBORNE or not a.power._now.is_empty() else 0.0
	if fig.form.infant and not lying: # quem ainda não anda não fica de pé: sentado no chão, e de gatinhas se sai do lugar
		if on and rig.gait > 0.05:
			Poses.crawl(r, fig.form, rig.phase)
		else:
			Poses.baby_sit(r, fig.form, sin(float(tick) * 0.0021))
		if not r.coarse:
			_expression(r)
		fig.draw(true)
		_dress_up(r)
		_props.clear()
		return
	var stoop: float = fig.form.stoop
	var hip_old: Vector3 = body * Vector3(0, a.hip_y, 0)
	var walk := 0.0
	var up: float = a.power.lift * _u if a.power != null else 0.0 # #1368: no telhado ou no ar, o chão da passada é onde o corpo está, não a rua
	var flies: bool = up > 0.0 and a.power.pose in AIRBORNE
	if lying:
		r.rot[Rig.PELVIS] = lean
		r.rot[Rig.WAIST] = Basis.IDENTITY
		r.rot[Rig.CHEST] = Basis.IDENTITY
		r.hip = hip_old * _u - Vector3(0, r.hip_y, 0)
	else:
		if on:
			hip_old = rig._pelvis.position
			walk = 0.0 if flies else rig.gait
		var low := clampf((1.0 - hip_old.y / a.hip_y) / 0.35, 0.0, 1.0)
		r.hip = Vector3(hip_old.x * _u, (r.hip_y + (hip_old.y - a.hip_y) * _u if hip_old.y > a.hip_y else lerpf(hip_old.y / a.hip_y * r.hip_y, hip_old.y * _u + 0.03, low)) - r.hip_y - 0.006, hip_old.z * _u)
		if walk > 0.0: # a perna de apoio quase reta: a bacia fica na altura que as pernas desta pessoa alcançam, e não na do boneco
			var most := (r.thigh + r.shin) * 0.988
			var top := up + r.hip_y - 0.006
			for i in 2:
				var foot := _foot(r, i, rig, walk)
				_feet[i] = foot
				var gap := foot.z - r.hip.z
				var lift := foot.y + sqrt(maxf(most * most - gap * gap, 0.04)) - r._off[Rig.THIGH_L].y
				var h := clampf(0.5 + 0.5 * (lift - top) / 0.03, 0.0, 1.0)
				top = lerpf(lift, top, h) - 0.03 * h * (1.0 - h)
			r.hip.y = lerpf(r.hip.y, top - r.hip_y, walk)
		var q := lean.get_rotation_quaternion()
		var sway := 0.0
		var twist := 0.0
		if walk > 0.0:
			sway = sin(rig.phase) * walk; twist = cos(rig.phase) * walk
		var still := 1.0 - walk
		var side := 1.0 if a.npc_id % 2 == 0 else -1.0
		r.rot[Rig.PELVIS] = Poses.e(0.02, -0.10 * twist + 0.04 * still * side, 0.035 * sway + 0.045 * still * side * (1.0 - low))
		if flown > 0.0:
			r.rot[Rig.PELVIS] = Basis(r.rot[Rig.PELVIS].get_rotation_quaternion().slerp(q, flown))
			q = q.slerp(Quaternion.IDENTITY, flown)
		r.rot[Rig.WAIST] = Basis(Quaternion.IDENTITY.slerp(q, 0.45)) * Poses.e(stoop * 0.30, 0.09 * twist, -0.03 * sway - 0.05 * still * side * (1.0 - low))
		r.rot[Rig.CHEST] = Basis(Quaternion.IDENTITY.slerp(q, 0.55)) * Poses.e(stoop * 0.45 - 0.03, 0.12 * twist - 0.03 * still * side, -0.03 * still * side * (1.0 - low))
	var nod: Basis = a._head.transform.basis.orthonormalized()
	r.rot[Rig.NECK] = Poses.e(0.03 - stoop * 0.30, 0, 0) * Basis(Quaternion.IDENTITY.slerp(nod.get_rotation_quaternion(), 0.35))
	r.rot[Rig.HEAD] = Poses.e(-0.03 - stoop * 0.30, 0, 0) * Basis(Quaternion.IDENTITY.slerp(nod.get_rotation_quaternion(), 0.65))
	r.trunk()
	_held = rig.holding.held_by if on and rig.holding != null and rig.holding.needed(a, rig) else NONE
	var lead := 1 if _held[1] != null and _held[1].has("first") else 0 # a mão que manda vai primeiro: a outra segue a peça
	_first = null
	for i in 2:
		_arm(r, i if lead == 0 else 1 - i, rig if on else null, body, lean)
		_leg(r, i, rig if on else null, lying or flown > 0.5, walk)
	if not lying:
		Poses.crutch(r, fig.form, 0.10 + (0.22 * cos(rig.phase) * walk if on else 0.0))
	if not r.coarse:
		_expression(r)
	fig.draw(true, on and not lying and flown <= 0.5)
	_dress_up(r)
	_props.clear()
	if on:
		_carry(rig, body)
	_props_back()


static var REST_HAND: Array[Basis] = [Poses.e(0, -0.16, 0), Poses.e(0, 0.16, 0)]


## O braço: a mão vai para onde a pose do jogo a pôs, na medida deste braço; o cotovelo cai para fora e para trás.
func _arm(r: Rig, i: int, rig, body: Transform3D, lean: Basis) -> void:
	var s := -1.0 if i == 0 else 1.0
	var root := Rig.ARM_R if i == 0 else Rig.ARM_L
	var arm: Node3D = a._arms[i]
	var b := arm.transform.basis.orthonormalized()
	var fore: Basis = rig._elbows[i].transform.basis if rig != null else Basis.IDENTITY
	var v: Vector3 = (b * Vector3(0, -Pose.UPPER_ARM, 0) + b * fore * Vector3(0, -Pose.FOREARM, 0)) / (Pose.UPPER_ARM + Pose.FOREARM)
	var reach := r.upper + r.fore
	var loose := smoothstep(0.80, 0.99, -v.y / maxf(v.length(), 0.01))
	var free: float = rig.free_arm[i] if rig != null else 0.0
	if rig != null: # #1419: o braço que balança com o passo é solto o arco inteiro: o cotovelo abria para fora, e voltava, cada vez que a mão ia atrás
		loose = lerpf(loose, 1.0, maxf(free, rig.run * rig.gait))
	elif a._last_effective == "walk": # de mais longe, sem o rig: o mesmo (o gesto e o colo erguem o braço mais que o passo)
		loose = lerpf(loose, 1.0, 1.0 - smoothstep(0.95, 1.15, absf(arm.rotation.x) + absf(arm.rotation.z)))
	var chest := r.turn[Rig.CHEST]
	var hand := chest * ((v + Vector3(s * sin(_open + 0.03), 0.0, 0.055) * loose) * reach * lerpf(0.97, 0.965, loose))
	var base := r.at[r.PARENT[root]] + r.turn[r.PARENT[root]] * r._off[root]
	if free > 0.0: # a distância do ombro à mão sai da dobra do cotovelo: quase esticado, um milímetro a mais na mão era um salto no cotovelo
		var bend: float = rig._swung[i].z + 0.16
		hand = hand.lerp(hand.normalized() * sqrt(r.upper * r.upper + r.fore * r.fore + 2.0 * r.upper * r.fore * cos(bend)), free)
	hand += base
	var pole := lean * Vector3(s * lerpf(0.9, 0.45, loose), lerpf(-0.9, -0.1, loose), lerpf(-0.45, -1.0, loose))
	if free > 0.0: # o cotovelo de quem balança vai e volta com a mão, sem abrir para o lado: o eixo da dobra é o do peito
		pole = pole.lerp((chest.x.cross(hand - base) / reach + chest.x * s * 0.12), free)
	var grip := 0.14
	var fixed := 1.0 if a.power != null and a.power.climb != null else (float(rig._ik_w[i]) if rig != null else 0.0) # na parede a mão fica onde agarra
	if rig != null and fixed > 0.001:
		var old: Vector3 = (body * (arm.position + (b * Vector3(0, -Pose.UPPER_ARM, 0) + b * fore * Vector3(0, -Pose.FOREARM, 0)))) * _u
		hand = hand.lerp(old, fixed)
		grip = 0.35
	if _held[i] != null:
		_grasp(r, i, rig, body)
		return
	if rig != null and rig.run > 0.0: # #1361: correndo, o cotovelo dobrado vai para trás, junto do corpo, e a mão fecha
		var runs: float = rig.run * rig.gait
		pole = pole.lerp(chest.x.cross((hand - base).normalized()) + chest.x * s * 0.2, runs) # #1419: no eixo do peito: com a mão à frente ele abria como asa
		grip = lerpf(grip, 0.8, runs)
	var long := base.distance_to(hand)
	var soft := reach * 0.94
	if long > soft: # #1419: o braço chega ao fim aos poucos: esticar de uma vez dava um estalo no cotovelo
		hand = base + (hand - base) * ((reach - (reach - soft) * exp((soft - long) / (reach - soft))) / long)
	r.reach(root, hand, pole)
	r.rot[root + 2] = REST_HAND[i]
	if not r.coarse: # de longe os dedos vão com a mão
		Poses.grip(r, root + 2, grip)


## Onde a pose do jogo pôs o tornozelo, na medida desta pessoa.
func _foot(r: Rig, i: int, rig, walk: float) -> Vector3:
	var s := -1.0 if i == 0 else 1.0
	var leg: Node3D = a._legs[i]
	var b := leg.transform.basis.orthonormalized()
	var foot: Vector3 = leg.position + b * Vector3(0, -a.thigh, 0) + b * rig._knees[i].transform.basis * Vector3(0, -a.shin, 0)
	return Vector3(s * r._off[Rig.THIGH_L].x * lerpf(1.08, 0.80, walk) + rig._pelvis.position.x * _u, (foot.y - Pose.ANKLE_H) * _u + r.ankle, foot.z * _u + 0.035 * (1.0 - walk) * (s if a.npc_id % 2 == 0 else -s))


var _feet: Array[Vector3] = [Vector3.ZERO, Vector3.ZERO] ## os tornozelos desta pose, quando a passada já os achou
func _leg(r: Rig, i: int, rig, lying: bool, walk: float) -> void:
	var s := -1.0 if i == 0 else 1.0
	var root := Rig.THIGH_R if i == 0 else Rig.THIGH_L
	var leg: Node3D = a._legs[i]
	var b := leg.transform.basis.orthonormalized()
	if rig == null or lying:
		var knee: Basis = rig._knees[i].transform.basis if rig != null else Basis(Vector3.RIGHT, 0.06 + 0.35 * absf(leg.rotation.x))
		r.rot[root] = r.turn[Rig.PELVIS].inverse() * b * (Basis(Vector3.RIGHT, -0.03 - 0.17 * absf(leg.rotation.x)) if rig == null else Basis.IDENTITY)
		r.rot[root + 1] = knee
		r.rot[root + 2] = (r.rot[root] * knee).inverse() if not lying else Poses.e(0.5)
		return
	var knee: Basis = rig._knees[i].transform.basis
	var turn: Basis = (b * knee * rig._ankles[i].transform.basis).orthonormalized()
	var still := 1.0 - walk
	r.reach(root, _feet[i] if walk > 0.0 else _foot(r, i, rig, walk), Vector3(0.18 * s, 0, 1))
	r.rot[root + 2] = r.turn[root + 1].inverse() * turn * Poses.e(0, 0.14 * s * (0.5 + 0.5 * still), 0)


const PALM := Vector3(-0.026, -0.080, 0.004) ## do punho ao meio do punho fechado, na mão esquerda (a direita espelha x)
var _bend: Array[Vector3] = [Vector3.ZERO, Vector3.ZERO]
var _side: Array[Vector3] = [Vector3.ZERO, Vector3.ZERO] ## para que lado do cabo o antebraço ficou, na pose anterior (no corpo)
const SIDE_CLEAR := 0.35
var _roll: Array[float] = [0.0, 0.0] ## o giro do antebraço na pose anterior
const ROLL_KEEP := 0.7 ## rad além de meia volta até onde ele segue para o mesmo lado
var _first: Variant = null ## a palma que manda neste quadro: {old, new} (metros, no corpo)
var _props: Array = [] ## [peça, onde está no ator]
var _front := 0.18 ## até onde vão a barriga e as costas desta pessoa (metros), do eixo do corpo
var _back := 0.16
const DOLL_FRONT := 0.18
const DOLL_BACK := 0.165


const AIRBORNE: Array[String] = preload("res://Scenes/power/power_poses.gd").AIRBORNE
const DOLL_HEAD := 0.13 ## o raio da cabeça do boneco e, abaixo, meia largura e meia grossura do tronco dele, e do quadril ao ombro (unidades)
const DOLL_TRUNK := Vector3(0.15, 0.295, 0.114)
var _anchors: Dictionary = {} ## âncora -> nó que vai com o osso, na medida em que as peças do boneco cabem neste corpo
var _crest: MeshInstance3D ## o cabelo que se ergue de uma forma de poder
var _aura := Color(-1, 0, 0)


## O nó em que uma peça feita para o boneco se prende neste corpo.
func holder(anchor: String) -> Node3D:
	if not _anchors.has(anchor):
		var node := Node3D.new()
		add_child(node)
		_anchors[anchor] = node
		_seat(anchor, node, fig.rig)
	return _anchors[anchor]


func _seat(anchor: String, node: Node3D, r: Rig) -> void:
	var hs := r._scale[Rig.HEAD].x.x
	var hips := r.at[Rig.PELVIS]
	var top := (r.at[Rig.ARM_L] + r.at[Rig.ARM_R]) * 0.5
	var trunk := Vector3(_wide / DOLL_TRUNK.x, hips.distance_to(top) / DOLL_TRUNK.y, (_front + _back) * 0.5 / DOLL_TRUNK.z)
	var turn := r.turn[Rig.CHEST]
	match anchor:
		"head":
			turn = r.turn[Rig.HEAD]
			node.transform = Transform3D(turn * Basis.from_scale(Vector3(0.078, 0.118, 0.098) * hs / DOLL_HEAD), r.at[Rig.HEAD] + turn * Vector3(0, 0.105, 0.0) * hs)
		"torso":
			node.transform = Transform3D(turn * Basis.from_scale(trunk), hips.lerp(top, 0.34) + turn * Vector3(0, 0, (_front - _back) * 0.5))
		"back":
			trunk.x = r.at[Rig.ARM_L].distance_to(r.at[Rig.ARM_R]) * 0.5 / DOLL_TRUNK.x
			node.transform = Transform3D(turn * Basis.from_scale(trunk), top + turn * Vector3(0, 0.02, -_back * 0.85))
		"waist":
			turn = r.turn[Rig.WAIST]
			node.transform = Transform3D(turn * Basis.from_scale(trunk), hips.lerp(top, 0.2) + turn * Vector3(0, 0, (_front - _back) * 0.5))
		_:
			var left := anchor.ends_with("R") # o lado x positivo do corpo é o R das peças do boneco (`power_body._holder`)
			var bone := (Rig.HAND_L if left else Rig.HAND_R) if anchor.begins_with("hand") else (Rig.FOOT_L if left else Rig.FOOT_R)
			var fit := r._scale[Rig.FORE_L].x.length() if anchor.begins_with("hand") else r._scale[bone].x.length() * 1.15
			node.transform = Transform3D(r.turn[bone] * Basis.from_scale(Vector3(0.9, 1.3, 0.9) * fit), r.at[bone])


## O que está por cima do corpo neste quadro: a luz da roupa, da pele e do cabelo, as peças e o cabelo da forma. Tudo lido do boneco: quem o acende ou
## enfeita, seja o que for, aparece aqui.
func _dress_up(r: Rig) -> void:
	for anchor in _anchors:
		_seat(anchor, _anchors[anchor], r)
	var lit: Color = a._shirt.emission
	var hair: StandardMaterial3D = a._hair_mesh.material_override
	lit = lit.srgb_to_linear()
	lit.a = hair.emission_energy_multiplier if hair != null and hair.emission_enabled else 0.0
	if lit != _aura:
		_aura = lit
		fig.mesh_node.set_instance_shader_parameter("aura", Vector4(lit.r, lit.g, lit.b, lit.a))
	var raised: bool = a.power != null and (a.power.creature == null or not a.power.creature.visible) and not a.power.form.is_empty() and a.power.raises_hair()
	if raised:
		if _crest == null:
			_crest = MeshInstance3D.new()
			holder("head").add_child(_crest)
		_crest.mesh = a._hair_mesh.mesh
		_crest.material_override = a._hair_mesh.material_override
		_crest.material_overlay = a._hair_mesh.material_overlay
		_crest.rotation = a._hair_mesh.rotation
		_crest.scale = a._hair_mesh.scale
	elif _crest != null:
		_crest.queue_free()
		_crest = null


## #1361: a porta do rastro. A pessoa inteira na pose de agora, com o que veste, segura e leva da forma de poder: mesmas malhas, materiais e
## cores, sem remontar nada; vale também enquanto ela está borrada. Já em coordenadas do mundo (o pai fica na origem). Quem pede apaga.
func echo() -> Node3D:
	var out := Node3D.new()
	if fig == null:
		return out
	if a.power != null and a.power.creature != null and a.power.creature.visible: # #1370: o rastro é da criatura
		return a.power.creature.echo(out)
	var body: MeshInstance3D = Echo.of(fig)
	body.transform = fig.mesh_node.global_transform
	out.add_child(body)
	var rest := find_children("*", "MeshInstance3D", true, false)
	for prop in [a._tool, a._held, a._load, a._sack]:
		if prop != null and prop.visible:
			rest.append_array([prop] + prop.find_children("*", "MeshInstance3D", true, false))
	for piece in rest:
		if piece is MeshInstance3D and piece != fig.mesh_node and piece.visible:
			var twin := MeshInstance3D.new()
			twin.mesh = piece.mesh
			twin.material_override = piece.material_override
			twin.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			twin.transform = piece.global_transform
			out.add_child(twin)
	return out


## #1361: a malha que a rajada de quem passou correndo move; nulo enquanto não é este o corpo que se desenha.
func gust_mesh() -> GeometryInstance3D:
	return fig.mesh_node if stands() else null


## Uma palma no referencial deste nó (metros).
func palm(i: int) -> Vector3:
	var r: Rig = fig.rig
	var h := Rig.HAND_R if i == 0 else Rig.HAND_L
	return r.at[h] + r.turn[h] * _palm_off(r, i)


static func _root_of(i: int) -> int:
	return Rig.ARM_R if i == 0 else Rig.ARM_L


func _palm_off(r: Rig, i: int) -> Vector3:
	return PALM * Vector3(-1.0 if i == 0 else 1.0, 1, 1) * r._scale[Rig.HAND_L].y.length()


## #1188: fecha a mão `i` no que ela segura: o cabo atravessa o punho, o polegar para o lado da cabeça da peça, e o pulso dobra o que um pulso dobra.
func _grasp(r: Rig, i: int, rig, body: Transform3D) -> void:
	var s := -1.0 if i == 0 else 1.0
	var root := Rig.ARM_R if i == 0 else Rig.ARM_L
	var hold: Dictionary = _held[i]
	var old: Vector3 = body * (hold.palm as Vector3) * _u
	var axis: Vector3 = (body.basis * (hold.axis as Vector3)).normalized()
	var fist := _palm_off(r, i)
	var most := r.upper + r.fore + absf(fist.y) - 0.012
	var ratio: float = most / ((Pose.UPPER_ARM + Pose.FOREARM + Holding.PALM) * _u)
	var from := r.at[r.PARENT[root]] + r.turn[r.PARENT[root]] * r._off[root]
	var to: Vector3
	var slid := Vector3.ZERO
	if _first != null and hold.has("wide_too"): # a outra mão da caixa: do lado dela, na mesma altura e profundidade
		to = _first.new + old - _first.old
	elif _first != null and not hold.has("first"): # a segunda mão: no mesmo lugar da peça que a do boneco, mais perto da primeira se o braço não chega
		var gap: Vector3 = old - _first.old
		for k in 8:
			to = _first.new + gap * (1.0 - 0.07 * k)
			if from.distance_to(to) <= most:
				break
	else:
		var middle := old
		var half := Vector3.ZERO
		if hold.has("wide"): # as duas mãos dos lados: o meio da peça à frente do corpo
			var other: Vector3 = body * (_held[1 - i].palm as Vector3) * _u
			middle = (old + other) * 0.5; half = (old - other) * 0.5
		var c_old: Vector3 = body * Vector3(0, a._arms[i].position.y, 0) * _u
		var c_new := (r.at[Rig.ARM_L] + r.at[Rig.ARM_R]) * 0.5
		var ahead := body.basis.z.normalized()
		to = c_new + (middle - c_old) * ratio + half
		if hold.has("hang"): # o braço caído: ao lado do quadril desta pessoa
			to.x = s * maxf(absf(to.x), _wide + 0.05)
		else:
			to += ahead * maxf(_front - DOLL_FRONT, 0.0)
		if hold.has("wide"): # o braço não chega: as mãos correm para trás pelos lados da caixa e, se ainda falta, ela sobe
			var from_2 := r.at[r.PARENT[_root_of(1 - i)]] + r.turn[r.PARENT[_root_of(1 - i)]] * r._off[_root_of(1 - i)]
			for k in 16:
				var at := to + slid
				if from.distance_to(at) <= most and from_2.distance_to(at - half * 2.0) <= most:
					break
				if k < 8:
					slid -= ahead * 0.015
				else:
					slid += Vector3.UP * 0.015
			to += slid
			slid = slid.dot(ahead) * ahead # a caixa não corre com as mãos, só sobe
	var pole := body.basis * Vector3(0.8 * s, -0.85, -0.35)
	var d := (to - from).normalized()
	var last: Vector3 = _bend[i] # do pulso à palma na pose anterior: quase sempre a de agora
	var wrist := to - (body.basis * last if last != Vector3.ZERO else d * absf(fist.y))
	var hand := Basis.IDENTITY
	var settled := false
	var lean_side := Vector3.ZERO
	for k in 3: # o pulso depende do antebraço, e o antebraço do pulso
		r.reach(root, wrist, pole)
		var fore: Vector3 = (r.at[root + 2] - r.at[root + 1]).normalized()
		var along := axis if axis.dot(Vector3.UP) + 0.4 * axis.z > -0.2 or not hold.has("hang") else -axis
		var side := fore - along * fore.dot(along)
		var clear := side.length()
		if clear < SIDE_CLEAR: # #1419: o cabo quase no rumo do antebraço: o lado da mão mudava a cada passo; vale o de antes
			var kept: Vector3 = body.basis * _side[i] if _side[i] != Vector3.ZERO else Vector3.DOWN
			side += (kept - along * kept.dot(along)) * (SIDE_CLEAR - clear)
			if side.length() < 0.01:
				side = Vector3.DOWN - along * Vector3.DOWN.dot(along)
		side = side.normalized()
		lean_side = body.basis.inverse() * side
		var bent := clampf(acos(clampf(fore.dot(along), -1.0, 1.0)), 1.0, 2.15) # o cabo cruza a palma em diagonal antes de o pulso quebrar
		var out := along * cos(bent) + side * sin(bent)
		var z := (along - out * along.dot(out)).normalized()
		hand = Basis((-out).cross(z), -out, z)
		var was := wrist
		wrist = to - hand * fist
		if was.distance_squared_to(wrist) < 0.0000003: # meio milímetro: já está
			settled = true
			break
	_bend[i] = body.basis.inverse() * (to - wrist)
	_side[i] = lean_side
	if not settled:
		r.reach(root, wrist, pole)
	# o antebraço gira com a mão (como o osso de verdade), senão o pulso torce como pano
	var bone := r._off[root + 2].normalized()
	var q := (r.turn[root + 1].inverse() * hand).get_rotation_quaternion()
	var roll := wrapf(2.0 * atan2(Vector3(q.x, q.y, q.z).dot(bone), q.w), -PI, PI)
	var near := _roll[i] + angle_difference(_roll[i], roll) # #1419: perto de meia volta ele trocava de lado de um quadro para o outro, e o antebraço dava a volta
	if absf(near) < PI + ROLL_KEEP:
		roll = near
	_roll[i] = roll
	r.rot[root + 1] = r.rot[root + 1] * Basis(bone, roll * 0.7)
	r.turn[root + 1] = r.turn[root + 1] * Basis(bone, roll * 0.7)
	r.rot[root + 2] = r.turn[root + 1].inverse() * hand
	r.turn[root + 2] = hand
	Poses.grip(r, root + 2, 0.22 if hold.has("wide") or _held[1 - i] != null and _held[1 - i].has("wide") else 0.95)
	if hold.has("first"):
		_first = {"old": old, "new": r.at[root + 2] + hand * fist}
		hold.move = _first.new - _first.old - slid


## O que se segura vai com a palma desta pessoa; o que vai nas costas, com as costas dela.
func _carry(rig, body: Transform3D) -> void:
	for i in 2:
		var hold: Variant = _held[i]
		if hold != null and hold.has("first"):
			var at: Transform3D = body * (hold.at as Transform3D)
			at.origin += (hold.move as Vector3) / _u
			if hold.prop == a._tool and Grips.stands(a._tool_kind):
				at.origin.y = 0.016 # a ponta no chão
			_props.append([hold.prop, at])
	var back := Vector3(0, 0, minf(DOLL_BACK - _back, 0.02) / _u)
	if a._sack != null:
		a._sack.position = back


func _props_back() -> void:
	if _props.is_empty():
		return
	var into: Transform3D = a._body.transform.affine_inverse()
	for p in _props:
		if is_instance_valid(p[0]):
			(p[0] as Node3D).transform = into * p[1]


## A cabeça e o tronco como elipsoides por dentro da malha (mundo), para o teste.
func solids() -> Array:
	var r: Rig = fig.rig
	var hs := r._scale[Rig.HEAD].x.x
	var waist := (r.at[Rig.CHEST] + r.at[Rig.PELVIS]) * 0.5
	return [global_transform * Transform3D(r.turn[Rig.HEAD] * Basis.from_scale(Vector3(0.068, 0.10, 0.085) * hs), r.at[Rig.HEAD] + r.turn[Rig.HEAD] * Vector3(0, 0.10, 0.01) * hs),
		global_transform * Transform3D(r.turn[Rig.CHEST] * Basis.from_scale(Vector3(_wide * 0.85, (r.at[Rig.CHEST] - r.at[Rig.PELVIS]).length() * 0.8, (_front + _back) * 0.42)), waist + r.turn[Rig.CHEST] * Vector3(0, 0, (_front - _back) * 0.5))]


var _wide := 0.17


## A barriga, as costas e a largura do tronco no molde desta pessoa (de pé).
static func _measure(built: Dictionary) -> Vector3:
	var front := 0.0; var back := 0.0; var wide := 0.0
	var points: PackedVector3Array = built.body.p
	for k in range(0, points.size(), 3):
		var p := points[k]
		if p.y > 0.95 and p.y < 1.34 and absf(p.x) < 0.24:
			front = maxf(front, p.z)
			back = maxf(back, -p.z)
			if p.y < 1.08:
				wide = maxf(wide, absf(p.x))
	return Vector3(front, back, wide)


const FEEL := {"joy": [0.85, 0.12, 0.25, 0.0, 0.0], "anger": [-0.55, 0.0, -0.35, 1.0, 0.0], "grief": [-0.75, 0.05, 0.35, 0.0, 1.0], "fear": [-0.30, 0.45, 0.9, 0.0, 0.7],
	"shame": [-0.35, 0.0, 0.1, 0.2, 0.6], "loneliness": [-0.40, 0.0, 0.2, 0.0, 0.7]}

func _expression(r: Rig) -> void:
	var f: Array = FEEL.get(String(a.spec.get("expression", "")), [0.0, 0.0, 0.0, 0.0, 0.0])
	r.face.smile = f[0]; r.face.jaw = f[1]; r.face.brow = f[2]; r.face.frown = f[3]; r.face.sad = f[4]
	if a._bubble != null and a._bubble.visible: # fala: a boca abre e fecha
		r.face.jaw = 0.25 + 0.30 * sin(a._clock * 11.0) * sin(a._clock * 4.3)
	r.face.blink = clampf(1.0 - a._blink, 0.0, 1.0)
