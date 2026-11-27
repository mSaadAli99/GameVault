// ============================================================================
//  GLACIAL VAULT  -  3D third-person ice-adventure (shooting + chasing yetis)
//  (re-themed from "Glacial Vault": new map, hero, enemies and obstacles)
//  Drop this single file into Assets/Scripts/ of ANY Unity project (2022.3+ / Unity 6),
//  open any scene and press Play. The game builds itself at runtime (no setup needed).
//  Works with both the old Input Manager and the new Input System package.
// ============================================================================
using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

// ---------------------------------------------------------------- input shim
public static class Inp
{
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
    static bool K(System.Func<Keyboard, bool> f) { var k = Keyboard.current; return k != null && f(k); }
    public static Vector2 Move()
    {
        var k = Keyboard.current; if (k == null) return Vector2.zero;
        return new Vector2((k.dKey.isPressed ? 1 : 0) - (k.aKey.isPressed ? 1 : 0),
                           (k.wKey.isPressed ? 1 : 0) - (k.sKey.isPressed ? 1 : 0));
    }
    public static Vector2 Look() { var m = Mouse.current; return m == null ? Vector2.zero : m.delta.ReadValue() * 0.05f; }
    public static bool Sprint() => K(k => k.leftShiftKey.isPressed);
    public static bool Jump()   => K(k => k.spaceKey.wasPressedThisFrame);
    public static bool Esc()    => K(k => k.escapeKey.wasPressedThisFrame);
    public static bool Enter()  => K(k => k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame);
    public static bool Map()    => K(k => k.mKey.wasPressedThisFrame);
    public static bool Fire()   { var m = Mouse.current; return m != null && m.leftButton.isPressed; }
#else
    public static Vector2 Move() => new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
    public static Vector2 Look() => new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
    public static bool Sprint() => Input.GetKey(KeyCode.LeftShift);
    public static bool Jump()   => Input.GetKeyDown(KeyCode.Space);
    public static bool Esc()    => Input.GetKeyDown(KeyCode.Escape);
    public static bool Enter()  => Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
    public static bool Map()    => Input.GetKeyDown(KeyCode.M);
    public static bool Fire()   => Input.GetMouseButton(0);
#endif
}

// ---------------------------------------------------------------- torch flicker
public class Flicker : MonoBehaviour
{
    Light l; float baseI, seed;
    void Start() { l = GetComponent<Light>(); baseI = l.intensity; seed = Random.value * 100f; }
    void Update() { if (l) l.intensity = baseI * (0.8f + 0.4f * Mathf.PerlinNoise(Time.time * 6f, seed)); }
}

// ---------------------------------------------------------------- the game
public class GlacialVaultGame : MonoBehaviour
{
    // ===================== TWEAK ME (easy to change during evaluation) =====================
    const float CELL = 4f, WALL_H = 5f;
    const float WALK_SPEED = 5f, RUN_SPEED = 8f, JUMP_SPEED = 6.5f, GRAVITY = -20f, MOUSE_SENS = 2.2f;
    const int   START_LIVES = 3;
    const float TIME_LIMIT = 360f;      // seconds to find the Polar Star
    const float COLLAPSE_TIME = 75f;    // seconds left to escape once the Star is taken
    const int   KEY_SCORE = 100, DOOR_SCORE = 150, HEART_SCORE = 500, ESCAPE_SCORE = 1000;
    const int   HIT_PENALTY = 50, TIME_BONUS = 5 /*per sec left*/, LIFE_BONUS = 200;
    const float BOULDER_SPEED = 6f, BOULDER_R = 1.8f, BOULDER_ROW = 9.5f;
    const int   BOULDER_COL_A = 5, BOULDER_COL_B = 13;
    // third-person camera + combat
    const float CAM_DIST = 5.5f, CAM_HEIGHT = 1.7f, SHOULDER = 0.7f, TURN_SPEED = 720f;
    const float FIRE_RATE = 0.35f, FIRE_RANGE = 60f;
    const int   ENEMY_HP = 4, ENEMY_SCORE = 250;
    const float ENEMY_SPEED = 3.7f, ENEMY_AGGRO = 18f, ENEMY_RESPAWN = 25f, ENEMY_HIT_COOLDOWN = 1.2f;

    // Legend: # ice wall | S start | E frozen gate (exit) | a b c keys (Ember, Glacier, Aurora)
    //         A B C ice gates (vault, opened in that order) | ^ ice spikes | X falling ice slab | ~ crevasse
    //         G frost yeti (chases you) | H the Polar Star.   The 2-row hall at the bottom holds the spiked ice boulder.
    static readonly string[] MAP = {
        "#####################",
        "ES..#......G..X..a#H#",
        "###.#.#.#.#X###.###.#",
        "#.#.#b#.......#.^.#C#",
        "#.#.#####.#######.#.#",
        "#.......#G^c#..G^.#B#",
        "#^#.#~#X#####.#.#.#.#",
        "#G....#...^.^.X.~.#A#",
        "###.###.###.###.###.#",
        "#...............^.~.#",
        "#.........G.....^.~.#",
        "#####################" };

    static readonly string[] KEY_NAMES = { "Ember", "Glacier", "Aurora" };
    static readonly Color[] KEY_COLS = { Hex("#FF7A3D"), Hex("#4D8DFF"), Hex("#5CFFB0") };
    static readonly Color DEEP = Hex("#0A1A2E"), ACCENT = Hex("#9AE6FF"), LAMP = Hex("#7FDBFF"),
                          STAR = Hex("#FFF0A0"), DANGER = Hex("#FF4D4D");
    static readonly Color AMBIENT = new Color(0.16f, 0.2f, 0.3f), ALARM_AMBIENT = new Color(0.32f, 0.08f, 0.1f);

    // ===================== internals =====================
    enum State { Menu, Playing, Paused, Won, Lost }
    class KeyItem { public int id; public Transform t; public float baseY; public bool got; }
    class DoorItem { public int id; public GameObject go; public Vector3 pos; public bool open; }
    class SpikeItem { public Transform rods; public Vector3 pos; public float off, up; public bool active; }
    class CrusherItem { public Transform t; public Vector3 pos; public float off; }
    class EnemyItem { public Transform t; public Vector3 home; public int hp; public bool alive; public float respawn, atkCd, flash; }

