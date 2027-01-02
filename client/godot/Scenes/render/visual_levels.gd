extends RefCounted
## #1320: PONTO ÚNICO do nível de cada efeito visual: a tela de Opções lista daqui, `GameSettings` guarda daqui e quem desenha pergunta
## aqui (`of`). Quem precisa reagir na hora se inscreve com `watch`. O número é o índice em `levels` (0 = desligado ou o mais simples).

## `levels`: nomes na ordem de custo; `start`: o de fábrica; `note`: a dica da linha.
const EFFECTS := {
	"sky_light": {"name": "Luz e reflexo do céu", "levels": ["Simples", "Alta"], "start": 1, "note": "O céu da hora ilumina e aparece no que brilha"},
	"clouds": {"name": "Sombra das nuvens", "levels": ["Desligada", "Ligada"], "start": 1, "note": "Manchas macias que andam com o vento"},
	"bloom": {"name": "Brilho em volta das luzes", "levels": ["Desligado", "Ligado"], "start": 1, "note": "Halo leve no sol, nas chamas e nas janelas acesas"},
	"grade": {"name": "Cores por hora e lugar", "levels": ["Desligadas", "Ligadas"], "start": 1, "note": "A paleta muda aos poucos com a hora, a estação e o tempo"},
	"ssao": {"name": "Sombra de contato", "levels": ["Desligada", "Baixa", "Alta"], "start": 1, "note": "Escurece cantos e o encontro das coisas com o chão. Alta: cerca de 0,1 ms a mais"},
	"surface": {"name": "Relevo dos materiais", "levels": ["Desligado", "Perto", "Alto"], "start": 1, "note": "Pedra, tábua, telha, terra e capim com relevo e brilho próprios. Perto: cerca de 0,13 ms de placa na rua. Alto: também longe da vista, mais 0,06 ms"},
	"lamps": {"name": "Luz dos lampiões", "levels": ["Pintada", "Poucas luzes", "Muitas luzes"], "start": 1, "note": "Quantos lampiões perto iluminam gente e parede de verdade quando o céu escurece. Poucas: cerca de 0,3 ms de placa à noite"},
	"rays": {"name": "Raios de luz no ar", "levels": ["Desligados", "Leves", "Volume"], "start": 1, "note": "Sol pela janela e entre as copas, halo na neblina. Volume: a névoa inteira recebe luz, cerca de 0,2 ms de placa"},
	"cover": {"name": "Capim e folhas no chão", "levels": ["Desligado", "Baixo", "Alto"], "start": 1, "note": "Capim, flor, pedrinha e folha caída perto da vista, e o que o vento leva"},
	"trees": {"name": "Árvores", "levels": ["Simples", "Cheias perto", "Cheias até longe"], "start": 1, "note": "Galho, raiz e folhagem de verdade nas árvores perto da vista. Perto: cerca de 0,3 ms de placa por quadro na mata. Até longe: cerca de 0,9 ms"},
	"steps": {"name": "Pegadas e poeira", "levels": ["Desligadas", "Baixo", "Alto"], "start": 1, "note": "Marca na neve, na lama e na areia; poeira e respingo do passo"},
	"shards": {"name": "Blocos que se quebram", "levels": ["Desligados", "Baixo", "Alto"], "start": 1, "note": "Parede ferida, árvore cortada e projétil soltam pedaços"},
	"gaze": {"name": "Olhar que acompanha", "levels": ["Desligado", "Ligado"], "start": 1, "note": "Quem está perto vira a cabeça para quem passa"},
	"blur": {"name": "Borrão de velocidade", "levels": ["Desligado", "Leve", "Completo"], "start": 1, "note": "Só em queda, veículo ou corrida extrema; segue a opção de conforto da corrida. Quem corre com poder só tem borrão no Completo, com a luz no rastro"},
	"focus": {"name": "Foco na conversa", "levels": ["Desligado", "Ligado"], "start": 1, "note": "O fundo atrás de quem fala fica levemente desfocado"},
	"water": {"name": "Água", "levels": ["Simples", "Média", "Alta"], "start": 0, "note": "Média: onda miúda, fundo e espuma; com o rio à vista custa cerca de 0,4 ms de placa por quadro. Alta: fundo torcido de verdade e o reflexo da cena nos lagos (com lago à vista, desenha a cena de novo: até 20% menos quadros)"},
	"crowd": {"name": "Gente na rua", "levels": ["Pouca", "Média", "Cheia"], "start": 1, "note": "Quantos moradores aparecem nas calçadas da cidade cheia, os mais perto da câmera primeiro. Os outros continuam vivendo, só não são desenhados"},
	"penumbra": {"name": "Sombra que abre com a distância", "levels": ["Desligada", "Ligada"], "start": 0, "note": "Nítida junto do objeto e macia longe dele. Custa cerca de 0,3 ms de placa por quadro"},
}

static var _now := _factory() ## toda chave já existe: trocar um nível não refaz o dicionário que outro fio pode estar lendo
static var _watchers: Array[Callable] = []


static func _factory() -> Dictionary:
	var out := {}
	for key: String in EFFECTS:
		out[key] = int(EFFECTS[key].start)
	return out


static func of(key: String) -> int:
	return int(_now.get(key, EFFECTS[key].start))


static func on(key: String) -> bool:
	return of(key) > 0


static func put(key: String, level: int) -> void:
	if not EFFECTS.has(key):
		return
	var wanted := clampi(level, 0, (EFFECTS[key].levels as Array).size() - 1)
	if wanted == of(key):
		return
	_now[key] = wanted
	_watchers = _watchers.filter(func(call: Callable) -> bool: return call.is_valid())
	for call in _watchers.duplicate():
		call.call(key)


## `call(key)` a cada troca; some sozinho quando o dono é solto.
static func watch(call: Callable) -> void:
	_watchers = _watchers.filter(func(old: Callable) -> bool: return old.is_valid())
	if not _watchers.has(call):
		_watchers.append(call)


## O que as preferências guardam (só o que difere da fábrica) e o caminho de volta.
static func saved() -> Dictionary:
	var out := {}
	for key: String in EFFECTS:
		if of(key) != int(EFFECTS[key].start):
			out[key] = of(key)
	return out


static func restore(from: Dictionary) -> void:
	for key: String in EFFECTS:
		put(key, int(from.get(key, EFFECTS[key].start)))
