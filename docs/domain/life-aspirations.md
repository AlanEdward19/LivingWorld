# O que cada um quer da vida (#148)

A pessoa decidia o dia pelo corpo, pela rotina e pela companhia; ninguém queria nada para daqui a dez anos. Agora cada adulto pode ter **uma aspiração**, nascida
do que ele é e viveu, que organiza parte do dia e pesa nas grandes decisões. Não confundir com a aspiração do humor
([moods-and-aspirations.md](moods-and-aspirations.md)), que é do modo sandbox e só rende desejos e pontos.

## O dado (`Aspirations`, em `scenarios/catalog/default-aspirations.json`)
Bloco ausente ou sem tipos: ninguém aspira a nada e o mundo é byte a byte o de antes. Campo inválido é recusado pelo nome.
- Do bloco: `ReviewDays` (de quanto em quanto tempo pesa a vida), `FamilyWeight` (0 a 1), `MinPull` (abaixo disto vive o dia), `ChoiceNoise`, `ChangeMargin`,
  `RestMonths`, `PersonalityShift`, e o que o desfecho deixa na memória (`Achieved`, `Abandoned`).
- De cada tipo: `Goal`, `Target`, `GiveUpYears`, idades, `ExtraHours`, `Push`, `MarryLater` (a chance de deixar passar o ano em que procuraria par,
  enquanto quer isto: o aprendiz de 1563 não podia casar), e os pesos: `Base`, `Traits` (temperamento), `Home` (um adulto da casa já vive
  isto: a criação), `Envy` (um conhecido já chegou lá) e `Lived` (o que ela viveu, pela força da lembrança).

| `Goal` | Chegou lá quando | O que muda enquanto quer |
|---|---|---|
| `Mastery` | a habilidade do ofício passa de `Target` | horas a mais no posto: pratica, produz e ganha na proporção das que ficou |
| `Workshop` | é dona de uma oficina | chance do mês de abrir negócio × (1 + `Push`) |
| `Family` | casada, com `Target` filhos em casa | exigência no cortejo ÷ (1 + `Push`) |
| `Savings` | tem `Target` salários de um mês | horas a mais no posto |
| `Move` | vive noutra cidade, ou partiu para fora do mundo simulado | chance de emigrar × (1 + `Push`), também com emprego |
| `Invention` | uma coisa inventada por ela funciona | chance de tentar inventar × (1 + `Push`) |

Cada meta usa a regra que já existe (o aprendizado do ofício, o negócio, o cortejo, a emigração, a invenção); nenhuma foi copiada.

## O ciclo (`Simulation/Cognition/Aspirations`)
1. **Nasce** num despertar que a pessoa já teria, na revisão de cada `ReviewDays`: fica o tipo de maior puxão acima de `MinPull`. A primeira revisão cai
   espalhada, para a vila não se decidir toda no mesmo dia.
2. **Organiza o dia**: `ExtraHours` estende o turno em `PersonalRhythm`. É rotina, então fome, sede, sono e doença interrompem como interrompem o turno. Quem
   quer algo impossível e está com a despensa vazia come. A hora a mais só rende e só é paga quando foi feita (`AspirationState.Stay`): quem largou o posto por
   fome recebe o turno. Quem um jogador conduz não fica por conta da vontade dela.
3. **Termina** em `achieved`, `abandoned` (passou de `GiveUpYears`, perdeu o ofício, ficou velha) ou `changed` (outra coisa puxa mais por `ChangeMargin`).
4. **Deixa marca**: lembrança com orgulho ou frustração (AD-138), a ambição sobe ou desce `PersonalityShift` pontos (marca da vida,
   [personality.md](personality.md): os filhos não a herdam), e `RestMonths` sem querer nada.

## Histórico e biografia
`AspirationFormed` (`npcId|tipo|meta|causa|de quem`) e `AspirationEnded` (`npcId|tipo|desfecho|motivo|dias`), este com causa naquele. O desfecho tem significância
para entrar na biografia; o começo fica no histórico da pessoa.

## Custo
Fora da revisão, uma comparação de número por despertar. Nenhum despertar novo. A escolha olha a casa e os conhecidos uma vez por `ReviewDays`.

## A vila com aspirações (medido)
Em 60 vilas nunca usadas (seeds 461–520), dez anos: as vidas ficam mais diferentes em 57. Em 20 pares de cem anos, com as necessidades e a rotina do ano juntas, ninguém some nem
passa fome; o ano médio tem 10% menos gente, porque quem quer o ofício ou a oficina antes casa depois: 9% menos casamentos e 11% menos nascimentos. Partir não aumenta no século.
Na vila pequena (40 pessoas, 60 seeds, dez anos) nascem dois a menos e 0,7 parte: a média vai de 44,9 a 42,5 vivos, e 4 vilas terminam abaixo de 36 (nenhuma sem as aspirações).

Juntar 200 salários é difícil, e não impossível: em 15 anos, chegam lá 31% dos que tentam na vila pequena (34 de 109) e 21% na cidade medieval (106 de 495).

## O peso da família e o corpo conduzido
`FamilyWeight` é 0,5 (0 é cada um por si, 1 é a casa mandar): decidido pela orquestração, por delegação do dono, reversível. Enquanto alguém conduz o corpo, a vontade
não casa, não parte nem abre negócio; ao largar, volta a valer. Vê-la e trocá-la na tela é da #1272. A aspiração coletiva é das issues #116 e #117.

## Testes
`Aspirations148Tests` (desligado e vazio, gravação, recusas, corpo antes da meta, turno mais longo, fim com lembrança e biografia, nada fora do despertar) e
`AspirationPairsTests` (20 seeds: o mestre sabe mais, a oficina abre mais, vidas mais diferentes, parte não chega lá, faixa em `tests/baselines/aspirations.json`).
