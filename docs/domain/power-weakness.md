# Fraqueza por variante

Um poder declara a que é fraco em `IntrinsicVulnerabilities`; o que emana isso está em `Extraordinary.Origins.Emitters`
([powers-realtime.md](powers-realtime.md)). Sem mais nada, estar no alcance cala todos os poderes. `Origins.Weaknesses[]` (#1155) diz, tipo a tipo, o que
acontece: variantes do mesmo mineral são tipos diferentes. Vale para jogador e NPC. Campo errado recusa o cenário citando o campo.

## `Weaknesses[]`, uma regra por `Type`

| Campo | O que diz | Ausente |
|---|---|---|
| `CutPercent` | quanto corta dos poderes (0 a 100) | 100 |
| `Powers[]` | quais poderes corta | todos |
| `AfterSeconds` | por quanto tempo o que se sentia segue depois de sair ou de se afastar | 0 |
| `FullWithinM` | até onde o efeito é inteiro; dali cai em linha reta, em 20 passos, até nada no `RadiusM` do emissor | inteiro no alcance todo |
| `FullDoseSeconds` | quanto contato leva até o efeito inteiro, em décimos, pesado pela proximidade | na hora |
| `HealthPerHour` | saúde que tira por hora; mata, com a causa `fraqueza` | 0 |
| `Trait` | desvio de um traço, `<traço>:<±1-100>`; volta inteiro no fim | — |
| `Emotion` | emoção que sustenta, `<fear\|anger\|joy\|grief\|shame>:<1-100>` | — |
| `Form` | forma em que põe a pessoa com a dose completa; não sai dela por vontade, prazo nem energia | — |
| `ActsOn[]` | em quem age (basta um): `stranger`, `culture:<id>`, `source:<Source do poder>` | todos os vulneráveis |
| `Damage[]`, `Sources[]` | tipos de dano, ou origens de poder, cujo golpe vale um contato inteiro (pede `AfterSeconds`) | — |
| `BlockedBy[]` | o que barra: `box:<material>:<parede mm>`, `wall:<stone\|wood>` | nada |

`WeaknessSum` diz como se juntam dois cortes no mesmo poder: `strongest` (o maior, o padrão), `add` (soma) ou `multiply` (cada um corta do que o outro
deixou). Saúde, traço e emoção de fraquezas diferentes sempre se somam.

## O que o corte faz

- Cada efeito encolhe com o que resta: o que multiplica (força, velocidade) volta em direção a 1; dano, resistência, alcance e duração diminuem. O
  que não tem tamanho (o teto do voo, controlar, sentir) fica inteiro até o corte ser total.
- Corte total (o de toda fraqueza sem regra) cala o poder: o uso é recusado dizendo o tipo, o passivo para, o NPC não o oferece no dia a dia, e quem voava com ele cai.
- A reserva recupera menos na mesma medida. A forma com `Loss: ["weakness"]` cai com qualquer corte no poder dela.
- Um golpe de `Damage` ou `Sources` fere o dobro, como o de qualquer vulnerabilidade.

## Barreira

- **Caixa**: peça oca do material, com parede de ao menos tantos milímetros, fechada (a de lados retos precisa de tampa) e em que o objeto caiba. Barra
  quando está junto do objeto: na mesma casa, ou caída na mesma célula. À venda, não conta.
- **Parede**: a linha entre a fonte e a pessoa entra ou sai de um prédio com parede desse material.

## Quem vê, aprende

Quando o efeito aparece, a própria pessoa e quem está acordado e a vê passam a acreditar que aquilo a enfraquece. O relato (`HeardFact.About`) corre nas
conversas como qualquer outro: pode chegar com a pessoa ou com o tipo trocado, e a própria pessoa não o conta. Só vira fato da história
(`PowerWeakened`) quando alguém ali ainda não sabia. Pede história e conversa ligadas no cenário.

Numa briga, o NPC pesa em dobro o poder cujo tipo de dano é o que ele **acredita** que enfraquece o alvo (ou que a regra desse tipo conta como contato).
Quem ouviu errado escolhe errado; quem não sabe escolhe como antes.

## Em outro mapa

O mesmo pacote serve a qualquer mundo: a fonte escrita com um endereço (`place:<x>:<y>`) que o mapa não tem cai perto da cidade, a 8 células a primeira, 16 a segunda, e assim por diante. No
criador de poderes, o campo «Fraco perto de» é o `IntrinsicVulnerabilities`.

## Como roda

Nada roda por tick. O contato é conferido quando a pessoa muda de célula e na hora cheia; dose e saúde são contas a partir do último acerto. No passo fino,
o próximo décimo de dose e o fim do efeito são eventos marcados; no passo de uma hora, a hora cheia acerta todos. O que emana e não se move é medido uma vez
por célula e de novo quando um prédio muda. Quem só anda para mais perto ou mais longe tem o corte mudado na hora e o traço no acerto seguinte.

O estado (`Runtime.Weakened`) só existe enquanto há efeito. Quem sai do jogo para no ponto em que estava; quem parte para outro universo leva o que faltava.
Perder o poder no meio devolve o traço.

## O que se vê e se sente

O pacote diz em `Presentation.stones[]`, por tipo, as três cores do cristal (`colors`), o tamanho (`sizeM`), a luz (`light`) e o que se sente (`feel`): `pain` (dor), `euphoria`, `numb`
(dormência), `hollow` (vazio), `dread` (pavor) ou `other` (não é mais ele). O cliente põe os cristais onde os emissores estão e pinta a tela de quem os sente.

O jogador lê em `GET /players/{id}/powers` o campo `weakened`: a força de cada uma agora (0 a 100) e o tipo, este só depois que ele descobriu. Omitido sem
fraqueza; não diz quando passa, porque ele não tem como saber.

A dose zera quando o efeito acaba. Sem `Weaknesses`, o mundo é idêntico ao de antes.
