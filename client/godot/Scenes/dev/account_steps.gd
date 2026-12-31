extends RefCounted
## #1458: a tela da conta Claude com um estado de mentira, só para as fotos (`--steps "account:linked"`, `off`, `not-linked`, `expired`, `remote`;
## `account:linked+cronicas` com as crônicas ligadas; `account:` fecha). Sem servidor nem chave: nada sai do computador.

const AccountScreen := preload("res://Scenes/menu/claude_account_screen.gd")


static func run(app, arg: String) -> void:
	var old: Node = app._ui.get_node_or_null("AccountPhoto")
	if old != null:
		old.free()
	if arg == "":
		return
	var state := arg.get_slice("+", 0)
	var screen := AccountScreen.new()
	screen.name = "AccountPhoto"
	screen.open_page = func(_url: String) -> void: pass
	app._ui.add_child(screen)
	var saved := state in ["linked", "off", "expired"]
	screen.show_status({"state": state, "model": "claude-haiku-5-5", "lastFallback": "none", "account": null if state == "remote" else {"accepted": saved, "keySaved": saved,
		"vault": "windows", "dailyCapCents": 25, "spentTodayMicros": 31200 if saved else 0, "lastTest": "", "chronicles": arg.ends_with("+cronicas")}}, true)
