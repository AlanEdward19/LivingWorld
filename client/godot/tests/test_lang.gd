extends "res://tests/test_base.gd"
## #1373: a camada de idioma, sem catálogo de verdade: cada teste diz as suas frases.

const Phrases := preload("res://lang/phrases.gd")
const Lang := preload("res://lang/lang.gd")


func after() -> void:
	Lang.off()


func _with(catalog: Dictionary) -> Phrases:
	var made := Phrases.new()
	made.learn(catalog)
	return made


func _is(made: Phrases, text: String, expected: String) -> void:
	eq(String(made._get_message(text, "")), expected, "«%s»" % text)


func test_whole_text_case_and_final_mark() -> void:
	var made := _with({"Comer agora": "Eat now", "cadeira": "chair", "Você está com fome.": "You're hungry."})
	_is(made, "Comer agora", "Eat now")
	_is(made, "Comer agora:", "Eat now:")
	_is(made, "COMER AGORA", "EAT NOW")
	_is(made, "Cadeira", "Chair")
	_is(made, " cadeira ", " chair ")
	_is(made, "Você está com fome.", "You're hungry.")
	_is(made, "Ana", "Ana")
	_is(made, "", "")


func test_holes_are_translated_and_can_swap_places() -> void:
	var made := _with({"%s de %s": "{2}'s {1}", "casa": "house", "%s foi ao mercado.": "%s went to the market.", "%s, %d anos": "%s, %d years old"})
	_is(made, "casa de Ana", "Ana's house")
	_is(made, "Ana foi ao mercado.", "Ana went to the market.")
	_is(made, "Ana, 32 anos", "Ana, 32 years old")
	_is(made, "Ana, uns anos", "Ana, uns anos")


func test_a_capital_first_letter_still_finds_the_model() -> void:
	_is(_with({"casa de %s": "%s's house"}), "Casa de Ana", "Ana's house")
	_is(_with({"uma casa em %s": "a house in %s"}), "Uma casa em Elvor", "A house in Elvor")


func test_a_correction_takes_the_place_of_the_model() -> void:
	var made := _with({"casa dos %s": "house of the %s", "mapa": "map"})
	made.learn({"casa dos %s": "the %s house"})
	_is(made, "casa dos Barkar", "the Barkar house")
	made.learn({"casa dos %s": "%s's"}, false)
	_is(made, "casa dos Barkar", "the Barkar house")


func test_the_full_stop_belongs_to_the_sentence() -> void:
	for order in [["Do pacote %s", "Do pacote %s."], ["Do pacote %s.", "Do pacote %s"]]:
		var catalog := {"Doze Vidas": "Twelve Lives"}
		for key: String in order:
			catalog[key] = "From the %s pack" + ("." if key.ends_with(".") else "")
		_is(_with(catalog), "Do pacote Doze Vidas.", "From the Twelve Lives pack.")


func test_the_server_hears_the_language_only_when_it_is_not_portuguese() -> void:
	Lang.use(Lang.PT)
	eq(Lang.header(), PackedStringArray(), "em português o pedido é o de sempre")
	eq(Lang.tagged({"text": "oi"}), {"text": "oi"})
	Lang.use(Lang.EN)
	eq(Lang.header(), PackedStringArray(["Accept-Language: en-US"]))
	eq(Lang.tagged({"text": "hi"}), {"text": "hi", "language": "en-US"})
	Lang.off()


func test_a_refusal_is_known_without_the_protocol_before_it() -> void:
	Lang.use(Lang.EN)
	eq(tr("Há uma parede no caminho"), "There's a wall in the way")
	eq(tr("Lia está longe demais"), "Lia is too far away")
	eq(tr("Você já tem emprego."), "You already have a job.", "o nome do pedido também é traduzido")
	eq(tr("Candidatura: você já tem emprego"), "Application: you already have a job", "o celular deixa o nome do pedido")
	eq(tr("Não há visitante para mandar embora."), "There's no visitor to send away.")
	for raw: Array in [["conflict: a casa é alugada: só o dono vende", "This house is rented: only the owner can sell it."], ["conflict: já há um pulo de tempo em curso", "There's already a time skip under way."],
			["conflict: você está no trabalho até 18:00", "You're at work until 18:00."], ["conflict: gather_fuel: não dá para catar lenha agora", "Can't gather firewood right now."]]:
		eq(tr(load("res://Scenes/body_busy.gd").human_error(raw[0])), raw[1], "a recusa que só tem o tipo na frente")
	eq(tr("Faltam 30 moedas para pagar luz (200 moedas)."), "You're 30 coins short to pay light & power (200 coins).")
	Lang.off()


