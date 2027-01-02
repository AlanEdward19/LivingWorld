extends PanelContainer
## #912: a linha discreta que diz por que a colisão espera: o outro universo vive o tempo que deve (`jobs/current`), quanto já viveu e quantos
## dias faltam (`daysLeft`). Só existe com uma incursão à vista, e só aparece quando há o que dizer.

const WORKING := "catchingUp" ## a etapa do trabalho que é de uma incursão

const TOP := 64.0
const STEADY := 3 ## respostas seguidas com o mesmo trabalho antes de falar dele: a fatia de um dia comum acaba antes, e a linha piscaria

var app
var job_id := ""

var _seen_id := ""
var _seen := 0

var _label: Label
var _cancel: Button


func _init() -> void:
	name = "IncursionWait"
	visible = false
	set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	grow_horizontal = Control.GROW_DIRECTION_BOTH
	offset_top = TOP
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 10)
	add_child(row)
	_label = Label.new()
	row.add_child(_label)
	_cancel = Button.new()
	_cancel.text = "Cancelar"
	_cancel.tooltip_text = "Para por hoje. O outro universo continua amanhã, e a colisão espera por ele."
	_cancel.pressed.connect(cancel)
	row.add_child(_cancel)


## #1435: ela para o clique, então nunca fica por cima dos avisos nem dos botões do turno.
func _process(_delta: float) -> void:
	if visible and app != null and app.get("player_frame") != null:
		offset_top = maxf(TOP, app.player_frame.top_end() + 6.0)


## `one`: a incursão lida (`IncursionSky.read`); `job`: o corpo de `jobs/current`, ou nulo.
func tell(one: Dictionary, job: Variant) -> void:
	var id := str(job.get("jobId", "")) if working(job) else ""
	_seen = _seen + 1 if id != "" and id == _seen_id else 1
	_seen_id = id
	if _seen < STEADY:
		job = null
	var text := text_of(one, job)
	job_id = str(job.get("jobId", "")) if working(job) else ""
	_label.text = text
	_cancel.visible = job_id != "" and app.player_hud != null and app.player_hud.player_id != ""
	visible = text != ""


static func working(job: Variant) -> bool:
	return job is Dictionary and job.get("done") == false and job.get("stage") == WORKING


## Pura.
static func text_of(one: Dictionary, job: Variant) -> String:
	var days := int(one.get("days", 0))
	var left := "" if not one.get("waiting", false) or days <= 0 else "falta 1 dia" if days == 1 else "faltam %d dias" % days
	if working(job):
		var done: Variant = job.get("progress")
		var line := "O outro universo está alcançando o seu tempo: %d%%" % roundi(100.0 * clampf(float(done) if done is float or done is int else 0.0, 0.0, 1.0))
		return line if left == "" else "%s (%s para a colisão)" % [line, left]
	return "" if left == "" else "A colisão espera o outro universo alcançar o seu tempo: %s" % left


func cancel() -> void:
	if job_id == "" or app.api == null:
		return
	_cancel.disabled = true
	await app.api.cancel_multiverse_job(job_id, app.player_hud.player_id)
	_cancel.disabled = false
