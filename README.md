# Silver Bars

A BepInEx plugin for Lethal Company v81: **pay players out in silver bars instead of editing the crew's credits.** Changing
`groupCredits` from a mod is easy to get wrong (host and guests out of sync, a payment lost or paid twice). A bar is a piece of scrap:
the crew carries it to the Company and sells it, and the game does the rest. Five bars, $1, $10, $100, $1,000 and $10,000, always
worth exactly their value, whatever other mods do to scrap values. Amounts are paid with the fewest bars, largest first.

This page is for developers and modders; players want the [store page](release/README.md).

- **Changelog:** [release/CHANGELOG.md](release/CHANGELOG.md). **Licence:** GPL-3.0, [LICENSE](LICENSE).
- Plugin GUID `nine78.silverbars`, version 0.1.7. Hard dependency: BepInEx 5. Soft: LethalConfig, Store Sections 0.2.0 (the bars'
  own store section), DawnLib (its save keeps the bars).
- **Every player needs it** (the bars are network objects, and the store list must match).
- **Status: pre-release.** Built and checked in code; not run in the game yet.

## The API

```csharp
[BepInDependency(SilverBars.Plugin.Guid)]   // hard dependency: call it directly
public class MyPlugin : BaseUnityPlugin { }

// host: owe 2500 at the Company; it comes by dropship on the next landing there (saved with the game)
SilverBars.Api.DeliverAtCompany(2500, reason: "bounty", header: "Bounty paid", message: "The Company thanks you for the Thumper.");

// host: 340 in bars right here, now (3 x $100, 4 x $10)
var bars = SilverBars.Api.Spawn(340, enemy.transform.position, RoundManager.Instance.spawnedScrapContainer, inside: true);
```

All in `SilverBars.Api` (`src/SilverBars/Api.cs`; the package ships `SilverBars.xml` with the same docs for your editor):

| Member | What it does |
|---|---|
| `IReadOnlyList<int> Denominations` | 10000, 1000, 100, 10, 1 |
| `(int denomination, int count)[] Split(int value)` | The bars for an amount, largest first: 12345 → 1×10000, 2×1000, 3×100, 4×10, 5×1 |
| `bool IsSilverBar(GrabbableObject)`, `int DenominationOf(GrabbableObject)` | Is it a bar, and its value (0 if not) |
| `Item ItemFor(int denomination)` | The bar's game `Item` |
| `GrabbableObject SpawnBar(int denomination, Vector3 pos, Transform parent = null, bool inside = false)` | Host: one bar, for everyone. `parent` defaults to `StartOfRound.propsContainer` |
| `List<GrabbableObject> Spawn(int value, Vector3 pos, Transform parent = null, bool inside = false, float spread = 0.4f)` | Host: an amount as bars, all this frame |
| `void DeliverAtCompany(int value, string reason = null, string header = null, string message = null)` | Host: owed at the Company (below) |
| `int Owed`, `int OwedFor(string reason)` | Host: owed now, in all or under your reason |
| `event Action<int> Delivered` | Host: a drop of a Company delivery is out (its worth) |

Spawning and owing throw `InvalidOperationException` on a guest. For a soft dependency, find `SilverBars.Api` with
`AccessTools.TypeByName` and call it by reflection.

### Deliveries at the Company (`Delivery.cs`)

The owner (2026-12-13): "Silver bars mod should also have a public method to get bars delivered to the company, so other mods don't
have to handle that either". It was Extermination Crew's full-clear delivery (0.4.18-0.4.22).

- Everything owed, from every mod, waits in one queue, saved in the save file (`SilverBars_Owed`, written with the game's own save
  in orbit; read the first time anything asks, so a mod can owe before the game has loaded). Lost only when the crew is fired.
- At the Company, with something owed and no store order coming, the dropship comes on the game's own timer (20 s for the first
  order, then 40 s) and everything owed goes aboard. When its doors open, the total is split into bars largest first; at most
  `Delivery/PiecesPerDrop` (20) bars come in this drop, 5 a frame within 8 ms. The rest stays owed (by caller, in order) and the
  dropship comes again. If the dropship leaves unopened, or the ship leaves the Company, it all waits for the next one; a bar that
  fails to spawn is owed again.
