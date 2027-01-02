extends Translation
## #1373: a tradução de UM idioma. O texto em português é a chave; o Godot chama `_get_message` para todo texto de Label, Button,
## OptionButton, dica e Label3D, já com a frase montada ("Ana, 32 anos"), e aqui ela é casada com os modelos do catálogo ("%s, %d anos").
## Só apresentação: nada daqui volta ao servidor nem ao mundo. Como escrever o catálogo: docs/idiomas.md.

const MEMO_MAX := 4096 ## frases já resolvidas; cheio, começa de novo
const DEPTH_MAX := 5
const SMALL := 24 ## candidatos olhados por frase, dos mais longos para os mais curtos
const WORK_MAX := 400 ## pedaços olhados por texto inteiro, com todas as frases dele
const FRAME_US := 1000 ## o que a tradução gasta num quadro, com `paced`; o que não coube espera em `later`
const LATER_MAX := 2048
const FREE := "\u2068" ## começo e fim de uma fala livre (`Lang.speech`): caracteres que o Unicode reserva para texto alheio e que não aparecem
const FREE_END := "\u2069"
const LOWER := 4 ## o que pesa uma palavra minúscula sem tradução; a de inicial maiúscula pesa 1 (pode ser nome de gente)
## Do mais forte ao mais fraco: a frase sem modelo é cortada no primeiro que aparecer, e cada pedaço é traduzido só.
const CUTS: Array[String] = ["\n", " · ", " › ", " → ", "   ", " | ", " — ", " – ", ". ", "! ", "? ", "; ", ": ", " (", ", ", " + ", " / ", " e "]
const LISTS: Array[String] = ["\n", " · ", " › ", " → ", "   "] ## destes para cá, cada pedaço é uma frase inteira
const TAIL := ".!?…:,)"

var pairs := {} ## texto em português -> tradução
var names := {} ## palavras que também são nome de gente: dentro de uma frase ficam como estão
var decimal_point := true ## 3,5 vira 3.5 e 1.234 vira 1,234
var misses := {} ## o que ficou em português (só com `watch`)
var watch := false
var _models := {} ## palavra -> [[pedaços, tipos, tradução, letras, começo aberto, chave], …]
var _memo := {}
var kept := {} ## nomes de gente e de lugar deste mundo que também são palavra: o mundo disse que são nomes, nunca se traduzem
var paced := false ## no jogo aberto: o que passa de FRAME_US por quadro vai para `later`, e outro fio traduz
var later := {}
var _quoted := {} ## trechos entre “ ” que o próprio catálogo escreve
var _frame := -1
var _spent := 0
var _until := 0 ## a hora de parar (0 = sem pressa)
var _is_late := false
var _held: Array[String] = [] ## as falas livres tiradas da frase, já resolvidas
var _work := 0
var _said := {} ## pedaços já vistos nesta frase
var _word := RegEx.create_from_string("[A-Za-zÀ-ÿ]+(?:_[a-z]+)*")
var _hole := RegEx.create_from_string("%[sd]")
var _number := RegEx.create_from_string("^[-−+±×]?\\d[\\d.,]*[%×]?$")
var _protocol := RegEx.create_from_string("^(%s )?(?:(?:npcId, )?x, y|[a-z][A-Za-z ]*): ") ## "npcId: ", "%s powerId: "
var _edges := RegEx.create_from_string("^([^A-Za-zÀ-ÿ0-9]*)(.*?)([^A-Za-zÀ-ÿ0-9%]*)$") ## "🎲 Sortear", "◀ Voltar", "«Rua»"
var _aside := RegEx.create_from_string("^([^()]+) \\((.+)\\)([.:!?]?)$") ## "Correr (segure; dois toques)"
var _counted := RegEx.create_from_string("^([-−+±×]?\\d[\\d.,]*%?) (\\D+)$|^(\\D+) ([-−+±×]?\\d[\\d.,]*(?:%|/h| kg| km| m)?)$") ## "2 vilas", "Didática 22"
var _bullet := RegEx.create_from_string("^[•›▸◀▶✓✕+] ?(?=\\S)") ## "• Você está com fome"
var _key := RegEx.create_from_string("^(\\S+) (?:(segurado):? )?(.+)$") ## "Tab você", na linha das teclas
var _tag := RegEx.create_from_string("\\[/?[a-z_]+[^\\]]*\\]")
var _speech := RegEx.create_from_string("(?s)\u2068(.*?)\u2069|“([^“”\u2068]*)”")
var _phrase := RegEx.create_from_string("(?s)(\\S.*?(?:[.!?]+(?= |$)|$))(\\s*)")
var _slot := RegEx.create_from_string("%[sd%]|\\{(\\d)(?:\\|([^|}]*)\\|([^}]*))?\\}")
var _thousand := RegEx.create_from_string("(?<![\\d.,])\\d{1,3}(?:\\.\\d{3})+(?![\\d.])")
var _comma := RegEx.create_from_string("(\\d),(\\d)")


