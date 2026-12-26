# Ideologia (#61)

> Fase 24, [ADR-0085](../adr/ADR-0085-nome-novidade-linhagem-ideologia.md), [ADR-0013](../adr/ADR-0013-emergencia-aberta-motor-estrutura-llm-nome.md). Código: `IdeologySystem`, em `src/LivingWorld.Simulation/Cultures/`.
> Bloco opcional `Ideologies` dentro de `CultureValues` ([culture](culture.md)); sem ele nenhuma nasce e o mundo é o de antes, byte a byte.

Uma ideologia é uma **mutação dos valores de uma pessoa**: "mais coletivismo, menos comércio". Não há lista delas; a estrutura é quais eixos ela
prega e quanto, e o nome é de cada povo que a tem ([emergent-names](emergent-names.md)).

## Uma vez por ano, antes da virada da cultura
1. **Esquece**: quem morreu sai da conta. A ideologia sem adeptos acaba (`IdeologyFaded`) e fica como lembrança.
2. **Passa adiante**: só por laço. Conta quem mora na casa e aquele de quem a pessoa gosta. Adere mais fácil quem tem mais adeptos entre os seus e
   já pensa perto do que ela prega (`IdeologyAdopted`, com quem contou). Quem ficou sem nenhum adepto por perto pode largar; o fundador não larga.
3. **Nasce**: só no ano em que um acontecimento de `Experiences` (surto, fome, crime, falência) marcou a cidade. Quem é aberto e ambicioso tem mais
   chance de fundar. Muda o eixo que o acontecimento mais empurrou, e outro ao acaso (`IdeologyFounded`, com a causa).
   Se o que ele prega já é quase o de uma ideologia viva (`MinDistance`), ele adere a ela: esse é o limiar de novidade.
4. **Convence**: o adepto anda na direção do que ela prega, só nos eixos dela.

O corpo que um jogador conduz não funda, não adere nem larga sozinho; o que já seguia continua.

## O que muda no mundo
O adepto **decide** com o que ela prega pesando `Zeal` vezes mais do que o mesmo valor pesaria em quem só foi criado assim. Quem ainda pensa o
contrário decide como antes, até ela o trazer para o lado dela. Ajuda, migração, normas da cidade e cisão de um povo leem os valores da pessoa, que
já andaram. Com fome, sede ou sono críticos o `Zeal` não vale: mesmo no extremo da faixa, o faminto come e o exausto dorme.

| Campo | Padrão | O que é |
|---|---|---|
| `MinShock` | 1 | pontos que o acontecimento empurrou, por 100 moradores |
| `FoundingPerYear` | 0,15 | chance de nascer uma no ano do acontecimento |
| `MutatedAxes` / `MutationPoints` | 2 / 30 | quantos eixos mudam e quanto |
| `MinDistance` | 15 | a menos disto é a mesma ideologia |
| `ConversionPerYear` | 0,3 | chance máxima de aderir |
| `LapsePerYear` | 0,2 | chance de largar, sem adeptos por perto |
| `ConvictionPerYear` | 0,3 | parte da distância que o adepto anda |
| `Zeal` | 10 | peso do que ela prega na decisão |

## Medida
Vila padrão, 20 pares de mesma semente. Todos os adultos aderem a uma doutrina do grupo contra o indivíduo; conta-se, no terceiro ano, a parte do
tempo em conversa contra o mesmo mundo sem ela. É o que `IdeologyActionsTests` cobra (18 de 20).

As taxas são suposição declarada, não medida histórica. `Zeal` foi escolhido por medida: com 1 a doutrina muda a ajuda entre casas, mas não o uso do
tempo (10 de 20 sementes); com 4, em 15 de 20; com 10, em 18 de 20, em sementes que não serviram para escolher. O efeito é pequeno: cerca de 0,3
ponto percentual do dia.

## Ver
`GET /cultures` traz `ideologies` (o que prega, quem fundou, quantos seguem, quantos já seguiram e quando acabou). `GET /names` diz o nome dela.
