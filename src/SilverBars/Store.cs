using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;
using UnityEngine;

namespace SilverBars
{
    /// <summary>The bars in the terminal store (the owner, 2026-12-13: "buy silver bars from the console (they get their own section in the
    /// store) and have them delivered"). Added the way the game's own store items are: to Terminal.buyableItemsList, with a buy keyword, a
    /// confirm node and an info node, so the game's own order and dropship deliver them. Price = value × Store/PriceMultiplier (1 by default,
    /// so buying and selling again never makes money: the Company pays at most 100%). Never on sale.
    /// Keywords: silverone, silverten, silverhundred, silverthousand, silvertenthousand; typed "silver 1000", "silver bar $1,000",
    /// "silver 1k" or "silver10k" is read as one of them (the game reads the first number in a command as the amount, so the keywords
    /// can't have digits). With Store Sections installed, the bars are its section SILVER BARS.</summary>
    [HarmonyPatch]
    internal static class Store
    {
        internal const string SectionsGuid = "nine78.storesections";
        static readonly Dictionary<int, string> words = new Dictionary<int, string>
        { [1] = "silverone", [10] = "silverten", [100] = "silverhundred", [1000] = "silverthousand", [10000] = "silvertenthousand" };
        static readonly Dictionary<int, (TerminalKeyword key, TerminalNode buy, TerminalNode confirm, TerminalNode info)> made = new Dictionary<int, (TerminalKeyword, TerminalNode, TerminalNode, TerminalNode)>();
        static bool sectioned;
        const string SectionName = "SILVER BARS";
        const int SectionOrder = 620;   // Store Sections sorts by this: after its FUN section
        const int FullPrice = 100;      // a sale percentage of 100 is "not on sale"

        static int Price(int v) => Mathf.Max(v, Mathf.RoundToInt(v * Mathf.Max(1f, Plugin.PriceMultiplier.Value)));

        /// <summary>Patched as a prefix because Terminal.Awake reads the store list (LethalLib adds its items the same way): the bars go
        /// at the end of the list, with their keywords and nodes.</summary>
        [HarmonyPrefix, HarmonyPatch(typeof(Terminal), "Awake"), HarmonyPriority(Priority.Low)]
        static void Add(Terminal __instance)
        {
            if (!Plugin.Enabled.Value || !Plugin.StoreOn.Value) return;
            try
            {
                var all = __instance.terminalNodes?.allKeywords;
                var buy = all?.FirstOrDefault(k => k != null && k.word == "buy");
                var info = all?.FirstOrDefault(k => k != null && k.word == "info");
                var confirm = all?.FirstOrDefault(k => k != null && k.word == "confirm");
                var deny = all?.FirstOrDefault(k => k != null && k.word == "deny");
                var denied = buy?.compatibleNouns?.FirstOrDefault(n => n?.result?.terminalOptions != null && n.result.terminalOptions.Length > 1)?.result.terminalOptions[1].result;
                if (buy == null || info == null || confirm == null || deny == null || denied == null) { Plugin.Log.LogWarning("The terminal isn't as expected: the bars aren't in the store"); return; }
                var list = __instance.buyableItemsList.ToList();
                var keywords = all.ToList();
                var buyNouns = buy.compatibleNouns.ToList();
                var infoNouns = info.compatibleNouns.ToList();
                foreach (var v in Bars.Values.Reverse())
                {
                    var it = Bars.Items[v];
                    it.creditsWorth = Price(v);
                    int index = list.IndexOf(it);
                    if (index < 0) { list.Add(it); index = list.Count - 1; }
                    if (!made.TryGetValue(v, out var m))
                    {
                        m.key = ScriptableObject.CreateInstance<TerminalKeyword>();
                        m.key.name = m.key.word = words[v];
                        m.key.defaultVerb = buy;
                        m.confirm = ScriptableObject.CreateInstance<TerminalNode>();
                        m.confirm.name = "SilverBar" + v + "Bought";
                        m.confirm.displayText = $"Ordered [variableAmount] {it.itemName}. Your new balance is [playerCredits].\n\nOur contractors enjoy fast, free shipping while on the job! Any purchased items will arrive hourly at your approximate location.\r\n\r\n";
                        m.confirm.clearPreviousText = true; m.confirm.maxCharactersToType = 15; m.confirm.playSyncedClip = 0;
                        m.buy = ScriptableObject.CreateInstance<TerminalNode>();
                        m.buy.name = "SilverBar" + v + "Buy";
                        m.buy.displayText = $"You have requested to order {it.itemName}. Amount: [variableAmount].\nTotal cost of items: [totalCost].\n\nPlease CONFIRM or DENY.\r\n\r\n";
                        m.buy.clearPreviousText = true; m.buy.maxCharactersToType = 35;
                        m.buy.isConfirmationNode = true; m.buy.overrideOptions = true;
                        m.info = ScriptableObject.CreateInstance<TerminalNode>();
                        m.info.name = "SilverBar" + v + "Info";
                        m.info.displayText = $"{it.itemName}: a silver bar worth ${v:N0}, always. Sell it at the Company. {(it.twoHanded ? "Heavy: it takes both hands." : "")}\n" +
                            $"To order: BUY SILVER {v} (or SILVER {Short(v)}).\n\n";
                        m.info.clearPreviousText = true; m.info.maxCharactersToType = 25;
                        made[v] = m;
                    }
                    m.confirm.buyItemIndex = index; m.confirm.isConfirmationNode = false; m.confirm.itemCost = it.creditsWorth;
                    m.buy.buyItemIndex = index; m.buy.itemCost = it.creditsWorth;
                    m.buy.terminalOptions = new[] { new CompatibleNoun(confirm, m.confirm), new CompatibleNoun(deny, denied) };
                    // the keyword list is an asset that outlives the scene: add each once
                    if (!keywords.Contains(m.key)) keywords.Add(m.key);
                    if (!buyNouns.Any(n => n?.noun == m.key)) buyNouns.Add(new CompatibleNoun(m.key, m.buy));
                    if (!infoNouns.Any(n => n?.noun == m.key)) infoNouns.Add(new CompatibleNoun(m.key, m.info));
                }
                __instance.buyableItemsList = list.ToArray();
                __instance.terminalNodes.allKeywords = keywords.ToArray();
                buy.compatibleNouns = buyNouns.ToArray();
                info.compatibleNouns = infoNouns.ToArray();
                Section();
            }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't put the bars in the store: " + e); }
        }

