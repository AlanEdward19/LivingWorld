extends PanelContainer
## #1369: a vida dupla de quem joga, em qualquer mundo: que nome usa, se está com a máscara, quantos o veem agora e quem desconfia ou sabe. Tudo é do motor (`secret`, em
## `GET /players/{id}/powers`); aqui só se mostra e se avisa quando alguém passa a desconfiar ou descobre. Quem só tem uma vida não vê nada, e a pergunta fica rara.

const ASK_S := 2.0
const RARE_S := 20.0
const CALM := Color("cfd8e3")
const ALERT := Color("ffb347")
const DANGER := Color("ff6b5a")

var app
var line := Label.new()
var known := {} ## id -> porcentagem já avisada
var _left := 1.0
var _asking := false
var _whose := -1


const TOP := 64.0


static func attach(owner, layer: Node) -> PanelContainer:
	var made := new()
	made.name = "SecretView"
	made.app = owner
	layer.add_child(made)
	return made


func _init() -> void:
	visible = false
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	grow_horizontal = Control.GROW_DIRECTION_BOTH
	offset_top = TOP
	var back := StyleBoxFlat.new()
	back.bg_color = Color(0.05, 0.06, 0.09, 0.62)
	back.set_corner_radius_all(12)
	back.content_margin_left = 14
	back.content_margin_right = 14
	back.content_margin_top = 4
	back.content_margin_bottom = 5
	add_theme_stylebox_override("panel", back)
	line.add_theme_font_size_override("font_size", 14)
	add_child(line)


func _process(delta: float) -> void:
	if visible:
		offset_top = maxf(TOP, (app.player_frame.end_above(self) if app.player_frame != null else app.toasts.bottom()) + 6.0) # abaixo dos avisos, dos botões do turno e da espera da colisão, nunca por cima
	_left -= delta
	if _left > 0.0 or _asking or app.player_hud == null:
		return
	if not app.player_hud.is_active:
		visible = false
		_left = 1.0
		return
	_ask()


func _ask() -> void:
	_asking = true
	var id: int = app.player_hud.npc_id
	var response: Dictionary = await app.api.player_powers(app.player_hud.player_id)
	if not is_inside_tree():
		return
	_asking = false
	if response.ok and response.body is Dictionary: # o sol do painel de poderes muda ao entrar e sair de casa, e ele só relê depois de um uso
		var play = app.player_hud.power_play
		if play != null and play.view.sun.get_slice(" · ", 0) != play.view.sunlight(response.body.get("sun")).get_slice(" · ", 0): # compara com o que está escrito; o guardado muda a toda hora e não conta
			play.refresh()
		if app.player_hud.fine == Vector2.INF: # quem ia andando quando foi assumido está onde o motor diz, não onde a tela o desenhou por último
			app.player_hud._read_pose()
	var secret: Variant = response.body.get("secret") if response.ok and response.body is Dictionary else null
	_left = ASK_S if secret is Dictionary else RARE_S
	tell(id, secret if secret is Dictionary else {})


## Acabou de mexer na vida dupla: pergunta já.
func soon() -> void:
	_left = 0.2


func tell(id: int, secret: Dictionary) -> void:
	if id != _whose: # outro corpo: o que já se sabia dele não é novidade
		_whose = id
		known = {-1: 0}
	visible = not secret.is_empty()
	if secret.is_empty():
		return
	var news: Array = headlines(known, secret)
	var first: bool = known.has(-1)
	known = {}
	for who in secret.get("known", []):
		known[int(who.id)] = int(who.percent)
	if not first and app.toasts != null:
		for text in news:
			app.toasts.push(text)
	var said := status(secret)
	line.text = said[0]
	line.add_theme_color_override("font_color", said[1])


## [frase, cor]: mascarado, o risco é ser reconhecido de perto; de cara limpa, é usar o poder na frente de alguém.
static func status(secret: Dictionary) -> Array:
	var many := int(secret.get("watchers", 0))
	var seen := "ninguém olhando" if many == 0 else ("1 pessoa olhando" if many == 1 else "%d pessoas olhando" % many)
	if many > 0 and secret.get("nearest") is String:
		seen += " (%s)" % secret.nearest
	if bool(secret.get("masked", false)):
		return ["%s · %s" % [String(secret.persona).left(1).to_upper() + String(secret.persona).substr(1), seen], CALM if many == 0 else ALERT]
	return ["Cara limpa · %s" % seen, CALM if many == 0 else DANGER]


## O que mudou em quem sabe: quem descobriu e quem passou a desconfiar.
static func headlines(before: Dictionary, secret: Dictionary) -> Array:
	var out: Array = []
	for who in secret.get("known", []):
		var had := int(before.get(int(who.id), 0))
		var now := int(who.percent)
		if now >= 100 and had < 100:
			out.append("%s descobriu seu segredo%s" % [who.name, "" if bool(who.get("keeps", true)) else " e pode contar"])
		elif now > had:
			out.append("%s está desconfiando de você (%d%%)" % [who.name, now])
	return out
