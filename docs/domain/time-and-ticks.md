# Tempo e Ticks

Modelo de tempo do Living World: como o mundo mede sua própria passagem e em que
frequência cada sistema tem o direito de rodar.

## Relógio próprio

O mundo tem um `WorldDate` — ano, mês, dia e hora **do cenário**. O relógio da máquina
nunca é fonte da verdade: ele só decide *quando* o próximo tick acontece em tempo real,
nunca *que horas são* no mundo.

O tempo é guardado em **milissegundos inteiros** e cada tick avança Δ ms (ADR-0050): Δ = 1 hora sem jogador; os
sistemas rodam ao cruzar a fronteira do calendário. Regras, save, contrato v2 e o que ainda é hora:
[time-in-milliseconds.md](time-in-milliseconds.md).

O calendário é dado do cenário (quantos meses no ano, dias no mês, horas no dia). Um
cenário pode ter 12 meses de 30 dias; outro, 8 meses de 40. Nada no motor assume o
calendário gregoriano. Com planeta declarado (#309), o calendário sai da astronomia: horas = dia solar, meses = lunações
no ano ([planet-astronomy.md](planet-astronomy.md)).

O motor conta mês, dia e ano a partir de 0 (`WorldDate.Year` = anos já passados) e a API manda esse `year`. A tela conta
como calendário, a partir de 1 ("Ano 1" é o primeiro ano), por uma regra só: `calendar_text.gd` no cliente e `CalendarText` nos
textos que o servidor monta (AD-396). Idade é duração e não passa por ela.

## Escala de ticks

Cada escala é uma frequência de execução, que roda no tick que chega à fronteira; um tick maior acontece "por cima" dos menores.

| Escala | Passo | O que roda aqui |
|---|---|---|
| Hourly | 1 hora | Deslocamento, trabalho, sono, alimentação, eventos imediatos |
| Daily | 1 dia (hora 0) | Necessidades, consumo, relações, saúde |
| Midshift | 1 dia (hora `HoursPerDay*10/24`, meio do turno) | Produção, colheita, prática/ensino de habilidade, endurecimento por trabalho, obra — sistemas que dependem de **quem está trabalhando agora**; à meia-noite ninguém está no posto |
| Monthly | 1 mês | Salários, preços, migração, empregos, concepção e risco de morte (AD-130), comércio, criminalidade |
| Yearly | 1 ano | Educação, evolução de atributos, política, tecnologia |
| Historic | décadas/séculos | Só agregado: dinastias, ascensão e queda, deslocamentos de povos |

**Nem todo sistema roda em todo tick.** Cada sistema se registra na frequência mais barata
que ainda produz o comportamento desejado. Preço de pão não precisa recalcular de hora em
hora; fome precisa. Monthly custa ~1/720 de Hourly — é a principal alavanca do motor.

## A hora em que o mundo começa (#290)

O tick anda o relógio e só então roda os sistemas, então a hora de começo (07:00) nunca era olhada: a primeira passada era a das 08:00 e todo cheque de hora exata
(`CareerSystem`: despertador em `sai − AlarmLeadHours`, aviso em `sai − NoticeLeadHours`, falta em `começo + GraceHours`, conta em `BillHour`, busca de vaga às 10) perdia a hora de começo.
`WorldState.OpeningPassMs` (posto por `ScenarioLoaderV2` e `ScenarioRunner.Create`, nulo e omitido do snapshot depois do 1º tick) faz o 1º tick rodar antes, sem andar o relógio,
os sistemas `Hourly` e, se for a hora, `Midshift`. Diário, mensal e anual ficam de fora de propósito, mas não porque só fechem período: a maioria fecha (preço, emprego, fisiologia, crime, ajuda mútua) e rodar isso e o anual (idade, educação) com zero tempo decorrido mudaria todo mundo de cenário.
`WeatherSystem` e `NaturalWaterSystem` *abrem* o dia, e o dia 0 de um mundo continua sem eles até o 1º cruzamento da meia-noite (o tempo "nasce no próximo dia", como antes da #290; não é regressão). Separar os diários que abrem dos que fecham é trabalho à parte.
A janela de sair para o turno (`hod >= sai && hod <= começo`, d41c66f3) continua valendo para quem entra depois.
**A população sorteada decide na abertura** (#632, AD-412): o semeador agenda o 1º despertar para a hora seguinte; no mundo do menu (que deve a passada antes de semear) a gente sorteada acorda no instante da abertura. Antes a Vila que abre às 09:00 de inverno ficava até 10:00 sem ação nem emprego e às 10:00 saía inteira para o mesmo posto. A vila de código (deve a passada depois de semear, à meia-noite) e as famílias autoradas seguem como antes.

## Agendamento de eventos

Coisa rara e datável **não vira varredura por tick**. Em vez de perguntar a cada dia "esta
mulher deu à luz?" para toda a população, o evento é agendado quando a causa acontece.

```
gravidez inicia  -> agenda NascimentoEvent(alvo = WorldDate + ~9 meses)
tick(WorldDate)  -> processa fila[WorldDate]
```

Isso troca **O(população) por O(eventos)**. Vale para parto, colheita, a morte já sorteada no mês,
chegada de caravana, fim de contrato. A fila é indexada por tick alvo; ticks vazios custam
zero.

## Controle da simulação

| Controle | Efeito |
|---|---|
| Pausa | Nenhum tick avança; o mundo congela num `WorldDate` exato. Dura até quem pausou continuar; se o cliente dele some, solta depois de 1 h real sem sinal. A do console de admin solta no teto pedido (`maxMs`, em tempo real). A velocidade do laço não conta (#1033) |
| Velocidade | Multiplicador de ticks por segundo real |
| Avanço rápido | Roda N ticks o mais rápido possível, sem esperar tempo real |
| Snapshot | Estado completo num `WorldDate`, para salvar, ramificar ou depurar |

## Determinismo

Duas garantias, ambas obrigatórias:

1. **Ordem dos sistemas** dentro de um tick é fixa e declarada. Não depende de ordem de
   registro, de hash de dicionário nem de paralelismo oportunista.
2. **Ordem dos eventos** no mesmo tick desempata por ID. Dois nascimentos no mesmo tick
   sempre são processados na mesma sequência.

Sem isso, snapshot, replay e reprodução de bug deixam de funcionar.

## Ver também
- [simulation-lod.md](simulation-lod.md) — quanto detalhe simular por região
- [economy.md](economy.md) — quais sistemas econômicos rodam em cada escala
- [history.md](history.md) — como eventos processados viram linha do tempo
- [behavior.md](behavior.md) — decisão de NPC dentro do tick Hourly/Daily
- [time-in-milliseconds.md](time-in-milliseconds.md) — milissegundos, Δ variável, contrato v2 (ADR-0050)
