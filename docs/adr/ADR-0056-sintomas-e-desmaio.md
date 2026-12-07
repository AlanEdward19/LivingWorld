# ADR-0056: sintomas do corpo como estado em dado, e desmaio de verdade

- **Status**: Proposto (2026-12-07, issue #320, épico #246)
- **Data**: 2026-12-07
- **Decisores**: dono do projeto (regra: "uma pessoa realista tomaria essa decisão?"); implementação por agente

## Contexto
O corpo do sandbox só tinha barras de necessidade. Ninguém passava mal: a sede a zero matava sem antes
tontear, a febre do motor (`disease.md`, diária e de vila) não chegava ao dia a dia da casa, e não havia
como a doença (#321), a comida estragada (#322) ou a gravidez (#323) mudarem o corpo por algumas horas.
Faltava também um desmaio que fosse estado próprio (não "dormir") e que a casa visse.

## Decisão
1. **Sintoma é estado com intensidade e curva, declarado em dado** (`Symptoms` no catálogo da casa:
   `defs`, `causes`, `faint`, `texts`). Duas fontes: a causa do corpo de agora (derivada da necessidade
   preguiçosa, sem estado nem custo por tick) e o episódio (subida, pico, queda) guardado em `Npc.Symptoms`.
2. **Efeito muda decisão, não só barra**: recusar o uso que sobe uma necessidade, deitar, faltar ao turno
   avisando, andar mais devagar, render menos. Tudo passa pelo mesmo caminho do jogador e do NPC
   (`ObjectUsage.Begin`, a escolha da hora, `CareerWork`, `PaceMs`).
3. **Desmaio é tarefa do corpo** (`BodyTask` `faint`, como o uso e a conversa), com fim por evento agendado;
   quem acode recebe `aid`. O risco sai dos sintomas por pesos do dado e é sorteado **uma vez por hora,
   só para quem passou da linha**, pelo `OneShot` do mundo; o instante da queda é evento que recheca.
4. **Ganchos**: `BodySymptoms.Start(causa)` é a porta única para episódios; #321–#323 declaram causas, não código novo.
5. Sem o bloco no catálogo, nada roda: o mundo de hora cheia e o sandbox antigo seguem byte a byte.

## Alternativas consideradas
- Sintoma como necessidade nova (barra que decai) — mistura causa e efeito; a náusea não "decai", ela vem de algo.
- Sorteio de desmaio por tick — custo por NPC-tick e não determinístico em Δ variável.
- Desmaio como `Sleep` — o cliente e as regras de sono (barulho, cama, despertar) tratariam como sono.
- Reusar `SickBehavior` (AD-137) — é diário, de vila, sem curva em minutos nem efeito por sintoma.

## Consequências
- **Positivas**: o corpo sente e a casa reage; base em dado para doença, comida estragada e gravidez;
  custo zero para quem está abaixo das linhas (14 dias comuns: nenhum sintoma, nenhum sorteio).
- **Negativas / trade-offs**: as linhas (sede < 12, fome < 8, sono < 6) e o `perHour` são calibração
  inicial; a causa do corpo de agora é instantânea (beber água tira a tontura na hora).
- **Follow-ups**: médico (não existe no sandbox), calor e esforço como causas, vomitar no vaso,
  sintomas na ficha (`NpcInspection`), pose de queda e de socorro no cliente Godot.
