# Silver Bars

![Lethal Company: made for v81](https://img.shields.io/badge/Lethal%20Company-made%20for%20v81-3f9b57?style=flat-square&labelColor=1d1f24)
[![needs: BepInEx 5](https://img.shields.io/badge/needs-BepInEx%205-3f9b57?style=flat-square&labelColor=1d1f24)](https://thunderstore.io/c/lethal-company/p/BepInEx/BepInExPack/)
![status: pre-release](https://img.shields.io/badge/status-pre--release-3f9b57?style=flat-square&labelColor=1d1f24)
[![licence: GPL-3.0](https://img.shields.io/badge/licence-GPL--3.0-3f9b57?style=flat-square&labelColor=1d1f24)](https://github.com/9-7-8/LC_SilverBars/blob/HEAD/LICENSE)

Silver bars for Lethal Company v81, worth $1, $10, $100, $1,000 and $10,000. They are real scrap: carry them back and sell
them at the Company. A bar is always worth exactly its value, whatever your other mods do to scrap values.

## What you get

- **Rewards paid in bars.** Mods that reward your crew can pay in silver bars instead of changing your credits directly. Big
  rewards come down on the dropship at the Company, over several drops if it is a lot, with a message when it is all there.
  What you are owed is saved with the game and is lost only if the crew is fired.
- **Bars in the store.** Buy them at the terminal (`buy silver bar 1000`, `buy silver bars 10,000`, `buy silver 1k 3`) and the
  dropship brings them. They cost what they are worth and are never on sale, so buying and selling makes no money.
- **Five sizes.** Silver bar $1, $10, $100 and $1,000, and Silver bars $10,000: from a small one-handed ingot (2 lb) to a
  two-handed stack of six (60 lb).
- **Their own store section** when Store Sections is installed.

## What it needs

- Lethal Company v81 and BepInEx 5.
- **Every player needs it.**
- Optional: [LethalConfig](https://thunderstore.io/c/lethal-company/p/AinaVT/LethalConfig/) (settings in game), Store Sections
  0.2.0 (the store section), DawnLib (its save keeps the bars).

## Settings

In `BepInEx/config/nine78.silverbars.cfg`, or in game with LethalConfig.

| Setting | Default | What it does |
|---|---|---|
| `General/Enabled` | true | Off: no Company deliveries and no store. Bars you already have stay and keep their value |
| `Delivery/PiecesPerDrop` | 20 | Bars per dropship run (5 to 200). The host's setting counts |
| `Store/Enabled` | true | The bars in the store. Every player must use the same value |
| `Store/PriceMultiplier` | 1.0 | Price = value times this (1 to 10) |
| `Moons/AddToMoonLoot` | false | Bars as scrap on moons |
| `Moons/Bars` | 1, 10, 100 | Which bars, when that is on |
| `Moons/Rarity` | 3 | How often, when that is on |

## Install

Download the zip from [Releases](https://github.com/9-7-8/LC_SilverBars/releases) and import it in your mod manager, or copy its
`BepInEx` folder into the game folder.

## Known limits

- Bars never turn up on moons unless `Moons/AddToMoonLoot` is switched on.
- Only the host can owe or spawn bars; a mod that tries on a guest gets an error.

## Testing

Pre-release. It has an automated self-test for the host (deliveries, the store, the value kept, the save). It has not yet been
played with a second player.

## For modders

A small public API pays a crew in bars or has them delivered at the Company. See [DEVELOPERS.md](DEVELOPERS.md) for the API, how
it works, every game method it patches and how to build it.

## Licence

GPL-3.0, see [LICENSE](LICENSE). The bars, their icons and the mod's icon are made in code; no model or art from anyone else.
