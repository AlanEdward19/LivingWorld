<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/cover-dark.svg"><img alt="Living World" src="docs/media/cover-light.svg" width="100%"></picture></p><h2 align="center">Any world. Any universe. Endless possibilities.</h2><p align="center"><b>Living World is a persistent life and society simulator with a 3D sandbox client:</b> NPCs with families, jobs and memories, economies, growing towns, planets and a multiverse, all on one deterministic engine.</p><p align="center">Describe a world in data. Press play. People are born in it, work, fall in love, hold grudges and die, and it all keeps going whether you are watching or not.</p>
<p align="center"><a href="https://github.com/AlanEdward19/LivingWorld/releases/latest"><b>Download</b></a> · <a href="#play">Play</a> · <a href="#build-your-own-world">Build a world</a> · <a href="#how-it-works">How it works</a> · <a href="#whats-next">What's next</a> · <a href="docs/README.md">Docs</a> · <a href="CONTRIBUTING.md">Contributing</a></p><p align="center"><a href="https://github.com/AlanEdward19/LivingWorld/actions/workflows/ci.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/AlanEdward19/LivingWorld/ci.yml?branch=main&style=flat-square&label=CI"></a> <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-2f4577?style=flat-square"> <img alt="Godot 4.7" src="https://img.shields.io/badge/Godot-4.7-4f86b8?style=flat-square"> <img alt="Simulation: deterministic" src="https://img.shields.io/badge/simulation-deterministic-dd8d62?style=flat-square"> <img alt="LLM: optional" src="https://img.shields.io/badge/LLM-optional-a4553a?style=flat-square"></p>
<p align="center"><img alt="One continuous camera move: linked universes, a galaxy, a solar system with a comet, a planet, then farmland around a town" src="docs/media/descent.webp" width="100%"><br><sub>From the multiverse to the fields around one town, in a single zoom. Captured in the game.</sub></p>

## From the multiverse to a front door
Scroll out from a street and you reach the planet, then its star, the galaxy, and the other universes. Scroll back in and someone is still working the same field, in light that follows the hour and the weather, under drifting cloud shadows, until the lamps come on. The sky is not a backdrop: day length, year, seasons and tides are computed from the planet's size, tilt, orbit and moon. Change the numbers and you change the harvest.

| <img alt="A planet with clouds, a night side and an aurora near the pole" src="docs/media/planet.webp"> | <img alt="A black hole with a glowing accretion disk" src="docs/media/black-hole.webp"> |
|:---:|:---:|
| <sub>The planet a town lives on, with its own weather and aurora.</sub> | <sub>A black hole in the same universe. The galaxy grows from the world's seed.</sub> |

## People, not props
Everyone has a body, needs, a temperament, a family, a job and a memory. They learn trades, earn wages, pay rent, marry, pass on their genes and grow old. Each one has a face, a build and hair of their own, drawn from the same seed as the rest of the world. Towns grow, shrink and found new towns. When the last witness dies, the facts turn into stories, and every retelling bends them a little more.

<p align="center"><img alt="A timber-framed medieval town seen from above, in the snow, surrounded by bare trees" src="docs/media/winter-town.webp" width="100%"><br><sub>Winter in a medieval town. The season follows the planet around its star.</sub></p>

| <img alt="A character walking down a village street while neighbors work the soil" src="docs/media/street.webp"> | <img alt="An adult and a small child crossing a stream in the forest" src="docs/media/child.webp"> |
|:---:|:---:|
| <sub>Step into anyone's life and walk their street. The neighbors have work to do.</sub> | <sub>A child sent away from a dying world, and the stranger who went out to find them. Rarer than once a century.</sub> |

## Faster than the world
Run fast enough and the world slows down around you. At 240 meters per second, in the fastest pack, it moves at 7% of its normal pace. You leave a trail with your own silhouette and colors, and ordinary eyes see only a blur. It costs you. Speed burns food, and running tired, cold or hungry makes you slower. Turn too hard and you skid, then fall. Hit a wall and it hurts. Everyone has their own top speed, set at birth and raised by practice, and NPCs run by the same rules. The world only slows down when you play alone. To try it, pick **Campina do Poente** and become Elias.

## Powers are just data
<p align="center"><img alt="A small golden ship with a child inside flees a planet breaking apart in fire" src="docs/media/origin-escape.webp" width="100%"><br><sub>A world ends. One child gets out.</sub></p>

| <img alt="The ship burning through the upper atmosphere above clouds and continents" src="docs/media/origin-fall.webp"> | <img alt="Two people outside a farmhouse at sunset point at a bright streak in the sky" src="docs/media/origin-farm.webp"> |
|:---:|:---:|
| <sub>Falling toward someone else's sky.</sub> | <sub>Two people look up at the right moment.</sub> |

An origin, a gift, a weakness, a town that has to live with it. The four worlds below run on the same engine as the quiet medieval village. Their heroes, rivals, weaknesses and frightened neighbors come from JSON files. There is no code for any of them.

| <img alt="A red-haired fighter firing a blinding beam of energy" src="docs/media/world-embers.webp"> | <img alt="A figure wrapped in teal flames on a city square while neighbors watch" src="docs/media/world-hours.webp"> |
|:---:|:---:|
| <sub><b>Vale da Brasa.</b> Energy you charge, and four forms you earn.</sub> | <sub><b>Bairro das Horas.</b> A watch with twelve bodies, three minutes each.</sub> |
| <img alt="A young woman shooting a white thread across a paved square" src="docs/media/world-threads.webp"> | <img alt="A man in a straw hat with a golden aura firing heat from his eyes" src="docs/media/world-sunset.webp"> |
| <sub><b>Altos do Varal.</b> A light body, a strong thread, and a shiver before danger.</sub> | <sub><b>Campina do Poente.</b> Raised by a family here, built for another gravity.</sub> |

