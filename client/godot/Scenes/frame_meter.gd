extends Node
## #249: medida de continuidade da troca de escopo (só diagnóstico, ligada pelo passo `meter:`). Por trecho: quadros, tempo médio,
## pior quadro, quantos passaram de 100 ms, o maior salto da câmera entre quadros (metros) e quantos quadros o corpo do jogador
## ficou sem figura visível. #529: quadro com a cortina fechada (nada do mundo na tela) não conta salto nem corpo sumido; e a primeira
## distância da câmera ao corpo (no chão, metros) num quadro descoberto, para provar a 3ª pessoa já atrás dele.

const Grid := preload("res://Scenes/grid.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")

var app
var boot ## #536: medida que começa no menu (`menu;meter;resume`): o app nasce depois e é achado aqui
var frames := 0
var total_ms := 0.0
var worst_ms := 0.0
var over_100 := 0
var over_50 := 0
var over_33 := 0
var _samples := PackedFloat64Array()
var jump_worst := 0.0
var jump_at := 0.0
var rel_worst := 0.0 ## maior salto da câmera RELATIVO ao corpo seguido e ao giro (descontado o andar e o olhar do jogador)
var rel_at := 0.0
var _last_rel := Vector3.INF
var body_missing := 0
var first_reach := -1.0 ## #529: metros (no chão) da câmera ao corpo no 1º quadro descoberto com corpo; -1 = nenhum
var first_height := -1.0 ## e a altura da câmera sobre os pés do corpo nesse quadro (metros)
var first_at := -1.0 ## #552: segundos do começo do trecho até esse quadro (quanto a cortina durou)
var slow: Array = [] ## [{ms, t, onde}] de cada quadro > 100 ms no trecho (#536: `onde` = etapas do FrameCost que pesaram no quadro)
var _cost_before: Dictionary = {}
var _count_before: Dictionary = {}
var _last_us := 0
var _last_cam := Vector3.INF
var _clock := 0.0
var _ignore := 0
var worst_shown_ms := 0.0 ## #536: o pior quadro com o jogo à vista (fora dos que a tela de entrada cobre do começo ao fim)
var _covered_before := true


func _ready() -> void:
	_last_us = Time.get_ticks_usec()
	get_tree().process_frame.connect(_mark.bind(0)) # #561: o quadro lento diz se foi script, desenho ou o resto (física, espera da placa)
	RenderingServer.frame_pre_draw.connect(_mark.bind(1))
	RenderingServer.frame_post_draw.connect(_mark.bind(2))
	reset()


func reset() -> void:
	frames = 0
	total_ms = 0.0
	worst_ms = 0.0
	worst_shown_ms = 0.0
	over_100 = 0
	over_50 = 0
	over_33 = 0
	_samples.clear()
	jump_worst = 0.0
	rel_worst = 0.0
	_last_rel = Vector3.INF
	body_missing = 0
	first_reach = -1.0
	first_height = -1.0
	first_at = -1.0
	slow = []
	_clock = 0.0
	_last_cam = Vector3.INF
	_last_us = Time.get_ticks_usec()


## Os próximos `count` quadros não entram na medida (captura de tela).
func ignore(count: int) -> void:
	_ignore = count


## #561: o quadro é medido na virada (início do processo): o intervalo de uma virada à outra é o processo, o desenho e o resto do mesmo
## quadro, e as etapas do FrameCost somadas nele são as dele (antes, medido no `_process` do medidor, no meio do quadro).
func _tick() -> void:
	var now := Time.get_ticks_usec()
	var ms := (now - _last_us) / 1000.0
	_last_us = now
	if _ignore > 0:
		_ignore -= 1
		_costly_stages()
		return
	frames += 1
	total_ms += ms
	_samples.append(ms)
	if ms > 33.0:
		over_33 += 1
	_clock += ms / 1000.0
	worst_ms = maxf(worst_ms, ms)
	var where := _costly_stages() + _split()
	if app == null and boot != null and boot.get("app") != null:
		app = boot.app
	var covered := _covered()
	var behind := covered and _covered_before # o quadro inteiro atrás da tela de entrada (o jogo ainda não está à vista)
	_covered_before = covered
	if not behind:
		worst_shown_ms = maxf(worst_shown_ms, ms)
	if behind:
		where = "[tela de entrada] " + where
	if ms > 100.0:
		over_100 += 1
		slow.append({"ms": snappedf(ms, 0.1), "t": snappedf(_clock, 0.01), "onde": where})
	if ms > 50.0:
		over_50 += 1
		if ms <= 100.0 and slow.size() < 40:
			slow.append({"ms": snappedf(ms, 0.1), "t": snappedf(_clock, 0.01), "onde": where})


