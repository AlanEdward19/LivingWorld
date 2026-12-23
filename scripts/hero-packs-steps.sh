#!/usr/bin/env bash
# #694: os passos de uma cena de cada mundo de poder (docs/domain/hero-packs.md). Imprime o texto do `--steps`; grava quem chama o Godot.
# Uso: godot --path client/godot -- --steps "$(bash scripts/hero-packs-steps.sh <pacote> [id de quem tem o poder])"
# A semente é fixa (694): quem recebe o objeto é sempre a mesma pessoa (o teste HeroPackWorldsTests imprime quem).
set -euo pipefail
pack="${1:?diga o pacote: brasa-interior, doze-vidas, fio-e-telhado ou filho-do-poente}"
hero="${2:-0}"
case "$pack" in
  brasa-interior) name="Vila da Brasa"; looks="brasa-acesa brasa-rubra brasa-violeta brasa-branca"; fx="aurora-feixe fagulhas-caem" ;;
  doze-vidas) name="Vila do Relógio"; looks="barro-antigo vento-fino asa-de-ardosia casco-de-mare lume-errante mola-do-brejo fiandeira-lunar geodo-rosa sussurro raiz-mansa trovao-oco noite-liquida"; fx="trovao-cai quartzo-raio" ;;
  fio-e-telhado) name="Vila dos Telhados"; looks="traje-de-telhado fio-dourado"; fx="fio-balanco rede-abre" ;;
  filho-do-poente) name="Vila do Poente"; looks="manto-do-poente sol-inteiro"; fx="olhar-feixe clarao-estoura" ;;
  *) echo "pacote desconhecido: $pack" >&2; exit 2 ;;
esac
steps="menu;wait:2;new;wait:2;period:vila-pequena;pack:$pack;worldseed:694,$name;step:4;createplay;wait:3;skip:1;player:$hero;cam:third;wait:2;rec:$pack,1"
steps="$steps;snap:$pack-chegada|$name: quem recebeu o poder;key:H=2;key:X;wait:2;snap:$pack-uso|O primeiro poder, usado pela tecla"
for look in $looks; do steps="$steps;fx:$look,3;wait:2;snap:$pack-$look|A forma $look"; done
for effect in $fx; do steps="$steps;fx:$effect,2;wait:1;snap:$pack-$effect|O efeito $effect"; done
printf '%s' "$steps;orbit:120,6;cut;quit"