## Build your own world
If you can describe it, you can try to live in it. Start from a prehistoric, medieval, modern, futuristic or creature setting, then change the map, the people, the prices, the powers, the planet or the sky. This is the heat vision from Campina do Poente, above, straight from [`filho-do-poente/pack.json`](scenarios/packs/filho-do-poente/pack.json):

```json
{
  "Id": "olhar-de-brasa", "Source": "sangue do poente", "Mode": "Active", "Reliability": "Guaranteed",
  "Effects": ["combat.beam:calor:70:26"], "Costs": ["energy.spend:12"],
  "IntrinsicVulnerabilities": ["caco-do-poente:3"], "Manifestations": ["força que não é daqui"],
  "Cast": {"EffectId": "olhar-feixe", "WindupMs": 250, "DurationMs": 900, "CooldownMs": 1500},
  "Energy": {"Max": 1, "MasteryPerUse": 1}
}
```

It has a cost, a cooldown, practice that improves it, a shard that weakens him, and a visible sign the town can react to. Packs combine the effects the engine already knows; a brand-new kind of effect still needs code. A complete fifth world, ready to paste, is in [hero-packs.md](docs/domain/hero-packs.md), and the file format is in [packs.md](docs/domain/packs.md).

## How it works
<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/engine-diagram-dark.svg"><img alt="World data enters a deterministic engine, the only part that writes the world. The Godot client sends orders and shows the result. An optional language model proposes words that the engine checks, and cannot write to the world." src="docs/media/engine-diagram-light.svg" width="100%"></picture></p>

- **Same seed, same world.** Run the same scenario for the same time and you get a byte-identical world, checked by hash. The baseline is 100 people in a village for 100 years.
- **Everything has a cause.** Prices, marriages, migrations and new towns come out of the simulation, and an event log records why. Nobody writes the plot.
- **You can open a mind.** Pick a person and see what they noticed, how they weighed it and what they chose.
- **The language model only talks.** Connect one and people answer in their own words, from what they know. Leave it out and they still talk. Either way, [it never writes to the world](rules/llm-boundary.md).

## Play
**[Download the latest build](https://github.com/AlanEdward19/LivingWorld/releases/latest)** for Windows, Linux or macOS. Unzip it and open the game. The world server is inside and starts by itself, so there is nothing else to install. Your worlds are stored outside the game folder and stay there when you update.

The build is not signed yet, so your system warns you the first time. **Windows:** open `LivingWorld.exe`, then choose *More info* and *Run anyway*. **macOS:** move `LivingWorld.app` to Applications and try to open it. If macOS blocks it, right-click the app and choose *Open*, or allow it in *System Settings › Privacy & Security*. **Linux:** run `LivingWorld.x86_64`.

Click a person to meet them, press **I** to become them, **F1** for every shortcut. The game's interface is in Portuguese for now. More: [first run](client/godot/README.md), [controls](client/godot/docs/controles.md), [server and AI conversations](docs/server.md).

**Run it from source.** Install the [.NET 10 SDK](https://dotnet.microsoft.com/download), [Godot 4.7](https://godotengine.org/download) and, on Windows, [Git](https://git-scm.com/) (for Git Bash).

```bash
git clone https://github.com/AlanEdward19/LivingWorld && cd LivingWorld
bash scripts/play.sh      # starts the world and opens the game
```

Or double-click `Jogar.cmd` on Windows, `Jogar.command` on macOS. Changing the code? `bash scripts/verify.sh` is the gate and must exit 0; every other command is in [scripts](scripts/README.md).

## What's next
<p align="center"><img alt="The sky splits into glowing violet cracks and another universe's city towers hang through them, above a village house" src="docs/media/colliding-universes.webp" width="100%"><br><sub>In development, not in <code>main</code> yet: two universes collide, seen from the street.</sub></p>

- **Colliding universes.** Another world breaks through the sky, and both sides live with the outcome ([#691](https://github.com/AlanEdward19/LivingWorld/issues/691), [#912](https://github.com/AlanEdward19/LivingWorld/issues/912)).
- **Time travel you live through.** Today it is a menu command that opens a new branch and leaves the original untouched. It is being redesigned as part of play ([#695](https://github.com/AlanEdward19/LivingWorld/issues/695)).
- **Deeper civilizations.** Culture, organizations, government, law and diplomacy ([#111](https://github.com/AlanEdward19/LivingWorld/issues/111)).

**Rough edges in this build.** The first time you enter a world the picture can freeze for about three seconds ([#1389](https://github.com/AlanEdward19/LivingWorld/issues/1389)). NPC speedsters still walk to visits and shops ([#1397](https://github.com/AlanEdward19/LivingWorld/issues/1397)). Nobody runs up walls or across water yet ([#1361](https://github.com/AlanEdward19/LivingWorld/issues/1361)).

Phases and acceptance criteria live in the [ROADMAP](ROADMAP.md). Game captures come from development builds and may run slightly ahead of `main`.

## Contributing
Issues and pull requests are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md), open an issue before a big idea, and report vulnerabilities privately ([SECURITY.md](SECURITY.md)). Internal docs are written in Portuguese: [domain](docs/README.md) · [decisions](docs/adr/) · [engine rules](rules/) · [scripts](scripts/README.md) · [AI agents](AGENTS.md).

## License
All rights reserved ([LICENSE](LICENSE)). The code is public to read; copying, modifying or distributing it requires written permission from the author.

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/logo-dark.svg"><img alt="Living World" src="docs/media/logo-light.svg" width="260"></picture></p>
