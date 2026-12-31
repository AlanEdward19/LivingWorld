# Posse: disputa de vontade, estranhamento e reação [Estado: AD-197e/197f/197g/197d entregues; saber da pessoa #209 entregue; ritual #208]

Decisões do dono (2026-11-23): pelo admin a pessoa vira personagem do jogador e não recusa (posse plena); sem admin ela recusa o
que vai contra os vínculos **e os valores** dela, "tem que ser mais forte que o controle", cansa, pode ser persuadida, pode
expulsar ou impedir a posse; quem convive estranha a conduta, descobre e reage ("nada hardcoded"). Mesma base para a
possessão dentro do jogo, inclusive de um personagem de jogador. ADR-0049.

## Estado no motor
- `Npc.ControlMode` (comum/plena), `Npc.Captive` (`CaptiveMind`, plena), `Npc.Will` (`WillContest`, comum: resistência no tick,
  sob controle ou solta, checagens seguidas, última persuasão). `WorldState.Possession` (`PossessionLedger`: estranhamento por
  observador e corpo, boato, conclusão, vigília). Nulos sem jogador: o mundo sem jogador tem o hash de antes.
- Regras em `PlayerRules.Possession` (`PossessionRules`), dado de cenário; chaves `LW_AD197F=off|nowill|nostrange|noreact`.

## Disputa de vontade (posse comum) — `PossessionContest`
- **Vontade** (0..100) = (0,45 estabilidade emocional + 0,35 conscienciosidade + 0,20 (100 − impulsividade)) × mente (medo ou
  luto tiram até 40%) × corpo (saúde: 50% a 100%).
- **Controle do jogador** = 40 + 30 × min(1, horas de posse / 168): perícia naquele corpo. **Por poder** (AD-197g):
  (1 − risco do descritor) × (40 + 30 × min(1, custo + horas/168)), com risco e custo que `PowerOpportunity` já deriva
  (`Guaranteed` 0,1; `ResolutionCheck` 0,5 + 0,1 por modo de falha; 1 por declaração de custo). O sorteio por vigor de antes
  (REALISM-33/34) só vale com `LW_AD197F=nowill|off`. Personagem de jogador possuído por poder resiste pela mesma regra e não
  obedece ao jogador enquanto a outra vontade conduz o corpo.
- **Resistência** começa na vontade (menos o cansaço de uma posse anterior), cai 0,5/h × controle/40 sob controle, sobe 1/h
  solta; persuasão (`persuade`, 1 por hora) tira 8 × (0,5 + amabilidade/200); apoio de quem conclui a possessão devolve 15.
- **Ordem de ferir** pesa max(cuidado com o alvo, 0,8 × altruísmo): quem ajuda a todos recusa ferir qualquer um. Com peso ≥ 60
  (o limiar do dono, `RefuseHarmCare`) recusa se resistência × peso / 100 > 0,5 × controle. A recusa volta com o motivo (409),
  não muda o mundo e fica no registro; o replay confere que recusa de novo.
- **Impedir**: resistência ≥ 2,2 × 40 recusa a entrada. **Expulsar**: resistência ≥ 1,6 × controle em 3 checagens seguidas (a
  cada 6 h, evento agendado no `PossessionSystem`) devolve o corpo à pessoa, que vive a posse na psique (`PossessionExpelled`).
- **Plena** (admin): nunca recusa; a pessoa presa sofre o que vai contra ela (`CaptiveMind`) e lembra ao ser solta.

## Estranhamento, descoberta e reação — `PossessionWitness`
- **Desvio**: ação pedida igual à rotina da pessoa naquela hora (ofício, idade) não desvia — imitar bem não levanta suspeita;
  diferente desvia 15; golpe desvia max(30, peso contra os valores dela).
- **Quem repara**: quem mora com ela (peso 1) e quem tem vínculo próximo e está na mesma célula (peso do vínculo); quem vigia
  repara sempre.
- **Boato**: a 40, o observador comenta (`PossessionSuspected`) e quem mora com ele ouve pela metade.
- **Conclusão** (crença, não verdade): a 100 / crença de quem estranha (1 onde o extraordinário existe, 0,5 onde não, vezes o fator dos
  valores dele no alvo `belief.possession` da cultura; crença 0 nunca conclui). Lembrança "não é mais ele" (`PossessionConcluded`).
- **Reação** (`PossessionConfronted`): quem se importa (cuidado ≥ 50) apoia — a resistência da pessoa sobe e ela pode expulsar;
  quem não se importa e tem propensão à violência ≥ 1,5 ataca o corpo (`Violence.Fight`: ferimento, justiça, mágoa); o resto
  vigia. Violência contra família só como registro abstrato.

## A mente presa fala (#207) — `MindState`, `MindSpeech`, `MindHub`
- **Quem lê**: só quem possui: o jogador na posse plena ou o que conduz o corpo que possui por poder (o possuído pode ser personagem
  de outro jogador). Só pelo canal `/players/ws` (`mind`, `mindSay`, e o que ela diz empurrado como `push: "mind"`); outra sessão: 403.
