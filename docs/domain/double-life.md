# Vida dupla

Qualquer pessoa, em qualquer mundo, pode ter um segundo nome e uma máscara: o vigilante, o vilão, o herói que é outra pessoa de dia. Não pede poder nenhum. Quem tem uma forma de
poder com o campo `Persona` já se esconde por ela.

## Começar

- **No criador de personagem**: a linha «Vida dupla» (nenhuma, vigilante, fora da lei) e o nome. No dado, `Persona: { Side: "vigilant" | "outlaw", Name }`; nome em branco, o motor sorteia um.
- **No jogo**: dentro da própria casa, a oferta do tipo `persona`, a partir dos 12 anos: `vigilant` ou `outlaw` (com o nome depois de dois-pontos). Depois, em qualquer lugar, `mask` e
  `unmask`; e, com alguém, `confess`.

## O que muda com a máscara

- Quem vê só conhece o nome da máscara. Crime, socorro e gratidão ficam com ele: o que a máscara fez de bom e de mau é contado à parte.
- Pego em flagrante, a máscara cai para quem está ali.
- De perto (5 células), o rosto e o jeito denunciam aos poucos, mais a quem convive: a desconfiança de cada um vai de 0 a 100. Com o poder à mostra, conta mais.
- Usar o poder de cara limpa na frente de alguém entrega o segredo na hora.
- Aos 100, sabe. Quem gosta dele ou confia guarda; os outros contam a mais alguém entre seis horas e um dia depois, e o que a máscara fez de mau passa a pesar no nome da pessoa.
- Contar por vontade aproxima os dois.

## O que se lê

`GET /players/{id}/powers` traz `secret`: o nome, o lado, se está mascarado, quantos o veem agora, quem está mais perto e quem desconfia ou sabe. O observável da pessoa traz `persona`
(nome e lado) só enquanto ela está de máscara; o cliente desenha a tira, o capuz e a capa e troca o nome sobre a cabeça.

## Como roda

Quem está mascarado, ou com o poder à mostra, confere quem olha a cada 2 s; só andando de máscara, a cada minuto. Quem só tem uma vida não custa nada e não entra no snapshot.

As cenas em que a máscara ajuda estão em [emergencies.md](emergencies.md); o que enfraquece quem tem poder, em [power-weakness.md](power-weakness.md).
