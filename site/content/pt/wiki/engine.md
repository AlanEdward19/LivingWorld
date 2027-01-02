title: Motor e IA
nav: Motor e IA
desc: Só o motor pode mudar o mundo. Um modelo de linguagem opcional pode falar sobre ele, e mais nada.
---
## Três partes

- **Dados do mundo:** o mapa, as pessoas, os objetos e as regras, em arquivos JSON.
- **O motor:** escrito em .NET. Ele faz o tempo andar, decide o que acontece e salva.
- **O jogo:** feito em Godot. Ele desenha o que o motor informa e devolve o que você quer fazer.

## Mesma semente, mesmo mundo

Todo sorteio vem da semente do mundo. Rode o mesmo cenário pelo mesmo tempo e o mundo sai exatamente igual, conferido byte a byte. O teste de referência são 100 pessoas numa vila por 100 anos.

Isso permite rastrear histórias estranhas. Quando algo surpreendente acontece, dá para rodar de novo e seguir até a causa.

![Um globo gigante no alto da torre de um jornal, entre arranha-céus de janelas acesas](media:globe.webp "Rode o mesmo mundo duas vezes, e as mesmas pessoas acabam atrás destas janelas.")

## O que o modelo de linguagem pode fazer

Ele pode pôr palavras na boca de alguém, sugerir uma intenção de uma lista fechada e recontar algo que já aconteceu. Recebe só o que aquela pessoa sabe.

Ele não pode criar, matar nem mover ninguém, mudar um preço ou afirmar um fato que o motor não conhece. Toda resposta é conferida antes de ser usada, e a ruim é trocada pela resposta do próprio motor.

## Conversar pelo Claude

As pessoas podem responder a você pela sua própria conta Claude. Abra **Conta Claude** na tela de título ou em **Opções > Geral**, cole uma chave de API que você criou e escolha um modelo e um teto de gasto por dia. O uso é cobrado de você, e a chave nunca vai para um save nem para um log. No Windows, a chave fica no cofre de credenciais do sistema. No macOS e no Linux, ela vale até você fechar o jogo. A conta só responde a quem abriu o jogo naquele computador; os outros conversam pelas regras. As crônicas da cidade também podem usá-la, se você ligar essa opção e jogar em português. Os detalhes estão no [guia do servidor](repo:docs/server.md).

## Mais

[Determinismo](repo:rules/simulation-determinism.md), [limites do modelo de linguagem](repo:rules/llm-boundary.md), [registros de decisão](repo:docs/adr), [guia de contribuição](repo:CONTRIBUTING.md) (em inglês).
