extends RefCounted
## #1440 (só com --steps): o criador de poderes como a pessoa o usaria, pelos botões dele. No menu, com o prefixo `creator-`; no jogo, `gift:do,<passo>,<valor>`.
##   card,<id>             aperta o cartão · look,<id>  só passa por ele
##   ready[,<nome>]        abre "Copiar um pronto"; com o nome, copia esse
##   tab,<id>              aparencia, forca, preco, origem ou avancado
##   press,<texto>         aperta o botão com este texto
##   slide,<id>,<valor>[,<s>]  leva o deslizante até o valor em tantos segundos
##   name,<nome>           escreve o nome, letra por letra
##   try · walk,<-1 a 1>,<s> · use   "Experimentar": pega o poder, anda e usa
##   verdict               espera a conferência e imprime a frase, o preço e o motivo de uma recusa

const Kit := preload("res://Scenes/menu/menu_kit.gd")


static func run(editor, name: String, arg: String) -> bool:
	var tree: SceneTree = editor.get_tree()
	match name:
		"card", "look":
			for button in editor.cards.grid.get_children():
				if button.get_meta("card") == arg:
					button.grab_focus()
					if name == "card":
						button.pressed.emit()
		"ready":
			editor.cards.open(true)
			if arg != "":
				for button in editor.cards.shelf.get_children():
					if arg in Kit.all_text(button):
						button.pressed.emit()
						break
		"tab":
			editor.tuning.buttons[arg].grab_focus()
			editor.tuning.open(arg)
		"press":
			var button := Kit.find_button(editor, arg)
			if button == null:
				push_error("criador de poderes: sem o botão " + arg)
			else:
				button.grab_focus()
				button.pressed.emit()
		"slide":
			var a := arg.split(",")
			var slider: HSlider = editor.tuning.sliders["0/" + a[0]].slider
			slider.grab_focus()
			var from := slider.value
			var left := float(a[2]) if a.size() > 2 else 0.0
			var whole := left
			while left > 0.0:
				await tree.process_frame
				left -= tree.root.get_process_delta_time()
				slider.value = lerpf(from, float(a[1]), 1.0 - maxf(left, 0.0) / whole)
			slider.value = float(a[1])
		"name":
			editor.name_edit.grab_focus()
			editor.name_edit.text = ""
			for i in arg.length():
				editor.name_edit.text = arg.left(i + 1)
				editor.name_edit.text_changed.emit(editor.name_edit.text)
				editor.name_edit.caret_column = i + 1
				await tree.create_timer(0.05).timeout
		"try":
			editor.preview.take_hands()
		"walk":
			editor.preview.steer = float(arg.get_slice(",", 0))
			await tree.create_timer(float(arg.get_slice(",", 1))).timeout
			editor.preview.steer = 0.0
		"use":
			editor.preview.use()
		"verdict":
			while editor.error == "conferindo":
				await tree.process_frame
			print("criador: ", editor.summary.text, " | ", editor.powers[editor.index].get("Costs"), " | ", editor.error)
		_:
			return false
	return true
