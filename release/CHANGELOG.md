# Changelog

## 0.1.1
- Store: `buy silver bar 1,000 3` (a number with a comma, then how many) now buys three $1,000 bars. "silver bar" and "silver bars"
  both work, and so do values in words (`buy silver bar ten thousand`).
- With Store Sections 0.2.0, SILVER BARS is a section of its own after FUN.
- The developer self-test now also takes pictures of the bars, held bars, their icons and the store page.

## 0.1.0
- First version: five silver bars ($1, $10, $100, $1,000, $10,000), each always worth exactly its value, made in code (no outside models), saved with the ship.
- For mods: an API to pay out in bars instead of editing credits: split an amount into bars, spawn bars anywhere (host), or owe an amount that the dropship brings at the Company (saved, in several drops of at most 20 bars when it's big, with the caller's message and a "Delivered" tip when it's all there).
- The bars are in the terminal store at face value, never on sale (`buy silver 1000`, `buy silver 1k`), in their own SILVER BARS section with Store Sections 0.1.1.
- Settings: `Delivery/PiecesPerDrop`, `Store/Enabled`, `Store/PriceMultiplier`, and `Moons/AddToMoonLoot` (off) with `Moons/Bars` and `Moons/Rarity`.