## Junta um catálogo aos que já estão. `override`: quem chega por último vale (a correção); sem ele, vale o primeiro (os pacotes não trocam
## o que é do jogo).
func learn(catalog: Dictionary, override := true) -> void:
	var fresh := {}
	var old := {}
	for key in catalog:
		var said = catalog[key]
		if not override and said is String and _hole.search_all(key).size() != _hole.search_all(said).size() and not said.contains("{"):
			continue # o pacote de outra pessoa com buraco errado: fica o português inteiro
		if said is String and said != "" and (override or not pairs.has(key)):
			if pairs.has(key) and pairs[key] != said:
				old[key] = true
			pairs[key] = said
			fresh[key] = said
			var core := _edges.search(key) if not key.contains("%") and key == key.strip_edges() else null # "▸ Acontecimentos" também ensina "Acontecimentos"
			var core_said := _edges.search(said) if core != null and core.get_string(2) != "" else null
			if core_said != null and core.get_string(2) != key and not pairs.has(core.get_string(2)):
				pairs[core.get_string(2)] = core_said.get_string(2)
	for key: String in fresh.keys(): # "%s npcId: há uma parede…": a tela tira o que vem antes, que é do protocolo, e mostra só o resto
		var front := _protocol.search(key) if key.contains(": ") else null
		var front_said := _protocol.search(fresh[key]) if front != null else null
		if front_said == null or front.get_string(1) != front_said.get_string(1) or fresh[key].contains("{"):
			continue
		for from in [[front.get_end(1), front_said.get_end(1)], [front.get_end(), front_said.get_end()]]: # "candidatura: você já tem…" e "você já tem…"
			var bare := key.substr(maxi(from[0], 0))
			if pairs.has(bare) or bare.replace("%s", "").replace("%d", "").strip_edges().length() < 8:
				continue
			pairs[bare] = fresh[key].substr(maxi(from[1], 0))
			fresh[bare] = pairs[bare]
	if not old.is_empty(): # a correção toma o lugar do modelo: com os dois guardados, valeria o de antes
		for word in _models:
			_models[word] = _models[word].filter(func(model: Array) -> bool: return not old.has(model[5]))
	_index(fresh)
	_memo.clear()


func _index(catalog: Dictionary) -> void:
	for key: String in catalog:
		var open_end := key.ends_with(" ") or key.ends_with(": ") # "Cometa ": o código cola o resto no fim
		var open_start := key.begins_with(" ")
		if not key.contains("%"):
			if key.strip_edges() == "" or not (open_end or open_start):
				continue
		for hit in _speech.search_all(key):
			_quoted[hit.get_string(2)] = true
		var said: String = catalog[key]
		var shape := ("%s" if open_start else "") + key + ("%s" if open_end else "")
		if shape != key:
			said = ("{0}" if open_start else "") + said + ("{9}" if open_end and not said.contains("{9}") else "") # "há ": "{9} ago"
		shape = shape.replace("%%", "\u0001")
		var pieces := PackedStringArray()
		var kinds := PackedByteArray()
		var at := 0
		for hit in _hole.search_all(shape):
			pieces.append(shape.substr(at, hit.get_start() - at).replace("\u0001", "%"))
			kinds.append(1 if hit.get_string() == "%d" else 0)
			at = hit.get_end()
		pieces.append(shape.substr(at).replace("\u0001", "%"))
		var word := ""
		var letters := 0
		for i in pieces.size():
			for hit in _word.search_all(pieces[i]):
				var size := hit.get_end() - hit.get_start()
				letters += size
				# colada num buraco ("casa%s"), a palavra pode vir com outro fim: não serve de índice
				if (hit.get_start() == 0 and i > 0) or (hit.get_end() == pieces[i].length() and i < pieces.size() - 1):
					continue
				if size > word.length():
					word = hit.get_string()
		if letters == 0:
			continue
		var model := [pieces, kinds, said, letters, 1 if open_start else 0, key]
		if _models.has(word):
			_models[word].append(model)
		else:
			_models[word] = [model]


