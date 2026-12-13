extends RefCounted
## #433: os textos que mandam o jogador abrir o lançador falam a língua da plataforma (`OS.get_name()`): Jogar.cmd no
## Windows, Jogar.command no macOS, `bash scripts/play.sh` no Linux. Funções puras: o nome do sistema entra por parâmetro.


static func launcher(os_name: String = OS.get_name()) -> String:
	match os_name:
		"Windows":
			return "Jogar.cmd"
		"macOS":
			return "Jogar.command"
		_:
			return "bash scripts/play.sh"


## Um arquivo para dar dois cliques (Windows e macOS) ou um comando (Linux e o resto).
static func is_file(os_name: String = OS.get_name()) -> bool:
	return os_name == "Windows" or os_name == "macOS"


## Tela "O mundo ainda não está ligado" sem a opção de ligar daqui.
static func offline_instructions(os_name: String = OS.get_name()) -> String:
	if is_file(os_name):
		return "Feche esta janela e abra o jogo pelo arquivo %s, na pasta do Living World (dois cliques)." % launcher(os_name)
	return "Feche esta janela e abra o jogo pelo terminal, na pasta do Living World:\n%s" % launcher(os_name)


static func failed_instructions(os_name: String = OS.get_name()) -> String:
	return "Algo impediu o mundo de ligar. Feche o jogo e abra pelo %s: ele mostra o motivo." % launcher(os_name)


static func no_admin(os_name: String = OS.get_name()) -> String:
	return "Só quem ligou o mundo (o admin) controla o tempo: abra o jogo pelo %s, que cuida disso sozinho." % launcher(os_name)
