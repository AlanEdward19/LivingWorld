extends Node
## #1453: o que só quem viajou vive. O outro eu ganha um nome sobre a cabeça («você, há 5 dias»); quem zela pela história (#1174) fala e espera resposta, na mesma
## linguagem das conversas; e o corpo que não é daqui (#1172), o estranho reconhecido e a história mudada (#1173) são ditos uma vez, quando mudam. Quem decide é o motor.

const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const Talk := preload("res://Scenes/multiverse/guardian_talk.gd")
const ASK_S := 20.0 ## o que não vem por aviso (o corpo, o rastro) é perguntado de longe em longe
const NEAR_S := 2.0 ## com o guardião ou o outro eu à vista
const TAG_AT := Vector3(0, 2.15, 0)

var app
var data
var talk: Talk = null
var me := {} ## o outro eu, como o motor o contou da última vez ({} = nenhum à vista)
var tag: Label3D = null
var _since := 0.0
var _asked := false
var _told := {} ## assunto -> o que já foi dito


func setup(p_app, p_data) -> void:
	name = "Tidings"
	app = p_app
	data = p_data


func hear(body: Dictionary) -> void:
	_since = 0.0
	me = body.self if body.get("self") is Dictionary else {}
	_wear_tag()
	var guardian: Dictionary = body.guardian if body.get("guardian") is Dictionary else {}
	if talk == null and not guardian.is_empty():
		talk = Talk.new()
		add_child(talk)
		talk.setup(app, data)
	if talk != null:
		talk.hear(guardian)
	var felt: Dictionary = body.signature if body.get("signature") is Dictionary else {}
	_tell("signature", "" if felt.is_empty() else ("%s %s" % [felt.feeling, felt.get("why", "")]).strip_edges())
	var altered: Dictionary = body.altered if body.get("altered") is Dictionary else {}
	_tell("altered", "" if altered.is_empty() else Words.altered(altered))
	for other in body.get("strangers", []):
		_tell("stranger%d" % int(other.npcId), "Você sente em %s o que sente em si: não é deste universo." % other.name)


## Uma vez por assunto, e de novo só quando muda.
func _tell(subject: String, text: String) -> void:
	if text != "" and _told.get(subject, "") != text:
		app.toasts.push(text)
	if text != "" or not subject.begins_with("stranger"):
		_told[subject] = text


func _process(delta: float) -> void:
	if not app.player_hud.is_active:
		queue_free()
		return
	if not me.is_empty() and (tag == null or not is_instance_valid(tag)):
		_wear_tag() # a figura dele foi refeita
	_since += delta
	if _asked or _since < (NEAR_S if not me.is_empty() or talk != null and talk.visible else ASK_S):
		return
	_asked = true
	_since = 0.0
	var response: Dictionary = await data.crossing(app.player_hud.player_id)
	_asked = false
	if is_inside_tree() and response.ok:
		hear(response.body)


func _exit_tree() -> void:
	_drop_tag()


func _wear_tag() -> void:
	var body = app.world_view.npc_nodes.get(int(me.npcId)) if not me.is_empty() else null
	if body == null and not me.is_empty() and app.stage != null and app.stage.active:
		body = app.stage.interior_view.occupant_nodes.get(int(me.npcId))
	if body == null or not is_instance_valid(body):
		_drop_tag()
		return
	if tag == null or not is_instance_valid(tag) or tag.get_parent() != body:
		_drop_tag()
		tag = Label3D.new()
		tag.name = "OtherMe"
		tag.position = TAG_AT
		tag.font_size = 40
		tag.outline_size = 12
		tag.modulate = Color(1.0, 0.86, 0.55)
		tag.billboard = BaseMaterial3D.BILLBOARD_ENABLED
		tag.fixed_size = true
		tag.pixel_size = 0.0007
		body.add_child(tag)
	tag.text = Words.other_me(me, app.multiverse.calendar())


func _drop_tag() -> void:
	if tag != null and is_instance_valid(tag):
		tag.queue_free()
	tag = null