func test_a_long_report_is_said_to_the_last_sentence() -> void:
	Lang.use(Lang.EN)
	var said := tr("Última prova: 7 (3 vencidas). Você leva 120 moedas. Aulas: 4 h. Você ainda não aprendeu nada. Próxima aula: Caldeirão, agora, desde as 8 h.")
	check(said.begins_with("Last exam: 7 (3 passed). You're carrying 120 coins. Classes: 4 h. You haven't learned anything yet."), said)
	check(said.ends_with("on now since 8:00."), said)
	Lang.off()


func test_a_key_is_not_a_word() -> void:
	var made := _with({"e": "and", "Aperte %s": "Press %s", "interagir": "interact", "mais": "more", "segurado": "held"})
	_is(made, "Aperte E", "Press E")
	_is(made, "E interagir   Q mais", "E interact   Q more")
	_is(made, "E segurado mais   Q mais", "E (held) more   Q more")


func test_plural_follows_the_number() -> void:
	var made := _with({"%d dias": "{1} {1|day|days}", "Faltam %s moedas": "{1} {1|coin|coins} short"})
	_is(made, "1 dias", "1 day")
	_is(made, "3 dias", "3 days")
	_is(made, "Faltam 1.250 moedas", "1,250 coins short")


func test_numbers_follow_the_language() -> void:
	var made := _with({"%s m de altura": "%s m tall"})
	_is(made, "1,75 m de altura", "1.75 m tall")
	_is(made, "12.500", "12,500")
	_is(made, "1.234.567", "1,234,567")
	var pt := _with({})
	pt.decimal_point = false
	_is(pt, "1,75", "1,75")


func test_the_model_that_leaves_less_portuguese_wins() -> void:
	var made := _with({"%s comprou %s.": "%s bought %s.", "Ana comprou %s": "Ana got %s", "pão": "bread", "%s no mercado": "%s at the market"})
	_is(made, "Ana comprou pão no mercado.", "Ana bought bread at the market.")


func test_glued_pieces_are_cut_and_put_back() -> void:
	var made := _with({"Fome": "Hunger", "Sede": "Thirst", "alta": "high", "Coma logo.": "Eat soon."})
	_is(made, "Fome: alta · Sede: alta", "Hunger: high · Thirst: high")
	_is(made, "Fome\nSede", "Hunger\nThirst")
	_is(made, "Fome alta. Coma logo.", "Fome alta. Eat soon.")
	_is(made, "[url=3]Fome[/url] (alta)", "[url=3]Hunger[/url] (high)")


func test_icons_quotes_and_asides_stay_in_place() -> void:
	var made := _with({"Voltar": "Back", "Correr": "Run", "segure": "hold", "dois toques": "double tap"})
	_is(made, "◀ Voltar", "◀ Back")
	_is(made, "«Voltar»", "«Back»")
	_is(made, "Correr (segure; dois toques)", "Run (hold; double tap)")
	_is(_with({"Mapa de %s": "%s map", "1 vila": "1 village"}), "Mapa de 83 m · 1 vila", "83 m map · 1 village")
	_is(_with({"vilas": "villages", "Didática": "Teaching"}), "2 vilas", "2 villages")
	_is(_with({"vilas": "villages", "Didática": "Teaching"}), "Didática 22,5", "Teaching 22.5")


func test_key_with_an_open_end_takes_the_rest() -> void:
	var made := _with({"Cometa ": "Comet ", " das águas": " of the waters"})
	_is(made, "Cometa Halley", "Comet Halley")
	_is(made, "Vila das águas", "Vila of the waters")


