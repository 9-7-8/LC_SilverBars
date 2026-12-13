using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace SilverBars
{
    /// <summary>Debug builds only (never in a release). With --sb-delivery-test, as host: in orbit before the first landing it owes $34,567
    /// through Api.DeliverAtCompany (25 bars: 3 × $10,000, 4 × $1,000, 5 × $100, 6 × $10, 7 × $1; at the default 20 a drop, two drops); the
    /// harness then lands at the Company (--mb-moon=CompanyBuilding). Checks:
    /// 1. the store: five bars in the list at their value, never on sale, and "buy silver bar 1,000" / "silver 1k" read as the bar's keyword;
    /// 2. the dropship comes; the test opens each drop's doors (ItemDropship.TryOpeningShip, as the door trigger does);
    /// 3. frame times while the first drop comes out (FACT; FAIL only if the worst is over 250 ms);
    /// 4. every drop comes; the bars add up to exactly what was owed, with the right count of each bar, each worth its denomination;
    /// 5. a bar whose value another mod changes (SetScrapValue(5)) is worth its denomination again a frame later;
    /// 6. every bar is grabbable, resting on the ground, within 3 m of a drop spot;
    /// 7. the caller's message after the first drop, and "Delivered: 25 bars worth $34567, in 2 drops." after the last;
    /// 8. the local player grabs one bar through the game's own path (BeginGrabObject, looking at it) and holds it;
    /// 9. back in orbit, after the game's save: nothing owed in memory or in the save file.
    /// Lines start "SVB FACT" / "SVB PASS" / "SVB FAIL"; the last is "SVB RESULT PASSED" or "SVB RESULT FAILED: ...".</summary>
    internal static class DeliveryTest
    {
        const string Flag = "--sb-delivery-test";
        const int Owe = 34567;
        const string Reason = "svb test", Header = "Silver Bars test", Message = "Test delivery: here come the bars!";
        static int passes, fails;
        static string firstFail;
        static bool done;

        internal static void Start(GameObject host)
        {
            if (!Environment.GetCommandLineArgs().Contains(Flag)) return;
            host.AddComponent<Runner>();
            Fact("delivery test = on; it owes $34567 in orbit, then waits for the Company");
        }

        static void Fact(string s) => Plugin.Log.LogInfo("SVB FACT " + s);
        static void Check(bool ok, string name, string detail = "")
        {
            if (ok) passes++; else { fails++; firstFail ??= name; }
            Plugin.Log.LogInfo($"SVB {(ok ? "PASS" : "FAIL")} {name}{(detail != "" ? ": " + detail : "")}");
        }
        static void Result(string abort = null)
        {
            if (done) return;
            done = true;
            if (abort != null) { fails++; firstFail ??= abort; }
            string line = fails == 0 && passes > 0 ? $"SVB RESULT PASSED ({passes} checks)"
                : $"SVB RESULT FAILED: {(abort ?? (fails == 0 ? "no checks ran" : $"{fails} of {passes + fails} failed, first: {firstFail}"))}";
            Plugin.Log.LogInfo(line);
            try { File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "svb-selftest.txt"), $"passed {passes}\nfailed {fails}\n{line}\n"); } catch { }
        }

        static bool Host => GameNetworkManager.Instance != null && GameNetworkManager.Instance.isHostingGame;

        class Runner : MonoBehaviour
        {
            bool owed, started;
            float waited;

            void Update()
            {
                if (done) return;
                waited += Time.unscaledDeltaTime;
                var sor = StartOfRound.Instance;
                if (sor == null || sor.localPlayerController == null || !(Unity.Netcode.NetworkManager.Singleton?.IsServer ?? false)) { if (waited > 1800f) Result("no lobby as host within 30 minutes"); return; }
                if (!Host) { Result("not the host"); return; }
                if (!owed && sor.inShipPhase && !sor.travellingToNewLevel)
                {
                    owed = true;
                    StoreChecks();
                    int before = Api.Owed;
                    Api.DeliverAtCompany(Owe, Reason, Header, Message);
                    Check(Api.Owed == before + Owe && Api.OwedFor(Reason) == Owe, "owed", $"owed {before} -> {Api.Owed}; for \"{Reason}\": {Api.OwedFor(Reason)}");
                    var split = Api.Split(Owe);
                    Check(string.Join(",", split.Select(p => $"{p.denomination}x{p.count}")) == "10000x3,1000x4,100x5,10x6,1x7", "split_largest_first", string.Join(", ", split.Select(p => $"{p.count} x ${p.denomination}")));
                    return;
                }
                if (!owed || started) return;
                if (!Delivery.AtCompany || !sor.shipHasLanded) { if (waited > 1800f) Result("never landed at the Company"); return; }
                started = true;
                StartCoroutine(Run(sor));
            }

            static void StoreChecks()
            {
                var term = FindObjectOfType<Terminal>();
                if (term == null) { Check(false, "store", "no terminal"); return; }
                var bars = term.buyableItemsList.Select((it, i) => (it, i)).Where(x => x.it != null && x.it.spawnPrefab != null && x.it.spawnPrefab.GetComponent<SilverBar>() != null).ToList();
                Check(!Plugin.StoreOn.Value || bars.Count == 5, "store_has_five_bars", string.Join(", ", bars.Select(x => $"{x.it.itemName} ${x.it.creditsWorth}")));
                Check(bars.All(x => x.it.creditsWorth == Mathf.Max(x.it.spawnPrefab.GetComponent<SilverBar>().Denomination, Mathf.RoundToInt(x.it.spawnPrefab.GetComponent<SilverBar>().Denomination * Plugin.PriceMultiplier.Value))), "store_price_is_value", $"multiplier {Plugin.PriceMultiplier.Value}");
                term.SetItemSales();
                Check(bars.All(x => term.itemSalesPercentages.Length > x.i && term.itemSalesPercentages[x.i] == 100), "bars_never_on_sale");
                var rp = AccessTools.Method(typeof(Terminal), "RemovePunctuation");
                string a = rp.Invoke(term, new object[] { "buy silver bar 1,000 3" }) as string, b = rp.Invoke(term, new object[] { "buy silver 10k" }) as string;
                Check(a == "buy silverthousand 3" && b == "buy silvertenthousand", "store_words", $"\"{a}\", \"{b}\"");
            }

            IEnumerator Run(StartOfRound sor)
            {
                var ds = FindObjectOfType<ItemDropship>();
                if (ds == null) { Result("no dropship at the Company"); yield break; }
                float until = Time.time + 150f;
                while (Time.time < until && !ds.shipLanded) yield return null;
                Check(ds.shipLanded, "dropship_came", ds.shipLanded ? $"landed with ${Delivery.Aboard} aboard" : "not landed within 150 s");
                if (!ds.shipLanded) { Result(); yield break; }
                Delivery.LastTip = null;

                var frames = new List<float>();
                ds.TryOpeningShip();
                float watch = Time.realtimeSinceStartup + 5f;
                while (Time.realtimeSinceStartup < watch || (Delivery.Delivering && Time.realtimeSinceStartup < watch + 55f)) { frames.Add(Time.unscaledDeltaTime); yield return null; }
                float worst = frames.Count > 0 ? frames.Max() * 1000f : 0f, avg = frames.Count > 0 ? frames.Average() * 1000f : 0f;
                Fact($"frames = {frames.Count} after opening: worst {worst:0.0} ms, average {avg:0.0} ms; first drop {Delivery.LastDrop.Count} bars");
                Check(worst <= 250f, "worst_frame_under_250ms", $"{worst:0.0} ms");
                yield return new WaitForSeconds(1f);
                string firstTip = Delivery.LastTip;

                int drops = 1;
                float allBy = Time.time + 900f;
                while (Delivery.MoreDrops && Time.time < allBy)
                {
                    while (Time.time < allBy && ds.shipLanded) yield return new WaitForSeconds(0.5f);
                    while (Time.time < allBy && !ds.shipLanded) yield return new WaitForSeconds(0.5f);
                    if (!ds.shipLanded) break;
                    yield return new WaitForSeconds(1f);
                    ds.TryOpeningShip(); drops++;
                    while (Delivery.Delivering) yield return null;
                    Fact($"drop {drops}: {Delivery.LastDrop.Count} bars; more to come: {Delivery.MoreDrops}");
                }
                Check(!Delivery.MoreDrops && drops == 2, "all_drops_came", $"{drops} drop(s) of at most {Plugin.PiecesPerDrop.Value} bars{(Delivery.MoreDrops ? "; more still owed after 15 minutes" : "")} (2 expected at 20 a drop)");
                yield return new WaitForSeconds(7f);

                var got = Delivery.AllDelivered.Where(g => g != null).ToList();
                int sum = got.Sum(g => g.scrapValue);
                Check(sum == Owe, "sum_is_owed", $"bars add up to {sum}, owed {Owe}");
                string counts = string.Join(",", got.GroupBy(Api.DenominationOf).OrderByDescending(g => g.Key).Select(g => $"{g.Key}x{g.Count()}"));
                Check(counts == "10000x3,1000x4,100x5,10x6,1x7", "bar_counts", counts);
                var off = got.Where(g => g.scrapValue != Api.DenominationOf(g)).ToList();
                Check(off.Count == 0, "each_worth_its_denomination", off.Count == 0 ? "" : string.Join("; ", off.Take(5).Select(g => $"{g.itemProperties.itemName} worth {g.scrapValue}")));

                // another mod changes a bar's value
                var victim = got.FirstOrDefault(g => Api.DenominationOf(g) == 100);
                if (victim != null)
                {
                    victim.SetScrapValue(5);
                    yield return null; yield return null;
                    var scan = victim.GetComponentInChildren<ScanNodeProperties>();
                    Check(victim.scrapValue == 100 && scan != null && scan.scrapValue == 100, "value_kept", $"set to 5, worth {victim.scrapValue} a frame later (scan {scan?.scrapValue})");
                }

                yield return new WaitForSeconds(3f);
                var spots = ds.itemSpawnPositions.Where(x => x != null).Select(x => x.position).ToList();
                var bad = new List<string>();
                foreach (var g in got)
                {
                    var p = g.transform.position;
                    float near = spots.Count > 0 ? spots.Min(s => Vector3.Distance(new Vector3(s.x, 0, s.z), new Vector3(p.x, 0, p.z))) : 99f;
                    bool ground = Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out _, 2.5f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);
                    if (!g.grabbable || g.isHeld || g.fallTime < 1f || !ground || near > 3f)
                        bad.Add($"{g.itemProperties.itemName} at {p} (grabbable {g.grabbable}, fall {g.fallTime:0.##}, ground {ground}, {near:0.0} m from a spot)");
                }
                Check(bad.Count == 0, "bars_resting_in_reach", bad.Count == 0 ? $"all {got.Count}" : $"{bad.Count} not: " + string.Join("; ", bad.Take(5)));

                Check(firstTip == Message, "caller_message", $"shown \"{firstTip}\" after the first drop, expected \"{Message}\"");
                string doneWant = Delivery.DoneText(25, Owe, 2);
                Check(Delivery.LastTip == doneWant, "done_message", $"shown \"{Delivery.LastTip}\", expected \"{doneWant}\"");

                // grab one through the game's own path
                var me = sor.localPlayerController;
                var piece = got.FirstOrDefault(g => g != null && !g.isHeld && !g.itemProperties.twoHanded) ?? got.FirstOrDefault(g => g != null && !g.isHeld);
                if (piece == null) Check(false, "grab_one", "no bar to grab");
                else
                {
                    var at = piece.transform.position;
                    var dir = me.transform.position - at; dir.y = 0f; if (dir.sqrMagnitude < 0.01f) dir = Vector3.back;
                    var stand = at + dir.normalized * 1.2f;
                    if (Physics.Raycast(stand + Vector3.up * 1.5f, Vector3.down, out var floor, 4f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)) stand = floor.point;
                    bool cc = me.thisController != null && me.thisController.enabled;
                    if (me.thisController != null) me.thisController.enabled = false;
                    me.TeleportPlayer(stand);
                    me.transform.position = stand;
                    if (me.thisController != null) me.thisController.enabled = cc;
                    float aimUntil = Time.time + 0.8f;
                    while (Time.time < aimUntil)
                    {
                        var to = piece.transform.position - me.gameplayCamera.transform.position;
                        me.thisPlayerBody.rotation = Quaternion.LookRotation(new Vector3(to.x, 0f, to.z));
                        me.cameraUp = Mathf.Clamp(Mathf.Atan2(-to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg, -80f, 80f);
                        me.gameplayCamera.transform.localEulerAngles = new Vector3(me.cameraUp, 0f, 0f);
                        yield return null;
                    }
                    var ray = new Ray(me.gameplayCamera.transform.position, me.gameplayCamera.transform.forward);
                    bool sees = Physics.Raycast(ray, out var look, me.grabDistance, me.interactableObjectsMask);
                    Fact($"grab_aim = looking at {(sees ? look.collider.name : "nothing")} within {me.grabDistance:0.#} m");
                    me.BeginGrabObject();
                    yield return new WaitForSeconds(1.5f);
                    var held = me.currentlyHeldObjectServer;
                    Check(held != null && got.Contains(held) && held.playerHeldBy == me, "grab_one",
                        held == null ? $"nothing in hand (aimed at {piece.itemProperties.itemName})" : $"holding {held.itemProperties.itemName} ${held.scrapValue}");
                }

                Check(Api.Owed == 0, "owed_cleared_in_memory", $"owed {Api.Owed}");
                Fact("waiting for orbit to read the save");
                until = Time.time + 900f;
                while (Time.time < until && !(sor.inShipPhase && !sor.travellingToNewLevel && !sor.shipIsLeaving)) yield return new WaitForSeconds(1f);
                if (!sor.inShipPhase) { Check(false, "owed_cleared_in_save", "never back in orbit within 15 minutes"); Result(); yield break; }
                yield return new WaitForSeconds(5f);
                try { GameNetworkManager.Instance.SaveGame(); } catch (Exception e) { Fact("save_call = " + e.Message); }
                yield return new WaitForSeconds(1f);
                string file = GameNetworkManager.Instance.currentSaveFileName, saved = "?";
                try { saved = ES3.KeyExists("SilverBars_Owed", file) ? ES3.Load("SilverBars_Owed", file, "") : ""; } catch (Exception e) { Fact("save_read = " + e.Message); }
                Check(string.IsNullOrEmpty(saved), "owed_cleared_in_save", $"saved \"{saved}\"");
                Result();
            }
        }
    }
}
