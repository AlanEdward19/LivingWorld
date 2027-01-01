# Idiomas (#1373)

O jogo sai em português e em inglês. Escreva o texto em português, como sempre: ele é a chave da tradução (ADR-0093).
Na primeira abertura o jogo segue o idioma do sistema e pergunta; depois, Opções > Geral > Idioma. A troca vale na hora.

## O que o Godot já traduz sozinho
`text`, `tooltip_text`, `placeholder_text` e itens de Label, Button, OptionButton, RichTextLabel e Label3D, também com a frase montada
(`"%s, %d anos" % […]`) e com o texto que veio da API. Não chame nada.

## Onde é preciso `tr()`
- `draw_string`, `draw_multiline_string`, `get_string_size` e `add_text`: `tr(texto)`.
- Função estática (não tem `tr`): `algum_no.tr(texto)` ou `TranslationServer.translate(texto)`.
- Nunca grave nem compare um texto já traduzido.

## Os catálogos
`lang/en_US/`: `client` (telas), `engine` (servidor), `worlds` (cenários), `words` (palavras soltas), `fixes` (vale por último) e `names`
(palavra que também é nome de gente e não se traduz dentro de uma frase, como Rosa).

| Na tradução | Vira |
|---|---|
| `%s`, `%d` | os buracos, na ordem da chave |
| `{1}`, `{2}` | o buraco pela posição, para trocar a ordem |
| `{1\|day\|days}` | a palavra no singular ou no plural, pelo número do buraco 1 |
| `%%` | o sinal de porcento |

Não misture `%s` com `{1}` na mesma tradução. Chave que termina em espaço ou em `: ` aceita qualquer resto. O artigo `a` vira `an` sozinho,
`3,5` vira `3.5` e `1.234` vira `1,234`. A frase sem modelo é cortada (` · `, `. `, `: `…) e cada pedaço é traduzido.
A chave `…%d anos` diz como o prazo sai dentro de outra frase ("3 years"); sozinha, `%d anos` é idade. `{9}` é o resto de uma chave aberta.
Fala de gente dentro de um texto: `"%s: %s" % [nome, Lang.speech(fala)]`; a do jogo sai inteira traduzida, a outra fica como foi dita.
Nome de gente ou de lugar não se traduz: quem o recebe do servidor chama `Lang.person(nome)` ou `Lang.place(nome)`. Rótulo que só mostra um
nome dado pelo jogador: `auto_translate_mode = AUTO_TRANSLATE_MODE_DISABLED`. `names.json` é a reserva para quem só aparece numa frase.
A tradução gasta até 1 ms por quadro; o que passar disso aparece em português e troca sozinho uns quadros depois, vindo de outro fio.
O pacote traz a tradução dele em `texts`, no próprio `pack.json` (`docs/domain/packs.md`).

## Texto novo
```bash
python3 scripts/i18n.py                    # confere os catálogos e lista o que falta
python3 scripts/i18n.py --new novos.json   # grava o que falta, para preencher (null = não é texto de tela)
python3 scripts/i18n.py --add novos.json   # põe nos catálogos
```
O extrator acha frases; palavra solta e minúscula (`"forte"`) ele não sabe se é texto: ponha em `words.json`. As frases dos
acontecimentos (`sentences.json` do motor) entram pelo `scripts/i18n_events.py`, com cada forma de nome e número.
Mesma palavra com dois sentidos (banco de sentar e o do dinheiro): um deles termina em `\u2060`, que não aparece na tela, e ganha chave própria.

## A conversa com moradores
As falas por regras são traduzidas no cliente, como qualquer texto, e `SpeechCues` diz às regras o que a fala em inglês quer dizer
(«hello» é «oi»): entende as palavras da lista, não a frase. Com a conta Claude ligada, `Lang.header()` diz o idioma à API e o morador
responde nele (`SpeechLanguage`); em português o pedido é igual ao de sempre. A lembrança dessa conversa fica no mundo em português, pela
intenção da fala. Na mente de quem é possuído a resposta da IA é conferida em português, então em outro idioma responde o motor, e o cliente
traduz. A crônica escrita pela IA só existe em português: em outro idioma aparece a do motor, traduzida.

## Conferir no jogo
Com `--steps` o jogo fica em português, para medidas e fotos não mudarem. `LW_LANG=en_US` troca o idioma da execução, e
`LW_LANG_MISSES=arquivo` grava, ao sair, cada texto que ficou (todo ou em parte) em português.
