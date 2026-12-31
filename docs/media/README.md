# Fotos e vídeo do README e do site

Cada linha é uma vaga: troque o arquivo **com o mesmo nome e proporção**, e ele muda no README e no site. Depois rode
`bash scripts/site.sh`. Fotos são tiradas dentro do jogo, sem montagem. Limites: foto até 250 KB, animação até 3 MB, WebP.

| Arquivo | Tamanho | O que mostrar | Onde |
|---|---|---|---|
| `descent.webp` | 880×495, animado | **o vídeo principal**: um zoom só, do multiverso à rua | README, site |
| `town-day.webp` | 960×530, animado | um dia comum na cidade, gente trabalhando | README, site |
| `site-hero.webp` | 2560×1072 | a vila vista de cima, ao pôr do sol | topo do site |
| `planet.webp`, `black-hole.webp` | 1200×675 | o planeta com nuvem e aurora; o buraco negro | README, site |
| `town-dusk.webp`, `river.webp`, `night-street.webp` | 1600×900 | rua ao entardecer; o rio; a rua à noite | README, site |
| `people-close.webp`, `people-close-2.webp` | 1600×900 | gente de perto, com os corpos novos | README |
| `world-embers.webp`, `world-hours.webp`, `world-threads.webp`, `world-sunset.webp` | 1200×675 | um herói de cada mundo com poderes | README, site |
| `speedster.webp` | 1600×900 | quem corre: um exemplo entre os outros, nunca o destaque | README, site |
| `origin-escape.webp`, `origin-fall.webp`, `origin-farm.webp` | 1600×900 e 1200×675 | a chegada de Campina do Poente | README |
| `colliding-universes.webp` | 1600×829 | dois universos se encontrando, ainda fora da `main` | README, site |

**Vídeo com som**: o README do GitHub só toca animação WebP. No site cabe um MP4 (até 15 MB) aqui nesta pasta, com
`<video src="media:trailer.mp4" controls width="1280" height="720"></video>` em `site/content/{en,pt}/index.html`.

**Desenhos**: `logo-*.svg` e `cover-*.svg` (capa do README). A prévia de compartilhamento é `site/static/og.jpg` (1200×630); a do
próprio repositório se envia à mão, em Settings › General › Social preview, com o mesmo arquivo.

Ao trocar as fotos com poderes, apague a frase "were captured before the current character models" do README e de `site/site.json`.
