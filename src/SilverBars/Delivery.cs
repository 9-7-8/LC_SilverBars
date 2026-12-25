using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace SilverBars
{
    /// <summary>Host: amounts owed by other mods (Api.DeliverAtCompany) wait for the next landing at the Company, then come down on the
    /// store's dropship as bars (the owner, 2026-12-13: "a public method to get bars delivered to the company, so other mods don't have to
    /// handle that either").
    /// - Everything owed comes together, split into bars largest first. At most Delivery/PiecesPerDrop bars a drop: the dropship comes again
    ///   for the rest (the game's own 40 s timer) while the crew is at the Company; what hasn't come when the ship leaves waits for the next visit.
    /// - The bars come out a few a frame, so a big delivery doesn't freeze the game.
    /// - The first drop shows each caller's message (the newest one per reason) to everyone; after the last drop everyone sees
    ///   "Delivered: N bars worth $P, in D drops."
    /// - Saved with the game (in orbit, with the game's own save) under SilverBars_Owed; lost only when the crew is fired, like credits.</summary>
    [HarmonyPatch]
    internal static class Delivery
    {
        internal class Owed { public int Value; public string Reason = "", Header = "", Message = ""; public bool Shown; }

        internal static readonly List<Owed> Queue = new List<Owed>();
        static readonly List<Owed> aboard = new List<Owed>();
        const string SaveKey = "SilverBars_Owed";
        const char F = '\u001f', R = '\u001e';   // the saved text's separators: F between a record's fields, R between records
        static string loadedFor;

        internal const string TipMsg = "SilverBars.Tip";
        internal const string DefaultHeader = "Silver bars";

        // read by the API and the Debug self-test
        internal static int Total => Queue.Sum(o => o.Value) + aboard.Sum(o => o.Value);
        internal static int Aboard => aboard.Sum(o => o.Value);
        internal static bool Delivering, MoreDrops;
        internal static string LastTip;
        internal static readonly List<GrabbableObject> LastDrop = new List<GrabbableObject>(), AllDelivered = new List<GrabbableObject>();
        static int dropsDone, piecesDone, worthDone;
        static string doneHeader;

        static bool IsServer => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
        internal static bool AtCompany => StartOfRound.Instance?.currentLevel != null && StartOfRound.Instance.currentLevel.sceneName == Bars.CompanyScene;

        static string Clean(string s) => (s ?? "").Replace(F, ' ').Replace(R, ' ');

        internal static void Add(int value, string reason, string header, string message)
        {
            if (value <= 0) return;
            if (!IsServer) throw new InvalidOperationException("Only the host can owe a delivery");
            EnsureLoaded();
            Queue.Add(new Owed { Value = value, Reason = Clean(reason), Header = Clean(header), Message = Clean(message) });
            Plugin.Log.LogInfo($"${value} in silver bars owed at the Company{(string.IsNullOrEmpty(reason) ? "" : $" ({reason})")}; ${Total} owed in all");
        }

        internal static int OwedFor(string reason) => Queue.Concat(aboard).Where(o => o.Reason == Clean(reason)).Sum(o => o.Value);

        // ---------------- the save ----------------
        /// <summary>Reads this save file's queue once (any mod may owe something before the game has loaded its save: it's read first).</summary>
        internal static void EnsureLoaded()
        {
            string file = GameNetworkManager.Instance?.currentSaveFileName;
            if (string.IsNullOrEmpty(file) || file == loadedFor) return;
            loadedFor = file;
            Queue.Clear(); aboard.Clear(); MoreDrops = false;
            try
            {
                if (!ES3.KeyExists(SaveKey, file)) return;
                foreach (var rec in (ES3.Load(SaveKey, file, "") ?? "").Split(R))
                {
                    var f = rec.Split(F);
                    if (f.Length < 5 || !int.TryParse(f[0], out int v) || v <= 0) continue;
                    Queue.Add(new Owed { Value = v, Reason = f[1], Header = f[2], Message = f[3], Shown = f[4] == "1" });
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't read the owed silver bars from the save: " + e.Message); }
            if (Queue.Count > 0) Plugin.Log.LogInfo($"${Total} in silver bars waits at the Company");
        }

        /// <summary>Patched because a lobby begins here: the host reads what the save owes, a guest listens for the host's tips.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "Start")]
        static void Started() { loadedFor = null; if (IsServer) EnsureLoaded(); Net.Hook(); }

        /// <summary>Patched because a lobby ends here: nothing owed in it may show up in the next one.</summary>
        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        static void Stopped() { Net.Unhook(); loadedFor = null; Queue.Clear(); aboard.Clear(); MoreDrops = false; Delivering = false; }

        /// <summary>Patched so what's owed is written with the game's own save, in orbit (the only time the game saves the ship).</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(GameNetworkManager), nameof(GameNetworkManager.SaveGame))]
        static void Save(GameNetworkManager __instance)
        {
            if (!IsServer || StartOfRound.Instance == null || !StartOfRound.Instance.inShipPhase) return;
            try
            {
                EnsureLoaded();
                var all = aboard.Concat(Queue).ToList();
                string file = __instance.currentSaveFileName;
                if (all.Count == 0) { if (ES3.KeyExists(SaveKey, file)) ES3.DeleteKey(SaveKey, file); return; }
                ES3.Save(SaveKey, string.Join(R.ToString(), all.Select(o => string.Join(F.ToString(), o.Value.ToString(), o.Reason, o.Header, o.Message, o.Shown ? "1" : "0"))), file);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't save the owed silver bars: " + e.Message); }
        }

        /// <summary>Patched because ResetShip is the game's "fired": what's owed goes with everything else.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.ResetShip))]
        static void Fired() { if (IsServer) { Queue.Clear(); aboard.Clear(); MoreDrops = false; } }

        // ---------------- the dropship ----------------
        const float DropshipWait = 40f, FirstOrderHeadStart = 20f;

        /// <summary>Patched because the game only sends the dropship for its own orders. With only bars owed at the Company, this runs
        /// the same timer (the game's numbers: 20 s for the first order, otherwise 40 s).</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(ItemDropship), "Update")]
        static void Timer(ItemDropship __instance)
        {
            if (!IsServer || !Plugin.Enabled.Value || Queue.Count == 0 || !AtCompany || __instance.deliveringOrder) return;
            var term = __instance.terminalScript; var sor = __instance.playersManager;
            if (term == null || sor == null || !sor.shipHasLanded || sor.shipIsLeaving) return;
            if (term.orderedItemsFromTerminal.Count > 0 || term.orderedVehicleFromTerminal != -1) return;   // it's coming anyway
            __instance.shipTimer += Time.deltaTime;
            if (__instance.playersFirstOrder) { __instance.playersFirstOrder = false; __instance.shipTimer = FirstOrderHeadStart; }
            if (__instance.shipTimer > DropshipWait) __instance.LandShipOnServer();
        }

        /// <summary>Patched because the dropship sets off here: everything owed goes aboard, whoever called it.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.LandShipOnServer))]
        static void Landing()
        {
            if (!IsServer || !Plugin.Enabled.Value || !AtCompany || Queue.Count == 0) return;
            aboard.AddRange(Queue); Queue.Clear();
            Plugin.Log.LogInfo($"${Aboard} in silver bars is on the dropship");
        }

        /// <summary>Patched to know, before the game changes it, whether this call really opens the doors (landed and still shut).</summary>
        [HarmonyPrefix, HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.OpenShipDoorsOnServer))]
        static void Opening(ItemDropship __instance, out bool __state) => __state = __instance.shipLanded && !__instance.shipDoorsOpened;

        /// <summary>Patched because the game puts its own orders out when the doors open: the bars aboard come out with them.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.OpenShipDoorsOnServer))]
        static void Opened(ItemDropship __instance, bool __state)
        {
            if (!__state || !IsServer || aboard.Count == 0) return;
            var onBoard = aboard.ToList(); aboard.Clear();
            int total = onBoard.Sum(o => o.Value);
            var pieces = Bars.Pieces(total);
            int cap = Mathf.Max(1, Plugin.PiecesPerDrop.Value);
            var now = pieces.Take(cap).ToList();
            int worth = now.Sum();
            // what isn't in this drop stays owed, by caller, in the order it was owed
            int left = worth;
            foreach (var o in onBoard)
            {
                int paid = Mathf.Min(left, o.Value); left -= paid;
                if (o.Value - paid > 0) Queue.Add(new Owed { Value = o.Value - paid, Reason = o.Reason, Header = o.Header, Message = o.Message, Shown = true });
            }
            bool first = !MoreDrops;
            if (first) { dropsDone = 0; piecesDone = 0; worthDone = 0; AllDelivered.Clear(); doneHeader = null; }
            MoreDrops = pieces.Count > now.Count;
            // each caller's message once, on the first drop: the newest per reason
            var tips = onBoard.Where(o => !o.Shown && !string.IsNullOrEmpty(o.Message)).GroupBy(o => o.Reason).Select(g => g.Last()).ToList();
            if (doneHeader == null) doneHeader = onBoard.Select(o => o.Header).FirstOrDefault(h => !string.IsNullOrEmpty(h)) ?? DefaultHeader;
            if (MoreDrops) Plugin.Log.LogInfo($"Silver bars: {now.Count} in this drop, {pieces.Count - now.Count} more (${total - worth}) in the next drops ({cap} a drop, Delivery/PiecesPerDrop)");
            LastDrop.Clear(); Delivering = true;
            Ticker.Run(Deliver(now, __instance.itemSpawnPositions, __instance.playersManager.propsContainer, tips, !MoreDrops));
        }

        /// <summary>Bars spawned in one frame at most, and the time a frame may spend on them (the first always goes).</summary>
        const int PerFrame = 5; const float FrameBudget = 0.008f;
        const float TipSeconds = 5f;                  // one tip stays up this long before the next is shown
        const float SpreadStep = 0.15f, MostSpread = 0.6f;   // metres: each time round the dropship's item spots, the bars land a step further out

        static IEnumerator Deliver(List<int> plan, Transform[] spots, Transform parent, List<Owed> tips, bool last)
        {
            int put = 0, failed = 0, worth = 0;
            while (put < plan.Count)
            {
                float start = Time.realtimeSinceStartup;
                for (int k = 0; k < PerFrame && put < plan.Count && (k == 0 || Time.realtimeSinceStartup - start < FrameBudget); k++, put++)
                {
                    int v = plan[put];
                    GrabbableObject g = null;
                    try
                    {
                        // around the dropship's own item spots, a little apart so they can be picked up
                        var spot = spots[put % spots.Length].position;
                        float spread = Mathf.Min(MostSpread, SpreadStep * (put / spots.Length));
                        var at = spot + new Vector3(UnityEngine.Random.Range(-spread, spread), 0f, UnityEngine.Random.Range(-spread, spread));
                        g = Bars.Spawn(v, at, parent, false);
                    }
                    catch (Exception e) { Plugin.Log.LogWarning($"A ${v} silver bar couldn't be made: {e.Message}"); g = null; }
                    if (g == null) { failed += v; continue; }
                    worth += v; LastDrop.Add(g); AllDelivered.Add(g);
                }
                yield return null;
            }
            dropsDone++; piecesDone += LastDrop.Count; worthDone += worth;
            Plugin.Log.LogInfo($"The dropship brought {LastDrop.Count} silver bars worth ${worth}: {string.Join(", ", Bars.Split(worth).Select(p => $"{p.count} x ${p.denomination}"))} (drop {dropsDone}{(last && failed == 0 ? ", the last" : "")})");
            if (failed > 0) { Queue.Insert(0, new Owed { Value = failed, Reason = "", Header = doneHeader, Shown = true }); MoreDrops = true; Plugin.Log.LogInfo($"${failed} in bars couldn't be made; it comes with the next drop"); }
            Delivering = false;
            foreach (var o in tips) { Tip(string.IsNullOrEmpty(o.Header) ? DefaultHeader : o.Header, o.Message); yield return new WaitForSeconds(TipSeconds); }
            Api.RaiseDelivered(worth);
            if (last && !MoreDrops)
            {
                string done = DoneText(piecesDone, worthDone, dropsDone);
                Plugin.Log.LogInfo("Silver bar delivery complete: " + done);
                Tip(doneHeader ?? DefaultHeader, done);
            }
        }

        /// <summary>"Delivered: 3 bars worth $3000." / "..., in 4 drops."</summary>
        internal static string DoneText(int pieces, int worth, int drops) => $"Delivered: {pieces} bar{(pieces == 1 ? "" : "s")} worth ${worth}{(drops > 1 ? $", in {drops} drops" : "")}.";

        /// <summary>Patched because a dropship can leave without being opened: what was aboard is owed again, first in line.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.ShipLeave))]
        static void Left()
        {
            if (!IsServer || aboard.Count == 0) return;
            Queue.InsertRange(0, aboard); aboard.Clear();
            Plugin.Log.LogInfo($"The dropship left with silver bars still on it; they come next time (${Total})");
        }

        // ---------------- the tips ----------------
        /// <summary>Host: the game's tip on every machine.</summary>
        internal static void Tip(string header, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Show(header, text);
            Net.ToClients(TipMsg, w => { w.WriteValueSafe(header ?? ""); w.WriteValueSafe(text); });
            Plugin.Log.LogInfo($"Shown to everyone: {header}: {text}");
        }

        internal static void Show(string header, string text)
        {
            LastTip = text;
            try { HUDManager.Instance?.DisplayTip(header, text); } catch (Exception e) { Plugin.Log.LogWarning("Couldn't show a tip: " + e.Message); }
        }

        internal static void GotTip(FastBufferReader r) { r.ReadValueSafe(out string header); r.ReadValueSafe(out string text); Show(header, text); }
    }

    /// <summary>The one named message: the host's tips to everyone.</summary>
    internal static class Net
    {
        static bool hooked;

        internal static void Hook()
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || nm.IsServer) return;
            nm.CustomMessagingManager.RegisterNamedMessageHandler(Delivery.TipMsg, (_, r) => Delivery.GotTip(r));
            hooked = true;
        }

        internal static void Unhook()
        {
            if (!hooked) return;
            hooked = false;
            NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(Delivery.TipMsg);
        }

        internal static void ToClients(string name, Action<FastBufferWriter> write)
        {
            var nm = NetworkManager.Singleton;
            if (nm?.CustomMessagingManager == null || !nm.IsServer) return;
            using (var w = new FastBufferWriter(512, Allocator.Temp, 8192))
            {
                write(w);
                foreach (var id in nm.ConnectedClientsIds.ToList())
                    if (id != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(name, id, w);
            }
        }
    }
}