func _get_message(src: StringName, _context: StringName) -> StringName:
	if pairs.is_empty(): # português: nada a procurar
		return src
	var text := String(src)
	var known = _memo.get(text)
	if known != null:
		return known
	if text.strip_edges() == "":
		return src
	if not paced:
		return remember(text, whole(text))
	var frame := Engine.get_process_frames()
	if frame != _frame:
		_frame = frame
		_spent = 0
	var began := Time.get_ticks_usec()
	var at_once = _exact(text, 0)
	if at_once != null:
		return remember(text, [at_once, 0])
	_until = began + FRAME_US - _spent
	var said := whole(text)
	_until = 0
	_spent += Time.get_ticks_usec() - began
	if not _is_late:
		return remember(text, said)
	if later.size() >= LATER_MAX:
		later.erase(later.keys()[0])
	later[text] = true
	return src


func remember(text: String, said: Array) -> StringName:
	if _memo.size() >= MEMO_MAX:
		_memo.clear()
	if watch and said[1] > 0:
		misses[text] = said[1]
	_memo[text] = StringName(said[0])
	return _memo[text]


## O texto inteiro: [tradução, o quanto ficou em português]. A fala livre sai antes, para não se misturar com a frase em volta.
func whole(text: String) -> Array:
	_work = 0
	_is_late = false
	_said.clear()
	_held.clear()
	if pairs.is_empty() or not (text.contains(FREE) or text.contains("“")):
		return _told(text) if not pairs.is_empty() else [text, 0]
	var out := ""
	var at := 0
	for hit in _speech.search_all(text):
		var free := hit.get_start(1) >= 0
		if not free and _quoted.has(hit.get_string(2)):
			continue
		var inner := hit.get_string(1 if free else 2)
		_held.append(_spoken(inner) if free or inner.contains(" ") else String(_say(inner, 1)[0]))
		out += text.substr(at, hit.get_start() - at) + ("" if free else "“") + char(0xE000 + _held.size() - 1) + ("" if free else "”")
		at = hit.get_end()
	var said := _told(out + text.substr(at))
	for i in _held.size():
		said[0] = String(said[0]).replace(char(0xE000 + i), _held[i])
	return said


## O texto inteiro; o de muitas frases que não coube no limite vai de novo, uma frase por vez, cada uma com o limite dela.
func _told(text: String) -> Array:
	var said := _sentence(text)
	if said[1] == 0 or _is_late or text.count(". ") < 3:
		return said
	var out := PackedStringArray()
	var left := 0
	var parts := text.split(". ")
	for i in parts.size():
		var ends := "." if i < parts.size() - 1 else ""
		var one := _sentence(parts[i] + ends)
		out.append(String(one[0]).trim_suffix(ends) if ends != "" else String(one[0]))
		left += one[1]
	return [". ".join(out), left] if left < said[1] else said


## A frase como veio e, se ficou algo em português, sem o ponto final: a chave pode não o ter.
func _sentence(text: String) -> Array:
	_work = 0
	_said.clear()
	var said := _say(text, 0)
	if (said[1] < LOWER and said[0] != text) or _is_late or not text.ends_with(".") or text.ends_with(".."): # só um nome ficou: está dita
		return said
	_work = 0
	var bare := _say(text.left(-1), 0)
	return [bare[0] + ".", bare[1]] if bare[1] < said[1] else said


## Quem fala é gente (ou a IA): ou a fala é do jogo e sai inteira traduzida, ou fica como foi dita.
func _spoken(text: String) -> String:
	if not text.strip_edges().contains(" "): # "Terra" pode ser nome; "Olá!", com ponto, é fala
		return pairs[text] if pairs.has(text) and text[-1] in ".!?" else text
	var said := _say(text, 0)
	if said[1] >= LOWER: # as regras colam uma fala na outra: cada frase por si
		var told := ["", 0]
		for one in _phrase.search_all(text):
			var part := _say(one.get_string(1), 0)
			told = [told[0] + part[0] + one.get_string(2), told[1] + part[1]]
		said = _better(said, told)
	var people := _word.search_all(text).slice(1).filter(func(word: RegExMatch) -> bool: return word.get_string()[0] != word.get_string()[0].to_lower() and String(said[0]).contains(word.get_string())).size()
	return said[0] if said[1] - people < LOWER else text # a notícia que cita duas pessoas tem quatro nomes, e nome não conta


