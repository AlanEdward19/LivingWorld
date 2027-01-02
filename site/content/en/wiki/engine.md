title: Engine and AI
nav: Engine and AI
desc: One engine is the only thing that can change the world. An optional language model may talk about it, and that is all it may do.
---
## Three parts

- **World data:** the map, the people, the objects and the rules, in JSON files.
- **The engine:** written in .NET. It runs time, decides what happens and saves it.
- **The game:** made in Godot. It draws what the engine reports and sends back what you want to do.

## Same seed, same world

All chance comes from the world's seed. Run the same scenario for the same time and you get exactly the same world, checked byte by byte. The reference test is 100 people in a village for 100 years.

This makes strange stories traceable. When something surprising happens, it can be run again and followed back to its cause.

![A giant globe on top of a newspaper tower, among skyscrapers with lit windows](media:globe.webp "Run the same world twice and the same people end up behind these windows.")

## What the language model may do

It may put words in a person's mouth, suggest an intention from a closed list and retell something that already happened. It receives only what that person knows.

It may not create, kill or move anyone, change a price or state a fact the engine does not know. Every answer is checked before it is used, and a bad one is replaced by the engine's own reply.

## Talking through Claude

People can answer you through your own Claude account. Open **Claude account** on the title screen or in **Options > General**, paste an API key you created and choose a model and a daily spending limit. Usage is billed to you, and the key is never written to a save or a log. On Windows the key is kept in the system's credential store. On macOS and Linux it lasts until you close the game. The account only answers whoever opened the game on that computer; anyone else talks by the rules. The town chronicles can use it too, if you turn that on and play in Portuguese. The [server guide](repo:docs/server.md) has the details, in Portuguese.

## More

In Portuguese: [determinism](repo:rules/simulation-determinism.md), [language model limits](repo:rules/llm-boundary.md), [decision records](repo:docs/adr). The [contributing guide](repo:CONTRIBUTING.md) is in English.
