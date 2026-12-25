# Changelog

## 0.1.7
- Code clean-up; no change in behaviour.

## 0.1.6
- Loads faster in big packs. Looking up other mods' types no longer searches every type of every loaded mod each time.

## 0.1.5
- Held, the $1, $10 and $100 bars are tipped a little toward you, so their thickness shows (flat on, they looked like thin tiles).

## 0.1.4
- Held, the $1, $10 and $100 bars show their long side across your view, like the Gold bar, instead of their end.
- The $1,000 bar lies flat on the floor on its wide face (it stood on its end). It is held as before.

## 0.1.3
- The $1, $10 and $100 bars are held lying across your hand, the way the Gold bar is, instead of upright like a stick.
- A greyer, brushed silver with real metal shading (it looked almost pure white under a light), and only a very faint glow in the dark.

## 0.1.2
- The bars lie flat on the floor (the $10,000 one as a stack), and are held the way the game's own Gold bar is; the two-handed $1,000 bar and $10,000 stack are carried in front of you like the game's big scrap (before, the $1,000 bar couldn't be seen in your hands).
- A bright, clearly silver metal that you can still see in the dark, with a faint glow.
- New inventory icons: a big silver bar (or the stack) with its value on it ($1, $10, $100, $1k, $10k).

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
