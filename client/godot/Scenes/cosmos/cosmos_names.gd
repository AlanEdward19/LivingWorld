extends RefCounted
## #689: como cada coisa do céu se chama na tela. O nome do servidor manda; onde ele só tem um código ("1", "CORE", "u-8999…"), vale o que
## a pessoa entende ("Lua", "Buraco negro central") ou um nome próprio tirado da semente: mesma semente, mesmo nome.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const START: Array[String] = ["Al", "Be", "Ca", "Do", "E", "Fa", "Gui", "Ha", "I", "Jo", "Ka", "Lu", "Ma", "Ne", "O", "Pe", "Qui", "Ra", "Sa", "Ta", "U", "Ve", "Xa", "Ze"]
const MIDDLE: Array[String] = ["la", "ri", "no", "mi", "ve", "ra", "to", "le", "ne", "si", "du", "lo"]
const END: Array[String] = ["ra", "lis", "nor", "ria", "tis", "van", "ro", "nia", "rion", "dra", "mir", "xis", "lea", "bel", "zar", "thos"]


## Nome próprio para uma chave (semente + id).
static func proper(key: String) -> String:
	var out: String = START[int(M.seed01(key, 21) * START.size())]
	if M.seed01(key, 22) < 0.6:
		out += MIDDLE[int(M.seed01(key, 23) * MIDDLE.size())]
	return out + END[int(M.seed01(key, 24) * END.size())]


## O servidor mandou nome de gente? (vazio, o próprio id ou um número são código)
static func given(name: String, id: String) -> bool:
	var plain := name.strip_edges().to_lower()
	var code := id.to_lower()
	return plain != "" and plain != code and not plain.is_valid_int()


## Um corpo do sistema em foco. `world` = o nome do mundo salvo.
static func body(b: Dictionary, system: Dictionary, universe: Dictionary, world: String) -> String:
	if given(b.name, b.id):
		return b.name
	if b.is_star:
		return star(b.id, "", universe)
	if b.id == universe.body:
		return world
	if b.parent == universe.body and system.order.filter(func(id: String) -> bool: return system.bodies[id].parent == b.parent).size() == 1:
		return "Lua"
	return proper("%s/%s" % [universe.seed, b.id])


## Uma estrela (da lista de vizinhas ou o centro do sistema em foco).
static func star(id: String, name: String, universe: Dictionary) -> String:
	if given(name, id):
		return name
	if id == universe.system:
		return "Estrela do mundo"
	if id == universe.galaxy.core:
		return "Buraco negro central"
	return proper("%s/%s" % [universe.seed, id])


static func system(name: String, id: String, universe: Dictionary) -> String:
	if given(name, id):
		return name
	return "Sistema do mundo" if id == universe.system else star(id, "", universe)


## `ours` = o nome que `/cosmos/universe` dá ao universo aberto (vazio no servidor antigo).
static func universe(u: Dictionary, home_id: String, ours := "") -> String:
	if given(u.name, u.id):
		return u.name
	if u.id == home_id and given(ours, home_id):
		return ours
	return "Nosso universo" if u.id == home_id else "Universo " + proper("%s/%s" % [u.seed, u.id])