## Um nome que o mundo mandou. Só interessa o que também é palavra; os outros o catálogo já não traduz. Devolve se é um desses.
func keep(name: String) -> bool:
	if name == "" or kept.has(name) or name[0] == name[0].to_lower() or (pairs.get(name) == null and _other_case(name) == null):
		return false
	kept[name] = true
	_memo.clear()
	return true


## Um tradutor igual para outro fio: os catálogos são os mesmos, e só os nomes são cópia.
func twin() -> RefCounted:
	var made = get_script().new()
	made.pairs = pairs
	made.names = names
	made.decimal_point = decimal_point
	made._models = _models
	made._quoted = _quoted
	made.kept = kept.duplicate()
	return made


func _hurry() -> bool:
	_is_late = _is_late or (_until > 0 and Time.get_ticks_usec() > _until)
	return _is_late


func _is_name(text: String, depth: int) -> bool:
	return kept.has(text) or (depth > 0 and names.has(text))


## [tradução, o quanto ficou em português].
func _say(text: String, depth: int) -> Array:
	var id := "%d%s" % [depth, text]
	if not _said.has(id):
		_said[id] = _try(text, depth)
	return _said[id].duplicate()


func _try(text: String, depth: int) -> Array:
	if _hurry():
		return [text, 0]
	var known = _exact(text, depth)
	if known != null:
		return [known, 0]
	var words := _word.search_all(text)
	if words.is_empty():
		return [_figures(text), 0]
	var best := [_figures(text), _left(words)]
	_work += 1
	if depth >= DEPTH_MAX or best[1] == 0 or _work > WORK_MAX:
		return best
	var mark := _bullet.search(text)
	if mark != null:
		var rest := _say(text.substr(mark.get_end()), depth)
		return [mark.get_string() + rest[0], rest[1]]
	var listed := _is_list(text) # uma lista: cada item é uma frase, e "Mapa de %s" não pode engolir o resto
	if listed:
		best = _better(best, _by_parts(text, depth))
	var modeled := false
	if best[1] > 0:
		var said := _by_model(text, words, depth)
		modeled = not said.is_empty() and said[1] < LOWER # só sobrou nome de gente ou de lugar: não vale procurar mais
		best = _better(best, said, not listed)
	if best[1] > 0 and not modeled and text[0] != text[0].to_lower() and not _is_name(words[0].get_string(), 1): # "Casa de Ana" onde a chave é "casa de %s"
		var low := text[0].to_lower() + text.substr(1)
		var said := _by_model(low, _word.search_all(low), depth)
		if not said.is_empty():
			best = _better(best, [_capital(said[0]), said[1]])
	if best[1] > 0 and not listed and not modeled:
		best = _better(best, _by_parts(text, depth))
	return best


static func _is_list(text: String) -> bool:
	for cut in LISTS:
		if text.contains(cut):
			return true
	return false


## O que deixou menos em português; no empate fica o de antes, a não ser que `tie`.
static func _better(best: Array, tried: Array, tie := false) -> Array:
	return tried if not tried.is_empty() and (tried[1] < best[1] or (tie and tried[1] == best[1])) else best


## A frase inteira no catálogo, tal e qual, com outra inicial, toda em maiúsculas ou com outra pontuação no fim.
func _exact(text: String, depth: int) -> Variant:
	var bare := text.strip_edges()
	if bare == "" or _is_name(bare, depth) or (TAIL.contains(bare[-1]) and _is_name(bare.left(-1), depth)):
		return text if bare == "" else null
	var said = pairs.get(bare)
	if said == null:
		said = pairs.get(text)
		if said != null:
			return said
		said = _other_case(bare)
	if said == null and TAIL.contains(bare[-1]):
		var stem := bare.left(-1)
		said = pairs.get(stem)
		if said == null:
			said = _other_case(stem)
		if said != null:
			said += bare[-1]
	if said == null:
		return null
	if bare.length() == text.length():
		return said
	var lead := text.length() - text.lstrip(" \n\t").length()
	return text.left(lead) + String(said) + text.substr(lead + bare.length())


func _other_case(text: String) -> Variant:
	if text.is_empty():
		return null
	var first := text[0]
	var low := first.to_lower()
	if first != low:
		if text.length() == 1: # "E" é a tecla, não o "e" do meio da frase
			return null
		var said = pairs.get(low + text.substr(1))
		if said != null:
			return _capital(said)
		if text.length() > 1 and text == text.to_upper():
			var calm := text.to_lower()
			said = pairs.get(calm)
			if said == null:
				said = pairs.get(calm[0].to_upper() + calm.substr(1))
			return null if said == null else String(said).to_upper()
	elif first != first.to_upper():
		var said = pairs.get(first.to_upper() + text.substr(1))
		if said != null and not String(said).begins_with("I ") and not String(said).begins_with("I'"):
			return said[0].to_lower() + String(said).substr(1)
	return null


