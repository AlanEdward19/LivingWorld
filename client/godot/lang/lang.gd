extends RefCounted
## #1373: o idioma do jogo. Português é o texto do código; os outros são catálogos em `lang/<idioma>/*.json` lidos por `phrases.gd`.
## Trocar vale na hora: o Godot reescreve cada controle da tela. Nada do idioma chega ao motor: o mundo e o hash são os mesmos.

const Phrases := preload("res://lang/phrases.gd")
const PT := "pt_BR"
const EN := "en_US"
const CHOICES: Array = [[PT, "Português (Brasil)"], [EN, "English (US)"]] ## cada um no próprio idioma: é assim que quem procura o acha
const FOLDER := "res://lang/%s/"
const FILES: Array[String] = ["words", "client", "engine", "worlds", "fixes"] ## o último corrige os de antes
const ENV := "LW_LANG" ## captura e teste em outro idioma sem mexer nas preferências
const MISSES := "LW_LANG_MISSES" ## arquivo que recebe o que ficou sem tradução

static var _made := {} ## idioma -> Phrases, lido uma vez
static var _on: Translation
static var current := PT
static var _heard := {} ## os nomes que o mundo mandou: gente e lugar
static var _task := -1 ## a tradução em segundo plano
static var _asked: Array = []
static var _kept := 0 ## quantos nomes havia quando ela começou
static var _answers: Array = []
static var _fresh := {} ## o que acabou de ser traduzido e a tela ainda não pegou
static var _visit: Array = [] ## nós ainda por visitar atrás de `_fresh`
static var _scene: Array = [] ## os do mundo 3D, depois dos da tela
const VISIT_US := 500 ## por quadro: avisar a árvore inteira de uma vez custa dezenas de ms


## O idioma do sistema: português de qualquer país fica em português; o resto, em inglês.
static func of_system(locale: String = "") -> String:
	return PT if (locale if locale != "" else OS.get_locale()).to_lower().begins_with("pt") else EN


static func known(id: String) -> String:
	for choice in CHOICES:
		if choice[0] == id:
			return id
	return PT


static func use(id: String) -> void:
	id = known(id)
	var wanted: Translation = phrases(id)
	if _on == wanted and current == id:
		return
	_wait()
	if _on != null:
		TranslationServer.remove_translation(_on)
	_on = wanted
	for name in _heard if id != PT else {}:
		wanted.keep(name)
	current = id
	var root: Window = Engine.get_main_loop().root if Engine.get_main_loop() is SceneTree else null
	if root != null and not root.tree_exiting.is_connected(_let_go):
		root.tree_exiting.connect(_let_go)
	TranslationServer.add_translation(wanted)
	TranslationServer.set_locale("C") # o Godot só avisa a tela quando o idioma muda
	TranslationServer.set_locale(id)


## O tradutor é um script: preso no TranslationServer depois do fim dos scripts, derruba o processo na saída.
static func _let_go() -> void:
	_wait()
	_asked = []
	_visit = []
	_scene = []
	if _on != null:
		TranslationServer.remove_translation(_on)
	_on = null
	_made.clear()
	_heard.clear()


## Devolve o jogo ao estado de fábrica (testes).
static func off() -> void:
	_let_go()
	current = PT
	TranslationServer.set_locale(OS.get_locale())


static func phrases(id: String) -> Phrases:
	if not _made.has(id):
		var made := Phrases.new()
		made.locale = id
		made.decimal_point = id != PT
		made.watch = OS.get_environment(MISSES) != ""
		for file in FILES:
			made.learn(read(id, file))
		for name in read(id, "names"):
			made.names[name] = true
		_made[id] = made
	return _made[id]


static func read(id: String, file: String) -> Dictionary:
	var path := FOLDER % id + file + ".json"
	if not FileAccess.file_exists(path):
		return {}
	var said = JSON.parse_string(FileAccess.get_file_as_string(path))
	return said if said is Dictionary else {}


## Texto que o Godot não traduz sozinho (desenhado com draw_string, add_text) e função estática, que não tem `tr`.
static func say(text: String) -> String:
	return String(TranslationServer.translate(text))


## Fala de gente dentro de um texto de tela: a que o jogo escreveu sai traduzida; a digitada (ou a da IA) fica como foi dita.
static func speech(text: String) -> String:
	return text if current == PT else Phrases.FREE + text + Phrases.FREE_END


## O idioma de quem joga, para a API: só a fala do morador com IA olha isto. Em português o pedido é o de sempre.
static func header() -> PackedStringArray:
	return PackedStringArray() if current == PT else PackedStringArray(["Accept-Language: " + current.replace("_", "-")])


## O mesmo, num recado que vai pelo canal do jogador.
static func tagged(message: Dictionary) -> Dictionary:
	return message if current == PT else message.merged({"language": current.replace("_", "-")})


## Nome de gente ou de lugar, dito por quem o recebe do mundo: "Morena" e "Ela" são nomes, não palavras. O lugar de cenário com nome
## composto ("Vale da Brasa") tem tradução própria e não passa por aqui.
static func person(name: String) -> void:
	if name != "" and not _heard.has(name):
		for part in name.split(" ", false):
			_hear(part)
		_heard[name] = true


