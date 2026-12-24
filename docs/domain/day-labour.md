# Trabalho por dia e volta ao trabalho (#172)

Quem perde o emprego não some da economia: vende o dia, procura vaga e sente o tempo parado. As regras moram em
`EconomyRules.DayLabour` (`DayLabourRules`); nula = só a obra contrata diarista (AD-179), com o mesmo hash. Precisa das
regras de rua (`StreetRules`), de onde vêm o jornal do dia e as horas da jornada. Com o catálogo de carreiras (o
sandbox) o emprego é o da carreira e este sistema não roda.

## Quem chama por dia (`DayLabourSystem`, diário, depois da contratação fixa)
- **Fazenda na ceifa:** com o grão maduro e menos braço do que ceifa tudo em 20 dias, chama o que falta e o caixa paga
  depois de reservar a folha. Quem está no campo ceifa como os empregados.
- **Casa com folga:** uma vez por semana, a casa com doente de cama, ou com o pote baixo e nenhum adulto livre, chama
  uma pessoa por 7 dias. Folga = 30 dias de jornal por morador, além do custo do trato.
- **Obra:** continua como era (AD-179, AD-184), inclusive quem carrega material (AD-195). Vem antes do trato por dia.

## O que o serviço de casa muda
- A pessoa anda até a fonte e volta com a água da casa (a mesma ida da AD-185), que entra no pote ao chegar.
- Quem ficava em casa cuidando do doente vai trabalhar.
- A jornada é paga na hora, da carteira da casa ou do caixa da fazenda. Sem moeda para pagar, o trato acaba.

## Quem é chamado (`Acquaintance`)
- Só vai quem quer: a mesma conta da obra (necessidade da casa, atrativo do jornal, distância).
- A ordem é a indicação (parente = 1; senão confiança e afeto) mais o nome (boa fama menos má fama).
- A casa em que um jogador conduz alguém não chama, não paga nem se muda sozinha.
- A casa aceita ter menos folga para chamar quem conhece. O estranho de má fama não é chamado.
- Na vaga fixa, quem conhece gente do ofício também passa à frente.
- **Quem não pega** (`DayWork.KeptFromIt`): o preso, o asilado e o cativo (#165); quem largou o trabalho pesado porque o corpo não dá,
  a gestante do último terço, a parida e quem cuida de um velho ou cobre uma parida da casa (#151). A mulher que dá o peito
  em casa ao bebê de uma presa ou sequestrada também não vai (#1258); se o bebê está na cela com a mãe, vai. O trato em curso acaba
  (`preso`, `corpo`, `cuidado`), e a pessoa não conta como parada à procura. A casa não se muda de cidade sem o parente preso.

## Procurar fora
Parado há 60 dias, uma vez por mês, o adulto lê as vagas de verdade das outras cidades (oficina que paga e precisa da
mão), no próprio ofício ou em outro. O salário, pesado pela habilidade e por quem conhece lá, tem de pagar em 6 meses
a viagem de todos. A casa em que outro adulto trabalha, ou com alguém de cama, não vai. Evento `MovedForWork`.

## Tempo parado
A cada 90 dias parado, a demissão volta à lembrança com 40% da força (vergonha e humor, AD-138). O empréstimo de comida
(AD-155) e o esquecimento da habilidade (AD-132) já valiam e continuam.

## O que se mede
`trabalho …` no `demography-report`: demitidos por falta de caixa ou falência, quantos voltaram em 12 meses, quantos
trabalhavam no 12º mês, dias trabalhados por adulto-ano, adultos sem nenhum trabalho no ano, jornadas e mudanças.
`LW_AG=noday` desliga a regra. Só conta trabalho com emprego, obra ou trato.

Prazos, folga e pesos são estimativas de jogo, com fonte a conferir; todos trocam no cenário (`"DayLabour": {}`).

## Limites
- Contratação por entrevista é a #68. Cuidar de velho ou doente dos outros não é ofício: a #151 trata do cuidado dentro da casa.
