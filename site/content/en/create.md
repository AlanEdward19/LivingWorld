title: Build your own world
nav: Create a world
desc: A shell picks someone, and water starts to obey. That is one JSON file, and you can write yours without programming.
---
## What a pack is

A pack is a file that adds content to a world when it is created. It can bring objects, trades, climate, a solar system or powers, with the effects and shapes that go with them. Packs do not carry a map or a population. Those belong to the place you choose in **Free world**.

A pack combines the effects the engine already knows. A completely new kind of effect still needs code.

![A man stands a few steps from a fighter wrapped in flames, on an ordinary street](media:neighbor.webp "One of them came out of a JSON file with a gift. The other has to live next door.")

## Your first pack

This one is about a shell that chooses someone. Water obeys that person, and a high tide changes their body.

1. Create `packs/guarda-da-mare/pack.json` in the game's data folder: `%APPDATA%\LivingWorld` on Windows, `~/Library/Application Support/LivingWorld` on macOS, `~/.local/share/LivingWorld` on Linux.
2. Paste the complete file from the [hero packs guide](repo:docs/domain/hero-packs.md). It is written in Portuguese, but the JSON works as it is.
3. Open the game, choose **Free world** and mark the pack in the first step. Only packs you installed are listed there.
4. Create the world and enter someone from the oldest family. The shell reaches them at the first full hour, so speed up time.
5. Press **R** to put a power in your hand, then click to use it.

## Anatomy of a power

This is the water spear from that file:

```
{ "Id": "lanca-de-agua", "Source": "concha", "Mode": "Active", "Reliability": "Guaranteed",
  "Effects": ["combat.projectile:agua:28:35:12"],
  "Costs": ["energy.spend:6"],
  "Manifestations": ["água que obedece"],
  "Energy": { "Max": 1, "MasteryPerUse": 2 },
  "Cast": { "EffectId": "agua-voa", "WindupMs": 200, "DurationMs": 500, "CooldownMs": 800 } }
```

| Field | What it decides |
|---|---|
| `Source` | Where the power comes from. Any text you like |
| `Mode` | Always on, or used on purpose |
| `Effects` | What it does, from the list the engine knows |
| `Costs` | What each use takes away |
| `Manifestations` | What other people see, so a culture can react to it |
| `Energy` | The reserve, and how much practice each use gives |
| `Cast` | Preparation, duration and rest, and which visual effect plays |

## Making it a story

| You want | Use |
|---|---|
| Someone to receive the power | An object in `Origins.Artifacts` |
| A rival by blood | `Genetics` in the power, with a low frequency |
| A place that changes the people near it | `Origins.Emitters` and `Origins.Exposures` |
| A weak point | `IntrinsicVulnerabilities` |
| A form that must be earned | `Forms` with `Learn`: training, emotion or contact |
| A town that reacts | `CulturalResponses` |

## Give a power to anyone

This needs no file, and it works in any world, even one that was born without powers.

1. Open someone's sheet and choose **More ▾**, then **Grant power…**. When you are playing a person, the same thing is in the person menu, under **Gain or lose a power…**.
2. Pick one from the list, grouped by type, or search with everyday words. For now the search only understands Portuguese, even with the game in English: try "voar" (fly) or "correr" (run). The list brings together the powers of every pack and the ones you made, and says what each one does, what it costs and what weakens it.
3. Say where it came from: birth, an accident, an object, training or another world. The person remembers it, and whoever was close may have seen it.

**Create a new power…** opens the power maker right there. It starts with **What does it do?**, shows the power as you change it, and lets you try it with your own hands. When you create a person from scratch you can choose powers too, in an optional step.

## Check it without opening the game

This loads the pack, runs one day and prints the result. A pack with a mistake is refused, with the name of the field that is wrong.

```
dotnet run --project src/LivingWorld.Workers -- pack-hash scenarios/default.json 24 path/to/pack.json
```

## Full reference

- [Pack format](repo:docs/domain/packs.md): every rule and limit
- [Worlds with powers](repo:docs/domain/hero-packs.md): the four ready-made worlds and a fifth one, complete
- [The packs that come with the game](repo:scenarios/packs)
- [Writing a whole period](repo:docs/domain/period-authoring.md)

These documents are in Portuguese.
