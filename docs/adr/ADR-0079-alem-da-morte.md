# ADR-0079: Além da morte como composição de tokens (não envelhecer, voltar, renascer, assombrar)

- **Status**: aceito
- **Data**: 2026-12-23
- **Decisores**: Alan Edward (dono, #217), agente da #217

## Contexto
O dono quer imortalidade, ressurreição, reencarnação e fantasma "reaproveitando o sistema atual, sem nada hardcoded". O catálogo de
primitivas (Fase 16) já tinha a longevidade, o `npc.reincarnate` (traços e habilidades), o `soul.persist-as-ghost` (uma marca) e o
`mind.commune`, mas ninguém voltava da morte, a criança renascida não lembrava de nada e o fantasma não mudava a vida de ninguém.

## Decisão
- **Tudo é token de efeito** no prefixo `soul.`, combinado no descritor com o modo, o custo, a confiabilidade e a condição que já existem.
  Nenhuma regra lê o nome do poder. O modificador sem o efeito que modifica é recusado na borda, citando o poder.
- **Não envelhecer anda a data de nascimento** (`soul.hold-age`), como a volta do personagem do jogador já fazia (AD-366). Fase da vida,
  fisiologia, fertilidade e risco de morte leem a mesma idade, sem exceção em nenhum deles.
- **Voltar da morte é uma volta** (`soul.restore`): usa a notícia de quem estava sumido (AD-366), com outra reação. O corpo não andou
  enquanto esteve morto. O que a vida deu a outros não volta sozinho: vaga, cônjuge casado de novo, herança.
- **O morto só é alvo de quem declara alcançá-lo**: o motor de invocação aceita um morto apenas se o poder tem `soul.restore`.
- **Quem decide é a mesma decisão de sempre**: o morto querido, ou o fantasma temido, vira uma oportunidade com alvo e peso (`Pull`), que
  concorre com a fome e o sono. O jogador escolhe na mesma lista.
- **Um livro só** (`WorldState.Afterlife`): quem ainda pode voltar, quem assombra e quem lembra. Nulo e fora do save e do hash enquanto nenhum
  poder do mundo alcança a morte. O prazo da volta é obrigatório, então o livro não cresce sem fim.
- **A outra vida passa por lista permitida** (`PastLifeTrace`), porque quem a recebe é uma criança. O motor escreve a frase a partir do
  estado e nunca copia o texto do morto. O vínculo só passa com parente de sangue: o motor esquece namoros já acabados, então de um
  amigo não dá para garantir que nunca foi par. Quem fez mal ao morto (lembrança, crença, mágoa) ou o matou também não passa, nem como mãe.
- **Só eventos agendados**: uma aparição, uma checagem da criança, o fim de um prazo. Nada roda por tick.
- **A reação das pessoas é regra do cenário** (`Extraordinary.Afterlife`), a mesma para qualquer poder; o que o poder faz fica no poder.

## Alternativas consideradas
- Um campo de idade congelada lido pela mortalidade: cada sistema que lê a idade precisaria conhecê-lo, e um esquecido envelheceria o corpo.
- Devolver a herança por decreto: apagaria a história já vivida (o viúvo que casou, a oficina que mudou de mãos).
- Fantasma como NPC que decide e anda: pagaria uma decisão por tick e precisaria de exceção em todo sistema que conta gente viva.
- Criar o recém-nascido com as lembranças prontas: ele saberia de tudo ao nascer; o reconhecimento acontece ao ver o lugar e a pessoa.

## Consequências
- **Positivas**: poder novo desse tipo é dado; o mundo sem ele não paga nada e guarda o mesmo hash.
- **Negativas / trade-offs**: quem morreu antes de o mundo ter um poder de volta não está no livro e não volta; o que foi para o caixa da
  cidade por falta de herdeiro não é devolvido, nem a despensa herdada (a comida já se misturou à da casa: só a moeda e a oficina voltam).
- **Follow-ups**: o desenho para quem o vê (#783, feito: o canal do jogador diz `saw`, `heard` ou `gone`, e só ao corpo que percebe).