func test_a_name_of_a_person_is_kept_inside_a_phrase() -> void:
	var made := _with({"Rosa": "Pink", "%s saiu": "%s left"})
	made.names = {"Rosa": true}
	_is(made, "Rosa saiu", "Rosa left")
	_is(made, "Rosa", "Pink")


func test_article_before_a_vowel() -> void:
	var made := _with({"Pegar um %s": "Take a %s", "machado": "axe", "balde": "bucket"})
	_is(made, "Pegar um machado", "Take an axe")
	_is(made, "Pegar um balde", "Take a bucket")


func test_a_pack_adds_but_never_changes_the_game() -> void:
	var made := _with({"Comida": "Food"})
	made.learn({"Comida": "Junk", "Pele de vidro": "Glass skin"}, false)
	_is(made, "Comida", "Food")
	_is(made, "Pele de vidro", "Glass skin")


func test_the_system_language() -> void:
	eq(Lang.of_system("pt_PT"), "pt_BR")
	eq(Lang.of_system("pt_BR.UTF-8"), "pt_BR")
	eq(Lang.of_system("en_GB"), "en_US")
	eq(Lang.of_system("fr_FR"), "en_US", "quem não lê português fica com o inglês")


func test_switching_rewrites_the_open_screen_and_comes_back() -> void:
	var label := Label.new()
	label.text = "Novo mundo"
	tree.root.add_child(label)
	Lang.use("en_US")
	eq(label.tr(label.text), "New world")
	eq(label.text, "Novo mundo", "o código continua a ler o texto dele")
	Lang.use("pt_BR")
	eq(label.tr(label.text), "Novo mundo")
	eq(label.tr("1,5"), "1,5")
	label.queue_free()


func _settings(path: String, saved: Dictionary = {}):
	var file := ConfigFile.new()
	for key in saved:
		file.set_value("general", key, saved[key])
	file.save(path)
	return preload("res://Scenes/menu/game_settings.gd").load_from(path)


func test_the_first_opening_follows_the_system_and_asks_once() -> void:
	var path := "user://test_lang_first.cfg"
	var settings = _settings(path)
	Lang.start(settings, false)
	eq(settings.language, Lang.of_system())
	var root := Control.new()
	tree.root.add_child(root)
	var ask = preload("res://lang/pick.gd").first(root, settings)
	check(ask != null, "primeira abertura pergunta")
	ask.buttons["en_US"].pressed.emit()
	eq(Lang.current, "en_US")
	await tree.process_frame
	check(not is_instance_valid(ask), "a tela some depois da escolha")
	var again = preload("res://Scenes/menu/game_settings.gd").load_from(path)
	eq(again.language, "en_US")
	check(preload("res://lang/pick.gd").first(root, again) == null, "não pergunta de novo")
	root.queue_free()
	DirAccess.remove_absolute(path)


func test_measures_and_captures_stay_in_portuguese() -> void:
	var path := "user://test_lang_steps.cfg"
	Lang.start(_settings(path, {"language": "en_US", "language_chosen": true}), true)
	eq(Lang.current, "pt_BR")
	DirAccess.remove_absolute(path)


func test_the_options_switch_at_once_and_save() -> void:
	var path := "user://test_lang_options.cfg"
	var settings = _settings(path, {"language": "pt_BR", "language_chosen": true})
	var pick := OptionButton.new()
	pick.add_item("x")
	pick.disabled = true
	var note := Label.new()
	preload("res://lang/pick.gd").wire(pick, note, settings)
	eq(pick.item_count, 2)
	check(not pick.disabled and not note.visible)
	eq(pick.selected, 0)
	pick.item_selected.emit(1)
	eq(Lang.current, "en_US")
	eq(preload("res://Scenes/menu/game_settings.gd").load_from(path).language, "en_US")
	pick.free()
	note.free()
	DirAccess.remove_absolute(path)


func test_packs_bring_their_own_texts() -> void:
	Lang.learn_packs([{"id": "x", "texts": {"en_US": {"Pele de brasa rara": "Rare ember skin"}}}, {"id": "y"}, 3])
	Lang.use("en_US")
	eq(Lang.say("Pele de brasa rara"), "Rare ember skin")


