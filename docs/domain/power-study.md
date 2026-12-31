# Poder que se estuda (`Extraordinary.Study`, #1371)

Um povo que tem um dom, e que aprende o que fazer com ele. O bloco é opcional: sem ele, o mundo é idêntico ao de antes.
Exemplo pronto: `scenarios/packs/varinha-e-vassoura/pack.json`, usado pelo período `ladeira-das-andorinhas`.
Tudo aqui é dado. O motor não conhece varinha, escola nem poção: conhece peça, lugar, aula e receita. Decisão: [ADR-0093](../adr/ADR-0093-poder-que-se-estuda.md).

## O bloco
| Campo | O que diz |
|---|---|
| `Folk` | O poder que marca quem é do povo; a parte da população que nasce nele quando o mundo não diz quem é; quanto um adulto já sabe por ano estudado |
| `Spells[]` | Qual poder se estuda, com que peça na mão, a palavra e o gesto, dificuldade, piso de erro, quanto se aprende a cada uso, idade mínima e o que acontece no erro |
| `Kits[]` | As peças do povo (ids de `Origins.Artifacts`): idade em que se ganha, loja, preço, desenho na mão, e se é de montar |
| `Classes[]` | Dias da semana, hora, duração, lugar, o que ensina, idades, tamanho da turma e quanto se aprende por hora |
| `Hidden[]` | Retângulos do mapa que quem não é do povo não acha |
| `Secrecy` | Multa por testemunha, em quantas quebras a pessoa fica suspensa, por quanto tempo, e quando e de que distância alguém apaga a lembrança |
| `Brews[]` | Receitas: eixo e substâncias da química do mundo, tempo de fogo, dificuldade e efeitos |

O leitor recusa campo desconhecido, poder, peça, lugar ou substância que não existe, e diz o caminho do campo.

## Feitiços (tokens de efeito, em `Descriptors[].Effects`)
| Token | Efeito |
|---|---|
| `spell.light:<min>` | Luz que anda com a pessoa e acende as lâmpadas do cômodo |
| `spell.move:<m>:<N·s>` | Empurra o alvo, ou traz a coisa solta mais perto da mira |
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
À meia-noite o motor chama quem cabe: um professor adulto que saiba a matéria e a turma, até o tamanho dela. Cada hora só conta para
quem está no lugar, com o professor presente. Quem nunca viu o feitiço o ganha ali.

## Segredo
Quem não é do povo nem mora com ele e vê um feitiço passa a saber. O autor paga a multa ao cofre da cidade e, na repetição, fica
suspenso. A testemunha conta em casa às 20 h se ninguém apagar antes. Um adulto do povo que passe perto apaga a lembrança.
De dentro do bairro escondido ninguém de fora vê nada.

## Onde mora
`Simulation/Extraordinary/Study/` (regras), `Core/WorldState.PowerStudy.cs` (estado, no save), `Culture/PowerStudyLoader.cs` (leitura).
Fatos na história: `SpellBackfired`, `PowerLessonHeld`, `PowerSecretBroken`, `PowerSecretErased`, `PotionBrewed`, `PotionDrunk`.

## Limites
- O cliente ainda desenha os prédios do bairro escondido para quem não é do povo; só não deixa entrar.
- Duelo é briga comum com feitiços: sem reverência, juiz nem prêmio.
