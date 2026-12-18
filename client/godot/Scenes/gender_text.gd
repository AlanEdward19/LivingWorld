extends RefCounted
## #593 (AD-402): a concordância de gênero do texto ao jogador, num lugar só (como `num_text.gd` para número e `Gendered.Pick` no
## servidor). Quem chama escreve as duas formas ("descansado"/"descansada", "ele"/"ela"): nunca troca de sufixo. O sexo vem do motor
## como ele o manda: "Female"/"Male" no observável, 0/1 na ficha (`Sex` do motor: 0 = mulher). Sem sexo conhecido (nulo, vazio), a
## forma masculina de sempre; onde o cliente não sabe quem é, a frase fica sem gênero (AD-385), sem passar por aqui.


## A pessoa é mulher pelo dado do motor (texto "Female" ou número 0); nulo, vazio ou outro valor não é.
static func female(sex: Variant) -> bool:
	if sex is String or sex is StringName:
		return String(sex) == "Female"
	if sex is int or sex is float:
		return int(sex) == 0
	return false


## A forma escrita para o sexo da pessoa: `female_text` para a mulher, `male_text` senão.
static func pick(sex: Variant, male_text: String, female_text: String) -> String:
	return female_text if female(sex) else male_text
