# ADR-0061: Uma conexão por contexto no banco do host, WAL no arquivo

- **Status**: aceito
- **Data**: 2026-12-07
- **Decisores**: correção da #326 (épico #246), a confirmar pelo dono

## Contexto
O `Program.cs` da API abria **uma** `SqliteConnection` no arranque e a entregava a todo `WorldDbContext`: a
migração, o repositório do mundo legado e o contexto por requisição do `AddDbContext` (períodos, auditoria do admin).
`SqliteConnection` não é thread-safe. Nas primeiras requisições paralelas (o menu do Godot pede períodos, o período
do sandbox e o catálogo juntos) dois contextos usavam a mesma conexão ao mesmo tempo: o SQLite respondia
`SQLite Error 5: database is locked` (ou `not an error` ao registrar funções com outra instrução ativa) e
`GET /periods/sandbox-casal` devolvia 500. Na #306 o contorno foi uma API nova por sessão e requisições em série.

## Decisão
Vamos dar a **cada contexto a sua conexão**, aberta a partir do texto da conexão (`WorldDatabase`, em
`Infrastructure/EfCore`), como se faz no Postgres (ADR-0002); o EF abre e fecha por operação e o pool do
Microsoft.Data.Sqlite torna a abertura barata.
- **Arquivo** (`play.sh`, `run.cmd`): `PRAGMA journal_mode=WAL` uma vez no arranque (fica gravado no arquivo). Leitores não
  bloqueiam o escritor; o escritor é único pelo próprio SQLite (`BEGIN IMMEDIATE`, o padrão do provedor) e quem acha
  o banco ocupado repete até o `Default Timeout` (30 s, o `busy_timeout` do provedor), em vez de falhar.
- **`:memory:`** (testes): vira um banco em memória com nome único no processo e cache compartilhado, mantido vivo
  por uma conexão-âncora até o host parar; assim todo contexto do mesmo host vê o mesmo banco.

## Alternativas consideradas
- Trancar a conexão única (um `lock` por requisição) — serializa até as leituras e esconde o defeito; cada caminho
  novo que esquecesse o `lock` voltaria a quebrar.
- Só `busy_timeout`/WAL mantendo a conexão única — não resolve: o conflito é dentro da mesma conexão, não entre
  conexões, e espera nenhuma conserta uso concorrente de um objeto não thread-safe.
- Uma fila única de escrita na API — desnecessária hoje: o SQLite já serializa quem escreve, e a fila não serviria
  ao Postgres.

## Consequências
- **Positivas**: requisições paralelas no arranque respondem 200 (teste `ParallelStartupRequestsTests`, disco e
  memória); o código do host já tem o formato de conexão por contexto que o Postgres pede.
- **Negativas / trade-offs**: arquivos `-wal`/`-shm` ao lado do banco enquanto houver conexão aberta (o pool as mantém
  até o host parar: desde a #351 o `WorldDatabase.Dispose` esvazia o pool do banco, AD-292); bancos `:memory:` de teste passam a ter cache compartilhado (trava por tabela, que o provedor
  também espera).
- **Follow-ups**: os bancos por mundo salvo (`SavedWorldLibrary`) continuam com um contexto de longa vida cada,
  usado sob o `Gate` da biblioteca; se um dia forem lidos fora dele, recebem o mesmo tratamento.