## Cada tradução usa os buracos da própria chave: %s na ordem, ou {1} por posição. O texto que falta quem lista é `scripts/i18n.py`.
## O catálogo do jogo de verdade, nas frases que a revisão da PR 1 achou erradas.
func test_the_game_in_english() -> void:
	var made: Object = Lang.phrases("en_US")
	for pair in [["Há 5 dias", "5 days ago"], ["há 3 anos", "3 years ago"], ["Há 2 anos e 3 meses", "2 years and 3 months ago"], ["32 anos", "32 years old"],
			["Casaram Ana e Bento", "Ana and Bento got married"], ["Ano 1 · Mês 1 · Dia 1 · 07:00 · Dia  ⏸", "Year 1 · Month 1 · Day 1 · 07:00 · Day  ⏸"]]:
		_is(made, pair[0], pair[1])
	eq(String(Lang.phrases("pt_BR")._get_message("Há 5 dias, 3,5 m", "")), "Há 5 dias, 3,5 m", "o português sai como entrou")


const LONG := "Hoje eu acordei cedo e fui ao mercado. Comprei pão, queijo e um pouco de sal. Depois encontrei a Clara na praça, e ela me contou da festa. Acho que vou com meu irmão."


func _shown(text: String) -> String:
	return String(Lang.phrases("en_US")._get_message(text, "")).replace(Lang.Phrases.FREE, "").replace(Lang.Phrases.FREE_END, "")


func test_what_people_say_is_whole_or_untouched() -> void:
	eq(Lang.speech("Oi, tudo bem?"), "Oi, tudo bem?", "em português nada é marcado")
	Lang.use("en_US")
	for said in ["No, I live here.", "No.", "Eu moro com minha mãe e gosto de peixe.", "Será que o meu pai ainda gosta de mim?", LONG]:
		eq(_shown("Você: %s" % Lang.speech(said)), "You: " + said)
		eq(_shown("Norela Karick pensa: “%s”" % Lang.speech(said)), "Norela Karick thinks: “%s”" % said)
	eq(_shown("Norela pensa: “Será que o meu pai ainda gosta de mim?”"), "Norela thinks: “Será que o meu pai ainda gosta de mim?”", "sem marca, as aspas bastam")
	eq(_shown("Você: %s" % Lang.speech("Quero que isto pare.")), "You: I want this to stop.", "a fala do jogo sai traduzida")
	eq(_shown("“%s” foi apagado." % Lang.speech("Terra")), "“Terra” was deleted.")
	eq(_shown("Ana: %s" % Lang.speech("Olá!")), "Ana: Hello!", "uma palavra com ponto é fala, não nome")
	eq(_shown("Ana: %s" % Lang.speech("Bom dia. Em que posso ajudar?")), "Ana: Good morning. What can I do for you?", "a fala por regras, sem IA")
	eq(_shown("Ana: %s" % Lang.speech("Não entendi direito. Pode falar de outro jeito?")), "Ana: I didn't quite catch that. Could you put it another way?")
	eq(_shown("Ana: %s" % Lang.speech("Corre a notícia: Viu: um casamento (Norela Karick e Bento Sá, hoje).")), "Ana: I saw it myself: a wedding (Norela Karick and Bento Sá, today).")
	eq(_shown("Ana: %s" % Lang.speech("Bom dia. Você prometeu casar comigo, e já se foram 3 meses. Preciso que decida.")), "Ana: Good morning. You promised to marry me, and 3 months have gone by. I need you to decide.", "falas coladas")
	eq(_shown("Ana: %s" % Lang.speech("Estou com muita sede. Boa noite. Estranho ver alguém de pé a esta hora.")), "Ana: I'm very thirsty. Good evening. Strange to see anyone up at this hour.")
	eq(_shown("Você: %s" % Lang.speech("Olá! Bom dia, moço")), "You: Olá! Bom dia, moço", "o que se digita não sai pela metade")
	eq(_shown("conflict: Ana ainda não conversa: chama chorando"), "conflict: Ana can't talk yet and calls by crying")
	eq(_shown("Há 3 dias: Conversamos, e eu fiz uma promessa."), "3 days ago: We talked, and I made a promise.", "a lembrança, no diário")


