# Informação à distância (#187)

> Parte de [invention.md](invention.md); decisão no [ADR-0077](../adr/ADR-0077-informacao-a-distancia.md). O bloco `Invention.Signals` é opcional e vem **desligado**: ausente, todos sabem de tudo na
> hora e o mundo é o mesmo, byte a byte. `{}` liga com os valores padrão; cada campo troca o seu, validado na borda.

## O que muda quando está ligado

Hoje a mãe que mora em outra cidade socorre a filha no dia em que falta comida, sem que ninguém a avise. Com o bloco, a necessidade de uma
casa tem de **chegar** a quem mora além do contato do dia a dia (`ContactM`): parente, amigo ou, sem mais ninguém, o vizinho mais perto. A criança ou o doente com sede é notado até `NoticeRangeM`.

| Peça | Regra |
|---|---|
| Recado | origem (casa), destino (pessoa), conteúdo (pedido de socorro), meio, saída e chegada em ms do mundo |
| A pé | o tempo da rota de verdade; uma pessoa por recado, ocupada na ida e na volta |
| Toque | qualquer oco percutido que se ouve até lá, com o significado já combinado; viaja a 343 m/s, mais o tempo dos sinais |
| Código | duas casas combinam o toque quando um recado chega a pé e uma delas já tem com que tocar |
| Rede | a casa que ouve, tem a sua peça e combinou com a próxima repete o toque (até `MaxRelays`) |
| Presença | ouve quem está em casa; o ausente (viagem, cadeia, cativeiro) é avisado na volta por quem ficou; casa vazia perde o recado, e a que pede manda outro |
| Quem bate | crescido, do jovem ao idoso, em casa, fora da cama e solto (`IsHeld`: nem cadeia, nem cativeiro, nem esconderijo) |
| Quem sai a pé | quem poderia bater e não tem de ficar em casa: quem cuida de um idoso, o idoso que depende e a parida não saem (#151) |
| Corpo conduzido | não sai nem bate por conta própria; mandar um recado pelo jogo é a #1271 |
| Casa parada | se ninguém da casa pode sair, a casa habitada mais perto com quem possa, até `NoticeRangeM` (5 km), nota, vai ver e leva a notícia; mais longe que isso, ninguém sabe |
| Decisão | quem ouviu decide na chegada se ajuda (`MutualAidSystem`), e segue sabendo por `NewsDays` dias; vale para comida, moeda e água, em remessa ou em mãos |

Eventos: `HelpAsked` (com a célula da casa) → `HelpHeard` (causa: o pedido) → `AidGiven` (causa: o que ouviu).

## A física (`PhysicsEvaluator.Sound`, só inteiros)

- A maior cavidade ressoa em `f = c / 2L`.
- A parte da batida que vira som cai com a massa da parede por área (lei da massa), com teto.
- Ouve-se até onde `P / 4πr²` chega ao ruído do lugar (35 dB), e o ar come o agudo antes (∝ 1/f²).
- Parede que não aguenta a batida quebra; o que não passa da voz não serve (`Faint`).

Um oco de madeira de 60 cm dá cerca de 1,2 km; parede leve chega a 3 ou 4 km. **A conferir** antes de virar padrão: potência da batida,
fração irradiada, alcance da voz, sinais por minuto, distância de contato e de quem nota.

## Invenção sobre invenção

As horas de espera pela resposta viram frustração, na mesma régua das outras, uma vez por pessoa e dia por mais parentes que ela chame. Passado o limiar, a pessoa parte de um oco que sabe fazer
ou que tem em casa. Sem oco, não há ideia. O design novo nasce com origem `Derived` e o pai apontado; quem já tem uma peça que não
alcança parte dela para fazer outra que se ouça mais longe. A cadeia recipiente → toque → toque melhor sai em `Lineage`
(`GET` do design, campo só acrescentado): quem, quando, a partir de qual e para quê.

## O que fica de fora

- O mensageiro não anda no mapa: conta como pessoa ocupada, sem ocupar o corpo dela.
- A comida e a moeda do socorro continuam indo na hora; só a notícia viaja. A esmola da cidade segue sem recado.
- Preço, notícia, fama e ordem ainda não correm por recado; escrita, fio, onda, obra de infraestrutura e abandono de ofício também não.

## Medida

`LW_SIGNALS=on` no `demography-report` liga o bloco num braço. A linha `invencao recados` conta recados a pé e por peça, protótipos,
falhas, invenções e quem ficou sem oco para bater.
