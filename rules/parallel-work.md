# rules/parallel-work.md — carregada em: várias frentes ao mesmo tempo / juntar PRs

Objetivo: várias entregas em curso, uma rodada de CI para o conjunto. Quem junta é o trem
(`scripts/merge-train.sh`); a frente só cuida da PR dela.

## Enquanto trabalha
- **Um dono por conjunto de arquivos.** Antes de começar, diga na issue as pastas que vai mexer e veja se
  outra PR aberta já mexe nelas (`gh api repos/AlanEdward19/LivingWorld/pulls/<n>/files`). Achou: combine quem
  fica com o arquivo, ou espere a outra entrar. Dois donos no mesmo arquivo viram conflito de código, e o trem
  deixa a segunda para trás.
- **PR em rascunho cedo**, no primeiro commit que compila, com `Refs #<n>`: é assim que as outras frentes veem
  o que já tem dono. Sai do rascunho quando está pronta para revisão.
- **Cada frente no seu worktree.** Nada de mexer no worktree de outra, `git stash` sem nome ou
  `git worktree prune`.
- **Pasta `lw-train-*` que sobrou:** desfaça os links dentro dela antes de `git worktree remove --force`; no Windows
  ele segue a junction e apaga o conteúdo do destino.
- **Não junte a `main` só porque ela andou.** Junte quando houver conflito de código ou quando precisar do
  que entrou. O trem testa o conjunto sobre a `main` do dia.
- **PR que contém outra** só entra se trouxer a ponta atual dela. Se a de dentro ganhou commit, junte de novo.
  Numa pilha, aponte a PR de cima para o ramo da de baixo: é assim que o trem sabe de quem é cada commit.
- **Contrato gravado** (`tests/contracts/`) em conflito tira a PR do trem: junte a `main` nela e refaça o arquivo
  pelo teste que o grava.

## Números do mundo
- A PR que muda o mundo regrava uma vez, para o CI dela ficar verde, e diz no corpo por que mudou
  (`rules/tests.md`). Não regrave de novo a cada merge dos outros.
- O valor que vai para a `main` é o do conjunto, regravado **uma vez, no trem**. Conflito nesses números não é
  motivo para juntar a `main` na PR.
- O trem só regrava o que `refresh-world-hashes.sh` regrava. `world-without-gossip`, o bloco `Reference`,
  tetos e catracas não: se estourarem no conjunto, alguém corrige a causa.

## A máquina
- Editar, compilar e rodar testes filtrados: em paralelo, à vontade.
- **Medida de tempo e de FPS é o único recurso exclusivo.** Uma por vez, com o resto parado: avise antes,
  meça, avise ao terminar. Número medido com outra coisa rodando não vale.
- Suíte inteira e corrida longa: no CI, não aqui.

## O trem
1. Reúna as PRs revisadas, com o sha aprovado, a mais importante primeiro (num conflito de código, sai a de trás):
   `bash scripts/merge-train.sh --dry-run --no-refresh <PR>:<sha> ...` mostra quem entra e quem sai.
2. Sem `--dry-run`, regrava os números e abre a PR do trem.
3. Verde: `--merge <trem>:<sha>`. É passo separado e só anda com `gate`, `client` e `integration` verdes nesse
   sha, a `main` parada e as pontas iguais às aprovadas.
4. Vermelho: `--blame <trem>:<sha>` diz a culpada ou a suspeita e o comando do próximo trem. Se o nome da falha
   não apontar uma só, ele divide o conjunto em dois trens, e o CI de cada um responde.

## Por que não a fila de merge do GitHub
Ela só existe em repositório de organização (documentação "Managing a merge queue", lida em 28/12/2026), e este é
de conta pessoal. E ela junta e testa, mas não regrava número: duas PRs que mudam o mundo continuariam em conflito.
