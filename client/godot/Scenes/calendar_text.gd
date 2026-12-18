extends RefCounted
## #557 (AD-396): o ano como o jogador o lê, num lugar só (como `num_text.gd` para números e `age_text.gd` para a idade). O motor conta
## os anos já passados desde o começo do mundo (`WorldDate.Year`: 0 no primeiro ano) e a API manda esse número em `year` (relógio,
## mundos salvos); a tela conta como um calendário, a partir de 1: o primeiro ano do mundo é o "Ano 1", como o mês e o dia
## (`day_cycle.date_parts`). Só a apresentação muda: o dado do motor e os hashes ficam. A idade não passa por aqui: idade é duração
## ("menos de 1 ano"), não data.

const FIRST_YEAR := 1 ## o número que o primeiro ano do mundo tem na tela


## O ano mostrado a partir do ano do motor: 0 -> 1, 5 -> 6.
static func year(engine_year: int) -> int:
	return engine_year + FIRST_YEAR


## "Ano 1" (ou "ano 1", no meio da frase) a partir do ano do motor.
static func year_text(engine_year: int, capital: bool = true) -> String:
	return "%s %d" % ["Ano" if capital else "ano", year(engine_year)]