- Tips (the game's own `HUDManager.DisplayTip`, sent to every guest as the named message `SilverBars.Tip`): on the first drop,
  each caller's `message` with its `header` (only the newest message per `reason`); after the last drop, "Delivered: N bars worth
  $P, in D drops." under the first caller's header (default "Silver bars").
- Logged: `$X in silver bars owed at the Company (reason)`, `The dropship brought N silver bars worth $P: 3 x $1000 (drop 1, the last)`.

### Keeping the value (`Bars.cs`, `SilverBar`)

A bar's value is its denomination. On every machine, each frame and right after any `SetScrapValue`, a bar not worth its
denomination is set back (the item and its scan node), and the first few times are logged. Only bars: nothing else's value is read
or changed. So scrap multipliers, value mods (Monitor Label Continued's `SetScrapValue` patch, ...) and the game's own load all
end with the bar at its value. No network message is needed: every machine knows a bar's value from its kind.

### The bars

Built in code at start-up (no asset bundle, no model from anywhere else): a cast-ingot mesh (a box narrower on top), bigger for
bigger values; the $10,000 one is a stack of six bars. The material is the game's own lit material (copied from the vanilla Gold
bar's, or HDRP/Lit) made silver and metallic; sounds and hold animations from the Gold bar (and the Large axle for the two-handed
ones); the inventory icon is drawn in code
(a silver ingot filling the frame, outlined, with the value in a 5x7 pixel font).
Since 0.1.3 the material is a grey silver (base 0.74/0.76/0.79, metallic 0.6, smoothness 0.55: brushed metal without a reflection
probe; fully metallic showed black, 0.1.2's lighter one white) with a very faint emissive glow (0.025, exposure weight 0) for the dark. Pose (`Bars.Fit`, at the first `StartOfRound.Awake`):
each bar copies `restingRotation`, `rotationOffset`, `positionOffset` and `floorYOffset` from the game's Gold bar (two-handed bars: the
Cash register, else the V-type engine, else the Large axle), and its mesh is turned so that in that item's resting pose the bar lies flat
with its length along the item's longest side (measured from its meshes); one-handed bars take the Gold bar's other flat side as their
length (0.1.3), so they lie across the hand as the Gold bar does. Logged as `<bar>: posed like the <item> (...)`. Each bar has its own `Item` and network prefab with a fixed `GlobalObjectIdHash`
(0x53564230 + index), added to `allItemsList` (the game's save) and to DawnLib under `silverbars:silver_bar_<value>`.

| Item name | Size (m) | Weight | Hands |
|---|---|---|---|
| Silver bar $1 | 0.15 × 0.04 × 0.07 | 2 lb | one |
| Silver bar $10 | 0.21 × 0.05 × 0.09 | 4 lb | one |
| Silver bar $100 | 0.30 × 0.075 × 0.135 | 9 lb | one |
| Silver bar $1,000 | 0.48 × 0.12 × 0.21 | 22 lb | two |
| Silver bars $10,000 | six bars, 0.40 × 0.30 × 0.54 | 60 lb | two |

The $10,000 item is "Silver bars" (plural) because it is a stack; the others are "Silver bar". Typing either works in the store.

They never spawn on moons unless a pack turns on `Moons/AddToMoonLoot`.

### The store (`Store.cs`)

The owner: "The mod should also allow you to buy silver bars from the console (they get their own section in the store) and have them
delivered, if you wanted to for any reason". In a `Terminal.Awake` prefix (as LethalLib adds store items) the bars go at the end of
`buyableItemsList` with a buy keyword, confirm and info nodes, so the game's own order and dropship bring them. Price = value ×
`Store/PriceMultiplier` (1): buying and selling again never makes money. `SetItemSales` postfix: bars are always at 100%.
Keywords `silverone`, `silverten`, `silverhundred`, `silverthousand`, `silvertenthousand` (the game reads the first number in a
command as the amount, so keywords can't have digits); a `RemovePunctuation` postfix (`Store.Rewrite`) turns what's typed into them:
`silver` or `silver bar` or `silver bars`, an optional `$`, then the value as digits (`1000`, `1,000`), with `k` (`1k`, `10k`), or in
words (`one`, `ten`, `hundred`, `thousand`, `ten thousand`). So `buy silver bar 1,000 3` buys three $1,000 bars and
`buy silver bars 10000` one stack. With Store Sections 0.2.0 the bars get their own section, added with
`StoreSectionsMod.Api.AddSection("SILVER BARS", "SILVER BARS", 620)` (after FUN and PEGASUS at 610) and filled with `Api.SetSection`; with 0.1.1 only
`SetSection` exists and the section comes just above OTHER; without Store Sections they're together at the end of the list.

### Settings (`BepInEx/config/nine78.silverbars.cfg`, or LethalConfig)

| Setting | Default | |
|---|---|---|
| `General/Enabled` | true | Off: no Company deliveries, no store; existing bars stay and keep their value |
| `Delivery/PiecesPerDrop` | 20 | Bars per dropship run (5-200), host |
| `Store/Enabled` | true | The bars in the store (every player the same) |
| `Store/PriceMultiplier` | 1.0 | Price = value × this (1-10) |
| `Moons/AddToMoonLoot` | false | Bars as scrap on moons |
| `Moons/Bars` | 1, 10, 100 | Which, when on |
| `Moons/Rarity` | 3 | Their weight in each moon's scrap list |

## Patched game methods

All Harmony patches, by file. Nothing else in the game is changed.

| Method | Patch | Why |
|---|---|---|
| `GameNetworkManager.Start` | postfix (`Bars.AddPrefabs`) | The five network prefabs are added once the network manager exists |
| `StartOfRound.Awake` | postfix (`Bars.AddItems`) | The bars join `allItemsList` (the save), take the Gold bar's look and sounds, and the moons' loot if asked |
| `GrabbableObject.SetScrapValue` | postfix (`Bars.AfterSetValue`) | A bar takes its own value back at once |
| `StartOfRound.Start` | postfix (`Delivery.Started`) | Host reads what the save owes; guests listen for the host's tips |
| `StartOfRound.OnDestroy` | prefix (`Delivery.Stopped`) | The lobby is over: what's owed in memory is cleared |
| `GameNetworkManager.SaveGame` | postfix (`Delivery.Save`) | What's owed is written with the game's own save (host, in orbit) |
| `StartOfRound.ResetShip` | postfix (`Delivery.Fired`) | Fired: what's owed is lost |
| `ItemDropship.Update` | postfix (`Delivery.Timer`) | Runs the dropship's timer at the Company when only bars are owed |
| `ItemDropship.LandShipOnServer` | postfix (`Delivery.Landing`) | Everything owed goes aboard |
| `ItemDropship.OpenShipDoorsOnServer` | prefix and postfix (`Delivery.Opening`, `Delivery.Opened`) | The bars come out when the doors really open |
| `ItemDropship.ShipLeave` | postfix (`Delivery.Left`) | An unopened dropship's bars are owed again |
| `Terminal.Awake` | prefix, low priority (`Store.Add`) | The bars, their keywords and pages go into the store |
| `Terminal.SetItemSales` | postfix, last (`Store.NoSales`) | Bars are never on sale |
| `Terminal.RemovePunctuation` | postfix (`Store.Words`) | What's typed ("silver bar 1,000") becomes the bar's keyword |

`SilverBar` (a `PhysicsProp`) overrides `Start` and `Update` to keep its value.

## Files

`Plugin.cs` settings; `Bars.cs` the items, their look and value; `Delivery.cs` the Company deliveries and tips; `Store.cs` the
store; `Api.cs`; `Dawn.cs` DawnLib; `LethalConfigSupport.cs`; `SelfTest/DeliveryTest.cs` (Debug builds only).

## Building

`python -I tools/package_release.py` builds Release and makes `release/Silver_Bars-<version>.zip`. Override `GameManaged`,
`Profile` (a profile with BepInEx) and `LethalConfigDll` for your machine. `tools/make_icon.py` draws the icon.

## Testing

Debug build, `--sb-delivery-test` as host with the harness landing at the Company: owes $34,567 (25 bars, two drops) and checks the
store, the drops, the exact sum and bar counts, the value kept after another mod changes it, the tips, a grab, and the save. Lines
`SVB PASS` / `SVB FAIL`, last line `SVB RESULT ...`. Not run yet.
