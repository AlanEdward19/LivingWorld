# ADR-0092 — Um poder chega a um mundo que já vive

- **Status**: aceito · 2026-12-30 · #1368

## Contexto
As definições de poder entravam só na criação do mundo, pelo cenário e pelos pacotes. Dar um poder a qualquer pessoa pede que
um mundo já aberto, talvez sem poder nenhum, passe a ter um. O replay e o save não podem depender do que há na pasta de pacotes.

## Decisão
1. O comando leva um **recorte**: um pedaço de cenário comum com o poder e só o que ele precisa. O servidor o tira do catálogo;
   o que o cliente mandar como recorte é ignorado.
2. O recorte vai no **registro de comandos** e, aplicado, no estado do mundo. O arquivo do pacote deixa de ser necessário.
3. O que o mundo já define **vence**. Quem chega entra no fim da lista e com genética calada; os antigos ficam com a frequência
   escrita, porque ela era a prevalência dividida pelo número de poderes.
4. Os sistemas de poder entram no fim do relógio **na hora em que o primeiro poder chega**, na ordem de um mundo que nasceu com eles.

## Consequências
- Mundo sem poder dado fica idêntico e sem custo.
- O registro cresce alguns KB por poder que ainda não estava no mundo.
- Atualizar um pacote não muda o poder já dado num mundo aberto.

## Alternativas
- Guardar só o id do pacote e do poder: menor, mas o mundo quebraria sem o pacote ou com outra versão dele.
- Carregar todo pacote em todo mundo: custo por NPC-tick em quem não usa poderes.