static func place(name: String) -> void:
	if not name.contains(" "):
		_hear(name)


static func _hear(name: String) -> void:
	if not _heard.has(name):
		_heard[name] = true
		if current != PT and _on is Phrases:
			_on.keep(name)


## Com o jogo aberto, a tradução nunca passa de `Phrases.FRAME_US` por quadro: o resto é traduzido em outro fio e a tela é avisada.
static func pace(tree: SceneTree) -> void:
	for choice in CHOICES:
		phrases(choice[0]).paced = true
	if not tree.process_frame.is_connected(_step):
		tree.process_frame.connect(_step)


static func _step() -> void:
	if _task >= 0:
		if WorkerThreadPool.is_task_completed(_task):
			_fresh.clear()
			for text in _asked:
				_fresh[text] = true
			_wait()
			_visit = [Engine.get_main_loop().root]
	elif not _visit.is_empty() or not _scene.is_empty():
		_deliver(Time.get_ticks_usec() + VISIT_US)
	elif _on is Phrases and not _on.later.is_empty():
		_asked = _on.later.keys()
		_on.later.clear()
		_answers = []
		_kept = _on.kept.size()
		_task = WorkerThreadPool.add_task(_work.bind(_on.twin(), _asked, _answers))


## Procura, aos poucos, quem mostra um texto que acabou de ser traduzido, e só a ele avisa.
static func _deliver(until: int) -> void:
	while Time.get_ticks_usec() < until:
		if _visit.is_empty():
			if _scene.is_empty():
				return
			_visit = _scene
			_scene = []
		var node = _visit.pop_back()
		if not is_instance_valid(node) or not node.is_inside_tree(): # saiu da tela no meio da visita
			continue
		for child in node.get_children(true):
			if child is Node3D and not node is Node3D:
				_scene.append(child)
			else:
				_visit.append(child)
		var text = node.get(&"text")
		if text is String:
			if _fresh.has(text) or (node is Control and _fresh.has(node.tooltip_text)) or node is OptionButton or node is LineEdit:
				node.notification(Node.NOTIFICATION_TRANSLATION_CHANGED)
		elif node is Control and not node is Container or node is Window and node != node.get_tree().root:
			node.notification(Node.NOTIFICATION_TRANSLATION_CHANGED)
		if node.get_script() != null:
			if text is not String and node is Container:
				node.notification(Node.NOTIFICATION_TRANSLATION_CHANGED) # o que ela escreveu uma vez, ela refaz
			if node is CanvasItem and node.has_method(&"_draw"):
				node.queue_redraw()


static func _work(maker: RefCounted, texts: Array, out: Array) -> void:
	for text in texts:
		out.append(maker.whole(text))


static func _wait() -> void:
	if _task < 0:
		return
	WorkerThreadPool.wait_for_task_completion(_task)
	_task = -1
	if _on is Phrases and _on.kept.size() != _kept: # chegou nome novo no meio: de novo, sabendo dele
		for text in _asked:
			_on.later[text] = true
	elif _on is Phrases:
		for i in mini(_asked.size(), _answers.size()):
			_on.remember(_asked[i], _answers[i])


## Avisa a tela de que há tradução nova: os controles se reescrevem, e quem desenha o próprio texto desenha de novo.
static func refresh() -> void:
	if not Engine.get_main_loop() is SceneTree:
		return
	var root: Window = Engine.get_main_loop().root
	root.propagate_notification(Node.NOTIFICATION_TRANSLATION_CHANGED)
	for item in root.find_children("*", "Control", true, false):
		if item.get_script() != null and item.has_method(&"_draw"):
			item.queue_redraw()


## Na partida. Com `--steps` (medidas e capturas) o jogo fica em português, a não ser que LW_LANG diga outro.
static func start(settings, steps: bool) -> void:
	if not steps and Engine.get_main_loop() is SceneTree:
		pace(Engine.get_main_loop())
	var forced := OS.get_environment(ENV)
	if forced != "":
		use(forced)
	elif steps:
		use(PT)
	else:
		if not settings.language_chosen:
			settings.language = of_system()
		use(settings.language)


## Os pacotes de mundo trazem as próprias traduções (`texts` no pack.json, servido em GET /packs).
static func learn_packs(packs: Variant) -> void:
	if not packs is Array:
		return
	_wait()
	for pack in packs:
		var texts = pack.get("texts") if pack is Dictionary else null
		if not texts is Dictionary:
			continue
		for choice in CHOICES:
			if texts.get(choice[0]) is Dictionary:
				phrases(choice[0]).learn(texts[choice[0]], false)


static func fetch_packs(api) -> void:
	var answer: Dictionary = await api.packs()
	if answer.ok:
		learn_packs(answer.body)
		if current != PT:
			refresh()


## O que apareceu na tela e não tem tradução (LW_LANG_MISSES=arquivo): uma linha JSON por texto.
static func dump_misses() -> void:
	var path := OS.get_environment(MISSES)
	if path == "" or not _on is Phrases:
		return
	var file := FileAccess.open(path, FileAccess.WRITE)
	for text in _on.misses:
		file.store_line(JSON.stringify([_on.misses[text], text, String(_on._get_message(text, ""))]))
