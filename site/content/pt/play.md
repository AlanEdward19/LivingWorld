title: Sua primeira hora
nav: Como jogar
desc: Instale o jogo, crie uma vila pequena, conheça quem mora nela e entre na vida de alguém.
---
## Instalar

Ainda não há um pacote pronto para baixar, então o jogo roda a partir do código. Você precisa de:

- [SDK do .NET 10](https://dotnet.microsoft.com/download)
- [Godot 4.7](https://godotengine.org/download)
- [Git](https://git-scm.com/). No Windows, o Git for Windows traz também o Git Bash, que o lançador usa.

Depois, baixe o código e abra o jogo:

```
git clone https://github.com/AlanEdward19/LivingWorld
cd LivingWorld
bash scripts/play.sh
```

Prefere clicar? Use o `Jogar.cmd` no Windows ou o `Jogar.command` no macOS, os dois na pasta do projeto. A primeira vez leva cerca de um minuto, porque compila o servidor do mundo. Ao fechar o jogo, esse servidor também é desligado.

### Se o Godot não for encontrado

O lançador procura nos lugares de costume. Se o seu Godot está em outra pasta, defina `GODOT_BIN` com o caminho completo do executável e abra o lançador de novo:

```
# Windows (cmd)
set GODOT_BIN=C:\caminho\Godot_v4.7-stable_win64.exe
# macOS e Linux
export GODOT_BIN=/caminho/Godot
```

## Criar um mundo

1. Escolha **Novo mundo**.
2. Escolha um lugar. A **Vila pequena** começa com 40 pessoas, e dá para conhecer todas pelo nome. A **Vila** tem 150 e a **Cidade**, 400.
3. Dê um nome e uma semente. A mesma semente sempre gera o mesmo mundo.
4. Confira a planta e o resumo e crie. **Surpreenda-me** faz as escolhas por você.

Para começar mais rápido, **Sandbox: casal**, na tela de título, abre um casal numa casa de subúrbio. Você controla um deles, e o outro vive por conta própria.

## Observe um pouco

Você começa acima da vila, como observador. Antes de mexer em qualquer coisa:

- Arraste com o botão direito para mover e use a roda para dar zoom.
- Aperte **N** para ir ao último acontecimento, ou **V** para a câmera acompanhar os acontecimentos sozinha.
- Clique numa pessoa para abrir a ficha: família, casa, trabalho e história recente.
- Aperte **B** para ver o que ela decidiu e o que pesou em cada decisão.
- Aperte de **1** a **5** para mudar a velocidade do tempo, e **0** para pausar.

## Entre na vida de alguém

Com uma pessoa selecionada, aperte **I**. Agora você está no corpo dela, em terceira pessoa.

- Ande com **WASD** e olhe em volta com o mouse.
- Mire em algo e aperte **E** para usar. Segure **E** para ver todas as opções.
- Coma, beba e durma. O cartão na tela mostra a necessidade mais urgente.
- Aperte **J** para metas e diário, **O** para a carreira e **I** para a mochila.
- Aperte **P** para o menu do personagem, onde também fica a opção de sair dele.

![Alguém caminha pela rua de uma vila enquanto os vizinhos trabalham a terra](media:street.webp "Andando pela rua da vila na vida de outra pessoa.")

O jeito de sair faz diferença. Se você entrou em alguém que já morava ali, essa pessoa retoma a própria vida. Se você criou o seu personagem, ele some do mundo, e quem é próximo sente a falta.

## O que experimentar depois

- Dê dois cliques num prédio para entrar.
- Afaste a câmera além da borda do mapa até chegar ao espaço. **Esc** traz você de volta.
- Converse com alguém pela tecla **T**. A pessoa pode recusar se estiver ocupada ou não gostar de você.
- Comece um dos [mundos com poderes](page:wiki/powers).
- [Crie o seu próprio mundo](page:create).

Todas as teclas estão na [página de controles](page:controls), e **F1** mostra os atalhos dentro do jogo.
