extends RefCounted
## #531: a idade em palavras, num lugar só (lista de pessoas, ficha do corpo): "menos de 1 ano", "1 ano", "2 anos".
## A API só manda anos inteiros; se um dia mandar meses, `months` já cobre a faixa < 1 ano sem tocar nos painéis.


static func years(age: int) -> String:
	if age < 1:
		return "menos de 1 ano"
	return "1 ano" if age == 1 else "%d anos" % age


## Idade em meses: "recém-nascido", "1 mês", "8 meses"; 12 meses ou mais cai em anos.
static func months(total_months: int) -> String:
	if total_months >= 12:
		return years(total_months / 12)
	if total_months < 1:
		return "recém-nascido"
	return "1 mês" if total_months == 1 else "%d meses" % total_months