static func _capital(text: String) -> String:
	return text if text.is_empty() else text[0].to_upper() + text.substr(1)


func _by_model(text: String, words: Array[RegExMatch], depth: int) -> Array:
	var found := []
	var seen := {}
	for hit in words:
		var word := hit.get_string()
		if seen.has(word):
			continue
		seen[word] = true
		if _hurry():
			return []
		if _models.has(word):
			for model in _models[word]:
				var caught := _fit(text, model)
				if caught.size() > 0:
					found.append([model, caught])
	for model in _models.get("", []):
		var caught := _fit(text, model)
		if caught.size() > 0:
			found.append([model, caught])
	if found.is_empty():
		return []
	found.sort_custom(func(a, b): return a[0][3] > b[0][3] or (a[0][3] == b[0][3] and _size(a[0][0]) > _size(b[0][0]))) # com as mesmas letras, o que leva o ponto final
	var best := []
	for i in mini(found.size(), SMALL):
		if _hurry():
			break
		var said := _fill(found[i][0], found[i][1], depth)
		if best.is_empty() or said[1] < best[1]:
			best = said
			if best[1] < LOWER: # só sobrou nome de gente ou de lugar
				break
	if not best.is_empty() and text[0] != text[0].to_lower(): # vazio: o tempo do quadro acabou antes do primeiro modelo
		best[0] = _capital(best[0])
	return best


static func _size(pieces: PackedStringArray) -> int:
	return "".join(pieces).length()


## O que caiu em cada buraco do modelo, ou vazio se a frase não é dele.
func _fit(text: String, model: Array) -> PackedStringArray:
	var pieces: PackedStringArray = model[0]
	var none := PackedStringArray()
	var last := pieces.size() - 1
	if last == 0 or not text.begins_with(pieces[0]) or not text.ends_with(pieces[last]):
		return none
	var end := text.length() - pieces[last].length()
	var at := pieces[0].length()
	var caught := PackedStringArray()
	for i in range(1, last + 1):
		var next := end
		if i < last:
			next = text.find(pieces[i], at) if pieces[i] != "" else at
		if next < at or next > end:
			return none
		var piece := text.substr(at, next - at)
		if model[1][i - 1] == 1 and _number.search(piece) == null:
			return none
		caught.append(piece)
		at = next + pieces[i].length()
	return caught


func _fill(model: Array, caught: PackedStringArray, depth: int) -> Array:
	var said: String = model[2]
	var shift: int = 1 - int(model[4]) # {0} é o que veio antes de uma chave que começa com espaço
	var out := ""
	var at := 0
	var turn := 0
	var left := 0
	var done := {}
	for hit in _slot.search_all(said):
		out += said.substr(at, hit.get_start() - at)
		at = hit.get_end()
		var mark := hit.get_string()
		if mark == "%%":
			out += "%"
			continue
		var i := turn
		if mark[0] == "{":
			var asked := int(hit.get_string(1))
			i = caught.size() - 1 if asked == 9 else asked - shift
		else:
			turn += 1
			if model[4] == 1:
				i += 1
		if i < 0 or i >= caught.size():
			continue
		if hit.get_start(2) >= 0:
			var many := caught[i].strip_edges().trim_prefix("-").trim_prefix("+")
			out += hit.get_string(2) if many in ["1", "um", "uma"] else hit.get_string(3)
			continue
		if not done.has(i):
			done[i] = _span(caught[i])
			if done[i].is_empty():
				done[i] = _say(caught[i], depth + 1)
			left += done[i][1]
		var piece: String = done[i][0]
		if piece != "" and "aeio".contains(piece[0].to_lower()) and (out.ends_with(" a ") or out == "A " or out == "a "):
			out = out.left(-1) + "n "
		out += piece
	return [out + said.substr(at), left]


## Dentro de outra frase "3 anos" é prazo, e sozinho é idade: a chave "…%d anos" diz o primeiro.
func _span(text: String) -> Array:
	if text.contains(" e "): # "2 anos e 3 meses"
		var both := PackedStringArray()
		for part in text.split(" e "):
			var said := _span(part)
			if said.is_empty():
				return []
			both.append(said[0])
		return [(" %s " % pairs.get("e", "e")).join(both), 0]
	var counted := _counted.search(text)
	if counted == null or counted.get_string(1) == "":
		return []
	if not pairs.has("…%d " + counted.get_string(2)):
		return []
	var said: String = pairs["…%d " + counted.get_string(2)]
	return [said.replace("%d", _figures(counted.get_string(1))), 0]


