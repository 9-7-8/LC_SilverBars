using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SilverBars
{
    /// <summary>Pay players in silver bars instead of editing the crew's credits (groupCredits): bars are physical scrap the crew carries
    /// back and sells, so nothing has to keep a credit total in sync between players. Five bars: $10,000, $1,000, $100, $10 and $1; a bar is
    /// always worth its own value, whatever other mods do to scrap values. Amounts are split into bars largest first.
    /// <para>Hard-depend on Silver Bars (<c>[BepInDependency(SilverBars.Plugin.Guid)]</c>) to call this directly, or find it by reflection
    /// for a soft dependency. Methods that spawn or owe bars are for the host only; the rest work everywhere.</para></summary>
    public static class Api
    {
        /// <summary>The bars' values, largest first: 10000, 1000, 100, 10, 1.</summary>
        public static IReadOnlyList<int> Denominations { get; } = Array.AsReadOnly(Bars.Values);

        /// <summary>An amount as bars, largest first: 12345 → (10000, 1), (1000, 2), (100, 3), (10, 4), (1, 5). Empty for 0 or less.</summary>
        public static (int denomination, int count)[] Split(int value) => Bars.Split(value).ToArray();

        /// <summary>Is this one of the bars?</summary>
        public static bool IsSilverBar(GrabbableObject item) => item is SilverBar;

        /// <summary>A bar's value (its denomination), or 0 for anything that isn't a bar.</summary>
        public static int DenominationOf(GrabbableObject item) => item is SilverBar b ? b.Denomination : 0;

        /// <summary>The game Item of a bar (1, 10, 100, 1000 or 10000), or null.</summary>
        public static Item ItemFor(int denomination) => Bars.Items.TryGetValue(denomination, out var it) ? it : null;

        /// <summary>Host: one bar of this denomination at a position, for everyone. <paramref name="parent"/> defaults to the ship's props
        /// container (StartOfRound.propsContainer); pass RoundManager.spawnedScrapContainer for scrap that belongs to the moon, and
        /// <paramref name="inside"/> = true inside the facility.</summary>
        /// <exception cref="ArgumentException">Not a denomination.</exception>
        /// <exception cref="InvalidOperationException">Not the host.</exception>
        public static GrabbableObject SpawnBar(int denomination, Vector3 position, Transform parent = null, bool inside = false)
            => Bars.Spawn(denomination, position, parent, inside);

        /// <summary>Host: an amount as bars (largest first), around a position, for everyone, all in this frame. For big amounts at the
        /// Company, <see cref="DeliverAtCompany"/> spreads them over frames and drops instead.</summary>
        /// <param name="value">The amount; the bars add up to exactly this.</param>
        /// <param name="position">Where they land; each is moved up to <paramref name="spread"/> metres to the side.</param>
        /// <param name="parent">As in <see cref="SpawnBar"/>.</param>
        /// <param name="inside">Inside the facility.</param>
        /// <param name="spread">How far apart they may land, in metres.</param>
        /// <returns>The bars spawned.</returns>
        public static List<GrabbableObject> Spawn(int value, Vector3 position, Transform parent = null, bool inside = false, float spread = 0.4f)
        {
            var list = new List<GrabbableObject>();
            foreach (var v in Bars.Pieces(value))
            {
                var at = position + new Vector3(UnityEngine.Random.Range(-spread, spread), 0f, UnityEngine.Random.Range(-spread, spread));
                list.Add(Bars.Spawn(v, at, parent, inside));
            }
            return list;
        }

        /// <summary>Host: owe an amount, delivered as bars by the dropship the next time the crew lands at the Company. Saved with the game
        /// and added to anything else owed (from any mod); a big amount comes in several drops (Delivery/PiecesPerDrop bars each) and
        /// whatever hasn't come when the ship leaves comes on the next visit. Lost only if the crew is fired.</summary>
        /// <param name="value">The amount.</param>
        /// <param name="reason">Your own label, to find your amount again with <see cref="OwedFor"/> (e.g. "full clear").</param>
        /// <param name="header">The tip's title for your message and for the "Delivered" tip (default "Silver bars").</param>
        /// <param name="message">Shown to everyone when the first drop with your amount opens (e.g. "Thank you for clearing Rend!"). If
        /// several amounts with the same reason come together, only the newest one's message is shown.</param>
        /// <exception cref="InvalidOperationException">Not the host.</exception>
        public static void DeliverAtCompany(int value, string reason = null, string header = null, string message = null)
            => Delivery.Add(value, reason, header, message);

        /// <summary>Host (0 on a guest): everything owed at the Company now, from every mod (including bars on a dropship that hasn't opened yet).</summary>
        public static int Owed { get { if (!Host) return 0; Delivery.EnsureLoaded(); return Delivery.Total; } }

        /// <summary>Host (0 on a guest): what's owed now under one reason.</summary>
        public static int OwedFor(string reason) { if (!Host) return 0; Delivery.EnsureLoaded(); return Delivery.OwedFor(reason); }

        static bool Host => Unity.Netcode.NetworkManager.Singleton != null && Unity.Netcode.NetworkManager.Singleton.IsServer;

        /// <summary>Host: a drop of a Company delivery is out of the dropship; its worth in bars.</summary>
        public static event Action<int> Delivered;

        internal static void RaiseDelivered(int worth)
        {
            if (Delivered == null) return;
            foreach (Action<int> d in Delivered.GetInvocationList())
                try { d(worth); } catch (Exception e) { Plugin.Log.LogWarning($"A mod's Delivered handler failed: {e}"); }
        }
    }
}
