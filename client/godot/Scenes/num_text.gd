extends RefCounted
## #534: número em português do Brasil, num lugar só (como `age_text.gd` para a idade): vírgula decimal ("1,54 m"), ponto de milhar
## ("12.345 moedas"), sinal de verdade ("−1,5") e plural pela contagem ("1 porção", "3 porções"). O arredondamento é feito à mão (meio
## para longe do zero), igual no Windows e no Linux: "%.1f" do sprintf arredonda diferente por plataforma.

const MINUS := "−" ## o sinal de menos tipográfico, o mesmo dos momentos do cartão ("Brigou com Ana −6")


## "1,5", "0,25", "1.234,5"; `places` casas (zeros à direita somem com `trim`: "2,0" vira "2"). `group` põe o ponto de milhar.
static func decimal(value: float, places: int = 1, trim: bool = true, group: bool = true) -> String:
	var scale := 1
	for i in places:
		scale *= 10
	var units := int(floor(absf(value) * scale + 0.5))
	var whole := units / scale
	var text := integer(whole) if group else str(whole)
	if places > 0:
		var fraction := str(units % scale).pad_zeros(places)
		if trim:
			fraction = fraction.rstrip("0")
		if fraction != "":
			text += "," + fraction
	return ("-" + text) if value < 0.0 and units > 0 else text


## O inteiro com ponto de milhar: 1234567 -> "1.234.567"; negativo com "-".
static func integer(value: int) -> String:
	var digits := str(absi(value))
	var out := ""
	while digits.length() > 3:
		out = "." + digits.substr(digits.length() - 3) + out
		digits = digits.substr(0, digits.length() - 3)
	return ("-" if value < 0 else "") + digits + out


## Com sinal sempre: "+0,5", "−1,5", "0" (o zero não leva sinal).
static func signed(value: float, places: int = 1) -> String:
	var text := decimal(absf(value), places)
	if text == "0":
		return text
	return ("+" if value > 0.0 else MINUS) + text


## Medida com unidade: "1,54 m", "105 m", "3,5 kg" (casas fixas só com `trim` falso).
static func measure(value: float, unit: String, places: int = 1, trim: bool = true) -> String:
	return "%s %s" % [decimal(value, places, trim), unit]


## A contagem com o substantivo no número certo: (1, "porção", "porções") -> "1 porção"; (0, ...) -> "0 porções".
static func count(n: int, one: String, many: String) -> String:
	return "%s %s" % [integer(n), one if absi(n) == 1 else many]


## Liga um SpinBox de passo fracionário à vírgula: o Godot escreve "105.0 m" sem olhar o idioma (só troca os dígitos de árabe, persa...).
## Depois de cada escrita dele (valor novo, redesenho, edição que começa ou acaba) a vírgula volta; o que se digita com vírgula o próprio
## SpinBox já lê ("106,5" vira 106,5). Sem ponto de milhar: o SpinBox leria "1.234" como 1,234.
static func localize_spin(spin: SpinBox) -> SpinBox:
	var fix := func() -> void: comma_spin_text(spin)
	spin.draw.connect(fix)
	spin.value_changed.connect(func(_v: float) -> void: fix.call_deferred())
	spin.get_line_edit().editing_toggled.connect(func(_on: bool) -> void: fix.call_deferred())
	fix.call_deferred()
	return spin


## O texto do SpinBox com vírgula no lugar do ponto, sem perder o cursor nem a seleção de "selecionar tudo ao focar".
static func comma_spin_text(spin: SpinBox) -> void:
	if not is_instance_valid(spin):
		return
	var edit := spin.get_line_edit()
	var text := edit.text
	var fixed := text.replace(".", ",")
	if fixed == text:
		return
	var all := edit.has_selection() and edit.get_selected_text() == text
	var caret := edit.caret_column
	edit.text = fixed
	edit.caret_column = caret
	if all:
		edit.select_all()
