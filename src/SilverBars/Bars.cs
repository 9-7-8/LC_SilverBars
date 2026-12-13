using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SilverBars
{
    /// <summary>The five bars: items built in code (no asset bundle, no model from anywhere else). Each is a plain silver ingot mesh made
    /// at start-up, bigger for bigger values; the $10,000 one is a stack of six bars. Each has its own Item and network prefab (fixed ids,
    /// the same on every machine), so the game's save keeps them like any scrap (with DawnLib, Dawn.cs registers them too).</summary>
    [HarmonyPatch]
    internal static class Bars
    {
        /// <summary>Largest first.</summary>
        internal static readonly int[] Values = { 10000, 1000, 100, 10, 1 };
        internal static readonly Dictionary<int, Item> Items = new Dictionary<int, Item>();
        static readonly Dictionary<int, GameObject> prefabs = new Dictionary<int, GameObject>();
        static bool networked, dressed;

        // length (x), height (y), width (z) in metres; and the hand-feel: pounds as the game shows them, two-handed
        static (Vector3 size, float pounds, bool two, string name) Spec(int v)
        {
            switch (v)
            {
                case 1: return (new Vector3(0.15f, 0.04f, 0.07f), 2f, false, "Silver bar $1");
                case 10: return (new Vector3(0.21f, 0.05f, 0.09f), 4f, false, "Silver bar $10");
                case 100: return (new Vector3(0.30f, 0.075f, 0.135f), 9f, false, "Silver bar $100");
                case 1000: return (new Vector3(0.48f, 0.12f, 0.21f), 22f, true, "Silver bar $1,000");
                default: return (new Vector3(0.40f, 0.10f, 0.18f), 60f, true, "Silver bars $10,000");   // one bar of the stack of six
            }
        }

        internal static string NameOf(int v) => Spec(v).name;

        // ---------------- made at start-up ----------------
        internal static void Create()
        {
            var holder = new GameObject("SilverBarsPrefabs") { hideFlags = HideFlags.HideAndDontSave };
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            int props = LayerMask.NameToLayer("Props"), scanLayer = LayerMask.NameToLayer("ScanNode");
            for (int i = 0; i < Values.Length; i++)
            {
                int v = Values[i];
                var spec = Spec(v);
                var go = new GameObject("SilverBar_" + v);
                go.transform.SetParent(holder.transform, false);
                var no = go.AddComponent<NetworkObject>();
                no.GlobalObjectIdHash = 0x53564230u + (uint)i;   // fixed: the same on every player's game
                no.AutoObjectParentSync = false;                  // the game parents items itself on every machine
                if (props >= 0) go.layer = props;
                go.tag = "PhysicsProp";

                var mesh = v == 10000 ? Stack(spec.size) : Ingot(spec.size);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                var box = go.AddComponent<BoxCollider>();
                box.center = mesh.bounds.center; box.size = mesh.bounds.size;

                var scan = new GameObject("ScanNode");
                scan.transform.SetParent(go.transform, false);
                if (scanLayer >= 0) scan.layer = scanLayer;
                var sc = scan.AddComponent<BoxCollider>(); sc.isTrigger = true; sc.size = mesh.bounds.size + Vector3.one * 0.1f;
                var node = scan.AddComponent<ScanNodeProperties>();
                node.headerText = spec.name; node.subText = $"Value: ${v}"; node.scrapValue = v;
                node.nodeType = 2; node.minRange = 1; node.maxRange = 13; node.requiresLineOfSight = true;
                var audio = go.AddComponent<AudioSource>();
                audio.playOnAwake = false; audio.spatialBlend = 1f; audio.rolloffMode = AudioRolloffMode.Linear; audio.maxDistance = 25f;

                var it = ScriptableObject.CreateInstance<Item>();
                it.name = "SilverBar_" + v;
                it.itemName = spec.name;
                it.spawnPrefab = go;
                it.isScrap = true;
                // only used if a pack puts bars in the moons' scrap lists: about the bar's value at the game's usual 0.4 scrap
                // multiplier (the bar takes its own value anyway once it's out)
                it.minValue = it.maxValue = Mathf.CeilToInt(v * 2.5f);
                it.creditsWorth = v;
                it.highestSalePercentage = 0;   // never on sale
                it.weight = 1f + spec.pounds / 105f;
                it.twoHanded = it.twoHandedAnimation = spec.two;
                it.grabAnim = spec.two ? "HoldLung" : "";
                it.isConductiveMetal = true;
                it.itemSpawnsOnGround = true;
                it.canBeGrabbedBeforeGameStart = true;
                it.saveItemVariable = false;
                it.requiresBattery = false;
                it.verticalOffset = mesh.bounds.extents.y + 0.02f;
                it.restingRotation = Vector3.zero;
                it.rotationOffset = Vector3.zero;
                it.positionOffset = spec.two ? new Vector3(0f, 0.1f, 0.3f) : new Vector3(0f, 0.05f, 0.1f);
                it.toolTips = new string[0];
                it.meshVariants = new Mesh[0]; it.materialVariants = new Material[0]; it.clinkAudios = new AudioClip[0];
                it.spawnPositionTypes = new List<ItemGroup>();
                it.itemIcon = Icon(v);

                var bar = go.AddComponent<SilverBar>();
                bar.Denomination = v;
                bar.grabbable = true; bar.grabbableToEnemies = true;
                bar.itemProperties = it; bar.mainObjectRenderer = r;

                Items[v] = it;
                prefabs[v] = go;
            }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(GameNetworkManager), "Start")]
        static void AddPrefabs()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || networked) return;
            foreach (var go in prefabs.Values) nm.AddNetworkPrefab(go);
            networked = true;
        }

        /// <summary>The game's item list (for its save), the look and sounds taken from the game's own Gold bar, and the moons' loot if
        /// the pack asked for it.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "Awake")]
        static void AddItems(StartOfRound __instance)
        {
            var list = __instance.allItemsList?.itemsList;
            if (list == null) return;
            foreach (var v in Values.Reverse()) if (!list.Contains(Items[v])) list.Add(Items[v]);
            Dress(list);
            if (Plugin.MoonLoot.Value) AddToMoons(__instance);
        }

        static void Dress(List<Item> list)
        {
            var gold = list.FirstOrDefault(i => i != null && i.itemName == "Gold bar");
            var big = list.FirstOrDefault(i => i != null && i.itemName == "Large axle") ?? list.FirstOrDefault(i => i != null && i.itemName == "V-type engine");
            foreach (var v in Values)
            {
                var it = Items[v];
                var like = it.twoHanded ? big ?? gold : gold;
                if (like != null)
                {
                    it.grabSFX = gold?.grabSFX ?? like.grabSFX; it.dropSFX = gold?.dropSFX ?? like.dropSFX; it.pocketSFX = gold?.pocketSFX ?? like.pocketSFX;
                    if (!string.IsNullOrEmpty(like.grabAnim)) it.grabAnim = like.grabAnim;
                    if (!it.twoHanded && gold != null) it.positionOffset = gold.positionOffset;
                }
            }
            if (dressed) return;
            dressed = true;
            var mat = Silver(gold);
            foreach (var go in prefabs.Values) go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        /// <summary>The game's own lit material (the Gold bar's, or HDRP/Lit), made silver.</summary>
        static Material Silver(Item gold)
        {
            Material from = null;
            try { from = gold?.spawnPrefab?.GetComponentsInChildren<MeshRenderer>(true).Select(x => x.sharedMaterial).FirstOrDefault(m => m != null); } catch { }
            var mat = from != null ? new Material(from) : new Material(Shader.Find("HDRP/Lit"));
            mat.name = "SilverBars_Silver";
            var silver = new Color(0.80f, 0.82f, 0.85f);
            foreach (var tex in new[] { "_BaseColorMap", "_MainTex" }) if (mat.HasProperty(tex)) mat.SetTexture(tex, null);
            foreach (var col in new[] { "_BaseColor", "_Color" }) if (mat.HasProperty(col)) mat.SetColor(col, silver);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 1f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.78f);
            return mat;
        }

        static void AddToMoons(StartOfRound sor)
        {
            var want = (Plugin.MoonBars.Value ?? "").Split(',', ';', ' ').Select(s => int.TryParse(s.Trim(), out int n) ? n : 0).Where(Items.ContainsKey).Distinct().ToList();
            int added = 0;
            foreach (var level in sor.levels ?? new SelectableLevel[0])
            {
                if (level?.spawnableScrap == null || level.sceneName == "CompanyBuilding") continue;
                foreach (var v in want)
                    if (!level.spawnableScrap.Any(s => s?.spawnableItem == Items[v]))
                    {
                        level.spawnableScrap.Add(new SpawnableItemWithRarity(Items[v], Plugin.MoonRarity.Value));
                        added++;
                    }
            }
            if (added > 0) Plugin.Log.LogInfo($"Bars added to the moons' scrap: {string.Join(", ", want.Select(NameOf))}, rarity {Plugin.MoonRarity.Value}");
        }

        // ---------------- the value ----------------
        [HarmonyPostfix, HarmonyPatch(typeof(GrabbableObject), nameof(GrabbableObject.SetScrapValue))]
        static void AfterSetValue(GrabbableObject __instance) { if (__instance is SilverBar b) b.Keep(); }

        // ---------------- splitting and spawning ----------------
        internal static List<(int denomination, int count)> Split(int value)
        {
            var parts = new List<(int, int)>();
            if (value <= 0) return parts;
            foreach (var v in Values)
            {
                int n = value / v;
                if (n > 0) { parts.Add((v, n)); value -= n * v; }
            }
            return parts;
        }

        /// <summary>One bar per piece, largest first.</summary>
        internal static List<int> Pieces(int value) => Split(value).SelectMany(p => Enumerable.Repeat(p.denomination, p.count)).ToList();

        internal static GrabbableObject Spawn(int v, Vector3 at, Transform parent, bool inside)
        {
            if (!prefabs.TryGetValue(v, out var prefab)) throw new ArgumentException($"There is no ${v} silver bar (the bars are {string.Join(", ", Values)})");
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer) throw new InvalidOperationException("Only the host can spawn silver bars");
            if (parent == null) parent = StartOfRound.Instance?.propsContainer;
            var go = Object.Instantiate(prefab, at, Quaternion.identity, parent);
            go.SetActive(true);
            var g = go.GetComponent<SilverBar>();
            g.fallTime = 0f;
            g.isInFactory = inside;
            g.isInShipRoom = false;
            go.GetComponent<NetworkObject>().Spawn();
            g.SetScrapValue(v);
            return g;
        }

        // ---------------- the look ----------------
        static Mesh Ingot(Vector3 size)
        {
            var b = new MeshBuild();
            b.Ingot(Vector3.zero, size);
            return b.Make("SilverIngot");
        }

        /// <summary>Six bars: three, two on them, one on top.</summary>
        static Mesh Stack(Vector3 bar)
        {
            var b = new MeshBuild();
            float h = bar.y, w = bar.z;
            for (int k = 0; k < 3; k++) b.Ingot(new Vector3(0f, -h, (k - 1) * w), bar);
            for (int k = 0; k < 2; k++) b.Ingot(new Vector3(0f, 0f, (k - 0.5f) * w), bar);
            b.Ingot(new Vector3(0f, h, 0f), bar);
            return b.Make("SilverStack");
        }

        class MeshBuild
        {
            readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            readonly List<Vector2> uv = new List<Vector2>();
            readonly List<int> t = new List<int>();

            /// <summary>A bar: a box whose top is narrower than its bottom (the cast shape), centred on c.</summary>
            internal void Ingot(Vector3 c, Vector3 s)
            {
                float hx = s.x / 2f, hy = s.y / 2f, hz = s.z / 2f, tx = hx - s.y * 0.35f, tz = hz - s.y * 0.35f;
                Vector3 B(float x, float z) => c + new Vector3(x, -hy, z);
                Vector3 T(float x, float z) => c + new Vector3(x, hy, z);
                Quad(c, T(-tx, -tz), T(-tx, tz), T(tx, tz), T(tx, -tz));       // top
                Quad(c, B(-hx, -hz), B(hx, -hz), B(hx, hz), B(-hx, hz));       // bottom
                Quad(c, B(-hx, -hz), T(-tx, -tz), T(tx, -tz), B(hx, -hz));     // sides
                Quad(c, B(hx, hz), T(tx, tz), T(-tx, tz), B(-hx, hz));
                Quad(c, B(hx, -hz), T(tx, -tz), T(tx, tz), B(hx, hz));
                Quad(c, B(-hx, hz), T(-tx, tz), T(-tx, -tz), B(-hx, -hz));
            }

            void Quad(Vector3 centre, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                var normal = Vector3.Cross(b - a, c - a).normalized;
                if (Vector3.Dot(normal, (a + b + c + d) / 4f - centre) < 0f) { (b, d) = (d, b); normal = -normal; }
                int i = v.Count;
                v.AddRange(new[] { a, b, c, d });
                n.AddRange(new[] { normal, normal, normal, normal });
                uv.AddRange(new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) });
                // Unity draws clockwise faces as front faces, seen from outside along -normal
                t.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }

            internal Mesh Make(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
                m.RecalculateBounds(); m.RecalculateTangents();
                return m;
            }
        }

        /// <summary>An inventory icon drawn in code: the bar (or the stack) in silver, bigger for bigger values.</summary>
        static Sprite Icon(int value)
        {
            const int N = 128;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "SilverBarIcon_" + value, filterMode = FilterMode.Bilinear };
            var px = new Color32[N * N];
            float scale = value == 1 ? 0.45f : value == 10 ? 0.6f : value == 100 ? 0.75f : 0.95f;
            var bars = value == 10000
                ? new[] { (-0.33f, -0.28f), (0f, -0.28f), (0.33f, -0.28f), (-0.165f, 0f), (0.165f, 0f), (0f, 0.28f) }
                : new[] { (0f, 0f) };
            float bw = value == 10000 ? 0.32f : 0.8f * scale, bh = value == 10000 ? 0.26f : 0.32f * scale;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float fx = (x + 0.5f) / N * 2f - 1f, fy = (y + 0.5f) / N * 2f - 1f;
                    Color32 c = new Color32(0, 0, 0, 0);
                    foreach (var (cx, cy) in bars)
                    {
                        float lx = fx - cx, ly = fy - cy;
                        if (ly < -bh / 2 || ly > bh / 2) continue;
                        float k = (ly + bh / 2) / bh;                 // 0 at the bottom, 1 at the top
                        float half = bw / 2 - k * bh * 0.45f;         // narrower at the top
                        if (Mathf.Abs(lx) > half) continue;
                        bool edge = Mathf.Abs(lx) > half - 0.035f || ly > bh / 2 - 0.035f || ly < -bh / 2 + 0.035f;
                        byte g = (byte)(edge ? 95 : 150 + 90 * k);
                        c = new Color32(g, (byte)Mathf.Min(255, g + 4), (byte)Mathf.Min(255, g + 10), 255);
                    }
                    px[y * N + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        }
    }

    /// <summary>A silver bar. Its value is its denomination, always: whatever another mod sets (scrap multipliers, value changes on
    /// spawn or load), it's set back, on every machine. Only bars: nothing else's value is ever touched.</summary>
    public class SilverBar : PhysicsProp
    {
        /// <summary>What this bar is worth: 1, 10, 100, 1000 or 10000.</summary>
        public int Denomination;
        static int told;
        ScanNodeProperties scan;

        public override void Start() { base.Start(); Keep(); }
        public override void Update() { base.Update(); Keep(); }

        internal void Keep()
        {
            if (Denomination <= 0) return;
            if (scrapValue != Denomination)
            {
                if (scrapValue != 0 && told++ < 5) Plugin.Log.LogInfo($"{itemProperties?.itemName} was given ${scrapValue} by something; a bar is always worth ${Denomination}");
                scrapValue = Denomination;
            }
            if (scan == null) scan = GetComponentInChildren<ScanNodeProperties>();
            if (scan != null && scan.scrapValue != Denomination) { scan.scrapValue = Denomination; scan.subText = $"Value: ${Denomination}"; }
        }
    }
}
