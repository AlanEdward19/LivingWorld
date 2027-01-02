title: Perguntas
nav: Perguntas
desc: Respostas curtas sobre o estado do projeto, idioma, IA, licença e como ajudar.
---
## Dá para baixar o jogo?

Sim. A [build mais recente](https://github.com/AlanEdward19/LivingWorld/releases/latest) roda no Windows, no Linux e no macOS, sem instalar mais nada. Ela ainda não é assinada, então o sistema pode avisar na primeira vez: [como abrir](page:play#baixar).

## O jogo está em português?

Sim, e em inglês também a partir da versão 0.2.0. Na primeira abertura o jogo pergunta o idioma, e dá para trocar depois em **Opções > Geral**. Os documentos internos também são quase todos em português, e as páginas principais do projeto no GitHub estão em inglês.

## As pessoas usam IA?

Não. Tudo o que elas fazem vem de regras e de sorteios com semente dentro do motor. Um modelo de linguagem é opcional e só ajuda nas suas conversas e, se você pedir, nas crônicas da cidade. Sem ele, as pessoas conversam do mesmo jeito. Veja [motor e IA](page:wiki/engine).

## Custa alguma coisa?

Rodar o jogo não custa nada. Se você decidir ligar uma conta Claude para as conversas, esse uso é cobrado na sua própria conta. O [guia do servidor](repo:docs/server.md) explica como ligar e quais são os limites de gasto.

## É código aberto?

O código é público para leitura, mas todos os direitos são reservados. Copiar, alterar ou distribuir exige permissão por escrito do autor. Os termos exatos estão na [licença](repo:LICENSE).

## Tem multiplayer?

Não como recurso pronto. O mundo roda num servidor ao qual outro cliente pode se conectar, mas o multiplayer completo ainda está no [roadmap](repo:ROADMAP.md).

## O que está sendo feito agora?

- [Colisões entre universos](https://github.com/AlanEdward19/LivingWorld/issues/1182) vistas de todas as visões, não só da rua.
- [Mais jeitos de atravessar o tempo](https://github.com/AlanEdward19/LivingWorld/issues/1168): uma máquina que se constrói, ou uma fenda que se abre no mundo.
- [Civilizações mais profundas](https://github.com/AlanEdward19/LivingWorld/issues/333), que mudam ao longo das eras: política, religião e tecnologia.

![Rachaduras brilhantes partem o céu da noite sobre uma vila na neve, com outra cidade de cabeça para baixo nelas](media:colliding-universes.webp "Já está no jogo: dois universos colidem, e esta vila vê primeiro.")

## Como posso ajudar?

Jogue e [conte o que deu errado](https://github.com/AlanEdward19/LivingWorld/issues/new/choose). Se quiser mudar alguma coisa, leia o [guia de contribuição](repo:CONTRIBUTING.md), em inglês, e veja as [issues para quem está começando](https://github.com/AlanEdward19/LivingWorld/labels/good%20first%20issue). Problemas de segurança devem ser relatados [em particular](repo:SECURITY.md).
