# Personalidade (#150)

Dez traços de 0 a 100 (`Personality`). Todos leem o traço **de agora**, direto na pessoa. O quanto ele já se afastou do de nascimento
fica num número só (`Npc.TraitDrift`, ausente do snapshot quando ninguém mudou), e é o de nascimento (`Npc.Nature`) que os filhos
herdam: o que a vida fez não passa para eles. Números em `PsycheRules.Personality` (`PersonalityRules`), dado do cenário;
`PersonalityRules.Disabled` devolve o mundo de antes, byte a byte.

## Nascer
- Em torno de 50, em sino, com desvio de 18 pontos (`BirthSpread`), no lugar do sorteio uniforme.
- A herança segue o modelo de sempre: média dos pais, mais segregação com metade da variância da população, mais sorteio próprio, no
  peso do cenário. A variância se mantém de geração em geração.
- Quem se parece se gosta mais, e a hora de acordar segue o temperamento. As duas contas foram calibradas com traços espalhados por igual;
  por isso comparam a diferença na régua da população (`GapScale`). Sem ela, em sino, todos se gostariam mais e acordariam juntos.
- O traço que o autor escreve fica exatamente como escrito: não recebe a mudança da idade.

## Amadurecer
A cada aniversário, dos 18 aos 75, a pessoa anda um ano na curva declarada (`Maturation`), em passo próprio (de nada a duas vezes
a média). Em média sobem disciplina, estabilidade e amabilidade, cai a impulsividade, a abertura sobe até os 30 e cede na velhice, e a
ambição sobe e depois cai. O fundador já nasce no mundo com a mudança da idade que tem; pessoa autorada fica como foi escrita.

## Mudar com a vida
| O que aconteceu | Direção |
|---|---|
| apanhar, ser violentado, ser sequestrado | menos estável, mais fechado, mais receoso |
| castigo; castigo injusto | menos leal e menos amável; mais receoso |
| fome longa | menos generoso, menos aberto, mais receoso |
| falência do negócio | menos ambicioso e estável, mais receoso |
| abrir negócio; invenção que funciona | mais ambicioso, disciplinado ou aberto |
| casar; ter filho | mais leal, disciplinado e generoso, menos impulsivo |
| crescer em casa violenta (lembrança viva ao virar adulto) | menos estável, amável e leal, mais impulsivo |

São 1 a 5 pontos por vez, no tamanho do acontecimento, e cada vez menos quanto mais a pessoa já mudou na mesma direção, até 30
pontos do nascimento. A marca do AD-138 na estabilidade (−2 e +1) continua.

## O que só cada traço faz
Muitos traços pesam na mesma escolha; cada um tem ao menos um desfecho seu (`TraitOutcomeTests`):

| Traço | Desfecho |
|---|---|
| Extroversão | mais gente conhecida |
| Amabilidade | os outros gostam mais dela |
| Disciplina | aprende mais o ofício com a mesma prática |
| Estabilidade | sofre menos e por menos tempo |
| Abertura | na folga, passeia ao ar livre em vez do lugar de sempre |
| Ambição | paga mais treino do ofício |
| Lealdade | o vínculo com quem não vê esfria mais devagar |
| Altruísmo | dá mais ajuda |
| Impulsividade | gasta mais no dia do pagamento |
| Aversão ao risco | guarda mais dias de comida |

### Quem não segura o dinheiro
A maioria não toca numa reserva de três salários. Acima de 60 de impulsividade essa reserva encolhe, e em 85 não sobra nenhuma: a pessoa gasta até o fim, no máximo cinco
salários por pagamento (`RecklessWagesPerPayday`, 0 desliga). O dinheiro vai para quem vende. Quem quebra segue o que o mundo já tem: comida fiada, dívida, calote, despejo de
quem paga aluguel e morada de favor. São cerca de um adulto em cem (`RecklessSpendersTests`). Sem número publicado: escolha do modelo.

## Fontes
**Direção conferida em resumos e resenhas achados por busca** (os artigos não foram lidos inteiros, nem os pontos por idade conferidos):
- Roberts, Walton e Viechtbauer 2006: disciplina e estabilidade sobem pela vida adulta; a abertura cede depois dos 50.
- Srivastava et al. 2003: disciplina e amabilidade sobem dos 21 aos 60. O desvio de 18 pontos ao nascer não aparece no resumo.
- Josef et al. 2016: o gosto pelo risco cai com a idade, com trajetória diferente em cada pessoa.
- Sparrow et al. 2021: os mais velhos são mais altruístas (g = 0,61 entre jovens e velhos).
- Bleidorn, Hopwood e Lucas 2018: acontecimentos podem mudar a personalidade, mas a evidência de como e quando ainda é preliminar.

**Não conferidas:** Specht et al. 2011; Barrick e Mount 1991; Judge e Kammeyer-Mueller 2012 (o que a ambição faz com o treino); Kimball 1990.
**Escolha do modelo:** ambição, lealdade e o tamanho de todas as marcas da vida.

## Ver também
[npc.md](npc.md) · [genetics-and-family.md](genetics-and-family.md) · [inner-life.md](inner-life.md) · [behavior.md](behavior.md)
