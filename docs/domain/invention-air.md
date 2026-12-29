# Ir pelo ar (#178)

> Ligado pelo bloco `Invention.Air` do cenário. Sem o bloco, o mundo e o hash são os de antes.
> Regras em `AirRules`; sonda em `PhysicsEvaluator.Air.cs`; motor em `Invention/AirInvention.cs` e `AirCrossing.cs`.

## O que muda
Quem perde tempo na água e resolve inventar às vezes pensa em ir por cima, mais quanto mais já falhou na água. Sem água no caminho,
ninguém tenta. Nada proíbe voar e nada diz como: a busca compõe partes, a sonda faz a conta e a prova decide. Ninguém começa o que acha que
não termina em um ano de horas livres (`MaxBuildDays`), seja ideia nova, cópia ou peça que já sabe fazer: o balão de 8 m de linho levaria de 5 a 35 anos de uma pessoa só.

## A sonda (`PhysicsEvaluator.Fly`)
- **Lâmina no vento**: parte chata no plano do chão; ergue ½ · ρ · v² · C · A. O pano só puxa: sem varas que atravessem os dois
  sentidos do vão, dobra. As varas aguentam o peso espalhado (M = P · L / 8) com a segurança e a junção de sempre, e têm de aguentar a
  **rajada** (1,5 vez o vento médio, 2,25 vezes a força), não só o vento. Peso mais para um lado do que as lâminas: **vira**.
  Quem nunca viu nada voar nem perdeu uma peça não conta com nenhuma das duas; aprende na primeira falha.
- **Ar quente**: o oco que segura o ar ergue ρ · V · ΔT / (T + ΔT), menos a peça e a lenha. A lenha repõe o calor perdido pela área.
  A caixa oca é aberta de um lado e vai de boca para baixo.
- **Força própria**: peso W em que W · v ÷ (L/D) cabe na potência de uma pessoa (75 W), ou seja, W³ = P² · (L/D)² · ρ · C · A / 2.
  Com lâminas que uma pessoa ergueria, dá uma fração do peso dela: por isso ninguém voa batendo asa.
- **Falhas**: pesa mais do que o ar leva; quebra na rajada; vira; ergue, mas não o bastante para o que se quer.

## O que se faz com o que voa
- **Linha**: a peça presa leva uma linha para a outra margem, e o vau guiado por ela custa metade. Precedente: em 1848 uma pipa levou a
  primeira linha da ponte de Niágara. Quanto mais larga a água, mais pesa a linha; num vau curto não compensa.
- **A bordo**: a peça que ergue a pessoa a leva na velocidade do vento, só se ele sopra para lá (até 45°) e não passa de 8 m/s.
- Vale o vento da **saída** (`WeatherNow`), guardado com a viagem (`AirTrip`) até a chegada: se o dia vira no caminho, quem foi a pé segue a
  pé e quem voou voou, com as mesmas horas. A escolha é pelo menor tempo, entre a pé, embarcação e ar. Quem se muda de cidade vai a pé.
- As peças são lidas por casa: quem não tem nenhuma não paga nada pela regra, por mais peças que haja no mundo.

## Na ficha do objeto
Com a leitura da peça ligada (bloco `Haul`), quem usa ou possui vê o peso, quanto ela ergue com o vento de hoje e quanto falta para levá-lo;
os outros só sabem se hoje ela sobe e se leva uma pessoa. A linha não leva ninguém, por mais que a peça puxe.

## Queda
Cada subida de gente arrisca um acidente (5‰ com peça perfeita, mais com peça ruim), e a prova que quebra derruba quem está nela. A
lâmina aberta freia. A altura que sobra fere e pode matar: metade morre a 14,8 m. Evento `FlightFell`; a morte é acidente, "queda no ar".
A queda da travessia sai na hora seguinte e não vale para quem, nesse meio-tempo, saiu do mundo ou foi preso.

## Materiais só do ar
Entram na lista por `Air.Materials`, com id próprio, e não aparecem nas outras buscas.

| Dado | Valor | Fonte |
|---|---|---|
| Linho 250 g/m², 24.000 min/kg | 575 h de fiar e 75 h de tecer para 6,5 m² = 100 h por m² (o peso por m² é escolha nossa) | acoup.blog, reconstrução da roupa antiga |
| Papel de trapo 100 g/m², 1500 min/kg | sem fonte achada para o trabalho | **precisa de conferência** |
| Ar 1,225 kg/m³ a 15 °C | atmosfera padrão | ISO 2533 |
| Sustentação 0,8; arrasto da placa 1,28 | placa plana inclinada | NASA Glenn, *Kite Lift* e *Flat plate drag* |
| Altura que mata metade: 14,8 m (48 pés) | estudo de quedas, 2017 | https://journals.sagepub.com/doi/abs/10.1177/1460408616689807 |
| Ar de dentro 80 K mais quente | ordem de grandeza dos balões de fogo | escolha nossa |
| Perda 7 W/m²K, lenha 15 MJ/kg, metade aproveitada | ordem de grandeza | escolha nossa |
| Rajada 1,5 vez o vento médio; torta acima de 10% da meia largura | escolha nossa | **precisa de conferência** |
| Vento seguro 8 m/s, acidente 5‰, linha 2 g/m | escolha nossa | dado do cenário |

## O que fica de fora
Ver de cima, levar recado e vender a peça de ar (#817). Motor a combustão. O arrasto do vento na linha não entra na conta.
Na vila de 1,5 m por célula vadear leva segundos: ninguém se frustra com a água e nada disso nasce (AD-286); as medidas são no mapa de região.

## Como medir
`LW_REGION=1 LW_PROVISION=+air` no `demography-report` (mapa de região; linha `invencao ar`); `LW_MEASURE_AIR=1` no `compare-simulation-cost.sh`;
`bash scripts/test.sh --scenarios --filter AirEmergence`.
Relacionados: [invenção](invention.md) · [por terra](invention-land.md) · [carga](invention-cargo.md).
