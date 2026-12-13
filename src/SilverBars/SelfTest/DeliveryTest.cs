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
    /// 0.1.1: the store words are read however they're typed (commas, "bar"/"bars", "1k", "ten thousand"), through the game's own
    /// RemovePunctuation and ParsePlayerSentence too; and pictures (FACTs, never a FAIL): BepInEx/svb-icon-V.png, svb-bars.png,
    /// svb-held-V.png, svb-store-*.png and svb-store.txt.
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
                // 0.1.1: the typed names, read the way the player types them (case, commas, "bar" or "bars", digits or words)
                var cases = new[] { ("buy silver bar 1,000 3", "buy silverthousand 3"), ("buy silver bar 1000 3", "buy silverthousand 3"),
                    ("buy silver bars 10000", "buy silvertenthousand"), ("buy silver bar 10000 2", "buy silvertenthousand 2"),
                    ("buy silver bars $10,000", "buy silvertenthousand"), ("buy silver 1k", "buy silverthousand"),
                    ("buy silver bar ten thousand", "buy silvertenthousand"), ("buy Silver Bar $100", "buy silverhundred"), ("buy silver 1 4", "buy silverone 4") };
                var wrong = cases.Select(c => (c.Item1, want: c.Item2, got: Store.Rewrite(c.Item1.ToLowerInvariant()))).Where(x => x.got != x.want).ToList();
                Check(wrong.Count == 0, "store_words", wrong.Count == 0 ? $"{cases.Length} ways of typing read right"
                    : string.Join("; ", wrong.Select(x => $"\"{x.Item1}\" read as \"{x.got}\", expected \"{x.want}\"")));
                var rp = AccessTools.Method(typeof(Terminal), "RemovePunctuation");
                var patches = Harmony.GetPatchInfo(rp);
                Fact($"remove_punctuation_patches = prefixes [{string.Join(", ", patches?.Prefixes.Select(x => x.owner) ?? new string[0])}], " +
                    $"postfixes [{string.Join(", ", patches?.Postfixes.Select(x => x.owner) ?? new string[0])}], transpilers [{string.Join(", ", patches?.Transpilers.Select(x => x.owner) ?? new string[0])}]");
                string viaGame = null;
                try { viaGame = rp.Invoke(term, new object[] { "buy silver bar 1,000 3" }) as string; } catch (Exception e) { viaGame = "error " + e.Message; }
                Check(viaGame == "buy silverthousand 3", "store_words_in_game", $"the game's RemovePunctuation gave \"{viaGame}\"");
                ParseCheck(term, "buy silver bar 1,000 3", 1000, 3);
                ParseCheck(term, "buy silver bars 10000", 10000, 1);
            }

            /// <summary>The game's own ParsePlayerSentence on typed text: the bar's buy page and the amount.</summary>
            static void ParseCheck(Terminal t, string typed, int v, int amount)
            {
                string text = t.screenText.text, cur = t.currentText;
                int added = t.textAdded;
                var node = t.currentNode;
                TerminalNode got = null; string err = null; int amt = -1;
                try
                {
                    t.currentNode = null;
                    t.screenText.text = text + typed;
                    t.modifyingText = false;
                    t.currentText = t.screenText.text;
                    t.textAdded = typed.Length;
                    got = t.ParsePlayerSentence();
                    amt = t.playerDefinedAmount;
                }
                catch (Exception e) { err = e.GetType().Name + " " + e.Message; }
                finally
                {
                    try { t.screenText.text = text; t.currentText = cur; t.textAdded = added; t.currentNode = node; t.modifyingText = false; } catch { }
                }
                var want = Store.BuyNodeFor(v);
                Check(err == null && got != null && got == want && amt == amount, $"store_parse_{v}",
                    err ?? $"\"{typed}\" gave {(got == null ? "no page" : got.name)} (want {want?.name}), amount {amt} (want {amount})");
            }

            // ---- pictures (0.1.1): never a FAIL; each is a FACT "picture = ..." or "picture_<name> = couldn't ..." ----

            static IEnumerator Picture(string name)
            {
                // 0.1.2: no tips over the picture (Company R&D's "Research this!" covered every shot)
                GameObject tips = null;
                try
                {
                    var hud = HUDManager.Instance;
                    tips = hud != null && hud.tipsPanelAnimator != null ? hud.tipsPanelAnimator.gameObject : null;
                    if (tips != null && tips.activeSelf) tips.SetActive(false); else tips = null;
                }
                catch (Exception e) { Fact("picture_tips = " + e.Message); }
                yield return null;
                yield return new WaitForEndOfFrame();
                try
                {
                    ScreenCapture.CaptureScreenshot(Path.Combine(Paths.BepInExRootPath, $"svb-{name}.png"));
                    Fact($"picture = svb-{name}.png");
                }
                catch (Exception e) { Fact($"picture_{name} = couldn't: {e.Message}"); }
                yield return new WaitForSeconds(0.4f);
                try { if (tips != null) tips.SetActive(true); } catch { }
            }

            /// <summary>A bright temporary lamp (a copy of the player's night-vision light, turned up through HDRP's light data).</summary>
            static GameObject Lamp(GameNetcodeStuff.PlayerControllerB me, Vector3 at)
            {
                if (me.nightVision == null) return null;
                var lamp = Instantiate(me.nightVision.gameObject, at, Quaternion.identity);
                lamp.SetActive(true);
                var l = lamp.GetComponent<Light>();
                if (l != null) { l.enabled = true; l.range = 15f; }
                var hd = lamp.GetComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>();
                if (hd != null)
                {
                    hd.lightDimmer = 1f;
                    hd.SetIntensity(10000f, UnityEngine.Rendering.HighDefinition.LightUnit.Lumen);
                    hd.SetRange(15f);
                }
                return lamp;
            }

            static void SaveIcon(int v)
            {
                var sp = Bars.Items[v].itemIcon;
                if (sp == null || sp.texture == null) { Fact($"picture_icon_{v} = no icon"); return; }
                var r = sp.textureRect;
                var rt = RenderTexture.GetTemporary(sp.texture.width, sp.texture.height, 0, RenderTextureFormat.ARGB32);
                var prev = RenderTexture.active;
                Graphics.Blit(sp.texture, rt);
                RenderTexture.active = rt;
                var copy = new Texture2D((int)r.width, (int)r.height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(r.x, r.y, r.width, r.height), 0, 0);
                copy.Apply();
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                File.WriteAllBytes(Path.Combine(Paths.BepInExRootPath, $"svb-icon-{v}.png"), copy.EncodeToPNG());
                Destroy(copy);
                Fact($"picture = svb-icon-{v}.png ({(int)r.width}x{(int)r.height})");
            }

            static void Stand(GameNetcodeStuff.PlayerControllerB me, Vector3 stand)
            {
                if (Physics.Raycast(stand + Vector3.up * 1.5f, Vector3.down, out var floor, 4f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)) stand = floor.point;
                bool cc = me.thisController != null && me.thisController.enabled;
                if (me.thisController != null) me.thisController.enabled = false;
                me.TeleportPlayer(stand);
                me.transform.position = stand;
                if (me.thisController != null) me.thisController.enabled = cc;
            }

            static IEnumerator Aim(GameNetcodeStuff.PlayerControllerB me, Func<Vector3> at, float secs)
            {
                float until = Time.time + secs;
                while (Time.time < until)
                {
                    var to = at() - me.gameplayCamera.transform.position;
                    me.thisPlayerBody.rotation = Quaternion.LookRotation(new Vector3(to.x, 0f, to.z));
                    me.cameraUp = Mathf.Clamp(Mathf.Atan2(-to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg, -80f, 80f);
                    me.gameplayCamera.transform.localEulerAngles = new Vector3(me.cameraUp, 0f, 0f);
                    yield return null;
                }
            }

            static void Drop(GameNetcodeStuff.PlayerControllerB me)
            {
                try { if (me.currentlyHeldObjectServer != null) me.DiscardHeldObject(); } catch (Exception e) { Fact("drop = " + e.Message); }
            }

            /// <summary>svb-icon-V.png (each bar's icon), svb-bars.png (the five side by side on the ground, lit, from a set spot),
            /// svb-held-V.png (first person, holding each), svb-store-*.png and svb-store.txt (the store page). The five are
            /// spawned for this and taken away again.</summary>
            IEnumerator Pictures(StartOfRound sor)
            {
                var me = sor.localPlayerController;
                Drop(me);
                yield return new WaitForSeconds(0.6f);
                foreach (var v in Bars.Values)
                    try { SaveIcon(v); } catch (Exception e) { Fact($"picture_icon_{v} = couldn't: {e.Message}"); }

                var fwd = me.transform.forward; fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
                fwd.Normalize();
                var right = Vector3.Cross(Vector3.up, fwd);
                var center = me.transform.position + fwd * 3f;
                var laid = new List<(int v, GrabbableObject g)>();
                GameObject lamp = null;
                try
                {
                    var order = Bars.Values.OrderBy(x => x).ToArray();
                    for (int i = 0; i < order.Length; i++)
                    {
                        var at = center + right * ((i - 2) * 0.8f);
                        if (Physics.Raycast(at + Vector3.up * 2f, Vector3.down, out var hit, 6f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)) at = hit.point;
                        laid.Add((order[i], Bars.Spawn(order[i], at + Vector3.up * 0.2f, null, false)));
                    }
                    lamp = Lamp(me, center + Vector3.up * 2.5f - fwd);
                }
                catch (Exception e) { Fact("picture_bars = couldn't lay them out: " + e.Message); }
                yield return new WaitForSeconds(2.5f);
                // 0.1.5: how each bar really lies once it has settled: its world rotation, its resting rotation, and its height on
                // the floor (the renderer's world bounds) against its mesh's own height; lying flat, they're the same
                foreach (var (v, g) in laid)
                {
                    if (g == null) continue;
                    var r = g.GetComponent<MeshRenderer>(); var mf = g.GetComponent<MeshFilter>();
                    if (r == null || mf == null || mf.sharedMesh == null) continue;
                    var local = mf.sharedMesh.bounds.size; var world = r.bounds.size;
                    Fact($"pose_{v} = rotation {g.transform.eulerAngles}, resting {g.itemProperties.restingRotation}, mesh {local}, on the floor {world}, hit ground {g.hasHitGround}");
                    float least = Mathf.Min(local.x, Mathf.Min(local.y, local.z));   // the meshes' long axis can be any local axis (turned to pose)
                    Check(world.y <= least * 1.1f + 0.005f, $"lies_flat_{v}", $"height on the floor {world.y:0.000} m, its mesh's smallest side {least:0.000} m");
                }
                // for the picture only: each bar turned about the up axis so its length runs across the view (seen end on, a flat
                // bar pointing at the camera looked upright in 0.1.3 and 0.1.4's pictures)
                foreach (var (v, g) in laid)
                {
                    var mf = g != null ? g.GetComponent<MeshFilter>() : null;
                    if (mf == null || mf.sharedMesh == null) continue;
                    var ls = mf.sharedMesh.bounds.size;
                    var len = g.transform.TransformDirection(ls.x >= ls.z ? Vector3.right : Vector3.forward); len.y = 0f;
                    if (len.sqrMagnitude < 1e-4f) continue;
                    g.transform.rotation = Quaternion.FromToRotation(len.normalized, right) * g.transform.rotation;
                }
                if (laid.Count > 0)
                {
                    try { Stand(me, center - fwd * 2.4f); } catch (Exception e) { Fact("picture_stand = " + e.Message); }
                    yield return Aim(me, () => center + Vector3.up * 0.1f, 0.8f);
                    yield return Picture("bars");
                }

                foreach (var (v, g) in laid)
                {
                    if (g == null) continue;
                    try { var to = g.transform.position - fwd * 1.2f; Stand(me, to); } catch (Exception e) { Fact("picture_stand = " + e.Message); }
                    yield return Aim(me, () => g.transform.position, 0.8f);
                    try { me.BeginGrabObject(); } catch (Exception e) { Fact($"picture_held_{v} = grab: {e.Message}"); }
                    yield return new WaitForSeconds(1.5f);
                    if (me.currentlyHeldObjectServer != g) { Fact($"picture_held_{v} = couldn't pick it up"); continue; }
                    me.cameraUp = 8f;
                    me.gameplayCamera.transform.localEulerAngles = new Vector3(me.cameraUp, 0f, 0f);
                    yield return new WaitForSeconds(0.5f);
                    yield return Picture($"held-{v}");
                    Drop(me);
                    yield return new WaitForSeconds(0.8f);
                }
                foreach (var (_, g) in laid)
                    try { if (g != null && g.NetworkObject != null && g.NetworkObject.IsSpawned) g.NetworkObject.Despawn(true); } catch (Exception e) { Fact("picture_cleanup = " + e.Message); }
                if (lamp != null) Destroy(lamp);

                // the store page, at the ship's terminal
                var t = FindObjectOfType<Terminal>();
                if (t == null) { Fact("picture_store = no terminal"); yield break; }
                bool open = false;
                Vector3 screen = t.terminalUIScreen != null ? t.terminalUIScreen.transform.position : t.transform.position;
                try
                {
                    var node = t.terminalTrigger != null ? t.terminalTrigger.playerPositionNode : null;
                    var face = t.terminalUIScreen != null ? t.terminalUIScreen.transform.forward : t.transform.forward;
                    face.y = 0f;
                    Stand(me, node != null ? node.position : screen - face.normalized * 0.9f);
                    t.BeginUsingTerminal();
                    open = true;
                }
                catch (Exception e) { Fact("picture_store = couldn't open the terminal: " + e.Message); }
                if (!open) yield break;
                yield return new WaitForSeconds(0.6f);
                string page = null;
                try
                {
                    for (int i = 0; i < 3 && t.currentNode != null && t.currentNode.acceptAnything; i++) Type(t, "help");
                    page = Type(t, "store");
                    File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "svb-store.txt"), page);
                    Fact($"store_page = svb-store.txt; SILVER BARS heading {(page.Contains("SILVER BARS:") ? "shown" : "not shown")}");
                }
                catch (Exception e) { Fact("picture_store = couldn't type: " + e.Message); }
                yield return new WaitForSeconds(0.8f);
                if (page != null)
                {
                    int at = page.IndexOf("SILVER BARS:", StringComparison.Ordinal);
                    var spots = new List<(string name, float value)> { ("store-top", 1f), ("store-bottom", 0f) };
                    if (at >= 0) spots.Insert(1, ("store-silver", Mathf.Clamp01(1f - (float)at / page.Length)));
                    foreach (var (name, value) in spots)
                    {
                        try { if (t.scrollBarVertical != null) t.scrollBarVertical.value = value; } catch { }
                        yield return Aim(me, () => screen, 0.5f);
                        yield return Picture(name);
                    }
                }
                try { t.QuitTerminal(); } catch (Exception e) { Fact("quit_terminal = " + e.Message); }
                yield return new WaitForSeconds(0.5f);
            }

            static string Type(Terminal t, string words)
            {
                string before = t.screenText.text;
                t.screenText.text = before + words;
                t.modifyingText = false;
                t.currentText = t.screenText.text;
                t.textAdded = words.Length;
                t.OnSubmit();
                return t.screenText.text;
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

                Fact("pictures = taking them (never a FAIL)");
                yield return StartCoroutine(Pictures(sor));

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