func _by_parts(text: String, depth: int) -> Array:
	var colon := text.find(": ")
	if colon > 0: # "Nome do pacote: a descrição inteira, com pontos"
		var rest = _exact(text.substr(colon + 2), depth + 1)
		if rest != null:
			var head := _say(text.left(colon), depth + 1)
			return [head[0] + ": " + rest, head[1]]
	if text.contains("["):
		var tags := _tag.search_all(text)
		if not tags.is_empty():
			var out := ""
			var left := 0
			var at := 0
			for hit in tags:
				var said := _say(text.substr(at, hit.get_start() - at), depth + 1) if hit.get_start() > at else ["", 0]
				out += said[0] + hit.get_string()
				left += said[1]
				at = hit.get_end()
			var rest := _say(text.substr(at), depth + 1) if at < text.length() else ["", 0]
			return [out + rest[0], left + rest[1]]
	var best := []
	var single := not _is_list(text)
	var edges := _edges.search(text) if single else null
	if edges != null and (edges.get_string(1) != "" or not TAIL.contains(edges.get_string(3))):
		var core := _say(edges.get_string(2), depth + 1)
		best = [edges.get_string(1) + core[0] + edges.get_string(3), core[1]]
	var aside := _aside.search(text) if single else null
	if aside != null:
		var before := _say(aside.get_string(1), depth + 1)
		var inside := _say(aside.get_string(2), depth + 1)
		best = _better(["", 1 << 30] if best.is_empty() else best, ["%s (%s)%s" % [before[0], inside[0], aside.get_string(3)], before[1] + inside[1]])
	var counted := _counted.search(text) if single else null
	if counted != null:
		var ahead := counted.get_string(1) != ""
		var noun := _say(counted.get_string(2 if ahead else 3), depth + 1)
		best = _better(["", 1 << 30] if best.is_empty() else best, ["%s %s" % ([_figures(counted.get_string(1)), noun[0]] if ahead else [noun[0], _figures(counted.get_string(4))]), noun[1]])
	if not best.is_empty() and best[1] == 0:
		return best
	for cut in CUTS:
		if not text.contains(cut):
			continue
		var parts := text.split(cut)
		var out := PackedStringArray()
		var left := 0
		var stop := cut[0] if ".!?".contains(cut[0]) else "" # o ponto final é da frase, e a chave o tem
		for i in parts.size():
			var part := parts[i]
			if part == "":
				out.append("")
				continue
			var ends := stop if i < parts.size() - 1 else ""
			var said := _say(part + ends, depth + 1)
			var span := _span(part) if cut == " e " else []
			said = said if span.is_empty() else span
			if cut == "   " and said[1] > 0:
				var pair := _key.search(part)
				if pair != null:
					var key := _say(pair.get_string(1), depth + 1)
					var does := _say(pair.get_string(3), depth + 1)
					said = _better(said, ["%s %s%s" % [key[0], "(%s) " % _say(pair.get_string(2), depth + 1)[0] if pair.get_string(2) != "" else "", does[0]], key[1] + does[1]])
			left += said[1]
			out.append(String(said[0]).trim_suffix(ends) if ends != "" else String(said[0]))
		if best.is_empty() or left < best[1]:
			best = [(" %s " % pairs.get("e", "e") if cut == " e " else cut).join(out), left]
		if left == 0 or cut == "\n":
			break
	return best


func _left(words: Array[RegExMatch]) -> int:
	var left := 0
	for hit in words:
		if hit.subject[hit.get_start() - 1] == "{" and hit.get_start() > 0: # {interact}: a tecla ainda entra aqui
			continue
		var word := hit.get_string()
		if (word.length() > 1 or word in ["e", "o", "a", "à", "é"]) and not _is_name(word, 1):
			left += LOWER if word[0] == word[0].to_lower() else 1
	return left


func _figures(text: String) -> String:
	if not decimal_point:
		return text
	var out := text
	if out.contains("."):
		for hit in _thousand.search_all(out):
			out = out.replace(hit.get_string(), hit.get_string().replace(".", "\u0002"))
	if out.contains(","):
		out = _comma.sub(out, "$1.$2", true)
	return out.replace("\u0002", ",")