    const string WORLD = "Vault World";
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (FindFirstObjectByType<GlacialVaultGame>() != null) return;   // scene was built with the editor tool
        new GameObject("GameManager").AddComponent<GlacialVaultGame>();
    }
    static void Kill(Object o) { if (Application.isPlaying) Destroy(o); else DestroyImmediate(o); }
    static Color Hex(string h) { Color c; ColorUtility.TryParseHtmlString(h, out c); return c; }

    State state = State.Menu;
    int rows, cols;
    GameObject world;
    CharacterController cc; Transform player, camT; Camera cam;
    Material defaultMat, matWall, matFloor, matMetal, matMetalDark, matWood, matFlame, matGround, matLeaf,
             matPit, matBoulder, matExit, matPedestal, matHeart,
             matJacket, matSkin, matPants, matFur, matScarf, matPack, matGoggle,
             matGuard, matYetiFace, matHorn, matEyes, matCrusher, matCrusherMark, matTracer, matSnow;
    Transform snowRoot; Transform[] flakes;
    AudioSource audioSrc; AudioClip sPick, sHit, sDoor, sHeart, sWin, sSlam, sShoot, sEnemyHit, sEnemyDie;
    List<KeyItem> keys = new List<KeyItem>(); List<DoorItem> doors = new List<DoorItem>();
    List<SpikeItem> spikes = new List<SpikeItem>();
    List<CrusherItem> crushers = new List<CrusherItem>(); List<EnemyItem> enemies = new List<EnemyItem>();
    Transform legL, legR; Vector3 shake;
    Transform boulder, heartObj; Light heartLight, exitLight; Vector3 startPos, checkpoint, exitPos;
    bool[,] seen;
    float yaw, pitch, faceYaw, shootCd, hitMarker, moveAmt, velY, clock, hitCooldown, flash, toastT, lockMsgT, boulderX, bdir = 1f;
    string toast = "", playerName = "Ranger", loseReason = "", bonusText = "";
    int score, lives; float timeLeft; bool[] hasKey = new bool[3]; bool hasHeart, showMap, newBest;
    GUIStyle st;

    // -------------------------------------------------------------- setup
    void Awake()
    {
        InitCommon();
        var existing = GameObject.Find(WORLD);
        if (existing) Bind(existing);                       // scene was baked in the editor
        else
        {
            foreach (var c in FindObjectsByType<Camera>(FindObjectsSortMode.None)) Destroy(c.gameObject);
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None)) Destroy(l.gameObject);
            BuildLevel();
        }
        MakeSnow();
        playerName = PlayerPrefs.GetString("gv_lastname", "Ranger");
        state = State.Menu; UnlockCursor();
    }

    public void BakeEditor() { InitCommon(); BuildLevel(); }   // used by Glacial Vault > Build Project menu

    void InitCommon()
    {
        var p = GameObject.CreatePrimitive(PrimitiveType.Cube);
        defaultMat = p.GetComponent<Renderer>().sharedMaterial; Kill(p);

        var ice = IceTex(0.45f, true); var floorTex = IceTex(0.25f, true); var rough = IceTex(0.5f, false);
        matWall = Mat(new Color(0.7f, 0.85f, 1f), ice, 1.5f, 0.05f, "Wall_Ice");
        matFloor = Mat(new Color(0.6f, 0.75f, 0.9f), floorTex, 1f, 0f, "Floor_Ice");
        matMetal = Mat(new Color(0.75f, 0.92f, 1f), null, 1, 0.9f, "Ice_Crystal"); matMetalDark = Mat(new Color(0.1f, 0.12f, 0.18f), null, 1, 0f, "Metal_Dark");
        matWood = Mat(new Color(0.22f, 0.14f, 0.1f), null, 1, 0f, "Pine_Trunk"); matFlame = Mat(LAMP, null, 1, 3f, "Lantern_Glow");
        matGround = Mat(new Color(0.85f, 0.92f, 1f), rough, 20f, 0f, "Snow_Ground"); matLeaf = Mat(new Color(0.08f, 0.3f, 0.22f), null, 1, 0f, "Pine_Needles");
        matPit = Mat(new Color(0.01f, 0.03f, 0.08f), null, 1, 0f, "Crevasse_Dark"); matBoulder = Mat(new Color(0.88f, 0.95f, 1f), rough, 2f, 0.1f, "Ice_Boulder");
        matExit = Mat(new Color(0.55f, 0.75f, 0.95f), ice, 1.5f, 0.2f, "Gate_Ice"); matPedestal = Mat(new Color(0.5f, 0.62f, 0.75f), ice, 1f, 0f, "Pedestal_Ice");
        matHeart = Mat(STAR, null, 1, 2.5f, "Polar_Star_Glow");
        matJacket = Mat(new Color(0.93f, 0.38f, 0.16f), null, 1, 0f, "Ranger_Parka"); matSkin = Mat(new Color(0.9f, 0.7f, 0.58f), null, 1, 0f, "Ranger_Skin");
        matPants = Mat(new Color(0.12f, 0.16f, 0.28f), null, 1, 0f, "Ranger_Pants"); matFur = Mat(new Color(0.95f, 0.97f, 1f), null, 1, 0f, "Fur_White");
        matScarf = Mat(new Color(0.1f, 0.65f, 0.7f), null, 1, 0f, "Ranger_Scarf"); matPack = Mat(new Color(0.2f, 0.28f, 0.2f), null, 1, 0f, "Ranger_Pack");
        matGoggle = Mat(ACCENT, null, 1, 2f, "Ranger_Goggles");
        matGuard = Mat(new Color(0.82f, 0.88f, 0.95f), null, 1, 0f, "Yeti_Fur"); matYetiFace = Mat(new Color(0.18f, 0.28f, 0.42f), null, 1, 0f, "Yeti_Face");
        matHorn = Mat(new Color(0.85f, 0.8f, 0.65f), null, 1, 0f, "Yeti_Horn"); matEyes = Mat(DANGER, null, 1, 3f, "Yeti_Eyes");
        matCrusher = Mat(new Color(0.6f, 0.82f, 0.98f), ice, 1.5f, 0.25f, "Ice_Slab"); matCrusherMark = Mat(DANGER, null, 1, 0.8f, "Slab_Warning");
        matTracer = Mat(ACCENT, null, 1, 4f, "Bullet_Tracer"); matSnow = Mat(Color.white, null, 1, 1.2f, "Snowflake");

        audioSrc = GetComponent<AudioSource>(); if (!audioSrc) audioSrc = gameObject.AddComponent<AudioSource>();
        audioSrc.playOnAwake = false;
        sPick = Tone(660, 1000, 0.3f, 0.5f); sHit = Tone(220, 60, 0.4f, 0.8f, true); sDoor = Tone(110, 70, 0.7f, 0.8f, true);
        sHeart = Tone(300, 1300, 1.1f, 0.5f); sWin = Tone(520, 1050, 1.4f, 0.5f); sSlam = Tone(90, 35, 0.9f, 1f, true);
        sShoot = Tone(900, 200, 0.12f, 0.5f, true); sEnemyHit = Tone(300, 120, 0.15f, 0.7f, true); sEnemyDie = Tone(250, 40, 0.5f, 0.8f, true);

        RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = 0.024f; RenderSettings.fogColor = DEEP;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = AMBIENT;
    }

    // re-attach to a level that already exists in the scene (built by the editor tool)
    void Bind(GameObject w)
    {
        world = w; rows = MAP.Length; cols = MAP[0].Length; seen = new bool[cols, rows];
        keys.Clear(); doors.Clear(); spikes.Clear(); crushers.Clear(); enemies.Clear(); heartObj = null;
        foreach (var t in w.GetComponentsInChildren<Transform>(true))
        {
            string n = t.name;
            if (n.StartsWith("Key_")) keys.Add(new KeyItem { id = System.Array.IndexOf(KEY_NAMES, n.Substring(4)), t = t, baseY = t.position.y });
            else if (n.StartsWith("Door_")) doors.Add(new DoorItem { id = System.Array.IndexOf(KEY_NAMES, n.Substring(5)), go = t.gameObject, pos = new Vector3(t.position.x, 0, t.position.z) });
            else if (n == "SpikeRods")
            {
                int c = Mathf.RoundToInt(t.position.x / CELL), r = Mathf.RoundToInt(-t.position.z / CELL);
                spikes.Add(new SpikeItem { rods = t, pos = new Vector3(t.position.x, 0, t.position.z), off = (c + r) * 0.7f });
            }
            else if (n == "Boulder") boulder = t;
            else if (n == "PolarStar") { heartObj = t; heartLight = t.GetComponentInChildren<Light>(); }
            else if (n == "ExitLight") exitLight = t.GetComponent<Light>();
            else if (n == "Player") { player = t; cc = t.GetComponent<CharacterController>(); }
            else if (n == "PlayerCamera") { camT = t; cam = t.GetComponent<Camera>(); }
            else if (n == "CrusherBlock")
            {
                int c = Mathf.RoundToInt(t.position.x / CELL), r = Mathf.RoundToInt(-t.position.z / CELL);
                crushers.Add(new CrusherItem { t = t, pos = new Vector3(t.position.x, 0, t.position.z), off = (c + r) * 0.7f });
            }
            else if (n == "Yeti") enemies.Add(NewEnemy(t));
            else if (n == "LegL") legL = t;
            else if (n == "LegR") legR = t;
        }
        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++)
        { if (MAP[r][c] == 'E') exitPos = CellPos(c, r); if (MAP[r][c] == 'S') startPos = CellPos(c, r); }
        boulderX = BOULDER_COL_A * CELL; bdir = 1f; checkpoint = startPos; yaw = -90f; pitch = 15f; faceYaw = yaw; velY = 0f; showMap = false;
        ApplyView();
    }

    Material Mat(Color c, Texture2D tex = null, float tile = 1f, float emis = 0f, string name = "Material")
    {
        var m = new Material(defaultMat); m.color = c; m.name = name;
        if (tex) { m.mainTexture = tex; m.mainTextureScale = new Vector2(tile, tile); }
        if (emis > 0f) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", c * emis); }
        return m;
    }

    Texture2D IceTex(float frost, bool bricks)
    {
        int S = 128; var t = new Texture2D(S, S); var px = new Color[S * S]; var rnd = new System.Random(3);
        for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
        {
            float n = Mathf.PerlinNoise(x * 0.07f, y * 0.07f) * 0.5f + Mathf.PerlinNoise(x * 0.31f + 20, y * 0.31f) * 0.35f + (float)rnd.NextDouble() * 0.15f;
            float v = 0.45f + 0.5f * n;
            if (bricks) { int off = ((y / 32) % 2) * 32; if (y % 32 < 2 || (x + off) % 64 < 2) v *= 0.6f; }   // ice-block seams
            var col = new Color(v * 0.82f, v * 0.93f, v);
            float m = Mathf.PerlinNoise(x * 0.05f + 50, y * 0.05f + 50);
            if (m > 1f - frost) col = Color.Lerp(col, new Color(0.95f, 0.98f, 1f), Mathf.Clamp01((m - (1f - frost)) * 6f));   // frost patches
            px[y * S + x] = col;
        }
        t.SetPixels(px); t.wrapMode = TextureWrapMode.Repeat; t.Apply(); return t;
    }

    AudioClip Tone(float f0, float f1, float dur, float vol, bool noise = false)
    {
        int n = (int)(44100 * dur); var d = new float[n]; float ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)n; ph += 2f * Mathf.PI * Mathf.Lerp(f0, f1, t) / 44100f;
            float s = noise ? Random.value * 2f - 1f : Mathf.Sin(ph);
            d[i] = s * (1f - t) * (1f - t) * vol;
        }
        var c = AudioClip.Create("tone", n, 1, 44100, false); c.SetData(d, 0); return c;
    }
    void Play(AudioClip c) { audioSrc.PlayOneShot(c); }

    GameObject Prim(PrimitiveType t, Vector3 pos, Vector3 sc, Material m, Transform parent, bool col = true, string name = null)
    {
        var g = GameObject.CreatePrimitive(t); g.transform.position = pos; g.transform.SetParent(parent, true);
        g.transform.localScale = sc; g.GetComponent<Renderer>().sharedMaterial = m;
        if (name != null) g.name = name;
        if (!col) Kill(g.GetComponent<Collider>());
        return g;
    }
    Light MakeLight(Transform parent, Vector3 pos, Color c, float range, float intensity, bool flicker)
    {
        var g = new GameObject("Light"); g.transform.position = pos; g.transform.SetParent(parent, true);
        var l = g.AddComponent<Light>(); l.type = LightType.Point; l.color = c; l.range = range; l.intensity = intensity;
        if (flicker) g.AddComponent<Flicker>(); return l;
    }

    char At(int c, int r) { return (c < 0 || r < 0 || r >= rows || c >= cols) ? '#' : MAP[r][c]; }
    Vector3 CellPos(int c, int r) { return new Vector3(c * CELL, 0f, -r * CELL); }

    // -------------------------------------------------------------- level builder
    readonly Dictionary<string, Transform> groups = new Dictionary<string, Transform>();
    Transform Grp(string path)
    {
        Transform parent = world.transform; string key = "";
        foreach (var part in path.Split('/'))
        {
            key += "/" + part; Transform t;
            if (!groups.TryGetValue(key, out t))
            { var g = new GameObject(part); g.transform.SetParent(parent, false); t = g.transform; groups[key] = t; }
            parent = t;
        }
        return parent;
    }

    void BuildLevel()
    {
        if (world) { world.SetActive(false); Kill(world); }
        world = new GameObject(WORLD); groups.Clear(); var wt = world.transform;
        keys.Clear(); doors.Clear(); spikes.Clear(); crushers.Clear(); enemies.Clear(); heartObj = null;
        rows = MAP.Length; cols = MAP[0].Length; seen = new bool[cols, rows];
        Transform gWalls = Grp("Environment/Walls"), gFloors = Grp("Environment/Floors"), gEntr = Grp("Environment/Entrance"),
                  gGround = Grp("Environment/Ground"), gTrees = Grp("Environment/Snowy Pines"), gTorches = Grp("Lighting/Lanterns"),
                  gKeys = Grp("Collectibles/Keys"), gHeart = Grp("Collectibles/Star Chamber"), gDoors = Grp("Puzzle/Ice Gates"),
                  gTraps = Grp("Hazards/Traps"), gEnemies = Grp("Enemies");
        int[] dc = { 1, -1, 0, 0 }, dr = { 0, 0, 1, -1 };

        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++)
        {
            char ch = MAP[r][c]; Vector3 p = CellPos(c, r);
            if (ch == '#') { Prim(PrimitiveType.Cube, p + Vector3.up * WALL_H / 2, new Vector3(CELL, WALL_H, CELL), matWall, gWalls, true, "Wall"); continue; }
            if (ch == 'E')
            {
                exitPos = p;
                Prim(PrimitiveType.Cube, p + Vector3.up * WALL_H / 2, new Vector3(CELL, WALL_H, CELL), matExit, gEntr, true, "Frozen Gate");
                var rune = Prim(PrimitiveType.Cube, p + new Vector3(CELL / 2f, 2.4f, 0), new Vector3(0.15f, 1.6f, 1.6f), Mat(ACCENT, null, 1, 1.5f, "Gate_Rune"), gEntr, false, "Gate Rune");
                rune.transform.rotation = Quaternion.Euler(45f, 0f, 0f);
                exitLight = MakeLight(gEntr, p + new Vector3(CELL / 2f + 1.5f, 2.4f, 0), ACCENT, 9f, 1.5f, false); exitLight.gameObject.name = "ExitLight";
                continue;
            }
            if (ch == '~')
            {
                var pit = new GameObject("Crevasse"); pit.transform.SetParent(gTraps, false);
                Prim(PrimitiveType.Cube, p + Vector3.down * 8.5f, new Vector3(CELL, 1, CELL), matPit, pit.transform, true, "Pit Bottom");
                for (int i = 0; i < 4; i++)
                {
                    Vector3 o = new Vector3(dc[i], 0, dr[i]) * (CELL / 2f);
                    Vector3 sc = dc[i] != 0 ? new Vector3(0.1f, 8f, CELL) : new Vector3(CELL, 8f, 0.1f);
                    Prim(PrimitiveType.Cube, p + o + Vector3.down * 4f, sc, matPit, pit.transform, false, "Pit Wall");
                }
                MakeLight(pit.transform, p + Vector3.down * 3f, ACCENT, 9f, 2f, true);
            }
            else Prim(PrimitiveType.Cube, p + Vector3.down * 0.25f, new Vector3(CELL, 0.5f, CELL), matFloor, gFloors, true, "Floor");

            switch (ch)
            {
                case 'S': startPos = p; break;
                case 'a': case 'b': case 'c': MakeKey(ch - 'a', p, gKeys); break;
                case 'A': case 'B': case 'C': MakeDoor(ch - 'A', p, gDoors); break;
                case '^': MakeSpikes(p, (c + r) * 0.7f, gTraps); break;
                case 'H': MakeHeart(p, gHeart); break;
                case 'X': MakeCrusher(p, (c + r) * 0.7f, gTraps); break;
                case 'G': MakeGuardian(p, gEnemies); break;
            }
            if ((ch == '.' || ch == 'S') && ((c * 5 + r * 3) % 7 == 0))
                for (int i = 0; i < 4; i++)
                    if (At(c + dc[i], r + dr[i]) == '#') { MakeTorch(p, new Vector3(dc[i], 0, -dr[i]), gTorches); break; }
        }
        MakeTorch(startPos, Vector3.forward, gTorches);

        float x0 = -2f, x1 = (cols - 1) * CELL + 2f, z1 = 2f, z0 = -(rows - 1) * CELL - 2f, zm = (z0 + z1) / 2f;
        Prim(PrimitiveType.Cube, new Vector3((x0 + x1) / 2f, -0.5f, z1 + 100f), new Vector3(500, 1, 200), matGround, gGround, true, "Ground North");
        Prim(PrimitiveType.Cube, new Vector3((x0 + x1) / 2f, -0.5f, z0 - 100f), new Vector3(500, 1, 200), matGround, gGround, true, "Ground South");
        Prim(PrimitiveType.Cube, new Vector3(x0 - 100f, -0.5f, zm), new Vector3(200, 1, z1 - z0), matGround, gGround, true, "Ground West");
        Prim(PrimitiveType.Cube, new Vector3(x1 + 100f, -0.5f, zm), new Vector3(200, 1, z1 - z0), matGround, gGround, true, "Ground East");
        var rnd = new System.Random(7); int made = 0;
        while (made < 60)
        {
            float x = (float)rnd.NextDouble() * 150f - 45f, z = (float)rnd.NextDouble() * 120f - 85f;
            if (x > x0 - 6f && x < x1 + 6f && z < z1 + 6f && z > z0 - 6f) continue;
            float h = 7f + (float)rnd.NextDouble() * 5f;
            var tree = new GameObject("Pine"); tree.transform.SetParent(gTrees, false);
            Prim(PrimitiveType.Cylinder, new Vector3(x, h / 2f, z), new Vector3(0.6f, h / 2f, 0.6f), matWood, tree.transform, false, "Trunk");
            float w = 5f + (float)rnd.NextDouble() * 2.5f;
            for (int tier = 0; tier < 3; tier++)                       // three stacked, snow-capped needle layers
            {
                float k = 1f - tier * 0.3f, ty = h * 0.55f + tier * h * 0.2f;
                Prim(PrimitiveType.Sphere, new Vector3(x, ty, z), new Vector3(w * k, w * 0.55f * k, w * k), matLeaf, tree.transform, false, "Needles");
                Prim(PrimitiveType.Sphere, new Vector3(x, ty + w * 0.2f * k, z), new Vector3(w * 0.7f * k, w * 0.25f * k, w * 0.7f * k), matGround, tree.transform, false, "Snow Cap");
            }
            made++;
        }

        boulderX = BOULDER_COL_A * CELL; bdir = 1f;
        boulder = MakeBoulder(gTraps);

        var pg = new GameObject("Player"); pg.transform.position = startPos + Vector3.up * 0.1f; pg.transform.SetParent(wt, true);
        cc = pg.AddComponent<CharacterController>(); cc.height = 1.8f; cc.radius = 0.4f; cc.center = new Vector3(0, 0.9f, 0); cc.stepOffset = 0.3f;
        player = pg.transform; MakePlayerModel(player);
        var cg = new GameObject("PlayerCamera"); cg.transform.SetParent(wt, false);
        cam = cg.AddComponent<Camera>(); cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = DEEP;
        cam.fieldOfView = 65f; cam.nearClipPlane = 0.1f; cam.farClipPlane = 150f; cg.AddComponent<AudioListener>(); camT = cg.transform;
        var tl = MakeLight(player, player.position + Vector3.up * 2.4f, new Color(0.8f, 0.92f, 1f), 15f, 2.6f, true);
        tl.gameObject.name = "RangerHeadlamp";
        yaw = -90f; pitch = 15f; faceYaw = yaw; velY = 0f; checkpoint = startPos; showMap = false;
        ApplyView();
    }

    void MakeTorch(Vector3 p, Vector3 dir, Transform parent)          // frost lantern on a wall bracket
    {
        Vector3 w = p + dir * (CELL / 2f - 0.2f) + Vector3.up * 2.2f;
        var root = new GameObject("Lantern"); root.transform.position = w; root.transform.SetParent(parent, true);
        Prim(PrimitiveType.Cylinder, w, new Vector3(0.1f, 0.35f, 0.1f), matMetalDark, root.transform, false, "Bracket");
        Prim(PrimitiveType.Cube, w + Vector3.up * 0.75f, new Vector3(0.34f, 0.08f, 0.34f), matMetalDark, root.transform, false, "Cap");
        Prim(PrimitiveType.Sphere, w + Vector3.up * 0.45f, new Vector3(0.42f, 0.5f, 0.42f), matFlame, root.transform, false, "Glow Orb");
        MakeLight(root.transform, w + Vector3.up * 0.5f - dir * 0.7f, LAMP, 11f, 2.2f, true);
    }

    void MakeKey(int id, Vector3 p, Transform wt)                     // a floating rune-gem on a short shaft
    {
        var root = new GameObject("Key_" + KEY_NAMES[id]); root.transform.SetParent(wt, true);
        Vector3 b = p + Vector3.up * 1.3f; root.transform.position = b;
        var m = Mat(KEY_COLS[id], null, 1, 1.8f, "Key_" + KEY_NAMES[id]);
        var gem = Prim(PrimitiveType.Cube, b + new Vector3(0, 0.35f, 0), Vector3.one * 0.42f, m, root.transform, false, "Gem");
        gem.transform.rotation = Quaternion.Euler(45, 0, 45);
        Prim(PrimitiveType.Cylinder, b + new Vector3(0, -0.2f, 0), new Vector3(0.08f, 0.45f, 0.08f), m, root.transform, false, "Shaft");
        Prim(PrimitiveType.Cube, b + new Vector3(0.14f, -0.5f, 0), new Vector3(0.28f, 0.08f, 0.08f), m, root.transform, false, "Tooth");
        Prim(PrimitiveType.Cube, b + new Vector3(0.12f, -0.32f, 0), new Vector3(0.22f, 0.08f, 0.08f), m, root.transform, false, "Tooth");
        MakeLight(root.transform, b, KEY_COLS[id], 7f, 2f, false);
        keys.Add(new KeyItem { id = id, t = root.transform, baseY = b.y });
    }

    void MakeDoor(int id, Vector3 p, Transform wt)
    {
        var m = Mat(Color.Lerp(Color.white, KEY_COLS[id], 0.55f), matWall.mainTexture as Texture2D, 1.5f, 0.35f, "Door_" + KEY_NAMES[id]);
        var g = Prim(PrimitiveType.Cube, p + Vector3.up * WALL_H / 2, new Vector3(CELL * 0.98f, WALL_H, CELL * 0.98f), m, wt);
        g.name = "Door_" + KEY_NAMES[id];
        doors.Add(new DoorItem { id = id, go = g, pos = p });
    }

    void MakeSpikes(Vector3 p, float off, Transform parent)           // clusters of leaning ice crystals that thrust up
    {
        var root = new GameObject("SpikeTrap"); root.transform.position = p; root.transform.SetParent(parent, true);
        Prim(PrimitiveType.Cube, p + Vector3.up * 0.04f, new Vector3(CELL * 0.85f, 0.08f, CELL * 0.85f), matMetalDark, root.transform, false, "Base Plate");
        var rods = new GameObject("SpikeRods"); rods.transform.position = p; rods.transform.SetParent(root.transform, true);
        var rnd = new System.Random((int)(Mathf.Abs(p.x) * 31f + Mathf.Abs(p.z) * 17f));
        for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++)
        {
            float h = 0.5f + (float)rnd.NextDouble() * 0.12f;
            var s = Prim(PrimitiveType.Capsule, p + new Vector3(i * 1.05f, h, j * 1.05f), new Vector3(0.24f, h, 0.24f), matMetal, rods.transform, false, "Ice Crystal");
            s.transform.rotation = Quaternion.Euler(((float)rnd.NextDouble() - 0.5f) * 16f, 0f, ((float)rnd.NextDouble() - 0.5f) * 16f);
        }
        spikes.Add(new SpikeItem { rods = rods.transform, pos = p, off = off });
    }

    void MakeHeart(Vector3 p, Transform wt)                           // the Polar Star: a glowing gem ringed by ice shards
    {
        Prim(PrimitiveType.Cube, p + new Vector3(0, 0.2f, 0), new Vector3(3f, 0.4f, 3f), matPedestal, wt);
        Prim(PrimitiveType.Cube, p + new Vector3(0, 0.6f, 0), new Vector3(2.4f, 0.4f, 2.4f), matPedestal, wt);
        Prim(PrimitiveType.Cube, p + new Vector3(0, 1.0f, 0), new Vector3(1.8f, 0.4f, 1.8f), matPedestal, wt);
        var root = new GameObject("PolarStar"); root.transform.SetParent(wt, true); root.transform.position = p + Vector3.up * 2.4f;
        var core = Prim(PrimitiveType.Cube, root.transform.position, Vector3.one * 0.8f, matHeart, root.transform, false, "Star Core");
        core.transform.rotation = Quaternion.Euler(45, 45, 0);
        for (int i = 0; i < 4; i++)
        {
            float a = i * 90f * Mathf.Deg2Rad;
            var sh = Prim(PrimitiveType.Capsule, root.transform.position + new Vector3(Mathf.Cos(a) * 0.95f, 0f, Mathf.Sin(a) * 0.95f), new Vector3(0.18f, 0.35f, 0.18f), matMetal, root.transform, false, "Orbit Shard");
            sh.transform.rotation = Quaternion.Euler(0, -i * 90f, 35f);
        }
        heartObj = root.transform; heartLight = MakeLight(root.transform, root.transform.position, STAR, 16f, 3.5f, false);
    }

    void MakeCrusher(Vector3 p, float off, Transform parent)          // a falling ice slab with icicles underneath
    {
        var root = new GameObject("Crusher"); root.transform.position = p; root.transform.SetParent(parent, true);
        Prim(PrimitiveType.Cube, p + Vector3.up * 0.05f, new Vector3(CELL * 0.9f, 0.08f, CELL * 0.9f), matCrusherMark, root.transform, false, "Warning Plate");
        Vector3 top = p + Vector3.up * (WALL_H / 2f + WALL_H * 0.95f);
        var blk = new GameObject("CrusherBlock"); blk.transform.position = top; blk.transform.SetParent(root.transform, true);   // unit-scale holder that moves
        Prim(PrimitiveType.Cube, top, new Vector3(CELL * 0.9f, WALL_H, CELL * 0.9f), matCrusher, blk.transform, false, "Slab");
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2)
            Prim(PrimitiveType.Capsule, top + new Vector3(i * 1.0f, -WALL_H / 2f - 0.15f, j * 1.0f), new Vector3(0.3f, 0.6f, 0.3f), matMetal, blk.transform, false, "Icicle");
        crushers.Add(new CrusherItem { t = blk.transform, pos = p, off = off });
    }

    void MakeGuardian(Vector3 p, Transform parent)                    // the Frost Yeti: hulking, horned, glowing red eyes
    {
        var root = new GameObject("Yeti"); root.transform.position = p; root.transform.SetParent(parent, true);
        Transform r = root.transform;
        Prim(PrimitiveType.Cube, p + new Vector3(0, 1.2f, 0), new Vector3(1.3f, 1.7f, 0.95f), matGuard, r, true, "Body");
        Prim(PrimitiveType.Cube, p + new Vector3(0, 2.4f, 0.05f), new Vector3(0.85f, 0.7f, 0.75f), matGuard, r, true, "Head");
        Prim(PrimitiveType.Cube, p + new Vector3(0, 2.35f, 0.43f), new Vector3(0.55f, 0.4f, 0.06f), matYetiFace, r, false, "Face");
        for (int s = -1; s <= 1; s += 2)
        {
            Prim(PrimitiveType.Sphere, p + new Vector3(0.17f * s, 2.42f, 0.47f), Vector3.one * 0.13f, matEyes, r, false, "Eye");
            Prim(PrimitiveType.Cube, p + new Vector3(0.12f * s, 2.17f, 0.47f), new Vector3(0.07f, 0.14f, 0.05f), matFur, r, false, "Fang");
            var horn = Prim(PrimitiveType.Capsule, p + new Vector3(0.45f * s, 2.85f, 0f), new Vector3(0.14f, 0.28f, 0.14f), matHorn, r, false, "Horn");
            horn.transform.rotation = Quaternion.Euler(0, 0, -25f * s);
            Prim(PrimitiveType.Cube, p + new Vector3(0.95f * s, 1.3f, 0.1f), new Vector3(0.4f, 1.5f, 0.4f), matGuard, r, false, "Arm");
            Prim(PrimitiveType.Sphere, p + new Vector3(0.95f * s, 0.5f, 0.1f), Vector3.one * 0.5f, matYetiFace, r, false, "Fist");
            Prim(PrimitiveType.Cube, p + new Vector3(0.35f * s, 0.3f, 0f), new Vector3(0.5f, 0.6f, 0.55f), matGuard, r, false, "Leg");
        }
        for (int i = -1; i <= 1; i++)                                  // ice spines down the back
        {
            var sp = Prim(PrimitiveType.Capsule, p + new Vector3(0.3f * i, i == 0 ? 2.15f : 1.9f, -0.55f), new Vector3(0.14f, 0.3f, 0.14f), matMetal, r, false, "Back Spine");
            sp.transform.rotation = Quaternion.Euler(-50f, 0, 0);
        }
        MakeLight(r, p + new Vector3(0, 2.4f, 0.7f), DANGER, 6f, 1.5f, false);
        enemies.Add(NewEnemy(r));
    }

    Transform MakeBoulder(Transform parent)                           // giant ice ball bristling with frost spikes
    {
        var root = new GameObject("Boulder"); root.transform.SetParent(parent, false);
        Vector3 c = new Vector3(boulderX, BOULDER_R, -BOULDER_ROW * CELL); root.transform.position = c;
        Prim(PrimitiveType.Sphere, c, Vector3.one * BOULDER_R * 2f, matBoulder, root.transform, false, "Ball");
        int n = 16; float ga = Mathf.PI * (3f - Mathf.Sqrt(5f));
        for (int i = 0; i < n; i++)
        {
            float y = 1f - (i / (float)(n - 1)) * 2f, rad = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y)), th = ga * i;
            Vector3 dir = new Vector3(Mathf.Cos(th) * rad, y, Mathf.Sin(th) * rad);
            var sp = Prim(PrimitiveType.Capsule, c + dir * (BOULDER_R + 0.15f), new Vector3(0.4f, 0.45f, 0.4f), matMetal, root.transform, false, "Frost Spike");
            sp.transform.rotation = Quaternion.FromToRotation(Vector3.up, dir);
        }
        return root.transform;
    }

    // ---- gentle snowfall that follows the player (runtime only, not baked into the scene) ----
    void MakeSnow()
    {
        if (snowRoot) return;
        snowRoot = new GameObject("Snowfall").transform; snowRoot.SetParent(transform, false);
        flakes = new Transform[160];
        for (int i = 0; i < flakes.Length; i++)
            flakes[i] = Prim(PrimitiveType.Sphere, new Vector3(Random.Range(-15f, 15f), Random.Range(-1f, 12f), Random.Range(-15f, 15f)),
                             Vector3.one * Random.Range(0.06f, 0.14f), matSnow, snowRoot, false, "Flake").transform;
    }
    void UpdateSnow(float dt)
    {
        if (flakes == null || player == null) return;
        Vector3 c = player.position;
        for (int i = 0; i < flakes.Length; i++)
        {
            Vector3 p = flakes[i].position;
            p.y -= (2.2f + (i % 5) * 0.5f) * dt; p.x += Mathf.Sin(clock * 0.8f + i) * 0.6f * dt;
            if (p.y < c.y - 1f || Mathf.Abs(p.x - c.x) > 16f || Mathf.Abs(p.z - c.z) > 16f)
                p = c + new Vector3(Random.Range(-15f, 15f), Random.Range(6f, 12f), Random.Range(-15f, 15f));
            flakes[i].position = p;
        }
    }
    EnemyItem NewEnemy(Transform t) { return new EnemyItem { t = t, home = t.position, hp = ENEMY_HP, alive = true }; }

    void MakePlayerModel(Transform pg)                                // the Arctic Ranger
    {
        Vector3 b = pg.position;
        Prim(PrimitiveType.Capsule, b + new Vector3(0, 1.0f, 0), new Vector3(0.62f, 0.5f, 0.5f), matJacket, pg, false, "Parka");
        Prim(PrimitiveType.Cube, b + new Vector3(0, 0.66f, 0), new Vector3(0.6f, 0.1f, 0.48f), matMetalDark, pg, false, "Belt");
        Prim(PrimitiveType.Sphere, b + new Vector3(0, 1.7f, 0.04f), Vector3.one * 0.32f, matSkin, pg, false, "Head");
        Prim(PrimitiveType.Sphere, b + new Vector3(0, 1.74f, -0.08f), Vector3.one * 0.5f, matFur, pg, false, "Fur Hood");
        Prim(PrimitiveType.Cube, b + new Vector3(0, 1.75f, 0.2f), new Vector3(0.36f, 0.1f, 0.1f), matGoggle, pg, false, "Goggles");
        Prim(PrimitiveType.Cylinder, b + new Vector3(0, 1.5f, 0), new Vector3(0.42f, 0.05f, 0.42f), matScarf, pg, false, "Scarf");
        Prim(PrimitiveType.Cube, b + new Vector3(0, 1.05f, -0.32f), new Vector3(0.42f, 0.6f, 0.22f), matPack, pg, false, "Backpack");
        legL = Prim(PrimitiveType.Cylinder, b + new Vector3(-0.15f, 0.35f, 0), new Vector3(0.2f, 0.35f, 0.2f), matPants, pg, false, "LegL").transform;
        legR = Prim(PrimitiveType.Cylinder, b + new Vector3(0.15f, 0.35f, 0), new Vector3(0.2f, 0.35f, 0.2f), matPants, pg, false, "LegR").transform;
        Prim(PrimitiveType.Cube, b + new Vector3(0.32f, 1.1f, 0.2f), new Vector3(0.16f, 0.16f, 0.5f), matJacket, pg, false, "Arm");
        Prim(PrimitiveType.Cube, b + new Vector3(0.32f, 1.15f, 0.5f), new Vector3(0.12f, 0.14f, 0.45f), matMetalDark, pg, false, "Blaster");
        Prim(PrimitiveType.Cube, b + new Vector3(0.32f, 1.15f, 0.78f), new Vector3(0.08f, 0.08f, 0.1f), matGoggle, pg, false, "Blaster Tip");
    }

    // -------------------------------------------------------------- game flow
    void StartGame()
    {
        playerName = playerName.Replace("|", "").Replace(";", "").Trim(); if (playerName.Length == 0) playerName = "Ranger";
        PlayerPrefs.SetString("gv_lastname", playerName);
        score = 0; lives = START_LIVES; timeLeft = TIME_LIMIT; hasHeart = false; collapsing = false;
        hasKey = new bool[3]; bonusText = ""; showMap = false; hitCooldown = 0;
        RenderSettings.ambientLight = AMBIENT;
        state = State.Playing; LockCursor(); Play(sSlam);
        Say("The gate freezes shut behind you! Find the Polar Star and escape.", 4f);
    }
    bool collapsing;

    void NewRun() { BuildLevel(); StartGame(); }
    void ToMenu() { BuildLevel(); state = State.Menu; UnlockCursor(); }
    void SetPaused(bool p) { state = p ? State.Paused : State.Playing; if (p) UnlockCursor(); else LockCursor(); }
    void LockCursor() { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
    void UnlockCursor() { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
    void Say(string s, float t = 3f) { toast = s; toastT = t; }
    void ApplyView() { faceYaw = yaw; player.rotation = Quaternion.Euler(0, faceYaw, 0); UpdateCamera(); }
    void LateUpdate() { if (player && camT) UpdateCamera(); }

    // third-person orbit camera behind the shoulder; a SphereCast pulls it in when a wall is in the way
    void UpdateCamera()
    {
        Vector3 pivot = player.position + Vector3.up * CAM_HEIGHT;
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0);
        Vector3 offset = rot * new Vector3(SHOULDER, 0, -CAM_DIST);
        float len = offset.magnitude; Vector3 dirv = offset / len; RaycastHit hit;
        if (Physics.SphereCast(pivot, 0.25f, dirv, out hit, len, ~0, QueryTriggerInteraction.Ignore)) len = Mathf.Max(0.6f, hit.distance - 0.1f);
        camT.position = pivot + dirv * len + shake; camT.rotation = rot;
    }

    void Update()
    {
        float dt = Time.deltaTime; if (state == State.Paused) dt = 0f;
        if (hitCooldown > 0) hitCooldown -= dt;
        if (flash > 0) flash -= dt * 1.5f;
        if (toastT > 0) toastT -= Time.deltaTime;
        Animate(dt); UpdateSnow(dt);
        switch (state)
        {
            case State.Menu: if (Inp.Enter() && playerName.Trim().Length > 0) StartGame(); break;
            case State.Playing: PlayGame(dt); break;
            case State.Paused: if (Inp.Esc()) SetPaused(false); break;
            case State.Won: case State.Lost: if (Inp.Enter()) NewRun(); break;
        }
    }

    void PlayGame(float dt)
    {
        if (Inp.Esc()) { SetPaused(true); return; }
        if (Inp.Map()) showMap = !showMap;
        MovePlayer(dt);
        timeLeft -= dt;
        if (timeLeft <= 0f) { Lose(hasHeart ? "The vault collapsed on you!" : "The vault froze over forever."); return; }
        int pc = Mathf.RoundToInt(player.position.x / CELL), pr = Mathf.RoundToInt(-player.position.z / CELL);
        for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++)
            if (pc + a >= 0 && pc + a < cols && pr + b >= 0 && pr + b < rows) seen[pc + a, pr + b] = true;
        CheckHazards(); if (state != State.Playing) return;
        Interact(); if (state != State.Playing) return;
        UpdateEnemies(dt);
        shake = hasHeart ? Random.insideUnitSphere * 0.05f : Vector3.zero;
    }

    void MovePlayer(float dt)
    {
        Vector2 look = Inp.Look() * MOUSE_SENS; yaw += look.x; pitch = Mathf.Clamp(pitch - look.y, -10f, 55f);
        Vector2 mv = Inp.Move();
        Vector3 dir = Quaternion.Euler(0, yaw, 0) * new Vector3(mv.x, 0, mv.y);   // camera-relative movement
        if (dir.sqrMagnitude > 1f) dir.Normalize();
        bool firing = Inp.Fire();
        float target = firing ? yaw : (dir.sqrMagnitude > 0.01f ? Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg : faceYaw);
        faceYaw = Mathf.MoveTowardsAngle(faceYaw, target, TURN_SPEED * dt);
        player.rotation = Quaternion.Euler(0, faceYaw, 0);
        if (firing) Shoot();
        if (cc.isGrounded) { if (velY < 0) velY = -2f; if (Inp.Jump()) velY = JUMP_SPEED; }
        velY += GRAVITY * dt; moveAmt = dir.magnitude;
        cc.Move((dir * (Inp.Sprint() ? RUN_SPEED : WALK_SPEED) + Vector3.up * velY) * dt);
    }

    // ---- shooting: a raycast from the camera centre (the crosshair) ----
    void Shoot()
    {
        if (shootCd > 0f) return;
        shootCd = FIRE_RATE; Play(sShoot);
        Ray r = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        float skip = Vector3.Distance(camT.position, player.position + Vector3.up * 1.2f) + 0.7f;   // start in front of the player
        Vector3 o = r.origin + r.direction * skip, end = o + r.direction * FIRE_RANGE; RaycastHit hit;
        if (Physics.Raycast(o, r.direction, out hit, FIRE_RANGE, ~0, QueryTriggerInteraction.Ignore))
        {
            end = hit.point;
            foreach (var e in enemies) if (e.alive && hit.collider.transform.IsChildOf(e.t)) DamageEnemy(e);
        }
        Vector3 muzzle = player.position + Vector3.up * 1.2f + player.forward * 0.8f, d = end - muzzle;
        var tr = Prim(PrimitiveType.Cube, muzzle + d / 2f, new Vector3(0.05f, 0.05f, d.magnitude), matTracer, null, false);
        if (d.sqrMagnitude > 0.001f) tr.transform.rotation = Quaternion.LookRotation(d); Destroy(tr, 0.06f);
    }

    void DamageEnemy(EnemyItem e)
    {
        e.hp--; e.flash = 0.15f; hitMarker = 0.15f;
        if (e.hp > 0) { Play(sEnemyHit); return; }
        e.alive = false; e.respawn = ENEMY_RESPAWN; e.t.gameObject.SetActive(false); score += ENEMY_SCORE; Play(sEnemyDie);
        Say("Yeti defeated!  +" + ENEMY_SCORE, 2.5f);
    }

    // ---- chasing enemies: breadth-first search over the maze grid gives the next cell towards the player ----
    bool Walk(int c, int r)
    {
        char ch = At(c, r);
        if (ch == '#' || ch == 'E' || ch == '~') return false;
        if (ch >= 'A' && ch <= 'C') { foreach (var d in doors) if (d.id == ch - 'A') return d.open; return false; }
        return true;
    }

    Vector3 NextStep(Vector3 from, Vector3 to)
    {
        int ec = Mathf.RoundToInt(from.x / CELL), er = Mathf.RoundToInt(-from.z / CELL);
        int pc = Mathf.RoundToInt(to.x / CELL), pr = Mathf.RoundToInt(-to.z / CELL);
        if (ec == pc && er == pr) return to;
        int s = er * cols + ec, g = pr * cols + pc; var prev = new int[cols * rows];
        for (int i = 0; i < prev.Length; i++) prev[i] = -2;
        prev[s] = -1; var q = new Queue<int>(); q.Enqueue(s); int[] dcs = { 1, -1, 0, 0 }, drs = { 0, 0, 1, -1 };
        while (q.Count > 0)
        {
            int cur = q.Dequeue(); if (cur == g) break;
            for (int k = 0; k < 4; k++)
            {
                int nc = cur % cols + dcs[k], nr = cur / cols + drs[k];
                if (!Walk(nc, nr)) continue;
                int ni = nr * cols + nc; if (prev[ni] != -2) continue;
                prev[ni] = cur; q.Enqueue(ni);
            }
        }
        if (prev[g] == -2) return from;
        int node = g; while (prev[node] != s) node = prev[node];
        return CellPos(node % cols, node / cols);
    }

    void UpdateEnemies(float dt)
    {
        Vector3 pp = player.position;
        foreach (var e in enemies)
        {
            if (!e.alive)
            {
                e.respawn -= dt;
                if (e.respawn <= 0f) { e.alive = true; e.hp = ENEMY_HP; e.t.position = e.home; e.t.gameObject.SetActive(true); }
                continue;
            }
            e.atkCd -= dt; e.flash -= dt;
            e.t.localScale = Vector3.one * (e.flash > 0f ? 1.12f : 1f);
            Vector3 d = pp - e.t.position; d.y = 0f; float dist = d.magnitude;
            if (dist > ENEMY_AGGRO) { e.t.position = new Vector3(e.t.position.x, Mathf.Sin(clock * 2f) * 0.05f, e.t.position.z); continue; }   // idle
            Vector3 mv = NextStep(e.t.position, pp) - e.t.position; mv.y = 0f;                                                               // chase
            if (dist > 1.4f && mv.sqrMagnitude > 0.0025f) e.t.position += mv.normalized * Mathf.Min(ENEMY_SPEED * dt, mv.magnitude);
            if (d.sqrMagnitude > 0.01f) e.t.rotation = Quaternion.Slerp(e.t.rotation, Quaternion.LookRotation(d.normalized), dt * 8f);
            e.t.position = new Vector3(e.t.position.x, Mathf.Abs(Mathf.Sin(clock * 6f)) * 0.08f, e.t.position.z);
            if (dist < 1.6f && e.atkCd <= 0f && hitCooldown <= 0f && pp.y < 1.5f)                                                            // close-quarter attack
            {
                e.atkCd = ENEMY_HIT_COOLDOWN; Hurt("mauled by a frost yeti", false);
                if (state == State.Playing) cc.Move(-d.normalized * 2.5f);
            }
        }
    }

    void CheckHazards()
    {
        Vector3 pp = player.position;
        foreach (var s in spikes)
            if (s.active && Mathf.Abs(pp.x - s.pos.x) < 1.7f && Mathf.Abs(pp.z - s.pos.z) < 1.7f && pp.y < 0.8f) { Hurt("skewered by ice spikes"); return; }
        float dx = pp.x - boulder.position.x, dz = pp.z - boulder.position.z, rr = BOULDER_R + 0.4f;
        if (dx * dx + dz * dz < rr * rr && pp.y < BOULDER_R) { Hurt("flattened by the ice boulder"); return; }
        foreach (var k in crushers)
            if (k.t.position.y - WALL_H / 2f < 2.2f && Mathf.Abs(pp.x - k.pos.x) < 2f && Mathf.Abs(pp.z - k.pos.z) < 2f && pp.y < 2f) { Hurt("crushed by a falling ice slab"); return; }
        if (pp.y < -3f) Hurt("swallowed by a crevasse");
    }

    void Hurt(string why, bool respawn = true)
    {
        if (hitCooldown > 0f || state != State.Playing) return;
        hitCooldown = 1.2f; lives--; score = Mathf.Max(0, score - HIT_PENALTY); flash = 1f; Play(sHit);
        if (lives <= 0) { Lose("You were " + why + "."); return; }
        Say("-" + HIT_PENALTY + " points!  Lives left: " + lives, 2.5f);
        if (respawn) { cc.enabled = false; player.position = checkpoint; cc.enabled = true; velY = 0f; }
    }

    void Interact()
    {
        Vector3 pp = player.position;
        foreach (var k in keys)
            if (!k.got && Vector3.Distance(pp + Vector3.up, k.t.position) < 1.8f)
            {
                k.got = true; hasKey[k.id] = true; k.t.gameObject.SetActive(false); score += KEY_SCORE; checkpoint = pp; Play(sPick);
                Say(KEY_NAMES[k.id] + " Key collected!  +" + KEY_SCORE, 2.5f);
            }
        foreach (var d in doors)
        {
            if (d.open) continue;
            float dd = Vector2.Distance(new Vector2(pp.x, pp.z), new Vector2(d.pos.x, d.pos.z));
            if (dd > CELL / 2f + 1.6f) continue;
            if (hasKey[d.id])
            {
                d.open = true; d.go.GetComponent<Collider>().enabled = false; score += DOOR_SCORE; Play(sDoor);
                Say("The " + KEY_NAMES[d.id] + " gate melts away!  +" + DOOR_SCORE, 2.5f);
            }
            else if (Time.time > lockMsgT) { Say("Frozen shut! This gate needs the " + KEY_NAMES[d.id] + " Key.", 2.5f); lockMsgT = Time.time + 3f; }
        }
        if (!hasHeart && heartObj && Vector3.Distance(pp + Vector3.up, heartObj.position) < 2.4f)
        {
            hasHeart = true; collapsing = true; score += HEART_SCORE; checkpoint = pp; heartObj.gameObject.SetActive(false);
            timeLeft = Mathf.Min(timeLeft, COLLAPSE_TIME); Play(sHeart);
            RenderSettings.ambientLight = ALARM_AMBIENT;
            Say("THE POLAR STAR!  +" + HEART_SCORE + "\nThe vault is cracking apart - RUN to the gate!", 5f);
        }
        float de = Vector2.Distance(new Vector2(pp.x, pp.z), new Vector2(exitPos.x, exitPos.z));
        if (de < CELL / 2f + 1.6f)
        {
            if (hasHeart) Win();
            else if (Time.time > lockMsgT) { Say("The gate is frozen solid. Only the Polar Star can melt it.", 2.5f); lockMsgT = Time.time + 3f; }
        }
    }

    void Win()
    {
        int tb = Mathf.CeilToInt(timeLeft) * TIME_BONUS, lb = lives * LIFE_BONUS;
        score += ESCAPE_SCORE + tb + lb;
        bonusText = "Escape +" + ESCAPE_SCORE + "   Time bonus +" + tb + "   Lives bonus +" + lb;
        SaveResult(true); state = State.Won; Play(sWin); UnlockCursor();
    }
    void Lose(string why) { loseReason = why; SaveResult(false); state = State.Lost; UnlockCursor(); }

    // -------------------------------------------------------------- world animation
    void Animate(float dt)
    {
        clock += dt; shootCd -= dt; hitMarker -= dt;
        foreach (var k in crushers)
        {
            float t = (clock + k.off) % 4f; bool slam = t >= 2.9f && t < 3.7f;
            float ty = slam ? WALL_H / 2f : WALL_H / 2f + WALL_H * 0.95f;
            float y = Mathf.MoveTowards(k.t.position.y, ty, (slam ? 16f : 3f) * dt);
            float sh = (t >= 2.4f && t < 2.9f) ? Mathf.Sin(clock * 60f) * 0.06f : 0f;       // warning shake before the slam
            k.t.position = new Vector3(k.pos.x + sh, y, k.pos.z);
        }
        float sw = moveAmt > 0.1f ? Mathf.Sin(clock * 10f) * 30f * moveAmt : 0f;             // walking leg swing
        if (legL) legL.localRotation = Quaternion.Euler(sw, 0, 0);
        if (legR) legR.localRotation = Quaternion.Euler(-sw, 0, 0);
        foreach (var s in spikes)
        {
            float t = (clock + s.off) % 3f, target = t < 1.4f ? 0f : (t < 1.8f ? 0.15f : 1f);
            s.up = Mathf.MoveTowards(s.up, target, dt * (target > s.up ? 9f : 3f)); s.active = s.up > 0.7f;
            s.rods.position = new Vector3(s.pos.x, Mathf.Lerp(-1.4f, 0f, s.up), s.pos.z);
        }
        foreach (var k in keys)
            if (!k.got) { k.t.Rotate(0, 120f * dt, 0); k.t.position = new Vector3(k.t.position.x, k.baseY + Mathf.Sin(clock * 2f) * 0.12f, k.t.position.z); }
        if (heartObj && heartObj.gameObject.activeSelf)
        {
            heartObj.Rotate(0, 60f * dt, 0, Space.World);
            heartObj.localScale = Vector3.one * (1f + 0.08f * Mathf.Sin(clock * 3f)); heartLight.intensity = 3.5f + Mathf.Sin(clock * 3f);
        }
        if (exitLight) exitLight.intensity = hasHeart ? 3.5f + 2f * Mathf.Sin(clock * 8f) : 1.5f;
        boulderX += bdir * BOULDER_SPEED * dt;
        float minX = BOULDER_COL_A * CELL, maxX = BOULDER_COL_B * CELL;
        if (boulderX > maxX) { boulderX = maxX; bdir = -1f; } else if (boulderX < minX) { boulderX = minX; bdir = 1f; }
        boulder.position = new Vector3(boulderX, BOULDER_R, -BOULDER_ROW * CELL);
        boulder.Rotate(0, 0, -bdir * BOULDER_SPEED * dt / BOULDER_R * Mathf.Rad2Deg, Space.World);
        foreach (var d in doors)
            if (d.open && d.go.activeSelf)
            {
                d.go.transform.position += Vector3.down * 3f * dt;
                if (d.go.transform.position.y < -WALL_H / 2f - 0.5f) d.go.SetActive(false);
            }
    }

    // -------------------------------------------------------------- profile & leaderboard
    void SaveResult(bool won)
    {
        string n = playerName;
        PlayerPrefs.SetInt("gv_games_" + n, PlayerPrefs.GetInt("gv_games_" + n, 0) + 1);
        if (won) PlayerPrefs.SetInt("gv_wins_" + n, PlayerPrefs.GetInt("gv_wins_" + n, 0) + 1);
        newBest = score > PlayerPrefs.GetInt("gv_best_" + n, 0);
        if (newBest) PlayerPrefs.SetInt("gv_best_" + n, score);
        var board = LoadBoard(); board.Add(new KeyValuePair<string, int>(n, score));
        board.Sort((a, b) => b.Value.CompareTo(a.Value)); if (board.Count > 5) board.RemoveRange(5, board.Count - 5);
        var parts = new List<string>(); foreach (var e in board) parts.Add(e.Key + "|" + e.Value);
        PlayerPrefs.SetString("gv_board", string.Join(";", parts)); PlayerPrefs.Save();
    }
    List<KeyValuePair<string, int>> LoadBoard()
    {
        var list = new List<KeyValuePair<string, int>>(); string raw = PlayerPrefs.GetString("gv_board", "");
        foreach (var part in raw.Split(';'))
        {
            var kv = part.Split('|'); int v;
            if (kv.Length == 2 && int.TryParse(kv[1], out v)) list.Add(new KeyValuePair<string, int>(kv[0], v));
        }
        return list;
    }
    string BoardText()
    {
        var b = LoadBoard(); if (b.Count == 0) return "No scores yet - be the first!";
        string s = ""; for (int i = 0; i < b.Count; i++) s += (i + 1) + ".  " + b[i].Key + "  -  " + b[i].Value + "\n"; return s;
    }

    // -------------------------------------------------------------- GUI
    float U { get { return Screen.height / 720f; } }
    void Box(Rect r, Color c) { var o = GUI.color; GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = o; }
    void Txt(Rect r, string s, int size, Color c, TextAnchor a = TextAnchor.MiddleCenter, FontStyle fs = FontStyle.Bold)
    {
        if (st == null) { st = new GUIStyle(GUI.skin.label); st.richText = true; st.wordWrap = true; }
        st.fontSize = Mathf.RoundToInt(size * U); st.alignment = a; st.fontStyle = fs; st.normal.textColor = c; GUI.Label(r, s, st);
    }
    bool Btn(Rect r, string s)
    {
        bool hov = r.Contains(Event.current.mousePosition);
        Box(r, hov ? ACCENT : new Color(0.1f, 0.3f, 0.5f, 0.95f));
        Txt(r, s, 24, hov ? DEEP : Color.white);
        return GUI.Button(r, GUIContent.none, GUIStyle.none);
    }
    void Shadow(Rect r, string s, int size, Color c)
    { Txt(new Rect(r.x + 2, r.y + 2, r.width, r.height), s, size, Color.black); Txt(r, s, size, c); }

    void OnGUI()
    {
        float W = Screen.width, H = Screen.height, u = U, cx = W / 2f;
        if (state == State.Playing || state == State.Paused) DrawHud(W, H, u);
        if (state == State.Menu) DrawMenu(W, H, u, cx);
        else if (state == State.Paused)
        {
            Box(new Rect(0, 0, W, H), new Color(0, 0, 0, 0.7f));
            Shadow(new Rect(0, 150 * u, W, 80 * u), "PAUSED", 56, ACCENT);
            if (Btn(new Rect(cx - 150 * u, 280 * u, 300 * u, 56 * u), "RESUME")) SetPaused(false);
            if (Btn(new Rect(cx - 150 * u, 350 * u, 300 * u, 56 * u), "RESTART")) NewRun();
            if (Btn(new Rect(cx - 150 * u, 420 * u, 300 * u, 56 * u), "MAIN MENU")) ToMenu();
        }
        else if (state == State.Won || state == State.Lost) DrawEnd(W, H, u, cx);
    }

    void DrawMenu(float W, float H, float u, float cx)
    {
        Box(new Rect(0, 0, W, H), new Color(0.02f, 0.06f, 0.05f, 0.82f));
        Shadow(new Rect(0, 24 * u, W, 70 * u), "GLACIAL VAULT", 54, ACCENT);
        Txt(new Rect(0, 92 * u, W, 30 * u), "3D ICE-ADVENTURE", 20, LAMP);
        Txt(new Rect(0, 128 * u, W, 24 * u), "RANGER NAME", 16, Color.white);
        var tf = new GUIStyle(GUI.skin.textField) { fontSize = Mathf.RoundToInt(24 * u), alignment = TextAnchor.MiddleCenter };
        playerName = GUI.TextField(new Rect(cx - 180 * u, 154 * u, 360 * u, 40 * u), playerName, 14, tf);
        string n = playerName.Replace("|", "").Replace(";", "").Trim();
        Txt(new Rect(0, 198 * u, W, 24 * u), "Games: " + PlayerPrefs.GetInt("gv_games_" + n, 0) + "    Wins: " + PlayerPrefs.GetInt("gv_wins_" + n, 0) +
            "    Best score: " + PlayerPrefs.GetInt("gv_best_" + n, 0), 16, STAR);
        Txt(new Rect(cx - 380 * u, 228 * u, 760 * u, 215 * u),
            "<color=#9AE6FF>GOAL</color>  Take the Polar Star from the vault, then run back to the frozen gate before everything freezes over.\n" +
            "<color=#9AE6FF>KEYS</color>  Find the Ember, Glacier and Aurora keys to melt the three ice gates of the vault.\n" +
            "<color=#9AE6FF>DANGER</color>  Ice spikes, crevasses, falling ice slabs and the spiked ice boulder cost a life (3 lives).\n" +
            "<color=#9AE6FF>COMBAT</color>  Frost yetis chase you. Shoot them (4 hits) or outrun them.\n" +
            "<color=#9AE6FF>CONTROLS</color>  WASD move  |  Mouse aim  |  Left click shoot  |  Shift run  |  Space jump  |  M map  |  Esc pause",
            18, Color.white, TextAnchor.UpperLeft, FontStyle.Normal);
        if (Btn(new Rect(cx - 150 * u, 452 * u, 300 * u, 52 * u), "ENTER THE VAULT") && n.Length > 0) StartGame();
        Txt(new Rect(cx - 200 * u, 514 * u, 400 * u, 26 * u), "TOP RANGERS", 18, ACCENT);
        Txt(new Rect(cx - 200 * u, 540 * u, 400 * u, 160 * u), BoardText(), 18, Color.white, TextAnchor.UpperCenter, FontStyle.Normal);
    }

    void DrawEnd(float W, float H, float u, float cx)
    {
        bool won = state == State.Won;
        Box(new Rect(0, 0, W, H), new Color(won ? 0.02f : 0.18f, won ? 0.1f : 0.02f, won ? 0.08f : 0.02f, 0.88f));
        Shadow(new Rect(0, 60 * u, W, 80 * u), won ? "YOU ESCAPED!" : "GAME OVER", 62, won ? STAR : DANGER);
        Txt(new Rect(0, 150 * u, W, 36 * u), won ? "The Polar Star is yours, " + playerName + "." : loseReason, 24, Color.white);
        Shadow(new Rect(0, 200 * u, W, 60 * u), "SCORE  " + score, 44, ACCENT);
        if (won) Txt(new Rect(0, 258 * u, W, 30 * u), bonusText, 18, LAMP);
        if (newBest) Txt(new Rect(0, 290 * u, W, 30 * u), "NEW PERSONAL BEST!", 22, STAR);
        Txt(new Rect(cx - 200 * u, 335 * u, 400 * u, 26 * u), "TOP RANGERS", 18, ACCENT);
        Txt(new Rect(cx - 200 * u, 360 * u, 400 * u, 130 * u), BoardText(), 18, Color.white, TextAnchor.UpperCenter, FontStyle.Normal);
        if (Btn(new Rect(cx - 320 * u, 530 * u, 200 * u, 56 * u), "PLAY AGAIN")) NewRun();
        if (Btn(new Rect(cx - 100 * u, 530 * u, 200 * u, 56 * u), "MAIN MENU")) ToMenu();
        if (Btn(new Rect(cx + 120 * u, 530 * u, 200 * u, 56 * u), "QUIT")) Application.Quit();
    }

    void DrawHud(float W, float H, float u)
    {
        if (flash > 0f) Box(new Rect(0, 0, W, H), new Color(0.85f, 0.1f, 0.1f, 0.45f * flash));
        if (hasHeart) Box(new Rect(0, 0, W, H), new Color(0.8f, 0.1f, 0.05f, 0.07f + 0.05f * Mathf.Sin(clock * 6f)));
        Box(new Rect(0, 0, W, 50 * u), new Color(0, 0, 0, 0.6f));
        Txt(new Rect(16 * u, 0, 400 * u, 50 * u), playerName + "    <color=#9AE6FF>Score " + score + "</color>", 22, Color.white, TextAnchor.MiddleLeft);
        int m = Mathf.Max(0, Mathf.FloorToInt(timeLeft)) / 60, s = Mathf.Max(0, Mathf.FloorToInt(timeLeft)) % 60;
        bool urgent = hasHeart || timeLeft < 30f;
        Txt(new Rect(W / 2 - 100 * u, 0, 200 * u, 50 * u), string.Format("{0:00}:{1:00}", m, s), 32, urgent ? DANGER : Color.white);
        string hearts = ""; for (int i = 0; i < START_LIVES; i++) hearts += i < lives ? "<color=#D9534F>O</color> " : "<color=#444444>O</color> ";
        Txt(new Rect(W - 300 * u, 0, 284 * u, 50 * u), "LIVES  " + hearts, 22, Color.white, TextAnchor.MiddleRight);
        for (int i = 0; i < 4; i++)
        {
            Rect r = new Rect(16 * u + i * 92 * u, 58 * u, 84 * u, 26 * u);
            bool got = i < 3 ? hasKey[i] : hasHeart; Color c = i < 3 ? KEY_COLS[i] : STAR;
            Box(r, got ? c : new Color(0.15f, 0.15f, 0.15f, 0.7f));
            Txt(r, i < 3 ? KEY_NAMES[i].ToUpper() : "STAR", 14, got ? DEEP : new Color(0.6f, 0.6f, 0.6f));
        }
        int alive = 0; foreach (var e in enemies) if (e.alive) alive++;
        Txt(new Rect(16 * u + 4 * 92 * u + 10 * u, 58 * u, 260 * u, 26 * u), "YETIS: " + alive, 16, DANGER, TextAnchor.MiddleLeft);
        string obj = "ESCAPE!  Return to the frozen gate!";
        if (!hasHeart) { int kc = 0; foreach (var b in hasKey) if (b) kc++; obj = "Reach the Polar Star   (keys " + kc + "/3)"; }
        Txt(new Rect(0, H - 50 * u, W, 40 * u), obj, 22, hasHeart ? DANGER : ACCENT);
        Color xc = hitMarker > 0f ? DANGER : new Color(1, 1, 1, 0.85f);
        Box(new Rect(W / 2 - 1, H / 2 - 14 * u, 2, 8 * u), xc); Box(new Rect(W / 2 - 1, H / 2 + 6 * u, 2, 8 * u), xc);
        Box(new Rect(W / 2 - 14 * u, H / 2 - 1, 8 * u, 2), xc); Box(new Rect(W / 2 + 6 * u, H / 2 - 1, 8 * u, 2), xc);
        if (toastT > 0f) Shadow(new Rect(W / 2 - 450 * u, 110 * u, 900 * u, 120 * u), toast, 26, Color.white);
        if (showMap) DrawMap(W, H, u);
    }

    bool DoorOpen(int id) { foreach (var d in doors) if (d.id == id) return d.open; return false; }
    bool KeyGot(int id) { foreach (var k in keys) if (k.id == id) return k.got; return false; }

    void DrawMap(float W, float H, float u)
    {
        float cs = 26 * u, ox = W / 2 - cols * cs / 2, oy = H / 2 - rows * cs / 2;
        Box(new Rect(ox - 12 * u, oy - 12 * u, cols * cs + 24 * u, rows * cs + 24 * u), new Color(0, 0, 0, 0.75f));
        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++)
        {
            if (!seen[c, r]) continue; char ch = MAP[r][c]; Color col;
            if (ch == '#') col = new Color(0.25f, 0.38f, 0.5f);
            else if (ch == 'E') col = ACCENT;
            else if (ch == '~') col = Color.black;
            else if (ch == '^' || ch == 'X') col = DANGER;
            else if (ch == 'H') col = STAR;
            else if (ch >= 'A' && ch <= 'C') col = DoorOpen(ch - 'A') ? new Color(0.45f, 0.55f, 0.65f) : KEY_COLS[ch - 'A'];
            else if (ch >= 'a' && ch <= 'c') col = KeyGot(ch - 'a') ? new Color(0.45f, 0.55f, 0.65f) : KEY_COLS[ch - 'a'];
            else col = new Color(0.6f, 0.72f, 0.82f);
            Box(new Rect(ox + c * cs, oy + r * cs, cs - 2, cs - 2), col);
        }
        float px = ox + player.position.x / CELL * cs, py = oy + (-player.position.z) / CELL * cs;
        Box(new Rect(px - 6 * u, py - 6 * u, 12 * u, 12 * u), Color.white);
    }
}
