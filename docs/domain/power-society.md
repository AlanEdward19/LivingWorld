# A sociedade de quem estuda poder (`Extraordinary.Study.Society`, #1371)

O povo do [poder que se estuda](power-study.md) com família, escola, lei, dinheiro e quem foge da lei. Cada parte é opcional e vem do
dado: o motor não conhece nome nenhum. Exemplo: `scenarios/packs/varinha-e-vassoura/pack.json`, no período `ladeira-das-andorinhas`.

## O bloco
| Campo | O que diz | O que muda no mundo |
|---|---|---|
| `Kin` | Nomes para família antiga, mista, primeira da família e quem é de fora | Vem dos pais. Quem é de família antiga e tem o gênio para isso humilha o colega: vergonha, mágoa e menos confiança |
| `Schools[]` | Nome, lugar, carta, casas, turmas | Na idade chega a carta. Vai-se para a escola dos pais ou irmãos; a casa sai do temperamento |
| `Exams` | Intervalo, nota que aprova, conceitos, taça | A nota é o que se sabe mais o nervosismo. Aprovação dá pontos à casa; de tantas em tantas provas, a taça |
| `Match` | Peça de montar, dia, hora, idades, queda | Duas casas jogam no ar. Conta quem foi; o treino pesa; pode-se cair |
| `Founding` | Crianças sem vaga, idade, preço, dias de obra | Sem o bloco vale o padrão; `Pupils` 0 desliga. Ver «Escolas que caem e nascem» |
| `Council` | O proibido, hora do julgamento, pena, prisão | Quem é visto lançando o proibido por gente do povo é julgado: cada testemunha tira a dúvida, e a pena é a prisão |
| `Circle` | Quantos cabem, chance de entrar, de agir e de atacar escola (`RaidPm`) | Adulto ambicioso e frio é chamado, aprende o proibido e ataca adulto que odeia. Não caça criança; numa briga, revida como puder |
| `Curses[]` | Poder com a forma, lua, mordida, remédio | Na lua cheia o corpo muda, foge ao controle e morde; a mordida pode passar o mal; a poção segura |
| `Coin` | Peças, câmbio, quem troca, taxa | Loja do povo cobra na moeda dele. A moeda comum fica no cofre de quem trocou: nada se cria nem se perde |
| `Line` | De onde sai o trem, aonde chega, de quantos em quantos minutos, quanto leva | Leva os alunos e quem estiver na plataforma na hora |
| `Passages` | Preço do pó e onde se sai | De uma lareira a outra, na hora |
| `Wands` | Madeiras (cada uma com um traço), miolos | A peça escolhe o dono: a que combina erra menos. Perde a confiança num duelo e pode partir |
| `Robes` | Loja, preço, duração, uniforme, modelos (por lugar, figura ou traço), cores | Veste comprada e gasta. Aluno usa a da escola com as cores da casa (`Houses[].Colors` ou `Palette`); quem vive só entre o povo anda sempre com ela, os outros só no chão do povo |
| `Relics` | História e peças de que há uma só: dono inicial, a peça que substitui (`As`), ajuda | A que serve de arma obedece a quem vence o dono (desarme, morte ou ataque). São objetos de poder: caem e são herdadas |
| `Figures` | Grão-mestre (`Head`) e quem chefia o círculo (`Lord`): título, nome que assume, idade, domínio | São moradores. Morto um, outro toma o lugar; o nome do vilão circula, a pessoa não |
| `Paper` | Nome, intervalo, quantas notícias guarda | Provas, jogos, julgamentos e fugas viram notícia na roda «Sua vida», com foto que se mexe |
| `Trades` · `Crafts` · `Waykeys` · `Journey` · `Gallery` | Trabalho, oficinas, chaves andantes, jornada e fotos | Em [power-hidden-life.md](power-hidden-life.md) |

O leitor recusa campo desconhecido e casa, turma, poder ou forma que não existe, com o caminho do campo. Campo que falta vale o padrão
de `PowerSocietyLoader`; o pacote só escreve o que difere, porque a prévia de um pacote tem um teto de trabalho (`PackProbe`).

