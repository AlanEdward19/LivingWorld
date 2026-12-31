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
	if _on != null:
		TranslationServer.remove_translation(_on)
	_on = wanted
	current = id
	var root: Window = Engine.get_main_loop().root if Engine.get_main_loop() is SceneTree else null
	if root != null and not root.tree_exiting.is_connected(_let_go):
		root.tree_exiting.connect(_let_go)
	TranslationServer.add_translation(wanted)
	TranslationServer.set_locale("C") # o Godot só avisa a tela quando o idioma muda
	TranslationServer.set_locale(id)


## O tradutor é um script: preso no TranslationServer depois do fim dos scripts, derruba o processo na saída.
static func _let_go() -> void:
	if _on != null:
		TranslationServer.remove_translation(_on)
	_on = null
	_made.clear()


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


## A fala da conversa: a que o jogo escreveu sai traduzida; a digitada (ou a da IA) fica como foi dita.
static func spoken(text: String) -> String:
	if not _on is Phrases or not text.strip_edges().contains(" "):
		return text
	var said: Array = _on.whole(text)
	return said[0] if said[1] < Phrases.LOWER else text


## Na partida. Com `--steps` (medidas e capturas) o jogo fica em português, a não ser que LW_LANG diga outro.
static func start(settings, steps: bool) -> void:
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
		if current != PT and Engine.get_main_loop() is SceneTree:
			Engine.get_main_loop().root.propagate_notification(Node.NOTIFICATION_TRANSLATION_CHANGED)


## O que apareceu na tela e não tem tradução (LW_LANG_MISSES=arquivo): uma linha JSON por texto.
static func dump_misses() -> void:
	var path := OS.get_environment(MISSES)
	if path == "" or not _on is Phrases:
		return
	var file := FileAccess.open(path, FileAccess.WRITE)
	for text in _on.misses:
		file.store_line(JSON.stringify([_on.misses[text], text, String(_on._get_message(text, ""))]))
