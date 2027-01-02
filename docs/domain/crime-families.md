# Famílias do crime (issue #1504)

Uma família do crime é uma [organização](organizations.md) com o bloco `Racket`. Sem o bloco, nada aqui acontece e o mundo é o de antes, com o mesmo hash.

Código: `RacketRules.cs` e `Rackets.cs`. Serve a qualquer mundo, pelo dado do cenário. Ainda não há tela para isso no criador.

## Ligar

```
"Organizations": {
  "Types": [ { "Id": "familia-do-crime", "Name": "Família do crime", "Succession": "trusted", "Racket": {} } ],
  "Founded": [ { "Type": "familia-do-crime", "Members": ["Um Nome", "Outro Nome"], "Treasury": 4000, "Businesses": [208] } ]
}
```

| Campo de `Racket` | Padrão | O que é |
|---|---|---|
| `ProtectionShare` | 0,12 | parte do que entrou no caixa desde a última cobrança. Sem família que mande ali, a conta volta a zero |
| `MinTill` | 50 | quem tem menos sobra que isto não é cobrado |
| `Spares` | nada | tipos de lugar que não se cobra, além dos públicos |
| `RefuseChance` | 0,35 | chance de o dono mais corajoso recusar; com medo, cai até zero |
| `SmashShare` | 0,3 | parte do estoque quebrada de quem recusou |
| `WageShare`, `LeaderParts` | 0,5 e 3 | parte da caixa repartida por mês, e quantas partes leva o chefe |
| `BribeShare`, `BribeBelow`, `HushPower` | 0,15, 50 e 0,8 | a parte dos guardas, quem aceita e quanto isso abafa |
| `RecruitWalletDays`, `MinAge` | 20 e 18 | quem procura a família, e a idade mínima, que nunca é menor que 18 |

Do tipo em `Organizations.Types`, para qualquer organização: `Cities` (em quais cidades existe), `Places` (quantas por cidade), `MinAge` e `Side` (`vigilant` ou `outlaw`: só entra quem tem essa vida dupla).

Para o dono e a renda já existirem na abertura: `Owners` = `[{Member, Workplace, Purse}]`, com o mesmo índice de lugar de `CareerStart`.

## O mês

1. **A rua tem um dono só.** Manda a família com mais gente solta, contra a distância da casa do chefe ou do negócio dela mais perto. Família que cai deixa a rua para outra.
2. **Cobrança.** Sai do que entrou desde a última cobrança, até a sobra: o caixa menos o giro da loja e menos quatro semanas dos turnos de quem tem cargo nela. No primeiro mês só se olha. Loja de membro, serviço público e os `Spares` ficam de fora.
3. **Recusa.** Quebram parte do estoque. É crime com vítima, vai para a [justiça](crime-and-justice.md). Sem estoque, fica na ameaça e não há caso.
4. **Partilha.** Recebem os membros soltos, também o personagem de um jogador. O resto fica na caixa.
5. **Vista grossa.** O guarda pouco reto recebe uma parte, e a queixa contra a família anda menos.

A moeda só muda de mão.

## A loja do jogador

O dono que um jogador conduz recebe a cobrança como proposta de vida, com o nome de quem cobra e o valor, e escolhe:

- **Pagar:** sai do caixa da loja.
- **Recusar**, ou deixar passar o prazo: quebram parte do estoque, e há caso com vítima.
- **Denunciar à guarda**, na roda dele: a queixa leva o nome de quem cobrava. Guarda comprado pode não anotar, e aí a família fica sabendo.

## Quem entra

- **Procura a família** quem está sem emprego e sem moeda, ou já vive fora da lei. Um membro que o conhece precisa confiar nele. Cada família da cidade recruta; se há menos que `Places`, nasce outra no lugar da que caiu.
- **Não entra** quem tem menos de `MinAge` anos nem quem tem vida dupla do lado da lei, também em `Founded` e no corpo do jogador. O dono de um lugar aberto não procura a família; se um jogador o conduz, pode pedir, e a família não cobra dos seus.

## Já de pé quando o mundo abre

`Founded` recusa, com o caminho do campo: nome que não existe ou repetido, gente de cidades diferentes, menor de idade, membros de menos, caixa negativa, negócio que não existe ou já tem dono.
O primeiro da lista é o chefe e o dono dos `Businesses`: paga salário e tira o lucro, e quem herda é a família dele.

## O que falta

- Empréstimo a juro alto e dinheiro para político.
- A investigação do caso sem testemunha.