## Feitiços a mais
| Token | Efeito |
|---|---|
| `spell.compel:<m>:<s>` | A pessoa deixa de mandar em si e entrega o que tem na mão; quem tem mente firme resiste |
| `spell.torment:<m>:<dano>` | Dor e medo, com trauma |
| `spell.guard:<m>:<s>` | Solta quem está preso ou mandado, tira o medo e afasta o que ronda |
| `spell.veil:<s>` | Ninguém o vê, nem para o segredo |
| `spell.echo:<alívio %>` | Ouve a voz de quem perdeu: o luto alivia, e a solidão cresce um pouco |

O feitiço que mata usa o dano comum do motor. Todo feitiço proibido **cobra de quem lança**: a mancha cresce, tira a alegria e afasta os outros.

## Escolas que caem e nascem
Vale para qualquer mundo com `Study`, com ou sem `Society` (`StudyFoundations`).
- **Cai** quando o prédio chega ao chão, seja qual for a causa (fogo, tempestade, poder, ataque do círculo): as aulas param, os alunos mudam de
  escola e a notícia corre. Reabre quando a obra de reparo da cidade acaba. A que se reúne no largo não tem prédio, e não cai. A turma sem escola também para com o prédio no chão.
- **Nasce** uma vez por mês onde sobra criança sem vaga: quem sabe ensinar e se importa põe metade do que tem, as famílias ajudam, a obra leva
  dias e o prédio fica num lugar escondido com chão livre (senão, num lote da cidade). As casas levam o nome do fundador e de quem mais ajudou.
- O jogador que sabe o bastante funda a dele na roda «Sua vida» e paga tudo.

## Quem usa
- **Morador:** estuda, faz prova, joga, compra, é julgado e foge pelas mesmas regras do jogador.
- **Jogador:** a roda «Sua vida» mostra escola, casa, nota, varinha, dinheiro e mal do corpo; ali se troca moeda, se lê o jornal, se usa a
  lareira e se entra no círculo.

## No mundo pronto (nomes nossos)
As três pagas do viajante (Vara do Primeiro Raio, Pedra do Eco, Manto da Hora Vazia), o grão-mestre e Dom Sem-Rosto.
Escola de Dentro e Colégio do Vento Alto; casas Raiz, Vidro, Lâmina, Brasa, Farol e Gaivota; Rua de Dentro com a loja de varinhas; Conselho de
Dentro e a Casa Calada (prisão); carro alado; mal-da-lua; um fantasma; e três bichos soltos (`Wildlife`): lebre-de-lume,
potro-de-neblina e serpe-do-telhado.

## Onde mora
`Simulation/Extraordinary/Study/` (`StudySocietyLife` chama as outras), estado em `StudyLedger.Commons` e nas páginas de cada pessoa, no save.
O que cada um vê: `StudyVeil` (regra) e `Api/Visual/Scope/ScopeVeil.cs` (corte por conexão).

## Limites
- Só vai a jogo quem não está com fome, sono ou no meio de um cuidado do corpo: há semana sem partida.
- A transformação da lua usa a forma do dado; não há corpo de lobo modelado.
- A animação da passagem pela lareira é a chegada comum. Quem não quer escrever o bloco marca o pacote no criador e recebe um
  mundo sorteado ([power-arcana.md](power-arcana.md)); mudar nomes e regras ainda é no arquivo do pacote.

## Sumir sem ter poder (#1504)

Vale para qualquer pessoa, com a técnica vinda do corpo ou de um objeto.

| Token | O que faz |
|---|---|
| `stealth.shadow:<s>` | no escuro, ninguém mais a vê nem a reconhece; na luz não sai, e quem ataca aparece |
| `stealth.smoke:<raio m>:<s>` | some quem estiver na nuvem, amigo ou não, até ela se abrir |

Quem some não tem testemunha do que faz enquanto está sumido. O criador tem as três peças: «Planar», «Sumir na sombra» e «Soltar fumaça».
