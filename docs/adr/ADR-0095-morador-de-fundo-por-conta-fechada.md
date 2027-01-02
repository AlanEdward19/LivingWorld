# ADR-0095: O morador de fundo é uma conta fechada sobre o agregado da cidade

- **Status**: proposto
- **Data**: 2027-01-02
- **Decisores**: dono do projeto (pedido da #257), a aprovar

## Contexto
A Campina do Poente tem 325 pessoas completas em 7 cidades. Num dia em passo fino (`StreetCensusReport`), Goteira (72 moradores) teve em média
0,6 pessoa andando às 10 h e às 18 h. A causa é aritmética: 109 idas vistas no dia, de 3,7 min cada, dão menos de meia pessoa na rua por vez.
Consertar os cargos que somem do mapa leva isso a 148 idas; não enche a rua. Uma pessoa completa custa de 120 a 190 µs e 16 kB por hora de mundo:
dez vezes mais gente custaria dez vezes mais. O agregado (`AggregatePopulationPool`, `PoolNpcIds`, `PoolFamilies`, `MaterializationProfile`) já dá
nome, família, idade e soma conservada, mas a gente dele não aparece, não gasta e não vê nada.

## Decisão
Três camadas, e a pessoa pertence a uma só de cada vez:
- **A, completa**: `Npc`, como hoje.
- **B, morador de fundo**: um id reservado do agregado. O dia dele é função pura de (semente, cidade, id, dia): casa, serviço, turno e até seis idas.
  Onde ele está é função do dia dele e do instante. Nada disso vai no save nem roda por tick.
- **C, só número**: a cidade longe avança em passos de um mês por faixa de idade e ofício.

1. **O dia é um valor sem alocação.** `BackgroundDay` sai de `world.Rng.DrawFor`, nunca de `OneShot` nem de `Profile`: derivar o perfil custa 1,2 µs ou mais e
   1,9 kB, e 7.800 por dia somariam uns 12% da alocação do mundo. O perfil inteiro só é montado na promoção ou na ficha.
2. **Olhar não muda o mundo.** A tabela de idas do dia é cache derivado, feita quando alguém pergunta. A câmera e a testemunha leem a mesma conta.
3. **O cliente recebe a ida, não a posição.** Rota, saída e chegada vão uma vez, no formato que o boneco (`Route`, `RouteArrivalAtMs`) e o carro
   (`CarTripVisual`) já usam.
4. **Promoção move, nunca cria.** Falar, seguir, roubar, ferir ou depor chama `MaterializeOne` com o id, na célula, na ação e com a roupa em que foi
   visto. Saem do agregado a pessoa (com a casa dela, se `PoolLife.Families`) e a parte dela do dinheiro. Quem tem laço, processo ou lembrança do jogador não volta.
5. **Consumidor causal.** O gasto do dia da cidade sai de `WealthSum` e entra no caixa das lojas, pela contagem de idas a cada uma; o salário das
   vagas de fundo faz o caminho de volta. Crime e poder à vista contam os moradores de fundo que tinham visão da célula naquele instante.
6. **Ligado por dado** (`Cities[].Background`). Sem o bloco, nada roda e o hash é o de antes.
7. Menor de idade de fundo só estuda, brinca e acompanha a família.

## Alternativas consideradas
- **Mais pessoas completas**: 1.500 por cidade levariam a hora de mundo de 40 ms para perto de 1 s.
- **Figurante sorteado no cliente**: dois jogadores veriam gente diferente, e ninguém ali poderia testemunhar, comprar ou ser conhecido.
- **Estado pequeno por morador, andado por tick**: barato por pessoa, mas o custo cresce com a população do mundo, não com o que se olha.
- **Campo de fluxo (só densidade por rua)**: bom para a camada C; não dá pessoa a quem perguntar o nome.

## Consequências
- **Positivas**: o custo segue as cidades perguntadas, não a população. A mesma conta serve a 2 mil e a 2 milhões. O passo para o planeta é a camada C.
- **Negativas**: duas descrições de rotina (a completa e a de fundo), que precisam de um teste de coerência na promoção. Quem é de fundo não
  aprende, não adoece e não muda de emprego no meio do dia. Carro de fundo não entra na conta de encontro de `CarTraffic`; precisa de intervalo próprio.
- **Follow-ups**:
  - `CityGrowthSystem` mede comida só na despensa das casas completas e moradia só na receita do prédio, que na Campina é 0 em todas: com
    agregado cheio mandaria embora até 9 por dia e por cidade (1.500 pessoas em uns seis meses). O bloco declara comida e moradia do fundo. Entra na fatia 1.
  - `PoolNpcIds` é lista explícita: vira faixa de ids com exceções antes de passar de dezenas de milhares por cidade.
  - `MaterializationIdleTicksBeforeEligible` é 1 na Campina: sem a regra do item 4, o promovido voltaria ao agregado no dia seguinte.
