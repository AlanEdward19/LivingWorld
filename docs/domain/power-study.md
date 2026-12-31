# Poder que se estuda (`Extraordinary.Study`, #1371)

Um povo que tem um dom, e que aprende o que fazer com ele. O bloco é opcional: sem ele, o mundo é idêntico ao de antes.
Exemplo pronto: `scenarios/packs/varinha-e-vassoura/pack.json`, usado pelo período `ladeira-das-andorinhas`.
Tudo aqui é dado. O motor não conhece varinha, escola nem poção: conhece peça, lugar, aula e receita. Decisão: [ADR-0094](../adr/ADR-0094-poder-que-se-estuda.md).

## O bloco
| Campo | O que diz |
|---|---|
| `Folk` | O poder que marca quem é do povo; quem do cenário nasce com cada poder, pelo nome (`Born`); a parte da população que nasce nele quando o mundo não diz quem é; quanto um adulto já sabe por ano estudado |
| `Spells[]` | Qual poder se estuda, com que peça na mão, a palavra e o gesto, dificuldade, piso de erro, quanto se aprende a cada uso, idade mínima e o que acontece no erro |
| `Kits[]` | As peças do povo (ids de `Origins.Artifacts`): idade em que se ganha, loja, preço, desenho na mão, e se é de montar |
| `Classes[]` | Dias da semana, hora, duração, lugar, o que ensina, idades, tamanho da turma e quanto se aprende por hora |
| `Hidden[]` | Retângulos do mapa que quem não é do povo não acha |
| `Secrecy` | Multa por testemunha, em quantas quebras a pessoa fica suspensa, por quanto tempo, e quando e de que distância alguém apaga a lembrança |
| `Society` | Famílias, escolas, provas, conselho, círculo, dinheiro, lareiras: [power-society.md](power-society.md) |
| `Brews[]` | Receitas: eixo e substâncias da química do mundo, tempo de fogo, dificuldade e efeitos |

O leitor recusa campo desconhecido, poder, peça ou substância que não existe, turma sem matéria e, com segredo, poder que ninguém vê
(sem `Manifestations`); diz o caminho do campo. Lugar que o mundo não tem não é erro: a peça vem de encomenda e a turma se reúne no largo.

## Feitiços (tokens de efeito, em `Descriptors[].Effects`)
| Token | Efeito |
|---|---|
| `spell.light:<min>` | Luz que anda com a pessoa (o escuro não a segura em casa, e ela vê a corda esticada) e acende as lâmpadas do cômodo |
| `spell.move:<m>:<N·s>` | Empurra o alvo, ou traz a coisa caída mais perto da mira, se não for de outra casa |
| `spell.open:<m>` | Destranca e abre a porta da rua mais perto da mira |
| `spell.disarm:<m>:<s>` | Tira a peça da mão do alvo por um tempo |
| `spell.ward:<s>:<%>` | Segura parte de todo dano por um tempo |
| `spell.mend:<m>:<‰>` | Conserta a construção mais perto da mira |

**Erro.** A chance é a dificuldade menos o que a pessoa sabe (0 a 1000), nunca abaixo do piso. Errar gasta a energia, ensina a
metade e pode machucar quem lançou, sem matar. O sorteio vem do RNG do mundo. Quem está sem a peça, desarmado ou suspenso não lança.

## Quem usa
- **Jogador:** os poderes na barra, a vassoura pelo voo de sempre, e a roda «Sua vida» para ver o que sabe, a próxima aula, comprar,
  preparar e beber. Na roda de outra pessoa, apagar o que ela viu.
- **Moradores:** vão à aula na hora dela, a não ser que tenham fome, sede, sono ou doença. Só os menores de 18 praticam à toa.
  Numa briga, protegem-se, desarmam ou empurram pelas mesmas regras. Fazem e bebem poção quando precisam.

## Aula
À meia-noite o motor chama quem cabe, cidade por cidade: um professor adulto que saiba a matéria e a turma, até o tamanho dela. Cada hora só conta para
quem está no lugar, com o professor presente. Quem nunca viu o feitiço o ganha ali.

## Segredo
Quem não é do povo nem mora com ele e vê um feitiço passa a saber. O autor paga a multa ao cofre da cidade e, na repetição, fica
suspenso. A testemunha conta em casa às 20 h se ninguém apagar antes. Um adulto do povo que passe perto apaga a lembrança.
De dentro do bairro escondido ninguém de fora vê nada.

## Onde mora
`Simulation/Extraordinary/Study/` (regras), `Core/WorldState.PowerStudy.cs` (estado, no save), `Culture/PowerStudyLoader.cs` (leitura).
Fatos na história: `SpellBackfired`, `PowerLessonHeld`, `PowerSecretBroken`, `PowerSecretErased`, `PotionBrewed`, `PotionDrunk`.

## Limites
- O bairro escondido não sai do servidor na cena (mapa, cidade, interior) nem na ficha de `/entities` para o corpo que não pode saber dele: nem
  prédio, nem rua, nem gente, nem notícia. Quem só assiste, sem corpo, vê tudo; as leituras sem corpo (`/npcs/{id}`, livro de vendas) também.
- Quem é de fora e trabalha no bairro escondido entra nele. Não ponha ali o único mercado do mundo: os outros não o acham.
- Duelo é briga comum com feitiços: sem reverência, juiz nem prêmio.

## O começo jogável
Nada é missão escrita: o mundo pronto (`ladeira-das-andorinhas`) só diz quem começa e em que idade, e o resto sai das regras acima.
- Quem fez a idade agora, foi criado por gente de fora e não sabe feitiço nenhum **não tem a peça em casa**: a carta chega na primeira manhã, e a varinha está na loja.
- Para quem um jogador conduz, a carta não se perde: volta ao painel até ele comprar a peça ou ir à primeira aula.
- As metas (`StudyGoals`, na lista de [player-goals.md](player-goals.md)) dizem o próximo passo: ir à loja e comprar (pelo menor paga quem na casa pode; quem
  paga por si troca o dinheiro antes), chegar à próxima aula, experimentar o primeiro feitiço.
- `Presentation.Lives` do período traz quatro vidas para o Modo carreira: a caloura, a quase formada, o do mal da lua e o do círculo proibido.

## O desenho dos lugares
A receita sorteia tudo pela semente: a mesma dá o mesmo desenho, outra dá outro. `arcane_castle.gd` (`castle_school`: monte, muralhas, nave, torre-mestra com um
de quatro sinais, aqueduto, cascata, cais), `arcane_places.gd` (`street`, `village`, `prison`) e `arcane_wilds.gd` (`council`, `forest`, `pitch`), em
`client/godot/Scenes/render/`. Fotos: `Scenes/dev/arcane_shots.gd`. O jogo ainda não a usa: espera a aprovação do estilo.
