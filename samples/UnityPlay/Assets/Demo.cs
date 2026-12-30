using System;
using System.IO;
using UnityEngine;
using Npc.Unity;
using Npc.Engine;
using Newtonsoft.Json;
using static UnityEngine.Mathf;
using T = UnityEngine.Transform;

public partial class Demo : MonoBehaviour
{
    T scene, hud;
    Camera cam;
    Light sun;
    MatchCamera film;
    ActorConfig[] profiles;
    string[] games;
    string outdir;
    Replay[] rounds;
    int chapter;
    int step => Time.frameCount;
    bool autoplay => rounds != null;
    string game => games[chapter];
    double started;
    float now, clock, lastButton;
    float elapsed => changed ? now - clock : -4;
    AutonomousNpc npc;
    string act;
    long active;
    bool changed, done, ready, firstUpdate, nextRound;
    Action updateScene;

    static string arg(string k, string fallback = "")
    {
        var a = Environment.GetCommandLineArgs();
        for (int i = 1; i < a.Length - 1; i++) if (a[i] == k) return a[i + 1];
        return fallback;
    }
    async void Start()
    {
        try
        {
            outdir = arg("-shots");
            if (arg("-replay") != "") rounds = Replay.Load(arg("-replay"));
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
            QualitySettings.shadowCascades = 0; QualitySettings.shadowDistance = 55;
            QualitySettings.shadowProjection = ShadowProjection.CloseFit;
            QualitySettings.antiAliasing = 4; QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            configureVoice();
            var warmup = withVoice ? Npc.Autonomy.NpcAgent.WarmUpSpeechAsync() : null;
            setupSettings();
            cam = group(transform).gameObject.AddComponent<Camera>();
            cam.tag = "MainCamera"; cam.allowHDR = false; cam.allowMSAA = true;
            cam.renderingPath = RenderingPath.Forward;
            film = cam.gameObject.AddComponent<MatchCamera>();
            sun = group(transform).gameObject.AddComponent<Light>();
            sun.type = LightType.Directional; sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 1; sun.shadowBias = .14f; sun.shadowNormalBias = .3f;
            sun.shadowCustomResolution = 4096; RenderSettings.sun = sun;
            profiles = JsonConvert.DeserializeObject<ActorConfig[]>(Resources.Load<TextAsset>("Profiles").text);
            string[] keys = Array.ConvertAll(profiles, c => c.Game.ToLowerInvariant());
            games = autoplay ? Array.ConvertAll(rounds, x => x.scene)
                : arg("-games", "all") == "all" ? keys : arg("-games").Split(',');
            Debug.Log($"BUILD {Application.unityVersion} {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType} games={games.Length} input={(autoplay ? "replay" : "interactive")}");
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new Exception("No graphics device");
            if (!autoplay && outdir.Length > 0)
                film.Prepare(Path.Combine(outdir, "session"), int.Parse(arg("-pixels", "960")));
            load(!autoplay && games.Length > 1 ? -1 : 0);
            if (warmup != null) await warmup;
            if (this == null) return;
            ready = true;
        }
        catch (Exception e) { fail(e); }
    }
    void OnDestroy()
    {
        closeConversation(); client?.Dispose(); resetLayers();
        if (ridgeGround != null) Destroy(ridgeGround);
        foreach (var batch in ridge) Destroy(batch.mesh);
    }
    void fail(Exception e) { ready = false; Debug.LogException(e); Application.Quit(2); }
    void load(int index)
    {
        closeConversation(); resetLayers();
        battle = null;
        if (scene != null) { scene.gameObject.SetActive(false); hud.gameObject.SetActive(false); Destroy(scene.gameObject); Destroy(hud.gameObject); }
        chapter = index; now = clock = 0; lastButton = -1; firstUpdate = true;
        changed = done = false; act = ""; active = 0; settingsOpen = false;
        idx = 0; Array.Clear(glows, 0, glows.Length);
        scene = group(transform);
        if (chapter < 0)
        {
            updateScene = null;
            buildPicker();
            return;
        }
        scene.name = game;
        var id = Array.FindIndex(profiles, c => c.Game.Equals(game, StringComparison.OrdinalIgnoreCase));
        if (id < 0) throw new ArgumentException("No scene " + game);
        UnityEngine.Random.InitState(3424 + id * 117);
        npc = group(scene).gameObject.AddComponent<AutonomousNpc>();
        npc.SecondsPerTick = 0; npc.Profile = profiles[id];
        story = dialogueFor(game);
        npc.Profile.DisplayName = story.profile.Name;
        npc.Profile.Personality = story.profile.Personality;
        npc.Profile.Voice = story.profile.Voice;
        npc.ConsentRequested.AddListener(selected);
        npc.ActionStarted.AddListener(selected);
        npc.ActionCancelled.AddListener((a, k) => Debug.Log($"CANCEL {game} {a} at={now:F3}"));
        state = new Round();
        require(npc.Step(0), "initial decision");
        switch (game)
        {
            case "cafe": cafe(); break;
            case "life": life(); break;
            case "rhythm": rhythm(); break;
            case "rpg": rpg(); break;
            case "sports": sports(); break;
            case "strategy": strategy(); break;
            case "survival": survival(); break;
        }
        Shader.SetGlobalVectorArray("_Bulbs", bulbs); Shader.SetGlobalVectorArray("_Glows", glows);
        if (withVoice) { openConversation(); buildPreferences(); }
        buildPlayHud();
        if (autoplay && outdir.Length > 0) film.Prepare(Path.Combine(outdir, $"{index:00}-{game}"), int.Parse(arg("-pixels", "960")));
    }
    void selected(string action, long ticket)
    {
        act = action; active = ticket;
        if (game != "life" && (act == story.action || game == "strategy" && act == "cover_north"))
            require(npc.ObserveInteraction(npc.LastEventId + 1, "player", story.cause, story.trustDelta,
                story.mood, 60, memoryKey: "incident"), "incident memory");
        Debug.Log($"PICK {game} {action} ticket={ticket} tick={npc.Tick} t={now:F3} phase={npc.Phase} need={npc.NeedLevel}");
    }
    void require(bool condition, string what)
    {
        if (!condition) throw new Exception(game + " failure: " + what + " " + act + " " + npc.Phase);
    }
    void press(KeyCode key)
    {
        Debug.Log(FormattableString.Invariant($"INPUT {game} {now:F3} {key} frame={step}"));
        if (key == KeyCode.F1)
        {
            if (withVoice) settingsOpen = !settingsOpen;
            if (settingsOpen && battle != null) battle.dragging = false;
            return;
        }
        if (key == KeyCode.T) { if (withVoice) setTiming(!timing.ShowResponseTime); return; }
        if (key == KeyCode.I) { if (withVoice) toggleIndicator(); return; }
        lastButton = now;
        play(key);
    }
    readonly KeyCode[] controls = { KeyCode.A, KeyCode.D, KeyCode.Space, KeyCode.F1, KeyCode.T, KeyCode.I };
    void Update()
    {
        if (!ready) return;
        try
        {
            if (nextRound) { nextRound = false; load(chapter + 1); }
            if (!autoplay)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) { Application.Quit(); return; }
                int selected = -1;
                if (games.Length > 1)
                {
                    for (int i = 0; i < games.Length; i++)
                        if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i)) selected = i;
                    if (chapter >= 0 && Input.GetKeyDown(KeyCode.Tab)) load(-1);
                    if (chapter < 0 && selected < 0)
                    {
                        if (cam.targetTexture == null) fitWindow();
                        selected = drawPicker();
                        if (selected < 0) return;
                    }
                }
                if (selected >= 0) load(selected);
                else if (Input.GetKeyDown(KeyCode.R)) load(chapter);
            }
            if (firstUpdate)
            {
                started = Time.unscaledTimeAsDouble; firstUpdate = false;
                Debug.Log(FormattableString.Invariant($"BEGIN {game} time={started:F6} frame={step}"));
            }
            float previous = now;
            now = (float)(Time.unscaledTimeAsDouble - started);
            if (autoplay)
            {
                while (rounds[chapter].TryRead(now, out var input))
                {
                    // Hit-test moving units where they were when the player clicked.
                    if (battle != null) advanceBattle(input.at);
                    if (input.key == KeyCode.None) issuePointer(input.mouse, input.point);
                    else press(input.key);
                }
            }
            else
            {
                if (battle != null) advanceBattle(now);
                foreach (var key in controls) if (Input.GetKeyDown(key)) press(key);
                bool menuWasOpen = settingsOpen;
                if (withVoice) readSettings();
                if (battle != null && !menuWasOpen && !settingsOpen)
                {
                    if (Input.GetKeyDown(KeyCode.W)) press(KeyCode.W);
                    if (Input.GetKeyDown(KeyCode.S)) press(KeyCode.S);
                    battlePointer();
                }
            }
            if (cam.targetTexture == null) fitWindow();
            simulate(now - previous);
            updateScene();
            if (withVoice) drawConversation();
            drawPlayHud();
            if (withVoice) drawSettings();
            if (!autoplay || now < rounds[chapter].seconds) return;
            if (withVoice) logConversation();
            Debug.Log("RESULT " + JsonConvert.SerializeObject(new { game, act, changed, done, now, need = npc.NeedLevel, state, frames = film.Count }));
            if (outdir.Length > 0) require(film.Count > 0, "no frames from game camera");
            film.Stop();
            if (chapter + 1 < games.Length) nextRound = true;
            else { ready = false; Debug.Log("ROUNDS_END " + games.Length); Application.Quit(0); }
        }
        catch (Exception e) { fail(e); }
    }
}