func test_the_mind_window_keeps_the_thought() -> void:
	Lang.use("en_US")
	var mind = preload("res://Scenes/mind_window.gd").new()
	tree.root.add_child(mind)
	mind.npc_name = "Morena"
	mind.is_open = true
	mind._add({"kind": "thought", "text": "Será que o meu pai ainda gosta de mim?", "about": ""})
	mind._add({"kind": "say", "text": "No, I live here.", "about": ""})
	var labels: Array = mind._history.find_children("*", "Label", true, false)
	eq(_shown(labels[0].text), "Morena thinks: “Será que o meu pai ainda gosta de mim?”")
	eq(_shown(labels[1].text), "You: No, I live here.")
	mind.free()


func test_a_name_the_world_sent_is_never_a_word() -> void:
	Lang.use("en_US")
	eq(_shown("Qua"), "Wed", "sem ninguém com esse nome, é o dia da semana")
	for name in ["Morena", "Ela", "Ele", "Pele", "Clara"]:
		Lang.person(name + " Karick")
		eq(_shown(name), name)
		eq(_shown("%s, 32 anos" % name), "%s, 32 years old" % name)
		eq(_shown("%s." % name), "%s." % name)
	for name in ["Cor", "Os", "Qua"]:
		Lang.place(name)
		eq(_shown(name), name)
	Lang.place("Vale da Brasa")
	eq(_shown("Vale da Brasa"), "Ember Vale", "o lugar de cenário tem tradução própria")
	eq(_shown("Ela mora com vocês, come da despensa e ajuda no que precisa. No fim do ano você paga 30 moedas."),
			"She will live with you, eat from the pantry and help where needed. At the end of the year you pay 30 coins.")


func test_the_store_says_which_words_are_names() -> void:
	Lang.use("en_US")
	var registry = preload("res://Store/entity_registry.gd").new()
	registry._learn_name("person", 7, "Morena")
	eq(_shown("Morena"), "Morena")


func test_the_speed_gauge() -> void:
	eq(_shown("8 m/s · 295 s de fôlego"), "8 m/s · 295 s of breath left")
	eq(_shown("120 m/s · 9 s até desmaiar de fome"), "120 m/s · 9 s until you faint from hunger")


func test_a_drawn_text_is_translated_once() -> void:
	Lang.use("en_US")
	var ruler := FileAccess.get_file_as_string("res://Scenes/multiverse/timeline_ruler.gd")
	check(not ruler.contains("tr(entry.text)"), "labels() já traduz")
	var hud := FileAccess.get_file_as_string("res://Scenes/power/power_hud.gd")
	check(hud.contains("_centered_as_is(lines[l]"), "split_name já recebeu o nome traduzido")


## O pior caso: uma tela inteira de textos longos e novos. O quadro gasta o combinado, e o resto chega por outro fio, igual ao feito na hora.
func test_the_frame_is_never_held() -> void:
	Lang.use("en_US")
	Lang.pace(tree)
	var made: Object = Lang.phrases("en_US")
	var best := 1 << 30
	for turn in 5: # o menor de cinco: a máquina de teste está ocupada
		await tree.process_frame
		var began := Time.get_ticks_usec()
		for i in 8:
			made._get_message("%s Dia %d%d. Ana foi ver o irmão dela." % [LONG, turn, i], "")
		best = mini(best, Time.get_ticks_usec() - began)
	print("  pior quadro: %d us" % best)
	check(best < 2000, "o quadro gastou %d us" % best)
	var long := "Norela pensa: “%s”" % Lang.speech("Quero que isto pare.") + " · " + LONG
	var label := Label.new()
	label.text = long
	tree.root.add_child(label)
	check(await wait_until(func(): return made._memo.has(long)), "o texto adiado chega")
	check(await wait_until(func(): return label.get_minimum_size().x == label.get_theme_font("font").get_string_size(Lang.say(long), HORIZONTAL_ALIGNMENT_LEFT, -1, label.get_theme_font_size("font_size")).x), "e o rótulo o mostra")
	var calm := Phrases.new()
	for file in Lang.FILES:
		calm.learn(Lang.read("en_US", file))
	for name in Lang.read("en_US", "names"):
		calm.names[name] = true
	eq(String(made._get_message(long, "")), String(calm._get_message(long, "")), "o resultado não depende do relógio")
	label.free()


