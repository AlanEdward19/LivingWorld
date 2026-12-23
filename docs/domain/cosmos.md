# Cosmos — do planeta à galáxia

Como o mundo cresce para além do planeta sem mecanismo novo: são degraus de LOD acima do global.

## O que existe (#688, ADR-0067)

Bloco opcional `Cosmos` do cenário (`CosmosRules`, `src/LivingWorld.Domain/Cosmos/`); ausente = nada muda no mundo. Exemplo
completo: `scenarios/cosmos/solar.json` (o Sistema Solar, instante 0 = 2000-01-01 00:00 UT).

- **Galáxia endereçável**: setores de 20 anos-luz; cada estrela sai da semente e do endereço `sx.sy.sz.n` quando alguém pergunta.
  Nada é guardado. Estrelas e buracos negros: [cosmos-physics.md](cosmos-physics.md).
- **Sistemas**: declarados no dado ou gerados da semente da estrela (planetas, luas, anéis, cinturões, cometas, atmosferas).
- **O planeta do mundo** não se declara aqui: raio, dia, ano, eixo e lua vêm de `PlanetRules` ([planet-astronomy.md](planet-astronomy.md)).
- **Órbita é dado, posição é função do tempo**: zero custo por tick. Rotas e a conta do cliente: [cosmos-api.md](cosmos-api.md).
- **O céu mexe no mundo**: eventos por janela e o que fazem aqui embaixo: [cosmos-events.md](cosmos-events.md) e [cosmos-effects.md](cosmos-effects.md).
- **Mundos do menu** (`scenarios/cosmos/menu.json`): galáxia da semente e cada evento na taxa real; o sistema de casa é declarado, com as órbitas do nosso
  (cinturão de asteroides, gigante com anéis, cinturão de gelo) e nomes da semente, e há um buraco negro com disco a 39 anos-luz.

## É o mesmo LOD, um nível acima

`simulation-lod.md` já resolve isto: a pilha espacial ganha degraus no topo (galáxia → sistema → planeta → global), não uma
segunda máquina. Conservação vale igual: promover uma lua a detalhe **move** população e recursos do agregado, não cria. Um
tick de sistema produz totais e datas, não pessoas.

## O céu não é cenário

Astronomia entra no mundo porque **tem consequência**:

| Fenômeno | Onde aterrissa |
|---|---|
| Calendário e estações | agricultura, colheita, fome, migração sazonal |
| Eclipse, cometa, conjunção | presságio: cultura, religião, legitimidade de um rei |
| Órbita e distância | custo de viagem, atraso de comunicação |
| Recursos orbitais | economia, motivo de colonização e de guerra |

Um eclipse previsto pelo motor vira presságio para quem não sabe prever e ferramenta política para
quem sabe: a mesma efeméride, dois usos, conforme o nível tecnológico.

## Contato promove ao detalhe

**Contato é a materialização de NPC um nível acima.** Uma civilização alienígena distante existe
como estatística — população, tecnologia, expansão — até tocar o planeta principal. Aí a região vira
detalhe, com cultura, líderes e economia coerentes com o agregado de onde veio, exatamente como o
ferreiro recém-materializado. Antes do contato custa quase nada; depois, custa o que qualquer
sociedade custa.

Aliens e conquistadores **não são um tipo novo**: são culturas num degrau tecnológico diferente,
chegando por contato. Reusam cultura, conhecimento, tecnologia, economia, guerra e diplomacia que já
existem. A Fase 13 (múltiplos períodos) já dá o vocabulário de níveis tecnológicos como módulo de
conteúdo — uma frota alienígena é o pacote "futurista" encostando num mundo que roda o "medieval".
Se um alien exigisse mudar o núcleo, a abstração estaria errada, pela mesma regra dos períodos.

## Assimetria tecnológica é pressão, não desfecho

Uma sociedade medieval que encontra uma frota entra em pressão extrema sobre cultura, política e
economia. Resultados possíveis, **nenhum roteirizado**:

- colapso cultural: os valores próprios perdem legitimidade de uma vez;
- culto de carga: a tecnologia é lida como divindade (ver `divinity-and-belief.md`);
- conquista, tutela ou vassalagem: quem chegou governa, direta ou indiretamente;
- extermínio ou colapso demográfico, inclusive por doença;
- adaptação: adoção seletiva e ascensão de quem fez a ponte.

Qual acontece sai dos valores culturais, da coesão política e do que os recém-chegados querem —
tudo calculado, nada garantido.

## Colônia e distância

Distância cobra três coisas: custo de viagem, atraso de comunicação e **autonomia**. Uma colônia que
leva meses para receber ordem decide sozinha, forma cultura própria, diverge da metrópole e
eventualmente se separa. Independência colonial não precisa de sistema: é divergência cultural mais
atraso, ambos já modelados.

## Ver também
- [simulation-lod.md](simulation-lod.md) — resoluções, materialização e conservação
- [society.md](society.md) — cultura, tecnologia e períodos como conteúdo
- [world-map.md](world-map.md) — o planeta principal e suas regiões
- [powers.md](powers.md) — tecnologia alienígena como fonte de potência
- [divinity-and-belief.md](divinity-and-belief.md) — culto de carga e presságio
- [economy.md](economy.md) — recursos orbitais, custo de rota, colônia
