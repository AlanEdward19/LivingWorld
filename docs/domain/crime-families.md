# Famílias do crime (issue #1504)

Uma família do crime é uma [organização](organizations.md) com o bloco `Racket`. Sem o bloco, nada aqui acontece e o mundo é o de antes, com o mesmo hash.

Código: `RacketRules.cs` e `Rackets.cs`. Serve a qualquer mundo, pelo cenário ou pelo criador.

## Ligar

```
"Organizations": {
  "Types": [ { "Id": "familia-do-crime", "Name": "Família do crime", "Succession": "trusted", "Racket": {} } ],
  "Founded": [ { "Type": "familia-do-crime", "Members": ["Um Nome", "Outro Nome"], "Treasury": 4000, "Businesses": [208] } ]
}
```

| Campo de `Racket` | Padrão | O que é |
|---|---|---|
| `ProtectionShare` | 0,12 | parte do que sobra no caixa da loja, por mês |
| `MinTill` | 50 | quem tem menos sobra que isto não é cobrado |
| `Spares` | nada | tipos de lugar que não se cobra (prefeitura, presídio) |
| `RefuseChance` | 0,35 | chance de o dono mais corajoso recusar; com medo, cai até zero |
| `SmashShare` | 0,3 | parte do estoque quebrada de quem recusou |
| `WageShare`, `LeaderParts` | 0,5 e 3 | parte da caixa repartida por mês, e quantas partes leva o chefe |
| `BribeShare`, `BribeBelow`, `HushPower` | 0,15, 50 e 0,8 | a parte dos guardas, quem aceita e quanto isso abafa |
| `RecruitWalletDays`, `MinAge` | 20 e 18 | quem procura a família, e a idade mínima, que nunca é menor que 18 |

## O mês

1. **A rua tem um dono só.** Manda a família com mais gente solta, contra a distância da casa do chefe. Família que cai deixa a rua para outra.
2. **Cobrança.** A sobra é o caixa menos o giro da loja e menos quatro semanas dos turnos de quem tem cargo nela. Loja de membro, lugar que vive do cofre da cidade e os `Spares` ficam de fora.
3. **Recusa.** Quebram parte do estoque. É crime com vítima, vai para a [justiça](crime-and-justice.md). Sem estoque, fica na ameaça e não há caso.
4. **Partilha.** Recebem os membros soltos, também o personagem de um jogador. O resto fica na caixa.
5. **Vista grossa.** O guarda pouco reto recebe uma parte, e a queixa contra a família anda menos.

A moeda só muda de mão. A loja de um jogador segue a mesma regra das outras; quem decide é o temperamento do personagem.

## Quem entra

- **Procura a família** quem está sem emprego e sem moeda, ou já vive fora da lei. Um membro que o conhece precisa confiar nele.
- **Não entra** quem tem menos de `MinAge` anos nem quem tem vida dupla do lado da lei. Vale para o jogador e para `Founded`.

## Já de pé quando o mundo abre

`Founded` recusa, com o caminho do campo: nome que não existe ou repetido, gente de cidades diferentes, menor de idade, membros de menos, caixa negativa, negócio que não existe ou já tem dono.
O primeiro da lista é o chefe e o dono dos `Businesses`: paga salário e tira o lucro, e quem herda é a família dele.

## O que falta

- O jogador dono de loja ainda não escolhe pagar ou recusar: não há tela para isso.
- Empréstimo a juro alto e dinheiro para político.
- A investigação do caso sem testemunha.
