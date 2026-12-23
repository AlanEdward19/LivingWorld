# ADR-0071: Atmosfera e oceano do planeta (sol → vento → chuva e corrente → clima do lugar e tempestade)

- **Status**: proposto
- **Data**: 2026-12-23
- **Decisores**: dono (épico #687, issues #311 e #312), agente

## Contexto
A astronomia (#309) e a tectônica (#310) já dão sol, estação, lua, terra, mar e relevo. O clima da cidade ainda era uma tabela
escrita (Oxford) que servia a qualquer lugar do globo, e o cliente (#689) precisa do planeta inteiro para desenhar. A #311 pede
circulação, chuva e tempestade com causa física; a #312, corrente, ressurgência, nível do mar e maré.

## Decisão
1. **Dado**: `AtmosphereRules` e `OceanRules` (`Climate.Weather.Planet.Atmosphere` e `.Ocean`), opcionais, padrões da Terra com
   fonte, limites físicos na borda (o erro cita o campo). Atmosfera pede tectônica; oceano pede atmosfera.
2. **Climatologia por equações de equilíbrio, não por previsão do tempo** (`PlanetClimate`, `LivingWorld.Domain`, puro): balanço de
   energia 2-D com estação; largura da célula de Hadley por Held e Hou; pressão dos cinturões + baixa térmica → vento com giro e
   atrito; água da coluna levada pelo vento → chuva pela saturação, pela convecção e pela encosta; corrente de Stommel e
   ressurgência de Ekman. 12 meses por célula de 2°, calculados uma vez por carga de mundo.
3. **Tempo do dia como função pura da hora** (`PlanetWeather`): a tempestade nasce de um fluxo semeado pelo dia, onde a física deixa, e
   o caminho inteiro sai dali. Perguntar pela hora X dá sempre a mesma resposta e não muda o mundo; nada vai ao snapshot.
4. **A cidade lê o lugar dela** (`CityClimatology`): ao carregar, a climatologia do lugar entra nas mesmas listas que o gerador diário
   (AD-180) já lia; a lista escrita no cenário ganha. O gerador continua o mesmo e recebe do planeta o ciclone e o furacão do dia.
5. **Mundo de antes intacto**: sem os blocos, o caminho, o snapshot e o hash são os de antes.

## Alternativas consideradas
- Modelo de circulação geral (equações primitivas passo a passo) — horas de conta por mundo e instável em planeta declarado à mão.
- Tabela de clima por latitude — não dá sombra de chuva, monção, costa leste × oeste nem muda com o giro ou o ar do planeta.
- Tempestade como estado do mundo, avançada no tick — custaria no tick e no snapshot, e a rota não poderia mostrar outra hora.
- Bioma só no cliente — o motor é a fonte da verdade e a #308 e a #216 vão precisar do mesmo bioma.

## Consequências
- **Positivas**: deserto, floresta, monção, sombra de chuva, giro oceânico e furacão aparecem onde a física manda e mudam com o
  planeta; o cliente recebe a superfície e o tempo por duas rotas; zero custo no tick de quem não declara os blocos.
- **Negativas / trade-offs**: a chuva de um lugar erra por um fator de ~2,4 em média nas 40 cidades conferidas (tabela no doc); não há El
  Niño nem ano a ano no oceano; ilha e baía menores que 2° não existem para o clima.
- **Follow-ups**: rio e foz (#215), pesca por espécie (#216), desastres (#317). Detalhe:
  [atmosfera](../domain/planet-atmosphere.md), [tempestades](../domain/planet-storms.md), [oceano](../domain/planet-ocean.md).