## O relógio que acaba na n-ésima olhada.
class OutOfTime extends "res://lang/phrases.gd":
	var looks := 0

	func _hurry() -> bool:
		looks -= 1
		_is_late = _is_late or looks < 0
		return _is_late


func test_the_time_may_end_at_any_point() -> void:
	var made := OutOfTime.new()
	for file in Lang.FILES:
		made.learn(Lang.read("en_US", file))
	made.paced = true
	made.looks = 1 << 20
	var text := "Ana foi ver Rui, 32 anos. Casa de Ana · Norela (dia 3)"
	made.whole(text)
	var all: int = (1 << 20) - made.looks
	check(all > 20, "a frase pede várias olhadas: %d" % all)
	for n in all:
		made.looks = n
		made.whole(text) # um erro de script aqui derruba o teste
		check(made._is_late, "parou na olhada %d" % n)


func test_a_window_that_left_the_tree_is_skipped() -> void:
	Lang.use("en_US")
	var gone := Window.new()
	var label := Label.new()
	label.text = "Texto adiado"
	tree.root.add_child(label)
	Lang._fresh = {"Texto adiado": true}
	Lang._visit = [label, gone]
	Lang._deliver(Time.get_ticks_usec() + 100000)
	check(Lang._visit.is_empty(), "a visita passa da janela solta e termina")
	gone.free()
	label.free()


func test_a_name_that_arrives_during_the_work_is_respected() -> void:
	Lang.use("en_US")
	Lang.pace(tree)
	var made: Object = Lang.phrases("en_US")
	var text := "Morena, 32 anos"
	made.later[text] = true
	Lang._step()
	Lang.place("Cor")
	check(await wait_until(func(): return made._memo.has(text)), "o texto volta para a fila e chega")
	eq(_shown("Cor"), "Cor")


func test_every_catalog_fits_its_own_keys() -> void:
	var hole := RegEx.create_from_string("%[sd]")
	var named := RegEx.create_from_string("\\{(\\d)(?:\\|[^|{}]*\\|[^{}]*)?\\}")
	for choice in Lang.CHOICES:
		for file in Lang.FILES:
			var path := Lang.FOLDER % choice[0] + file + ".json"
			if FileAccess.file_exists(path):
				check(JSON.parse_string(FileAccess.get_file_as_string(path)) is Dictionary, path + " é JSON válido")
			var catalog := Lang.read(choice[0], file)
			for key: String in catalog:
				var said := String(catalog[key])
				var holes := hole.search_all(key.replace("%%", "")).size()
				var ordered := hole.search_all(said.replace("%%", "")).size()
				var places := named.search_all(said)
				var fits := said.strip_edges() != "" and (ordered == holes if places.is_empty() else ordered == 0)
				if key.begins_with("…") or said.contains("{9}"):
					continue
				for place in places:
					fits = fits and int(place.get_string(1)) >= 1 and int(place.get_string(1)) <= holes
				if not fits:
					check(false, "%s/%s: «%s» -> «%s»" % [choice[0], file, key, said])
	check(Lang.read("en_US", "client").size() > 2500, "o catálogo do cliente está no jogo")


