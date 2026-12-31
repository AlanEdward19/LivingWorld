extends RefCounted
## Base mínima dos testes headless: `check`/`eq` registram falhas; o runner as relata.

var failures: Array[String] = []
var tree: SceneTree


## O executor chama no fim de cada teste, mesmo do que parou num erro: aqui volta o que é estático e o teste mexeu.
func after() -> void:
	pass


## #1308: as teclas de antes, como as tem quem apertou "Voltar às minhas teclas antigas". O executor desfaz no fim do teste.
func old_keys() -> void:
	var prefs := preload("res://Scenes/play_prefs.gd")
	prefs.use(1.0, false, 1.0, prefs.with_old_keys({}))


func check(condition: bool, message: String = "check falhou") -> void:
	if not condition:
		failures.append(message)


func eq(actual: Variant, expected: Variant, message: String = "") -> void:
	if actual != expected:
		failures.append("%s esperado %s, veio %s" % [message, str(expected), str(actual)])


## Espera uma CONDIÇÃO (não o relógio): avança quadro a quadro até `condition` valer, com teto de quadros. Devolve se valeu;
## quem chama confere (`check(await wait_until(...), "...")`) para a falha dizer o que não chegou. Não troca nenhuma asserção.
func wait_until(condition: Callable, max_frames: int = 1200) -> bool:
	for _i in max_frames:
		if condition.call():
			return true
		await tree.process_frame
	return condition.call()


## O app montado já assinou o mundo (o snapshot entrou e o canal está online): é o "pronto" que os testes esperavam com timer de 0,5 s.
func app_ready(app: Node) -> bool:
	return await wait_until(func(): return app.session.first_snapshot and app.stream.state == "online")
