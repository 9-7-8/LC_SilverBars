using System.Collections;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SilverBars
{
    /// <summary>Silver Bars: scrap that pays out. Five bars ($1, $10, $100, $1,000, $10,000) that keep their value whatever other mods do
    /// to scrap values, a public API for other mods to pay players in bars (spawned where they want, or delivered by the dropship at
    /// the Company), and the bars in the terminal store at face value. The owner's words (2026-12-13): "The point of the silver bars mod is
    /// to provide a better way to do payouts in game which doesn't require touching the exact credit amount, which can be buggy."</summary>
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(LethalConfigSupport.Guid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(Store.SectionsGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(Dawn.Guid, BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        /// <summary>The plugin's GUID, for [BepInDependency].</summary>
        public const string Guid = "nine78.silverbars";
        /// <summary>The plugin's name as BepInEx shows it.</summary>
        public const string Name = "Silver Bars";
        /// <summary>The plugin's version.</summary>
        public const string Version = "0.1.7";
        internal const string Description = "Silver bars worth $1 to $10,000 that keep their value: other mods can pay out in bars, and the store sells them at face value.";
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> Enabled, StoreOn, MoonLoot;
        internal static ConfigEntry<float> PriceMultiplier;
        internal static ConfigEntry<int> PiecesPerDrop, MoonRarity;
        internal static ConfigEntry<string> MoonBars;

        void Awake()
        {
            Log = Logger;
            Enabled = Config.Bind("General", "Enabled", true,
                "The bars keep their value (another mod that changes a bar's value is undone), and other mods' deliveries come at the Company. " +
                "Off: bars still exist (saved bars stay), but they don't come by dropship and the store doesn't sell them.");
            PiecesPerDrop = Config.Bind("Delivery", "PiecesPerDrop", 20, new ConfigDescription(
                "The most bars one dropship brings to the Company. A bigger delivery comes in several drops, one after the other while you're at the Company; " +
                "what hasn't come when the ship leaves comes on the next visit. The host's setting counts.", new AcceptableValueRange<int>(5, 200)));
            StoreOn = Config.Bind("Store", "Enabled", true,
                "Sell the five bars in the terminal store (BUY SILVER 1000, BUY SILVER 1K). Every player needs the same setting: the store list is the same on every machine.");
            PriceMultiplier = Config.Bind("Store", "PriceMultiplier", 1f, new ConfigDescription(
                "A bar's store price is its value times this. At 1 (the default) buying then selling never makes money, since the Company pays at most 100%. " +
                "Sales never apply to bars.", new AcceptableValueRange<float>(1f, 10f)));
            MoonLoot = Config.Bind("Moons", "AddToMoonLoot", false,
                "Let bars be found as scrap on every moon (off by default: they only come from other mods and the store). Restart the game after changing it.");
            MoonBars = Config.Bind("Moons", "Bars", "1, 10, 100", "Which bars can be found on moons, by value (1, 10, 100, 1000, 10000), when AddToMoonLoot is on.");
            MoonRarity = Config.Bind("Moons", "Rarity", 3, new ConfigDescription("The chance weight of each of those bars in every moon's scrap list (a common vanilla scrap is about 30-80).",
                new AcceptableValueRange<int>(1, 100)));

            Bars.Create();
            Dawn.Register();
            var holder = new GameObject("SilverBars.Ticker") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(holder);
            holder.AddComponent<Ticker>();
#if DEBUG
            DeliveryTest.Start(holder);
#endif
            // the three settings that are read each time they're used; the others need a restart
            LethalConfigSupport.TryRegister(Config, Description, Logger, new[] { "General/Enabled", "Delivery/PiecesPerDrop", "Store/PriceMultiplier" });
            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            Log.LogInfo($"{Name} {Version} loaded");
        }
    }

    /// <summary>Runs the waits and the deliveries' frames.</summary>
    internal class Ticker : MonoBehaviour
    {
        static Ticker me;
        void Awake() { me = this; }
        internal static void Run(IEnumerator c) { if (me != null) me.StartCoroutine(c); }
    }
}