func _process(_delta: float) -> void:
	if app == null and boot != null and boot.get("app") != null:
		app = boot.app
	if app == null or not is_instance_valid(app) or app.get("rig") == null:
		return
	var cam: Camera3D = app.rig.camera
	if _covered(): # #529: sob a cortina nada se vê: o corte da câmera para o corpo não é salto visível
		_last_cam = Vector3.INF
		_last_rel = Vector3.INF
	elif cam != null and cam.is_inside_tree():
		if _last_cam != Vector3.INF:
			var jump := cam.global_position.distance_to(_last_cam) * Grid.cell_meters
			if jump > jump_worst:
				jump_worst = jump
				jump_at = _clock
		_last_cam = cam.global_position
		var followed = app.rig.following
		if followed != null and is_instance_valid(followed) and followed.is_inside_tree():
			var rel: Vector3 = Basis(Vector3.UP, -app.rig.yaw) * (cam.global_position - followed.global_position)
			if _last_rel != Vector3.INF and rel.distance_to(_last_rel) * Grid.cell_meters > rel_worst:
				rel_worst = rel.distance_to(_last_rel) * Grid.cell_meters
				rel_at = _clock
			_last_rel = rel
		else:
			_last_rel = Vector3.INF
	if app.player_hud != null and app.player_hud.is_active and not _covered():
		var own = app.player_actor()
		if own == null or not is_instance_valid(own) or not own.is_visible_in_tree():
			body_missing += 1
		elif first_reach < 0.0 and cam != null and cam.is_inside_tree():
			var gap: Vector3 = cam.global_position - own.global_position
			first_reach = Vector2(gap.x, gap.z).length() * Grid.cell_meters
			first_height = gap.y * Grid.cell_meters
			first_at = _clock




## #536: as etapas medidas (FrameCost) que somaram mais de 4 ms desde o quadro anterior: diz o que pesou num quadro lento.
func _costly_stages() -> String:
	var parts: Array[String] = []
	for key in FrameCost.usec:
		var spent: int = int(FrameCost.usec[key]) - int(_cost_before.get(key, 0))
		if spent > 4000:
			var times: int = int(FrameCost.count.get(key, 0)) - int(_count_before.get(key, 0))
			parts.append("%s=%.0f%s" % [key, spent / 1000.0, "" if times <= 1 else "/%d" % times])
	_cost_before = FrameCost.usec.duplicate()
	_count_before = FrameCost.count.duplicate()
	return " ".join(parts)


var _marks := [0, 0, 0] ## #561: início do processo, antes do desenho e depois do desenho (µs) do quadro corrente
var _phases := [0.0, 0.0, 0.0] ## ms do último quadro inteiro: processo (script), desenho, resto (de depois do desenho ao processo seguinte)


func _mark(phase: int) -> void:
	var now := Time.get_ticks_usec()
	if phase == 0:
		var whole: bool = _marks[0] < _marks[1] and _marks[1] < _marks[2]
		_phases = [(_marks[1] - _marks[0]) / 1000.0, (_marks[2] - _marks[1]) / 1000.0, (now - _marks[2]) / 1000.0] if whole else [0.0, 0.0, 0.0]
		_tick()
	_marks[phase] = now


## #561: as fases do último quadro inteiro (ms): separa o quadro lento de script do de desenho (shader compilado, malha enviada à placa).
func _split() -> String:
	return " (processo=%.0f desenho=%.0f resto=%.0f)" % _phases


## Nada do mundo na tela: o menu (sem jogo ainda), a tela de entrada do jogo (#536) ou a cortina da entrada fechada (#529).
func _covered() -> bool:
	if app == null or not is_instance_valid(app):
		return true
	var loading = app.get("loading")
	if loading != null and is_instance_valid(loading) and loading.is_visible_in_tree():
		return true
	var curtain = app.get("curtain")
	return curtain != null and curtain.visible and curtain.modulate.a >= 0.99


func _percentile(sorted: PackedFloat64Array, fraction: float) -> float:
	if sorted.is_empty():
		return 0.0
	return sorted[clampi(ceili(sorted.size() * fraction) - 1, 0, sorted.size() - 1)]


func report(label: String) -> String:
	var sorted := _samples.duplicate()
	sorted.sort()
	return "meter[%s]: quadros=%d medio=%.1fms pior=%.1fms pior_a_vista=%.1fms >100ms=%d >50ms=%d salto_camera_max=%.2fm(t=%.2f) salto_relativo_max=%.2fm(t=%.2f) sem_figura=%d camera_corpo_1o=%.2fm(alto %.2fm, t=%.2fs) p50=%.2fms p99=%.2fms >33ms=%d heap_mib=%.1f lentos=%s" % [
		label, frames, total_ms / maxf(float(frames), 1.0), worst_ms, worst_shown_ms, over_100, over_50, jump_worst, jump_at, rel_worst, rel_at, body_missing, first_reach, first_height, first_at,
		_percentile(sorted, 0.5), _percentile(sorted, 0.99), over_33, OS.get_static_memory_usage() / 1048576.0, slow]
