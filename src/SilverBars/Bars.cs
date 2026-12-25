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
        const uint FirstPrefabId = 0x53564230u;    // "SVB0": the five network prefabs' ids count up from here
        internal const string CompanyScene = "CompanyBuilding";
        const int StackValue = 10000;              // the one value that is a stack of six bars, not one bar
        const float PoundsPerWeightUnit = 105f;    // the game shows (weight - 1) x 105 as pounds
        const float RestClearance = 0.02f;         // metres a resting bar is held above the floor, so it doesn't sink in
        const float ScanMargin = 0.1f;             // metres the scan node's box is bigger than the bar
        const float OneHandedTip = 25f;            // degrees a held one-handed bar is tipped about its length, so its thickness shows
        static readonly Color FaintGlow = new Color(0.025f, 0.026f, 0.028f);   // seen only in the dark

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
                no.GlobalObjectIdHash = FirstPrefabId + (uint)i;   // fixed: the same on every player's game
                no.AutoObjectParentSync = false;                  // the game parents items itself on every machine
                if (props >= 0) go.layer = props;
                go.tag = "PhysicsProp";

                var mesh = v == StackValue ? StackMesh(spec.size) : Ingot(spec.size);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                var box = go.AddComponent<BoxCollider>();
                box.center = mesh.bounds.center; box.size = mesh.bounds.size;

                var scan = new GameObject("ScanNode");
                scan.transform.SetParent(go.transform, false);
                if (scanLayer >= 0) scan.layer = scanLayer;
                var sc = scan.AddComponent<BoxCollider>(); sc.isTrigger = true; sc.size = mesh.bounds.size + Vector3.one * ScanMargin;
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
                it.weight = 1f + spec.pounds / PoundsPerWeightUnit;
                it.twoHanded = it.twoHandedAnimation = spec.two;
                it.grabAnim = spec.two ? "HoldLung" : "";
                it.isConductiveMetal = true;
                it.itemSpawnsOnGround = true;
                it.canBeGrabbedBeforeGameStart = true;
                it.saveItemVariable = false;
                it.requiresBattery = false;
                it.verticalOffset = mesh.bounds.extents.y + RestClearance;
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

        /// <summary>Patched because the network manager exists from here on, and prefabs have to be known to it before any lobby starts.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(GameNetworkManager), "Start")]
        static void AddPrefabs()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || networked) return;
            foreach (var go in prefabs.Values) nm.AddNetworkPrefab(go);
            networked = true;
        }

        /// <summary>Patched because the game's item list is first there in StartOfRound.Awake: the bars go into it (for its save), take
        /// their look and sounds from the game's own Gold bar, and join the moons' loot if the pack asked for it.</summary>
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
            Item Named(string n) => list.FirstOrDefault(i => i != null && i.itemName == n && i.spawnPrefab != null);
            var gold = Named("Gold bar");
            // two-handed: held in front like the game's boxy two-handed scrap
            var big = Named("Cash register") ?? Named("V-type engine") ?? Named("Large axle");
            foreach (var v in Values)
            {
                var it = Items[v];
                var like = it.twoHanded ? big ?? gold : gold;
                if (like != null)
                {
                    it.grabSFX = gold?.grabSFX ?? like.grabSFX; it.dropSFX = gold?.dropSFX ?? like.dropSFX; it.pocketSFX = gold?.pocketSFX ?? like.pocketSFX;
                    if (!string.IsNullOrEmpty(like.grabAnim)) it.grabAnim = like.grabAnim;
                }
                if (!dressed) Fit(v, like);
            }
            if (dressed) return;
            dressed = true;
            var mat = Silver(gold);
            foreach (var go in prefabs.Values) go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        /// <summary>The bar is posed and held the way the game's own item "like" is (the Gold bar; for two-handed bars the Cash
        /// register, V-type engine or Large axle): its resting rotation, hold rotation and hold offset are copied, and the bar's mesh is
        /// turned so that, in that item's resting pose, the bar lies flat on its wide face with its length along that item's longest
        /// side. So it lies flat on the floor and sits in the hands as the game's item does. Without "like", it lies as built (flat).</summary>
        static void Fit(int v, Item like)
        {
            var go = prefabs[v]; var it = Items[v]; var spec = Spec(v);
            var turn = Quaternion.identity;
            if (like != null)
            {
                try
                {
                    var rest = Quaternion.Euler(like.restingRotation.x, 0f, like.restingRotation.z);
                    var size = RestSize(like, rest);
                    bool longZ = size.z > size.x;
                    // a one-handed bar takes the Gold bar's other flat side as its length: matched to its longest side, it would sit in
                    // the hand upright like a stick; this way it lies across the hand. On the floor it still lies flat (only turned).
                    if (!it.twoHanded) longZ = !longZ;
                    turn = Quaternion.Inverse(rest) * (longZ ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity);
                    it.restingRotation = like.restingRotation;
                    it.rotationOffset = like.rotationOffset;
                    it.positionOffset = like.positionOffset;
                    it.floorYOffset = like.floorYOffset;
                    if (!it.twoHanded)
                    {
                        // held as the Gold bar is, a one-handed bar would show its end face (its length pointing away). Its held pose
                        // is turned a quarter about the hand's up axis (the bar's third axis: neither its length nor the floor's up), so
                        // its length runs across the view like the Gold bar's. Only the hold changes, not how it lies on the floor.
                        var up = Quaternion.Inverse(rest) * Vector3.up;
                        var length = turn * Vector3.right;
                        var axis = Vector3.Cross(up, length);
                        // and tipped about its length, so the side's thickness shows (flat on, it reads as a thin tile)
                        if (axis.sqrMagnitude > 1e-4f)
                            it.rotationOffset = (Quaternion.Euler(like.rotationOffset) * Quaternion.AngleAxis(90f, axis.normalized) * Quaternion.AngleAxis(OneHandedTip, length.normalized)).eulerAngles;
                    }
                    else if (v == 1000)
                    {
                        // the Cash register's resting rotation would stand the $1,000 bar on its end. It keeps the register's hold but
                        // gets its own rest: the mesh as built (flat on its wide face, long side down) with no resting rotation, and the
                        // hold rotation takes up the turn the mesh no longer has, so in the hands it looks the same.
                        it.rotationOffset = (Quaternion.Euler(like.rotationOffset) * turn).eulerAngles;
                        it.restingRotation = Vector3.zero;
                        turn = Quaternion.identity;
                    }
                    Plugin.Log.LogInfo($"{spec.name}: posed like the {like.itemName} (its resting {like.restingRotation}, held {like.rotationOffset} at {like.positionOffset}; its size at rest {size}); this bar: resting {it.restingRotation}, held {it.rotationOffset}");
                }
                catch (Exception e) { turn = Quaternion.identity; Plugin.Log.LogWarning($"Couldn't pose {spec.name} like the {like.itemName}; it lies as built: {e.Message}"); }
            }
            var mesh = v == StackValue ? StackMesh(spec.size) : Ingot(spec.size);
            if (turn != Quaternion.identity)
            {
                var verts = mesh.vertices; var norms = mesh.normals;
                for (int i = 0; i < verts.Length; i++) { verts[i] = turn * verts[i]; norms[i] = turn * norms[i]; }
                mesh.vertices = verts; mesh.normals = norms;
                mesh.RecalculateBounds(); mesh.RecalculateTangents();
            }
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var box = go.GetComponent<BoxCollider>();
            box.center = mesh.bounds.center; box.size = mesh.bounds.size;
            var sc = go.GetComponentsInChildren<BoxCollider>(true).FirstOrDefault(c => c.isTrigger);
            if (sc != null) sc.size = mesh.bounds.size + Vector3.one * ScanMargin;
            it.verticalOffset = (v == StackValue ? spec.size.y * 1.5f : spec.size.y / 2f) + RestClearance;
        }

        /// <summary>The item's model size along the world axes when it lies at rest (rotation "rest", no turn about up).</summary>
        static Vector3 RestSize(Item like, Quaternion rest)
        {
            var root = like.spawnPrefab.transform;
            var toRoot = root.worldToLocalMatrix;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            foreach (var mf in like.spawnPrefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.GetComponent<MeshRenderer>() == null) continue;
                var b = mf.sharedMesh.bounds;
                var m = toRoot * mf.transform.localToWorldMatrix;
                for (int k = 0; k < 8; k++)
                {
                    var c = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                    var p = rest * m.MultiplyPoint3x4(c);
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                }
            }
            if (float.IsInfinity(min.x)) throw new InvalidOperationException("it has no mesh");
            return max - min;
        }

        /// <summary>The game's own lit material (the Gold bar's, or HDRP/Lit), made a bright silver that still reads in the dark: a light
        /// base colour, metallic but not a mirror (a full mirror shows black where there's nothing to reflect), and a faint glow.</summary>
        static Material Silver(Item gold)
        {
            Material from = null;
            try { from = gold?.spawnPrefab?.GetComponentsInChildren<MeshRenderer>(true).Select(x => x.sharedMaterial).FirstOrDefault(m => m != null); }
            catch (Exception) { /* a Gold bar another mod has changed beyond reading: the plain lit material below is used instead */ }
            var mat = from != null ? new Material(from) : new Material(Shader.Find("HDRP/Lit"));
            mat.name = "SilverBars_Silver";
            var silver = new Color(0.74f, 0.76f, 0.79f);   // a grey silver (0.90 reads as white under a lamp)
            foreach (var tex in new[] { "_BaseColorMap", "_MainTex", "_MaskMap", "_EmissiveColorMap" }) if (mat.HasProperty(tex)) mat.SetTexture(tex, null);
            foreach (var col in new[] { "_BaseColor", "_Color" }) if (mat.HasProperty(col)) mat.SetColor(col, silver);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.6f);      // brushed metal, without needing a reflection probe
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.55f);
            if (mat.HasProperty("_EmissiveColor"))
            {
                mat.SetColor("_EmissiveColor", FaintGlow);
                if (mat.HasProperty("_EmissiveExposureWeight")) mat.SetFloat("_EmissiveExposureWeight", 0f);
            }
            if (mat.HasProperty("_EmissionColor")) { mat.EnableKeyword("_EMISSION"); mat.SetColor("_EmissionColor", FaintGlow); }
            return mat;
        }

        static void AddToMoons(StartOfRound sor)
        {
            var want = (Plugin.MoonBars.Value ?? "").Split(',', ';', ' ').Select(s => int.TryParse(s.Trim(), out int n) ? n : 0).Where(Items.ContainsKey).Distinct().ToList();
            int added = 0;
            foreach (var level in sor.levels ?? new SelectableLevel[0])
            {
                if (level?.spawnableScrap == null || level.sceneName == CompanyScene) continue;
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
        /// <summary>Patched because this is where the game and other mods give scrap its value: a bar takes its own back at once.</summary>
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
        static Mesh StackMesh(Vector3 bar)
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

        static readonly Dictionary<char, string[]> Glyphs = new Dictionary<char, string[]>
        {
            ['$'] = new[] { "..#..", ".####", "#.#..", ".###.", "..#.#", "####.", "..#.." },
            ['0'] = new[] { ".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###." },
            ['1'] = new[] { "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###." },
            ['k'] = new[] { "#....", "#....", "#..#.", "#.#..", "##...", "#.#..", "#..#." },
        };

        /// <summary>The inventory icon, drawn in code: a bright silver ingot (or the stack of six) filling most of the frame,
        /// with a dark outline, on transparent, and the value on it ($1, $10, $100, $1k, $10k) in dark letters edged in white.</summary>
        static Sprite Icon(int value)
        {
            const int N = 128;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "SilverBarIcon_" + value, filterMode = FilterMode.Bilinear };
            var px = new Color32[N * N];
            // (centre x, centre y, bottom width, height) in pixels; y up
            var bars = value == StackValue
                ? new[] { (22f, 30f, 44f, 30f), (64f, 30f, 44f, 30f), (106f, 30f, 44f, 30f), (43f, 60f, 44f, 30f), (85f, 60f, 44f, 30f), (64f, 90f, 44f, 30f) }
                : new[] { (64f, 64f, 122f, 76f) };
            foreach (var (cx, cy, w, h) in bars)
                for (int y = (int)(cy - h / 2); y < cy + h / 2; y++)
                    for (int x = 0; x < N; x++)
                    {
                        if (y < 0 || y >= N) continue;
                        float k = (y + 0.5f - (cy - h / 2)) / h;               // 0 at the bottom, 1 at the top
                        float half = w / 2f - k * h * 0.32f;                    // narrower at the top
                        float dx = Mathf.Abs(x + 0.5f - cx);
                        if (dx > half) continue;
                        float edgeDist = Mathf.Min(half - dx, Mathf.Min(k * h, (1f - k) * h));
                        Color32 c;
                        if (edgeDist < 3f) c = new Color32(52, 56, 66, 255);   // outline
                        else
                        {
                            float lx = (x + 0.5f - cx) / w;
                            float shine = Mathf.Clamp01(1f - Mathf.Abs((lx + (k - 0.5f) * 0.6f) * 6f));   // a diagonal glint
                            int g = (int)(180 + 55 * k + 30 * shine);
                            c = new Color32((byte)Mathf.Min(255, g - 4), (byte)Mathf.Min(255, g), (byte)Mathf.Min(255, g + 6), 255);
                        }
                        px[y * N + x] = c;
                    }
            // the value
            string label = value >= 1000 ? "$" + value / 1000 + "k" : "$" + value;
            int s = label.Length <= 3 ? 5 : 4, tw = label.Length * 6 * s - s, th = 7 * s;
            int ox = (N - tw) / 2, oy = value == StackValue ? 64 - th / 2 : 64 - th / 2 - 2;
            var ink = new bool[N, N];
            for (int ci = 0; ci < label.Length; ci++)
            {
                var gl = Glyphs[label[ci]];
                for (int r = 0; r < 7; r++)
                    for (int col = 0; col < 5; col++)
                        if (gl[r][col] == '#')
                            for (int yy = 0; yy < s; yy++)
                                for (int xx = 0; xx < s; xx++)
                                {
                                    int X = ox + (ci * 6 + col) * s + xx, Y = oy + (6 - r) * s + yy;
                                    if (X >= 0 && X < N && Y >= 0 && Y < N) ink[X, Y] = true;
                                }
            }
            bool plate = value == StackValue;   // over the stack: white letters on a dark plate
            if (plate)
                for (int y = oy - 4; y < oy + th + 4; y++)
                    for (int x = ox - 4; x < ox + tw + 4; x++)
                        if (x >= 0 && x < N && y >= 0 && y < N) px[y * N + x] = new Color32(30, 34, 42, 240);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    if (ink[x, y]) { px[y * N + x] = plate ? new Color32(250, 251, 255, 255) : new Color32(28, 32, 40, 255); continue; }
                    if (plate) continue;
                    bool near = false;
                    for (int dy = -2; dy <= 2 && !near; dy++)
                        for (int dx = -2; dx <= 2 && !near; dx++)
                        {
                            int X = x + dx, Y = y + dy;
                            near = X >= 0 && X < N && Y >= 0 && Y < N && ink[X, Y];
                        }
                    if (near) px[y * N + x] = new Color32(250, 251, 255, 255);
                }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        }
    }

    /// <summary>A silver bar. Its value is its denomination, always: whatever another mod sets (scrap multipliers, value changes on
    /// spawn or load), it's set back, on every machine. Only bars: nothing else's value is ever touched.</summary>
    public class SilverBar : PhysicsProp
    {
        /// <summary>What this bar is worth: 1, 10, 100, 1000 or 10000.</summary>
        public int Denomination;
        const int MostTold = 5;   // how many times a changed value is logged, over all bars
        static int told;
        ScanNodeProperties scan;

        /// <summary>The game's start for an item, then the bar's value.</summary>
        public override void Start() { base.Start(); Keep(); }
        /// <summary>The game's update for an item, then the bar's value: no network message is needed to keep it.</summary>
        public override void Update() { base.Update(); Keep(); }

        internal void Keep()
        {
            if (Denomination <= 0) return;
            if (scrapValue != Denomination)
            {
                if (scrapValue != 0 && told++ < MostTold) Plugin.Log.LogInfo($"{itemProperties?.itemName} was given ${scrapValue} by something; a bar is always worth ${Denomination}");
                scrapValue = Denomination;
            }
            if (scan == null) scan = GetComponentInChildren<ScanNodeProperties>();
            if (scan != null && scan.scrapValue != Denomination) { scan.scrapValue = Denomination; scan.subText = $"Value: ${Denomination}"; }
        }
    }
}
