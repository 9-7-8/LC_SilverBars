# Silver Bars

![Lethal Company: made for v81](https://img.shields.io/badge/Lethal%20Company-made%20for%20v81-3f9b57?style=flat-square&labelColor=1d1f24)
[![needs: BepInEx 5](https://img.shields.io/badge/needs-BepInEx%205-3f9b57?style=flat-square&labelColor=1d1f24)](https://thunderstore.io/c/lethal-company/p/BepInEx/BepInExPack/)
![status: pre-release](https://img.shields.io/badge/status-pre--release-3f9b57?style=flat-square&labelColor=1d1f24)
[![licence: GPL-3.0](https://img.shields.io/badge/licence-GPL--3.0-3f9b57?style=flat-square&labelColor=1d1f24)](https://github.com/9-7-8/LC_SilverBars/blob/HEAD/LICENSE)

**Get paid in silver.** Silver bars worth $1, $10, $100, $1,000 and $10,000: real scrap you carry back and sell at the Company.
A bar is always worth exactly its value, whatever your other mods do to scrap.

## Why install it

- **Payouts that can't go wrong.** Mods that reward your crew can pay in bars instead of changing your credits behind your back.
  Big rewards come down on the dropship at the Company, a few drops if it's a lot, with a message when it's all there.
- **In the store.** Buy bars at the terminal (`buy silver bar 1000`, `buy silver bars 10,000`, `buy silver 1k 3`) and the dropship brings them. They cost exactly
  what they're worth and are never on sale, so it's a way to carry savings around, not to print money.
- **Five sizes.** Silver bar $1, $10, $100 and $1,000, and Silver bars $10,000: from a palm-sized ingot up to a two-handed stack of six. The heavier the value, the heavier the bar.
- **Its own store section** with Store Sections installed.

## Good to know

- Needs Lethal Company v81 and BepInEx 5. Every player needs it.
- The bars never turn up on moons unless your pack switches it on (`Moons/AddToMoonLoot`).
- Settings (BepInEx config, or LethalConfig in game): bars per dropship run, the store on or off, the store price (1x by default).
- Rewards you are owed are saved with the game and lost only if the crew is fired.

## Testing

Pre-release. It has an automated self-test for the host. It has not yet been played with a second player.

## For modders

A small public API pays a crew in bars. See the
[developer notes](https://github.com/9-7-8/LC_SilverBars/blob/HEAD/DEVELOPERS.md).

Licence: [GPL-3.0](https://github.com/9-7-8/LC_SilverBars/blob/HEAD/LICENSE).