        /// <summary>The buy page of the bar worth v (for the self-test).</summary>
        internal static TerminalNode BuyNodeFor(int v) => made.TryGetValue(v, out var m) ? m.buy : null;

        static string Short(int v) => v >= 1000 ? v / 1000 + "K" : v.ToString();

        /// <summary>Patched last, after the game and any mod has set the sales: they never apply to bars.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(Terminal), nameof(Terminal.SetItemSales)), HarmonyPriority(Priority.Last)]
        static void NoSales(Terminal __instance)
        {
            var sales = __instance.itemSalesPercentages; var list = __instance.buyableItemsList;
            if (sales == null || list == null) return;
            for (int i = 0; i < list.Length && i < sales.Length; i++) if (list[i] is Item it && it.spawnPrefab != null && it.spawnPrefab.GetComponent<SilverBar>() != null) sales[i] = FullPrice;
        }

        // "silver 1000", "silver bar 1000", "silver bars $10000", "silver 1,000", "silver 1k", "silver10k", "silver bar ten thousand"
        // (the game takes out punctuation first, so "1,000" is usually "1000" by then; both are read)
        static readonly Regex Typed = new Regex(
            @"\bsilver\s*(?:bars?\s*)?\$?\s*(?:(\d{1,3}(?:,\d{3})+|\d+)\s*(k)?|(ten\s*thousand|one\s*thousand|thousand|one\s*hundred|hundred|ten|one))(?=\s|$)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>Typed text with each bar's name turned into its keyword ("buy silver bar 1,000 3" is "buy silverthousand 3").</summary>
        internal static string Rewrite(string typed)
        {
            if (typed == null || typed.IndexOf("silver", StringComparison.OrdinalIgnoreCase) < 0) return typed;
            return Typed.Replace(typed, m =>
            {
                long n;
                if (m.Groups[3].Success)
                {
                    var w = Regex.Replace(m.Groups[3].Value.ToLowerInvariant(), @"\s+", "");
                    n = w == "tenthousand" ? 10000 : w.EndsWith("thousand") ? 1000 : w.EndsWith("hundred") ? 100 : w == "ten" ? 10 : 1;
                }
                else if (!long.TryParse(m.Groups[1].Value.Replace(",", ""), out n)) return m.Value;
                if (m.Groups[2].Success) n *= 1000;
                return n <= int.MaxValue && words.TryGetValue((int)n, out var k) ? k : m.Value;
            });
        }

        /// <summary>Patched because the game's ParsePlayerSentence reads the typed text through RemovePunctuation first: the bar names
        /// become their keywords there, before the game looks for a keyword.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(Terminal), "RemovePunctuation")]
        static void Words(ref string __result)
        {
            if (Plugin.StoreOn.Value) __result = Rewrite(__result);
        }

        /// <summary>Store Sections (soft): the bars are its section SILVER BARS, added with its Api.AddSection (0.2.0; after FUN) and
        /// filled with Api.SetSection (0.1.1 has only that: the section then comes just above OTHER).</summary>
        static void Section()
        {
            if (sectioned || !BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(SectionsGuid)) return;
            sectioned = true;
            try
            {
                var api = TypeFinder.Find("StoreSectionsMod.Api");
                AccessTools.Method(api, "AddSection", new[] { typeof(string), typeof(string), typeof(int) })?.Invoke(null, new object[] { SectionName, SectionName, SectionOrder });
                var set = AccessTools.Method(api, "SetSection", new[] { typeof(string), typeof(string) });
                if (set == null) { Plugin.Log.LogInfo("Store Sections has no Api.SetSection (0.1.1 or later has it): the bars are in its OTHER section"); return; }
                foreach (var v in Bars.Values) set.Invoke(null, new object[] { Bars.Items[v].itemName, SectionName });
            }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't give the bars their Store Sections section: " + e.Message); }
        }
    }
}
