# ADR-0084: A travessia leva tempo: etapas em dado, um evento por travessia e estado salvo no mundo

- **Status**: aceito
- **Data**: 2026-12-24
- **Decisores**: agente da #1166; aceito pela sessão de orquestração, que informa decidir por delegação do dono

## Contexto
A travessia (#690, ADR-0068) acontecia num instante: o poder pedia, o hospedeiro rolava e a pessoa sumia. A #1165 quer que viajar seja um
acontecimento: que se prepare, que se possa impedir, que se veja de fora e que deixe rastro. O jogador e os outros pela mesma regra.

## Decisão
- **Quatro etapas fixas, conteúdo em dado** (`Multiverse.Passages`): `Prepare`, `Open`, `Pass`, `Arrive`. A ordem é do motor porque cada uma tem um
  sentido no mundo; duração, custo, sinais e o que cada interrupção faz são do cenário. Quem ninguém conduz, com meio sem passagem declarada, atravessa na hora, como antes.
- **Para quem joga, atravessar nunca é na hora** (a #1167 encerrou o que era provisório no aceite): sem passagem declarada para o meio, vale a comum do
  motor (`PassageRules.Plain`). A ordem do admin continua na hora.
- **A travessia em curso é estado do mundo** (`MultiverseState.Ongoing`), com o instante em que a etapa acaba. Fechar e abrir não muda nada.
- **Um evento agendado por travessia**, no próximo instante dela: o passo de quem corre, o fim da etapa ou a próxima olhada. O instante que vale é o
  do evento, não o do passo do relógio; no passo de uma hora a ordem do que acontece é a mesma do passo fino. Nada roda por tick.
- **Quatro causas interrompem** (ferimento, alguém que segura, falta de energia ou do meio, desistência). Causa sem consequência declarada não
  interrompe a etapa. A falta de energia é obrigatória onde algo pode faltar.
- **A história é rolada uma vez, no fim de `Open`**, com o `CrossingRoll` de sempre. O pedido que chega ao hospedeiro leva o resultado, e ele não rola de novo.
- **Quem já passou não espera a virada do dia**: o relógio avisa o hospedeiro no mesmo passo. O pedido sem etapas segue atendido na virada.
- **Quem vê é o mesmo de um poder à vista** (`PowerWitness`); a reação sai do temperamento, do medo e do laço, com peso do cenário.
- **Quem sai do mundo com o jogador leva a etapa parada**: ela continua quando ele volta, do ponto em que estava.

## Alternativas consideradas
- Lista livre de etapas, com nomes do cenário: a tela e a reação de quem vê precisariam de regra para dizer quando a passagem está aberta.
- Contador por tick em quem atravessa: custo em todo NPC-tick e resultado diferente conforme o passo do relógio.
- Guardar as etapas no hospedeiro, fora do mundo: não entraria no save nem no hash, e um universo parado não as viveria.
- Rolar ao pedir e só encenar depois: interromper não mudaria nada, e a tela mostraria um risco que já não existe.

## Consequências
- **Positivas**: meio novo é dado; o mundo sem o bloco guarda o mesmo hash e não paga nada; jogador e NPC passam pelo mesmo código.
- **Negativas / trade-offs**: `POST /multiverse/jump` e `/enter` podem responder `preparing`, e quem chama precisa olhar `GET /multiverse/crossing`.
  Quem ninguém conduz parte na hora, mas chega na virada do dia do destino, como toda travessia assim.
- **Follow-ups**: a máquina e a fenda como meios (#1168), a marca de cada pessoa (#1172).