## #1444: os pedidos e "Minha história" no catálogo do jogo, com as palavras que o motor põe no meio da frase.
func test_requests_and_life_story_are_read_in_english() -> void:
	Lang.use(Lang.EN)
	for pair in [
		["Pedidos (2)", "Requests (2)"],
		["Ana pede a sua ajuda: falta comida. Responda em Pedidos (Tab).", "Ana is asking for your help: short of food. Answer under Requests (Tab)."],
		["Ana: dívida vencida", "Ana: overdue debt"],
		["Pedir ajuda: companhia", "Ask for help: company"],
		["Pedir ajuda: conserto, por 3 moedas", "Ask for help: repair, for 3 coins"],
		["Ana espera a sua ajuda: recado", "Ana is waiting for your help: news to deliver"],
		["Ana recebeu o seu pedido e ainda vai responder.", "Ana got your request and hasn't answered yet."],
		["Ana prometeu ajudar (faltam 3 dias)", "Ana promised to help (3 days left)"],
		["Ana prometeu ajudar (falta 1 dia)", "Ana promised to help (1 day left)"],
		["Ana disse que não pode", "Ana said they can't"],
		["Ana cumpriu e recebeu 2 moedas", "Ana kept their word and received 2 coins"],
		["Ana cumpriu", "Ana kept their word"],
		["Fazer uma visita (o que você prometeu)", "Pay a visit (what you promised)"],
		["Você cumpriu o que prometeu a Ana e recebeu 1 moedas.", "You did what you promised Ana and received 1 coin."],
		["Você é filha de Ana e Davi. Já não estão vivos.", "You are the daughter of Ana and Davi. They are no longer alive."],
		["Você é filho de Ana.", "You are the son of Ana."],
		["Tem um filho ou filha.", "You have a child."],
		["Tem 3 filhos.", "You have 3 children."],
		["Além de Ana, você já se despediu de mais uma pessoa.", "Besides Ana, you have also lost one more person."],
		["Além de Ana, você já se despediu de mais 2 pessoas.", "Besides Ana, you have also lost 2 people."],
		["Davi: fez mal à sua família.", "Davi: harmed your family."],
		["Você furtou o que não era seu. Ninguém ligou você ao que aconteceu.", "You stole what wasn't yours. Nobody has linked you to what happened."],
		["Ana ajudou Davi, como foi pedido", "Ana helped Davi, as requested"],
	]:
		eq(Lang.say(pair[0]), pair[1])
	Lang.off()


func test_a_refusal_about_a_cell_is_translated_without_the_field_name() -> void:
	_is(_with({"x, y: aqui há luz demais para sumir": "x, y: there is too much light to vanish here"}), "Aqui há luz demais para sumir", "There is too much light to vanish here")


## O jogo monta o menu e as Opções no idioma do sistema, e só então pergunta: a escolha tem de chegar ao seletor e a todo texto.
func test_the_language_of_the_first_question_is_the_one_marked_in_the_options() -> void:
	const PATH := "user://test-lang-first.cfg"
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))
	Lang.use(Lang.PT)
	var settings = load("res://Scenes/menu/game_settings.gd").load_from(PATH)
	var plain := _options(settings)
	var expected := _texts(plain)
	plain.free()

	Lang.use(Lang.EN)
	settings.language = Lang.EN
	settings.language_chosen = false
	var screen := _options(settings)
	screen.visible = false
	var ask = load("res://lang/pick.gd").first(tree.root, settings)
	ask.buttons[Lang.PT].pressed.emit()
	var emitted := [0]
	screen.language_pick.item_selected.connect(func(_i: int): emitted[0] += 1)
	screen.visible = true

	eq(screen.language_pick.get_item_text(screen.language_pick.selected), "Português (Brasil)", "o seletor mostra o que se escolheu")
	eq(emitted[0], 0, "só mostra, não escolhe de novo")
	eq(settings.language, Lang.PT)
	eq(_texts(screen), expected, "nenhum texto das Opções fica no idioma de antes")
	screen.free()
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PATH))


func _options(settings) -> Control:
	var screen = load("res://Scenes/menu/options_screen.gd").new()
	screen.settings = settings
	tree.root.add_child(screen)
	return screen


## O que se lê na tela: cada texto passado pela tradução do próprio controle.
func _texts(root: Node) -> Array:
	var out := []
	for node in root.find_children("*", "Control", true, false):
		if node is OptionButton:
			for i in node.item_count:
				out.append(node.atr(node.get_item_text(i)))
		elif node is Label or node is Button:
			out.append(node.atr(node.text))
		if node.tooltip_text != "":
			out.append(node.atr(node.tooltip_text))
	return out