- **O que ela diz**: fatos do estado (sofrimento, a última objeção, necessidades, sentimentos, resistência, tempo presa, a casa), com
  frases do motor. A cada ordem cumprida, um pensamento: contra os valores (a objeção que a posse contou), o que precisava, o que
  faria por si, ou nada disso. Andar não é ordem: é contínuo.
- **LLM**: opcional, reescreve. Vocabulário fechado: palavra que não está num fato, no assunto de um fato nem no vocabulário simples
  recusa a fala inteira e vale a frase do motor; negar um fato também. Com a janela fechada os pensamentos não chamam a LLM.
- **Dado**: `Players.Possession.Mind` (limiares, frases, palavras; validado na borda). A conversa vive em memória, fora do mundo e do
  save, e some ao soltar ou trocar de corpo: o hash é o mesmo com e sem conversa.
- **Com o saber da pessoa (#209)**, ela diz que tem família, mas só diz o nome que quem a possui já aprendeu.

## Saber da pessoa (#209) — `PossessorLore`, dado `Players.Possession.Knowledge`
- **Sem o bloco**, nada muda (hash e ofertas iguais). Com ele, quem possui (jogador ou outra vontade) não sabe os **nomes** de
  quem o corpo conhece, a **casa** nem o **ofício**; o personagem do próprio jogador sabe tudo. O que falta não se lê: a oferta
  diz "alguém que Marina conhece" (`unnamed`), as metas e o guia não mandam para casa, "trabalhar" some.
- **A lacuna é uma escolha errada declarada**: o nome na conversa (`name:<id>`, com `NameChoices` nomes de verdade), a porta
  ("entrar como quem mora aqui" ou tocar a campainha da própria casa), o serviço no trabalho (`make`, um produto entre as
  receitas do mundo). Pesa `NameDeviation`, `HomeDeviation`, `CraftDeviation` no mesmo estranhamento; quem foi chamado pelo
  nome errado sempre repara. A certa não pesa: quem imita bem não levanta suspeita.
- **Aprende-se** errando (a pessoa corrige), estando em casa e persuadindo (a pessoa que cede lembra casa, ofício ou um nome).
  O que cada jogador sabe de cada corpo fica em `PossessionLedger.Lore`; só comando aceito ensina (replay igual).

## Tratamento (#208) — `PossessionTreatment`
Bloco opcional `Players.Possession.Rite` (`PossessionRite`), que só age onde há `CultureValues`:
`{"Players": {"Possession": {"Rite": {"Profession": 3, "Skill": 9, "Material": 4, "MaterialUnits": 2, "Fee": 10}}}}`
- **Ofício**: `Profession` e a habilidade `Skill` entram nas regras de habilidade do mundo (`WorldState.TradesOf`): escolhido na
  juventude, aprendido em casa e com mestre, praticado na oficina e a cada ritual, esquecido sem uso.
- **Procura**: o adulto que concluiu, se importa e crê ao menos `SeekBelief` vai a quem mais saiba na cidade (habilidade ≥
  `MinSkill`, que também creia e esteja livre): `RiteSought`. Sem ninguém que saiba, volta a procurar a cada `EveryHours`.
- **Ritual**: os dois andam até o corpo e ficam com ele `Hours` (nesse tempo não trabalham); gasta a paga e o material. A chance é
  `SuccessBase` + `SuccessPerSkill` × habilidade. Certo: resistência +30 e controle −40% por 48 h, na medida da habilidade; quem
  expulsa segue sendo a pessoa. Errado: −12 de saúde (nunca mata) e −10 de resistência. `RiteHeld` diz como acabou.
- **Quem possui** pode levar o corpo embora antes do fim (`escapou`). A posse plena não tem disputa: o ritual não a alcança.
- **Preso ou sequestrado** (`PossessionTreatment.Held`): quem trata, quem chama e o corpo não saem dali nem recebem ritual; o caso espera
  a soltura, e a prisão no meio o encerra (`interrompido`). Quem trata e cai
  (desmaio, arremesso) também o interrompe; caído a caminho, ninguém chega, e quem chamou tenta de novo na hora seguinte.
- **Jogador** (`PlayerRite`, oferta `rite`): o corpo que concluiu só chama quem trate se ele pedir (`seek`, com a paga e o material dele);
  o corpo tido por possuído recusa (`refuse`, `recusou`), e recusar se estranha. A ficha traz `riteNote`: quem vem e por que falhou.
- **Sem cultura**: a crença é a do mundo (1 ou 0,5), a disputa segue e ninguém trata; um ritual salvo no meio solta todos no fim.
- Medido (20 seeds, 5 possuídos de vontade fraca cada, 7 dias): 57% expulsam com quem trate, 0% sem.

## Fora desta fatia (issues)
- ~~Outras ordens contra a vontade~~: feito na AD-197d (`OrderHarm`, `PossessionContest.OrderWeight`/`RefusesOrder`, `PlayerOrders`):
  o peso sai do que a ordem faz (quem fere e quanto, se tira a casa), sem lista por ação; vender a casa e abandonar o filho
  dependente recusam pela mesma disputa (ADR-0051).
