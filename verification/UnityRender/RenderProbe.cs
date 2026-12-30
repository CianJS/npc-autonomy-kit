using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.LocalLlm;
using UnityEngine;
using UnityEngine.Rendering;
using Stopwatch = System.Diagnostics.Stopwatch;

/// <summary>Renders the cafe offscreen on a real D3D11 GPU and times whole frames, with or without local speech.</summary>
public sealed class RenderProbe : MonoBehaviour
{
    private const int FirstTurnFrame = 10;
    private const int SpeechTimeoutMs = 14000; // Below LlamaCppModel's 15 s transport limit.
    private const int EarlyProofFrame = 30;
    private const int EnduranceTurns = 48; // Six cycles through Scenes. Every turn is still a new NPC, chat and inference.

    // Name, personality, voice, situation, player line. Names differ early so the server cannot reuse most of a prompt.
    private static readonly string[][] Scenes =
    {
        new[] { "연우", "호기심 많은 여행자", "짧고 자연스러운 존댓말", "비 오는 저녁 여관 창가에서 따뜻한 보리차를 마시고 있다", "지금 무엇을 마시고 계세요?" },
        new[] { "도윤", "꼼꼼한 제빵사", "짧고 다정한 존댓말", "새벽부터 구운 호두빵을 진열대에 올리고 있다", "오늘은 어떤 빵을 구우셨어요?" },
        new[] { "하린", "느긋한 정원사", "짧고 차분한 존댓말", "마당에서 시든 장미에 물을 주고 있다", "마당에서 무슨 일을 하고 계세요?" },
        new[] { "서준", "말수가 적은 목수", "짧고 담백한 존댓말", "다리가 부러진 의자를 고치는 중이다", "그 의자는 왜 고치고 계세요?" },
        new[] { "미래", "명랑한 우편배달부", "짧고 밝은 존댓말", "눈길을 걸어 산골 마을에 편지를 전하고 돌아왔다", "오늘 배달은 어디까지 다녀오셨어요?" },
        new[] { "태오", "낚시를 좋아하는 어부", "짧고 소탈한 존댓말", "아침에 강에서 송어 두 마리를 잡아 왔다", "오늘 낚시는 어떠셨어요?" },
        new[] { "나은", "수줍은 연주자", "짧고 조심스러운 존댓말", "오늘 밤 홀에서 피리를 불기로 해서 연습하고 있다", "오늘 밤에 어떤 악기를 연주하세요?" },
        new[] { "준호", "부지런한 여관 주인", "짧고 친절한 존댓말", "이 층 끝 방에 새 이불을 깔고 난로를 피워 두었다", "제가 묵을 방은 준비되었나요?" }
    };

    private int _width, _height, _passes, _frames, _warmup, _port, _reliefPort, _turns, _every;
    private int _stepUp = -1, _stepDown = -1; // Measured frames where -LoadStep raises and lowers the passes.
    private bool _warmUpSpeech, _singleSentence, _loadStep;
    private double _warmUpSpeechMs;
    private string _results;
    private Cafe _cafe;
    private Camera _camera;
    private RenderTexture _target;
    private Texture2D _early;

    // Only with -ResolveOnce. _target keeps its 4x samples. Frame f is resolved into _resolved[f % length].
    // One output, or three with -Buffered, so that a finished frame stays intact until its slot.
    private bool _resolveOnce;
    private RenderTexture[] _resolved;
    private int[] _resolvedFrame; // Which frame each output holds.
    private Material _resolver;
    private int _resolves; // Includes warm-up.

    private int _frame;
    private long _last;
    private long[] _wall, _wait, _update;
    private bool[] _pending;
    private int[] _rendered;
    private int _completedBefore, _workDuringFrames, _workDuringSpeech, _completedDuringSpeech;
    private AsyncGPUReadbackRequest _marker;
    private Action<AsyncGPUReadbackRequest> _markerDone;
    private bool _gpuError, _ready, _finished;
    private string _engineError;

    private int _framesInFlight = 1; // 2 with -Pipeline, 3 with -Buffered.

    private WindowsFrameClock _clock; // Only with -PreciseClock. Replaces Unity's frame cap from the first warm-up frame on.
    private int TargetFps => _clock != null ? WindowsFrameClock.FramesPerSecond : Application.targetFrameRate;

    // Only with -Pipeline or -Buffered. Frame f uses marker f % _framesInFlight; frames below _settled are known to be complete.
    private bool _pipeline, _lastMarkerError;
    private AsyncGPUReadbackRequest[] _markers;
    private int _settled, _completedFrames, _markerErrors, _inFlightAtStart, _inFlightAtEnd;
    private long _start, _drained;
    private long[] _submit, _seen;

    // Only with -Buffered. Each Update has one slot: a game would show finished frame f - 3 there, before submitting frame f.
    // Entry i is when the slot of measured Update i could show its frame. The extra last entry is the closing Update's slot.
    private bool _buffered;
    private long[] _slotReady;
    private bool[] _slotLate; // The frame was unfinished at the start of that Update.
    private int _slots, _peakInFlight;
    private long _slotBlocked; // How long the previous Update waited for its late slot, or 0. Reported to the paced workers.

    private IDialogueModel _model;
    private AdaptiveLlamaCppModel _adaptive; // Same object as _model, only with -ReliefPort or -PacedCpuThreads.
    private WindowsInferenceLoad _load;
    private DialogueService _service;
    private NpcAgent _speaker;
    private Conversation _chat;
    private SpeechScene _scene;
    private SpeechTurn _turn;
    private long _turnStart;
    private readonly List<Turn> _spoken = new List<Turn>();
    private int _begun;

    // Only with -PacedWorker. Counts cover measured frames; the model's own totals cover its whole life.
    private PacedLlamaCppModel _paced; // Same object as _model, or the GPU worker of _adaptive.
    private PacedLlamaCppModel _pacedRelief; // CPU-only worker of _adaptive, only with -PacedCpuThreads.
    private readonly CancellationTokenSource _quitting = new CancellationTokenSource();
    private bool _noPacing;
    private int _pacedGpuLayers, _pacedThreads, _pacedCpuThreads, _reportedFrames, _loadFrames;
    private readonly int[] _levelFrames = new int[4], _reliefLevelFrames = new int[4];
    private readonly List<LoadSample> _samples = new List<LoadSample>(1024); // Each fresh sample seen in measured frames, once.
    private double _pacedStartMs, _reliefStartMs;
    private LoadSample _sample, _countedSample; // _sample is replaced whole by the sampler thread.
    private int _msaa;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Launch() => new GameObject("Render probe").AddComponent<RenderProbe>();

    private async void Start()
    {
        try
        {
            await Prepare();
            _ready = true;
        }
        catch (Exception error) { Fail(error); }
    }

    private void Update()
    {
        if (!_ready || _finished) return;
        // The clock's wait counts in full: it is part of the wall interval that Advance closes with this actual start time.
        try { Advance(_clock != null ? _clock.WaitForNextFrame() : Stopwatch.GetTimestamp()); }
        catch (Exception error) { Fail(error); }
    }

    private async Task Prepare()
    {
        Application.logMessageReceived += (text, _, type) =>
        {
            if (type != LogType.Log && type != LogType.Warning) _engineError ??= text;
        };
        _width = Number("-renderWidth");
        _height = _width * 9 / 16;
        _passes = Number("-renderPasses");
        _frames = Number("-renderFrames");
        _warmup = Number("-renderWarmup");
        _port = Number("-modelPort");
        bool paced = Environment.GetCommandLineArgs().Contains("-pacedWorker");
        bool speech = _port != 0 || paced;
        _turns = speech ? Number("-speechTurns") : 0;
        _every = Number("-speechEvery");
        int warmUpSpeech = Number("-warmUpSpeech");
        _warmUpSpeech = warmUpSpeech == 1;
        int singleSentence = Number("-singleSentence");
        _singleSentence = singleSentence == 1;
        _reliefPort = Number("-reliefPort");
        int loadStep = Number("-loadStep");
        _loadStep = loadStep == 1;
        int pipeline = Number("-renderPipeline");
        int buffered = Number("-renderBuffered");
        _buffered = buffered == 1;
        _pipeline = pipeline == 1 || _buffered;
        _framesInFlight = _buffered ? 3 : _pipeline ? 2 : 1;
        _markers = new AsyncGPUReadbackRequest[_framesInFlight];
        int resolveOnce = Number("-renderResolveOnce");
        _resolveOnce = resolveOnce == 1;
        int preciseClock = Number("-preciseClock");
        int noPacing = paced ? Number("-noPacing") : 0;
        _noPacing = noPacing == 1;
        if (paced)
        {
            _pacedGpuLayers = Number("-pacedGpuLayers");
            _pacedThreads = Number("-pacedThreads");
            _pacedCpuThreads = Number("-pacedCpuThreads");
        }
        if (_loadStep)
        {
            _stepUp = _frames * 20 / 100;
            _stepDown = _frames * 70 / 100;
        }
        _results = Argument("-renderResults");
        if (_reliefPort != 0 && (_port == 0 || _reliefPort == _port || _singleSentence) ||
            paced && _port != 0 || noPacing is not (0 or 1) ||
            _pacedCpuThreads is < 0 or > 64 || _pacedCpuThreads > 0 && (_pacedGpuLayers < 1 || _noPacing) ||
            pipeline is not (0 or 1) || buffered is not (0 or 1) || pipeline + buffered > 1 || loadStep is not (0 or 1) || _loadStep && _passes < 2 ||
            resolveOnce is not (0 or 1) || preciseClock is not (0 or 1) || singleSentence is not (0 or 1) || _singleSentence && _port == 0 ||
            warmUpSpeech is not (0 or 1) || _width < 640 || _width % 16 != 0 || _width > SystemInfo.maxTextureSize || _passes < 1 || _frames < 1 ||
            _warmup <= EarlyProofFrame || _turns > Scenes.Length && _turns != EnduranceTurns || _every < 1 ||
            speech && (_turns < 1 || FirstTurnFrame + (_turns - 1) * _every >= _frames))
            throw new ArgumentException("Invalid render or speech settings.");

        var device = SystemInfo.graphicsDeviceName;
        Debug.Log($"RENDER_DEVICE api={SystemInfo.graphicsDeviceType} vendor=0x{SystemInfo.graphicsDeviceVendorID:X4} " +
            $"memory_mb={SystemInfo.graphicsMemorySize} name={device} version={SystemInfo.graphicsDeviceVersion}");
        // 0x1414 is Microsoft's own adapter: WARP or the Basic Render Driver.
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 || SystemInfo.graphicsDeviceVendorID == 0x1414 ||
            new[] { "Basic Render", "WARP", "SwiftShader", "llvmpipe" }.Any(n => device.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0))
            throw new Exception("A hardware Direct3D 11 device is required.");
        if (!SystemInfo.supportsAsyncGPUReadback) throw new Exception("Asynchronous GPU completion is unavailable.");

        Application.runInBackground = true;
        QualitySettings.vSyncCount = 0;
        QualitySettings.maxQueuedFrames = _framesInFlight;
        Application.targetFrameRate = 60;
        if (preciseClock == 1) _clock = new WindowsFrameClock(); // Throws when unavailable. There is no fallback to Unity's cap.
        QualitySettings.shadows = ShadowQuality.All;
        QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
        QualitySettings.shadowProjection = ShadowProjection.CloseFit;
        QualitySettings.shadowCascades = 1;
        QualitySettings.shadowDistance = 60;
        QualitySettings.pixelLightCount = 3;

        var shader = Resources.Load<Shader>("Cafe");
        if (shader == null || !shader.isSupported) throw new Exception("Cafe shader missing or unsupported.");
        _cafe = new Cafe(shader);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.34f, 0.36f, 0.44f);
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = new Color(1, 0.88f, 0.7f);
        sun.intensity = 1.05f;
        sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.LookRotation(new Vector3(-0.5f, -1, 0.65f));
        foreach (float x in new[] { -3f, 2.3f })
        {
            var lamp = new GameObject("Lamp").AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.color = new Color(1, 0.62f, 0.3f);
            lamp.intensity = 1.5f;
            lamp.range = 6;
            lamp.renderMode = LightRenderMode.ForcePixel;
            lamp.transform.position = new Vector3(x, 2.7f, -0.6f);
        }

        // bindTextureMS turns off Unity's automatic resolves, so with -ResolveOnce Advance resolves once after the last pass.
        // Only valid because nothing samples or reads the picture between passes. Such a reader would need its own resolve.
        _target = new RenderTexture(_width, _height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4, bindTextureMS = _resolveOnce };
        if (!_target.Create()) throw new Exception("Render target creation failed.");
        if (_resolveOnce)
        {
            _resolved = new RenderTexture[_buffered ? _framesInFlight : 1];
            _resolvedFrame = new int[_resolved.Length];
            for (int i = 0; i < _resolved.Length; i++)
            {
                _resolvedFrame[i] = i - _resolved.Length; // Not drawn yet: the frame that would have been there before frame 0.
                _resolved[i] = new RenderTexture(_width, _height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
                if (!_resolved[i].Create()) throw new Exception("Resolve target creation failed.");
            }
            var resolve = Resources.Load<Shader>("Resolve");
            if (resolve == null || !resolve.isSupported) throw new Exception("Resolve shader missing or unsupported.");
            _resolver = new Material(resolve);
            _resolver.SetTexture("_Source", _target);
        }
        CheckQuality();
        _camera = new GameObject("Camera").AddComponent<Camera>();
        _camera.enabled = false;
        _camera.targetTexture = _target;
        _camera.renderingPath = RenderingPath.Forward;
        _camera.allowHDR = false;
        _camera.clearFlags = CameraClearFlags.SolidColor;
        _camera.backgroundColor = new Color(0.1f, 0.13f, 0.19f);
        _camera.fieldOfView = 28;
        _camera.nearClipPlane = 8;
        _camera.farClipPlane = 70;
        _camera.transform.position = new Vector3(13.8f, 11.8f, -15.3f);
        _camera.transform.LookAt(new Vector3(-0.3f, 0.4f, 0.2f));

        _wall = new long[_frames];
        _wait = new long[_frames];
        _update = new long[_frames];
        _pending = new bool[_frames];
        _rendered = new int[_frames];
        _submit = new long[_frames];
        _seen = new long[_frames];
        if (_buffered)
        {
            _slotReady = new long[_frames + 1];
            _slotLate = new bool[_frames + 1];
        }
        _markerDone = request => _gpuError |= request.hasError;
        if (_port != 0)
        {
            if (_reliefPort != 0)
            {
                _model = _adaptive = new AdaptiveLlamaCppModel(_port, _reliefPort);
                _load = new WindowsInferenceLoad(_adaptive); // The only source of load samples. The pass count is never reported.
            }
            else _model = new LlamaCppModel(_port, _singleSentence);
        }
        else if (paced)
        {
            long start = Stopwatch.GetTimestamp();
            _model = _paced = await PacedLlamaCppModel.StartAsync(Argument("-pacedWorker"), _pacedGpuLayers, _pacedThreads, _quitting.Token);
            _pacedStartMs = Milliseconds(Stopwatch.GetTimestamp() - start);
            if (_pacedCpuThreads > 0)
            {
                // If either step fails, OnDestroy still disposes the workers that did start.
                start = Stopwatch.GetTimestamp();
                _pacedRelief = await PacedLlamaCppModel.StartAsync(Argument("-pacedWorker"), 0, _pacedCpuThreads, _quitting.Token);
                _reliefStartMs = Milliseconds(Stopwatch.GetTimestamp() - start);
                _model = _adaptive = new AdaptiveLlamaCppModel(_paced, _pacedRelief);
            }
            // Without pacing nothing is reported, so the sampler's own cost stays out of that run too.
            if (!_noPacing)
                _load = WindowsInferenceLoad.Start((cpu, gpu) =>
                {
                    Volatile.Write(ref _sample, new LoadSample(cpu, gpu));
                    _adaptive?.ReportLoad(cpu, gpu); // Once per fresh sample, never from the frame loop.
                });
        }
        if (_model != null) _service = new DialogueService(_model, SpeechTimeoutMs, cacheCapacity: 0);
        if (_warmUpSpeech)
        {
            long start = Stopwatch.GetTimestamp();
            await NpcAgent.WarmUpSpeechAsync(); // Resumes on the main thread, so the time includes that delay.
            _warmUpSpeechMs = Milliseconds(Stopwatch.GetTimestamp() - start);
        }
        if (_clock != null) Application.targetFrameRate = -1; // Only now, so loading above does not run uncapped.
        Debug.Log($"RENDER_START size={_width}x{_height} msaa={_msaa} passes={_passes} warmup={_warmup} frames={_frames} " +
            $"target_fps={TargetFps} vsync={QualitySettings.vSyncCount} port={_port} turns={_turns} every={_every} " +
            $"warm_up_speech={_warmUpSpeech} single_sentence={_singleSentence} relief_port={_reliefPort} " +
            $"load_step={_loadStep} step_up_frame={_stepUp} step_down_frame={_stepDown}");
        if (_pipeline) Debug.Log($"RENDER_PIPELINE frames_in_flight={_framesInFlight} max_queued_frames={QualitySettings.maxQueuedFrames}");
        if (_buffered) Debug.Log($"RENDER_BUFFERED rendering_threading_mode={SystemInfo.renderingThreadingMode}");
        if (_resolveOnce) Debug.Log($"RENDER_RESOLVE_ONCE source={_target.graphicsFormat} msaa={_msaa} resolved={_resolved[0].graphicsFormat}");
        if (_clock != null) Debug.Log($"RENDER_PRECISE_CLOCK target_fps={TargetFps} unity_target_fps={Application.targetFrameRate}");
        if (_paced != null) Debug.Log($"RENDER_PACED mode={PacedMode} gpu_layers={_pacedGpuLayers} threads={_pacedThreads} cpu_threads={_pacedCpuThreads}");
        GC.Collect();
    }

    private string PacedMode => _paced == null ? "off" : _noPacing ? "no-pacing" : _pacedRelief != null ? "dual" : "paced";

    // Called before the first frame and after the last, so no run can pass with a cheaper picture.
    private void CheckQuality()
    {
        // The property alone keeps the requested value, so also ask what this format gets on this device.
        _msaa = Math.Min(_target.antiAliasing, SystemInfo.GetRenderTextureSupportedMSAASampleCount(_target.descriptor));
        if (!_target.IsCreated() || _target.width != _width || _target.height != _height || _msaa != 4 ||
            QualitySettings.shadows != ShadowQuality.All || QualitySettings.shadowResolution != ShadowResolution.VeryHigh ||
            QualitySettings.shadowProjection != ShadowProjection.CloseFit || QualitySettings.shadowCascades != 1 ||
            QualitySettings.shadowDistance != 60 || QualitySettings.pixelLightCount != 3)
            throw new Exception($"Render quality changed: size={_target.width}x{_target.height} msaa={_msaa}.");
        if (_resolveOnce) CheckResolve();
    }

    // The size and MSAA of _target itself are checked above.
    private void CheckResolve()
    {
        foreach (var resolved in _resolved)
            if (!_target.bindTextureMS || !_target.sRGB || _target.depth < 24 || _target.format != RenderTextureFormat.ARGB32 ||
                !resolved.IsCreated() || resolved.width != _width || resolved.height != _height ||
                resolved.antiAliasing != 1 || resolved.bindTextureMS || resolved.depth != 0 || !resolved.sRGB ||
                resolved.format != RenderTextureFormat.ARGB32 || resolved.graphicsFormat != _target.graphicsFormat)
                throw new Exception($"Resolve targets changed: source={_target.graphicsFormat} bind_ms={_target.bindTextureMS} depth={_target.depth} " +
                    $"resolved={resolved.width}x{resolved.height} {resolved.graphicsFormat} msaa={resolved.antiAliasing} depth={resolved.depth}.");
        int outputs = _resolved.Distinct().Count();
        if (outputs != (_buffered ? 3 : 1)) throw new Exception($"Wrong number of distinct resolve outputs: {outputs}.");
        if (_resolves != _frame) throw new Exception($"Expected one resolve per frame: resolves={_resolves} frames={_frame}.");
    }

    // The most recently drawn single-sample picture. Without -ResolveOnce Unity resolves _target by itself.
    // Uses _resolves, not _frame, so it means the same frame before and after Advance counts _frame up.
    private RenderTexture Output => _resolveOnce ? _resolved[(_resolves - 1) % _resolved.Length] : _target;

    // Wall time i runs from Update i to Update i+1. The extra Update after the last measured frame closes its interval.
    private void Advance(long now)
    {
        int index = _frame - _warmup;
        if (index > 0) _wall[index - 1] = now - _last;
        long frameTicks = _frame > 0 ? now - _last : 0;
        _last = now;
        if (index == _frames)
        {
            if (_pipeline) Drain();
            else
            {
                if (!_marker.done) _marker.WaitForCompletion();
                _drained = Stopwatch.GetTimestamp();
            }
            Finish();
            return;
        }

        // Before the GPU wait, so the worker hears of a slow frame at once. The cost counts as update time, not as waiting.
        long reported = now;
        if (_paced != null)
        {
            Pace(index, frameTicks, now);
            reported = Stopwatch.GetTimestamp();
        }

        // Batch mode has no swap chain, so maxQueuedFrames alone cannot stop GPU work from piling up unseen.
        // Allow one frame in flight: wait only when the previous frame's GPU work is still unfinished.
        // With -Pipeline this only looks. The wait comes after the CPU work, so that work overlaps the GPU.
        if (_pipeline) Settle(-1);
        else if (_frame > 0 && !_marker.done) _marker.WaitForCompletion();
        if (_gpuError) throw new Exception("GPU completion marker failed.");
        long ready = Stopwatch.GetTimestamp();
        if (_adaptive != null && frameTicks > 0)
        {
            double target = 1000d / TargetFps;
            _adaptive.ReportFrame(Milliseconds(frameTicks), Math.Min(SpeechTimeoutMs, target * _every),
                Milliseconds(_pipeline ? _slotBlocked : ready - reported), target);
        }

        if (index == 0)
        {
            _completedBefore = _cafe.Completed;
            _start = now;
            _inFlightAtStart = _frame - _settled; // Left over from warm-up. Its GPU time counts against the measured frames.
        }
        bool speaking = index >= 0 && _model != null && Speak(index);
        int completed = _cafe.Completed;
        _cafe.Step(_frame + 1);
        int passes = PassesAt(index);
        long slotWait = 0;
        if (_pipeline)
        {
            long before = Stopwatch.GetTimestamp();
            bool late = _settled <= _frame - _framesInFlight; // Nothing was settled since the look at the start of this Update.
            Settle(_frame - _framesInFlight); // The frame that last used this marker must be complete.
            long submit = Stopwatch.GetTimestamp();
            slotWait = submit - before;
            if (index >= 0) _submit[index] = submit;
            if (_buffered)
            {
                _slotBlocked = late ? slotWait : 0;
                TakeSlot(index, late, late ? submit : ready);
                _peakInFlight = Math.Max(_peakInFlight, _frame + 1 - _settled); // Includes the frame submitted below.
            }
        }
        for (int i = 0; i < passes; i++) _camera.Render();
        if (_resolveOnce)
        {
            Resolve();
            _resolves++;
        }
        // The D3D11 queue is ordered, so one copied pixel completes after every pass and resolve above.
        var marker = AsyncGPUReadback.Request(Output, 0, 0, 1, 0, 1, 0, 1, TextureFormat.RGBA32, _pipeline ? null : _markerDone);
        if (_pipeline) _markers[_frame % _framesInFlight] = marker;
        else _marker = marker;
        GL.Flush();
        if (_frame == EarlyProofFrame) _early = ReadTarget();

        if (index >= 0)
        {
            _pending[index] = speaking;
            _rendered[index] = passes;
            _workDuringFrames += _cafe.Working;
            if (speaking)
            {
                _workDuringSpeech += _cafe.Working;
                _completedDuringSpeech += _cafe.Completed - completed;
            }
            _wait[index] = ready - reported + slotWait;
            _update[index] = Stopwatch.GetTimestamp() - ready - slotWait + (reported - now);
        }
        _frame++;
    }

    // ResolveAntiAliasedSurface made edges darker than Unity's automatic resolve, so a shader averages the samples in linear light.
    private void Resolve()
    {
        int output = _frame % _resolved.Length;
        var active = RenderTexture.active;
        bool srgbWrite = GL.sRGBWrite;
        try
        {
            _resolvedFrame[output] = _frame;
            RenderTexture.active = _resolved[output];
            GL.sRGBWrite = true;
            if (!_resolver.SetPass(0)) throw new Exception("Resolve pass could not be set.");
            Graphics.DrawProceduralNow(MeshTopology.Triangles, 3);
        }
        finally
        {
            RenderTexture.active = active;
            GL.sRGBWrite = srgbWrite;
        }
    }

    // Reports the wall time of the frame that just closed, plus the latest load sample if it is at most one second old.
    // With -Buffered also how long that frame waited for its GPU slot. The CPU-only worker ignores it.
    // With -NoPacing the worker is told nothing; only its level is read, which must then stay 0.
    private void Pace(int index, long frameTicks, long now)
    {
        if (!_noPacing && frameTicks > 0)
        {
            var sample = Volatile.Read(ref _sample);
            if (sample != null && now - sample.At > Stopwatch.Frequency) sample = null;
            _paced.ReportFrame(Milliseconds(frameTicks), sample?.Cpu ?? -1, sample?.Gpu ?? -1, Milliseconds(_slotBlocked));
            _pacedRelief?.ReportFrame(Milliseconds(frameTicks), sample?.Cpu ?? -1, sample?.Gpu ?? -1, Milliseconds(_slotBlocked));
            if (index >= 0)
            {
                _reportedFrames++;
                if (sample != null)
                {
                    _loadFrames++;
                    if (sample != _countedSample) _samples.Add(sample);
                    _countedSample = sample;
                }
            }
        }
        if (index < 0) return;
        _levelFrames[_paced.LastLevel]++;
        if (_pacedRelief != null) _reliefLevelFrames[_pacedRelief.LastLevel]++;
    }

    // Takes finished markers in frame order and blocks only for frames up to `through`.
    // The recorded time is when the main thread saw the completion, so the GPU finished then or earlier.
    // Checks every marker in flight, because Unity keeps a finished marker's data for one frame only.
    private void Settle(int through)
    {
        for (; _settled < _frame; _settled++)
        {
            ref var marker = ref _markers[_settled % _framesInFlight];
            // Unity refreshes markers once per frame, before the frame clock's wait, so its answer is old by now.
            if (_buffered && _clock != null && !marker.done) marker.Update();
            if (!marker.done)
            {
                if (_settled > through) break;
                marker.WaitForCompletion();
            }
            long seen = Stopwatch.GetTimestamp();
            // Everything in the scene is opaque, so the copied pixel's alpha byte is never zero.
            _lastMarkerError = !marker.done || marker.hasError || marker.GetData<byte>()[3] == 0;
            if (_lastMarkerError) _markerErrors++;
            int index = _settled - _warmup;
            if (index < 0) continue;
            _seen[index] = seen;
            if (!_lastMarkerError) _completedFrames++;
        }
        if (_markerErrors > 0) throw new Exception($"GPU completion marker failed: errors={_markerErrors}.");
    }

    // Records when the oldest frame could be shown: at the look that starts the Update, or after the wait if it was late.
    // Settle has checked its marker by then. Warm-up slots are bounded too, but not recorded.
    private void TakeSlot(int slot, bool late, long at)
    {
        if (_frame - _settled >= _framesInFlight)
            throw new Exception($"Frame {_frame - _framesInFlight} was not complete at its slot: submitted={_frame} settled={_settled}.");
        // Frame _frame reuses this output next, so it must still hold the frame shown now.
        if (_resolveOnce && _resolvedFrame[_frame % _resolved.Length] != _frame - _framesInFlight)
            throw new Exception($"Output for frame {_frame - _framesInFlight} was overwritten by frame {_resolvedFrame[_frame % _resolved.Length]} before its slot.");
        if (slot < 0) return;
        _slotReady[slot] = at;
        _slotLate[slot] = late;
        _slots++;
    }

    // Runs after the last wall interval has closed, so its cost is reported separately and never hidden in a frame.
    private void Drain()
    {
        Settle(-1);
        _inFlightAtEnd = _frame - _settled;
        if (_buffered)
        {
            bool late = _settled <= _frame - _framesInFlight;
            Settle(_frame - _framesInFlight);
            TakeSlot(_frames, late, Stopwatch.GetTimestamp());
        }
        Settle(_frame - 1);
        _drained = Stopwatch.GetTimestamp();
        if (_completedFrames != _frames) throw new Exception($"Only {_completedFrames} of {_frames} frames completed on the GPU.");
    }

    // With -LoadStep: one pass in warm-up, before 20% and from 70% of the measured frames, all passes in between.
    private int PassesAt(int index) => !_loadStep || index >= _stepUp && index < _stepDown ? _passes : 1;

    // Returns true when a request is in flight for the rest of this frame.
    private bool Speak(int index)
    {
        if (_turn != null && _turn.Ready.IsCompleted) Present(index);
        if (_begun < _turns && index == FirstTurnFrame + _begun * _every)
        {
            if (_turn != null)
                throw new Exception($"overlaps=1: turn {_begun - 1} was still pending at frame {index}. Increase -SpeechEvery.");
            var line = Scenes[_begun % Scenes.Length];
            _speaker = new NpcAgent("guest-" + _begun);
            _chat = new Conversation(_speaker.Id, "player");
            _chat.Hear("player", line[4]);
            _scene = new SpeechScene(new SpeechProfile(line[0], line[1], line[2]), "player", "민호", line[3]);
            _turnStart = Stopwatch.GetTimestamp();
            _turn = _speaker.TryBeginSpeech(_chat, _scene, _service, timeoutMilliseconds: SpeechTimeoutMs)
                ?? throw new Exception($"Turn {_begun} did not start.");
            _spoken.Add(new Turn { index = _begun, speaker = line[0], beginFrame = index, beginPasses = PassesAt(index) });
            _begun++;
        }
        return _turn != null;
    }

    private void Present(int index)
    {
        var record = _spoken[_spoken.Count - 1];
        RecordDecision(record); // Before the check below, so a failed turn keeps its evidence.
        var source = _turn.Source;
        if (!_speaker.TryPresentSpeech(_turn, _chat, _scene, out var line) || line.Source != DialogueSource.Model)
            throw new Exception($"Turn {record.index} failed: source={source?.ToString() ?? "faulted"}.");
        record.presentFrame = index;
        record.pendingFrames = index - record.beginFrame;
        record.durationMs = Milliseconds(Stopwatch.GetTimestamp() - _turnStart);
        record.text = line.Text;
        _speaker.Dispose();
        _speaker = null;
        _turn = null;
    }

    private void RecordDecision(Turn record)
    {
        if (_adaptive == null) return;
        var decision = _adaptive.LastDecision;
        record.decisionNumber = decision.Number;
        record.route = decision.Number == 0 ? "" : decision.Route.ToString();
        record.cpuLoad = decision.Cpu ?? -1;
        record.gpuLoad = decision.Gpu ?? -1;
        record.sampleAgeMs = decision.SampleAge?.TotalMilliseconds ?? -1;
        record.avoidedFailure = decision.AvoidedFailure;
        record.timingReason = decision.Reason.ToString();
        record.startDelayMs = decision.StartDelayMilliseconds;
        if (_pacedRelief == null) return;
        record.gpuCompleted = _paced.CompletedRequests;
        record.reliefCompleted = _pacedRelief.CompletedRequests;
    }

    // Empty when every speech made exactly one decision from a valid, fresh load sample.
    // With two paced workers, also only the chosen worker may have generated, exactly once, and neither may have died.
    private string AdaptiveProblem()
    {
        if (_adaptive == null) return "";
        long gpu = 0, relief = 0;
        foreach (var turn in _spoken)
        {
            if (turn.decisionNumber != turn.index + 1)
                return $"turn {turn.index} has decision {turn.decisionNumber}, expected {turn.index + 1}";
            // Mono rounds the age to whole milliseconds, so 1000 may already be stale.
            if (!(turn.cpuLoad >= 0 && turn.cpuLoad <= 1 && turn.gpuLoad >= 0 && turn.gpuLoad <= 1 &&
                turn.sampleAgeMs >= 0 && turn.sampleAgeMs < 1000))
                return $"turn {turn.index} was routed without a valid load sample under 1 s old";
            if (_pacedRelief == null) continue;
            if (turn.avoidedFailure) return $"turn {turn.index} avoided a stopped worker";
            if (turn.route == nameof(LlamaRoute.Gpu)) gpu++;
            else relief++;
            if (turn.gpuCompleted != gpu || turn.reliefCompleted != relief)
                return $"turn {turn.index} went to {turn.route}, but the workers completed gpu={turn.gpuCompleted} " +
                    $"relief={turn.reliefCompleted}, expected gpu={gpu} relief={relief}";
        }
        long total = _adaptive.LastDecision.Number;
        return total == _turns ? "" : $"{total} decisions for {_turns} turns";
    }

    // Called after measuring, so logging does not disturb the frames.
    private void LogDecisions()
    {
        if (_adaptive == null) return;
        foreach (var turn in _spoken)
            Debug.Log(FormattableString.Invariant($"RENDER_DECISION turn={turn.index} number={turn.decisionNumber} route={turn.route} ") +
                FormattableString.Invariant($"cpu={turn.cpuLoad:F3} gpu={turn.gpuLoad:F3} sample_age_ms={turn.sampleAgeMs:F0} ") +
                $"avoided_failure={turn.avoidedFailure} begin_frame={turn.beginFrame} begin_passes={turn.beginPasses} " +
                $"reason={turn.timingReason} start_delay_ms={turn.startDelayMs}");
    }

    private void Finish()
    {
        if (_turn != null || _spoken.Count != _turns)
            throw new Exception($"Speech incomplete at the last frame: begun={_begun} pending={_turn != null} expected={_turns}.");
        if (_gpuError) throw new Exception("GPU completion marker failed.");
        int completed = _cafe.Completed - _completedBefore;
        if (completed == 0 || _turns > 0 && _workDuringSpeech == 0) throw new Exception("No agent work in the measured frames.");
        CheckQuality();
        if (_resolveOnce) Debug.Log($"RENDER_RESOLVE count={_resolves} frames={_frame}"); // Both include warm-up.
        if (_buffered && _resolveOnce) Debug.Log($"RENDER_RETAINED outputs={_resolved.Distinct().Count()}");

        var late = ReadTarget();
        var (colours, commonest, changed) = Inspect(_early, late);
        File.WriteAllBytes(Path.Combine(_results, "proof-early.png"), _early.EncodeToPNG());
        File.WriteAllBytes(Path.Combine(_results, "proof-final.png"), late.EncodeToPNG());
        if (colours < 64 || commonest > 0.9f || changed < 0.0005f)
            throw new Exception($"Render proof failed: colours={colours} commonest={commonest} changed={changed}.");

        File.WriteAllText(Path.Combine(_results, "frames.csv"), FrameCsv(_frames));
        if (_pipeline) File.WriteAllText(Path.Combine(_results, "pipeline.json"), JsonUtility.ToJson(MeasurePipeline(), true));
        if (_buffered) File.WriteAllText(Path.Combine(_results, "buffered.json"), JsonUtility.ToJson(MeasureBuffer(), true));
        // at_ms counts from the start of measured frame 0, so the first sample can be slightly negative.
        if (_pacedRelief != null)
            File.WriteAllText(Path.Combine(_results, "loads.csv"), "at_ms,cpu,gpu\n" + string.Concat(_samples.Select(s =>
                FormattableString.Invariant($"{Milliseconds(s.At - _start):F1},{s.Cpu:F4},{s.Gpu:F4}\n"))));

        Stats Phase(int from, int to) => Measure(_loadStep ? _wall.Skip(from).Take(to - from).ToArray() : Array.Empty<long>());
        var summary = new Summary
        {
            framesInFlight = _framesInFlight, resolveOnce = _resolveOnce, explicitResolves = _resolves,
            retainedOutputs = _buffered && _resolveOnce ? _resolved.Length : 0,
            reliefPort = _reliefPort, adaptiveProblem = AdaptiveProblem(),
            loadStep = _loadStep, stepUpFrame = _stepUp, stepDownFrame = _stepDown,
            lowBeforeStep = Phase(0, _stepUp), highLoad = Phase(_stepUp, _stepDown), lowAfterStep = Phase(_stepDown, _frames),
            unity = Application.unityVersion, device = SystemInfo.graphicsDeviceName, graphicsApi = SystemInfo.graphicsDeviceVersion,
            cpu = SystemInfo.processorType, width = _width, height = _height, passes = _passes,
            warmup = _warmup, frames = _frames, targetFps = TargetFps, port = _port,
            preciseClock = _clock != null, unityTargetFps = Application.targetFrameRate,
            warmUpSpeech = _warmUpSpeech, warmUpSpeechMs = _warmUpSpeechMs, singleSentence = _singleSentence,
            msaa = _msaa, pacing = MeasurePacing(), reliefPacing = MeasureReliefPacing(),
            drainMs = Milliseconds(_drained - _last), totalMs = Milliseconds(_drained - _start),
            fpsIncludingDrain = _frames * 1000 / Milliseconds(_drained - _start),
            all = Measure(_wall), whileModelPending = Measure(_wall.Where((_, i) => _pending[i]).ToArray()),
            meanQueueWaitMs = Milliseconds(_wait.Sum()) / _frames, maxQueueWaitMs = Milliseconds(_wait.Max()),
            meanUpdateMs = Milliseconds(_update.Sum()) / _frames, maxUpdateMs = Milliseconds(_update.Max()),
            agentActionsCompleted = completed, agentTicksWorked = _workDuringFrames, agentTrace = _cafe.Trace.ToString("X16"),
            agentTicksWhilePending = _workDuringSpeech, agentActionsWhilePending = _completedDuringSpeech,
            turnsRequested = _turns, turnsGenerated = _spoken.Count, overlaps = 0, turns = _spoken.ToArray(),
            proofColours = colours, proofChanged = changed
        };
        if (_engineError != null) throw new Exception("Unity reported an error: " + _engineError);
        File.WriteAllText(Path.Combine(_results, "summary.json"), JsonUtility.ToJson(summary, true));
        // After writing the files, so a sensor failure can still be examined.
        if (summary.adaptiveProblem != "") throw new Exception("Adaptive evidence failed: " + summary.adaptiveProblem + ".");
        LogDecisions();
        Debug.Log($"RENDER_PASS frames={_frames} pending_frames={summary.whileModelPending.frames} " +
            $"generated={_spoken.Count} actions={completed} trace={summary.agentTrace}");
        _finished = true;
        Application.Quit(0);
    }

    private PipelineSummary MeasurePipeline()
    {
        var lag = _seen.Zip(_submit, (seen, submit) => seen - submit).ToArray();
        double totalMs = Milliseconds(_drained - _start);
        return new PipelineSummary
        {
            framesInFlight = _framesInFlight, completedFrames = _completedFrames,
            markerErrors = _markerErrors, lastMarkerError = _lastMarkerError,
            warmupFramesInFlightAtStart = _inFlightAtStart, framesInFlightAtEnd = _inFlightAtEnd,
            wallMs = Milliseconds(_wall.Sum()), drainMs = Milliseconds(_drained - _last),
            totalMs = totalMs, fpsIncludingDrain = _frames * 1000 / totalMs,
            meanSubmitToSeenMs = Milliseconds(lag.Sum()) / _frames, maxSubmitToSeenMs = Milliseconds(lag.Max()),
            seenIntervals = Measure(_seen.Skip(1).Zip(_seen, (later, earlier) => later - earlier).ToArray())
        };
    }

    private BufferSummary MeasureBuffer()
    {
        var intervals = _slotReady.Skip(1).Zip(_slotReady, (later, earlier) => later - earlier).ToArray();
        // Slot i shows frame i - 3. The first three slots show warm-up frames, whose submit times are not kept.
        var ages = _slotReady.Skip(_framesInFlight).Zip(_submit, (shown, submit) => shown - submit).ToArray();
        var age = Measure(ages);
        return new BufferSummary
        {
            renderingThreadingMode = SystemInfo.renderingThreadingMode.ToString(),
            capacity = _framesInFlight, maxQueuedFrames = QualitySettings.maxQueuedFrames, peakInFlight = _peakInFlight,
            submittedTotal = _frame, completedTotal = _settled - _markerErrors,
            readySlots = _slots, lateSlots = _slotLate.Count(late => late),
            closingReadyMs = Milliseconds(_slotReady[_frames] - _start), closingLate = _slotLate[_frames],
            meanSubmitToReadyMs = Milliseconds(ages.Sum()) / ages.Length, p99SubmitToReadyMs = age.p99Ms, maxSubmitToReadyMs = age.maxMs,
            meanReadyIntervalMs = Milliseconds(intervals.Sum()) / intervals.Length, readyIntervals = Measure(intervals)
        };
    }

    private PacingSummary MeasurePacing() => MeasureWorker(_paced, _pacedGpuLayers, _pacedThreads, _pacedStartMs, _levelFrames);

    private PacingSummary MeasureReliefPacing() => MeasureWorker(_pacedRelief, 0, _pacedCpuThreads, _reliefStartMs, _reliefLevelFrames);

    private PacingSummary MeasureWorker(PacedLlamaCppModel worker, int gpuLayers, int threads, double startMs, int[] levelFrames)
    {
        var pacing = new PacingSummary { mode = worker == null ? "off" : PacedMode, levelFrames = levelFrames };
        if (worker == null) return pacing;
        pacing.gpuLayers = gpuLayers;
        pacing.threads = threads;
        pacing.startMs = startMs;
        pacing.reportedFrames = _reportedFrames;
        pacing.loadFrames = _loadFrames;
        pacing.loadSamples = _samples.Count;
        if (_samples.Count > 0)
        {
            pacing.cpuMin = _samples.Min(s => s.Cpu);
            pacing.cpuMean = _samples.Average(s => s.Cpu);
            pacing.cpuPeak = _samples.Max(s => s.Cpu);
            pacing.gpuMin = _samples.Min(s => s.Gpu);
            pacing.gpuMean = _samples.Average(s => s.Gpu);
            pacing.gpuPeak = _samples.Max(s => s.Gpu);
        }
        pacing.completedRequests = worker.CompletedRequests;
        pacing.totalTokens = worker.TotalTokens;
        pacing.totalSteps = worker.TotalSteps;
        pacing.totalWaits = worker.TotalWaits;
        pacing.totalWaitMs = worker.TotalWaitMilliseconds;
        return pacing;
    }

    private void Fail(Exception error)
    {
        _finished = true;
        if (_turn != null) RecordDecision(_spoken[_spoken.Count - 1]); // Still pending: show the latest decision made.
        LogDecisions();
        Debug.LogError("RENDER_ERROR " + error);
        try { SaveFailedFrames(); }
        catch (Exception saving) { Debug.Log("RENDER_FAIL frames.failed.csv not saved: " + saving.GetType().Name); }
        Application.Quit(2);
    }

    // Diagnosis only, after measuring stopped. Reply text is never logged here.
    private void SaveFailedFrames()
    {
        int presented = _spoken.Count - (_turn != null ? 1 : 0); // Only the newest turn can be unpresented.
        // Advance closes interval index - 1 before anything can throw, so exactly this many rows are complete.
        int rows = Math.Max(0, _frame - _warmup);
        if (rows > 0 && _wall[rows - 1] == 0) rows--; // The frame clock failed before Advance, so the last interval never closed.
        Debug.Log($"RENDER_FAIL complete_frames={rows} begun={_begun} presented={presented} expected={_turns}");
        if (_pipeline)
            Debug.Log($"RENDER_FAIL pipeline submitted={_frame} settled={_settled} measured_completed={_completedFrames} " +
                $"marker_errors={_markerErrors} last_marker_error={_lastMarkerError} " +
                FormattableString.Invariant($"drain_ms={(_drained == 0 ? -1 : Milliseconds(_drained - _last)):F4}"));
        if (_paced != null) Debug.Log("RENDER_FAIL pacing " + JsonUtility.ToJson(MeasurePacing()));
        if (_pacedRelief != null) Debug.Log("RENDER_FAIL relief_pacing " + JsonUtility.ToJson(MeasureReliefPacing()));
        foreach (var turn in _spoken.Take(presented))
            Debug.Log(FormattableString.Invariant($"RENDER_REPLY turn={turn.index} begin_frame={turn.beginFrame} ") +
                FormattableString.Invariant($"present_frame={turn.presentFrame} duration_ms={turn.durationMs:F1}"));
        if (rows == 0) return;
        // Renamed only when fully written, so an I/O failure cannot leave a truncated CSV under the final name.
        var path = Path.Combine(_results, "frames.failed.csv");
        File.WriteAllText(path + ".tmp", FrameCsv(rows));
        File.Move(path + ".tmp", path);
    }

    private string FrameCsv(int count)
    {
        // submit_ms and gpu_seen_ms count from the start of measured frame 0. -1 means the completion was never seen.
        // ready_ms, on the same clock, is when this Update could show the frame submitted three Updates earlier.
        var csv = new StringBuilder("frame,wall_ms,gpu_queue_wait_ms,update_ms,model_pending,passes" +
            (_pipeline ? ",submit_ms,gpu_seen_ms" : "") + (_buffered ? ",ready_ms,ready_late\n" : "\n"));
        for (int i = 0; i < count; i++)
        {
            csv.AppendFormat(CultureInfo.InvariantCulture, "{0},{1:F4},{2:F4},{3:F4},{4},{5}",
                i, Milliseconds(_wall[i]), Milliseconds(_wait[i]), Milliseconds(_update[i]), _pending[i] ? 1 : 0, _rendered[i]);
            if (_pipeline)
                csv.AppendFormat(CultureInfo.InvariantCulture, ",{0:F4},{1:F4}",
                    Milliseconds(_submit[i] - _start), _seen[i] == 0 ? -1 : Milliseconds(_seen[i] - _start));
            if (_buffered)
                csv.AppendFormat(CultureInfo.InvariantCulture, ",{0:F4},{1}", Milliseconds(_slotReady[i] - _start), _slotLate[i] ? 1 : 0);
            csv.Append('\n');
        }
        return csv.ToString();
    }

    private void OnDestroy()
    {
        if (_clock != null)
        {
            Application.targetFrameRate = WindowsFrameClock.FramesPerSecond; // Unity's own cap again, as without the clock.
            _clock.Dispose();
        }
        _quitting.Cancel(); // Stops a worker that is still starting. A started one is disposed below.
        _speaker?.Dispose();
        _cafe?.Dispose();
        _load?.Dispose(); // Before the model it reports to.
        (_model as IDisposable)?.Dispose();
        // _model owns these after a full start. After a partial one it does not, and disposing twice is harmless.
        _paced?.Dispose();
        _pacedRelief?.Dispose();
        if (_resolver != null) Destroy(_resolver);
        if (_resolved == null) return;
        foreach (var resolved in _resolved)
            if (resolved != null) Destroy(resolved);
    }

    // Blocking readback. Used only in warm-up and after the last measured frame.
    private Texture2D ReadTarget()
    {
        var image = new Texture2D(_width, _height, TextureFormat.RGB24, false);
        RenderTexture.active = Output;
        image.ReadPixels(new Rect(0, 0, _width, _height), 0, 0);
        RenderTexture.active = null;
        return image;
    }

    private (int Colours, float Commonest, float Changed) Inspect(Texture2D first, Texture2D second)
    {
        var a = first.GetPixels32();
        var b = second.GetPixels32();
        var counts = new Dictionary<int, int>();
        int step = Math.Max(1, _width / 480), samples = 0, changed = 0;
        for (int y = 0; y < _height; y += step)
            for (int x = 0; x < _width; x += step)
            {
                var p = a[y * _width + x];
                var q = b[y * _width + x];
                int key = q.r >> 3 << 10 | q.g >> 3 << 5 | q.b >> 3;
                counts.TryGetValue(key, out int seen);
                counts[key] = seen + 1;
                if (Math.Abs(p.r - q.r) > 24 || Math.Abs(p.g - q.g) > 24 || Math.Abs(p.b - q.b) > 24) changed++;
                samples++;
            }
        return (counts.Count, counts.Values.Max() / (float)samples, changed / (float)samples);
    }

    private static Stats Measure(long[] ticks)
    {
        if (ticks.Length == 0) return new Stats();
        var ms = ticks.Select(Milliseconds).OrderBy(v => v).ToArray();
        double Rank(double p) => ms[Math.Max(0, (int)Math.Ceiling(p * ms.Length) - 1)];
        return new Stats
        {
            frames = ms.Length, p50Ms = Rank(0.5), p95Ms = Rank(0.95), p99Ms = Rank(0.99), maxMs = ms[ms.Length - 1],
            over20Ms = ms.Count(v => v > 20), over25Ms = ms.Count(v => v > 25),
            over33Ms = ms.Count(v => v > 33.333), over50Ms = ms.Count(v => v > 50),
            effectiveFps = ms.Length * 1000 / ms.Sum()
        };
    }

    private static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    private static int Number(string name) => int.Parse(Argument(name), CultureInfo.InvariantCulture);

    private static string Argument(string name)
    {
        var args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : throw new ArgumentException("Missing " + name);
    }

    [Serializable]
    private sealed class Turn
    {
        public int index;
        public string speaker;
        public int beginFrame, presentFrame, pendingFrames;
        public double durationMs;
        public string text;
        public int beginPasses;
        // Adaptive runs only. -1 means no sample; JSON has no null numbers here.
        public long decisionNumber;
        public string route = "";
        public double cpuLoad = -1, gpuLoad = -1, sampleAgeMs = -1;
        public bool avoidedFailure;
        public string timingReason = "";
        public int startDelayMs;
        public long gpuCompleted = -1, reliefCompleted = -1; // Two paced workers only: each worker's total after this reply.
    }

    [Serializable]
    private sealed class Stats
    {
        public int frames;
        public double p50Ms, p95Ms, p99Ms, maxMs;
        public int over20Ms, over25Ms, over33Ms, over50Ms;
        public double effectiveFps;
    }

    // Only with -Buffered. Totals include warm-up. There is one slot per measured Update plus the closing one.
    // readyIntervals is when finished frames could be shown, in order and without drops. It is not a physical display time.
    [Serializable]
    private sealed class BufferSummary
    {
        public string renderingThreadingMode;
        public int capacity, maxQueuedFrames, peakInFlight, submittedTotal, completedTotal, readySlots, lateSlots;
        public double closingReadyMs;
        public bool closingLate;
        public double meanSubmitToReadyMs, p99SubmitToReadyMs, maxSubmitToReadyMs; // Latency: how old a frame is when shown.
        public double meanReadyIntervalMs;
        public Stats readyIntervals;
    }

    // Only with -Pipeline or -Buffered. totalMs runs from measured frame 0 until the GPU finished the last frame: wallMs + drainMs.
    // Queue waits are already inside wallMs. seenIntervals shows completions as the main thread saw them, not GPU timestamps.
    [Serializable]
    private sealed class PipelineSummary
    {
        public int framesInFlight, completedFrames, markerErrors;
        public bool lastMarkerError;
        public int warmupFramesInFlightAtStart, framesInFlightAtEnd;
        public double wallMs, drainMs, totalMs, fpsIncludingDrain;
        public double meanSubmitToSeenMs, maxSubmitToSeenMs;
        public Stats seenIntervals;
    }

    // Immutable, so the game thread never sees half a sample.
    private sealed class LoadSample
    {
        public readonly double Cpu, Gpu;
        public readonly long At = Stopwatch.GetTimestamp();

        public LoadSample(double cpu, double gpu)
        {
            Cpu = cpu;
            Gpu = gpu;
        }
    }

    // mode is off, paced, no-pacing or dual. gpuLayers and threads are the requested values.
    // levelFrames[n] counts measured frames whose level was n right after the report.
    // Loads are 0..1 over the counted samples, or -1 without any. Both workers of a dual run get the same samples.
    [Serializable]
    private sealed class PacingSummary
    {
        public string mode;
        public int gpuLayers, threads;
        public double startMs;
        public int reportedFrames, loadFrames, loadSamples;
        public double cpuMin = -1, cpuMean = -1, cpuPeak = -1, gpuMin = -1, gpuMean = -1, gpuPeak = -1;
        public int[] levelFrames;
        public long completedRequests, totalTokens, totalSteps, totalWaits;
        public double totalWaitMs;
    }

    [Serializable]
    private sealed class Summary
    {
        public int framesInFlight, msaa;
        public bool resolveOnce;
        public int explicitResolves; // Warm-up plus measured frames with -ResolveOnce, otherwise 0.
        public int retainedOutputs; // 3 with -Buffered and -ResolveOnce, otherwise 0.
        // From measured frame 0 until the GPU finished the last frame. drainMs is the part after the last frame interval.
        public double drainMs, totalMs, fpsIncludingDrain;
        public PacingSummary pacing, reliefPacing; // reliefPacing is off unless two paced workers ran.
        public string unity, device, graphicsApi, cpu;
        public int width, height, passes, warmup, frames, targetFps, port;
        public bool preciseClock;
        public int unityTargetFps; // Unity's own cap: -1 with -PreciseClock, otherwise the same as targetFps.
        public bool warmUpSpeech, singleSentence;
        public double warmUpSpeechMs;
        public int reliefPort;
        public string adaptiveProblem;
        public bool loadStep;
        public int stepUpFrame, stepDownFrame;
        public Stats all, whileModelPending, lowBeforeStep, highLoad, lowAfterStep;
        public double meanQueueWaitMs, maxQueueWaitMs, meanUpdateMs, maxUpdateMs;
        public int agentActionsCompleted, agentTicksWorked;
        public string agentTrace;
        public int agentTicksWhilePending, agentActionsWhilePending;
        public int turnsRequested, turnsGenerated, overlaps;
        public Turn[] turns;
        public int proofColours;
        public float proofChanged;
    }
}

/// <summary>
/// Starts frames at 60 Hz for a Windows standalone game, instead of Unity's own frame cap.
/// Set QualitySettings.vSyncCount = 0 and Application.targetFrameRate = -1, then call WaitForNextFrame first in one Update.
/// Needs Windows 10 version 1803 or later. Every failure throws.
/// </summary>
public sealed class WindowsFrameClock : IDisposable
{
    public const int FramesPerSecond = 60;

    private const uint HighResolution = 2, ModifyStateAndSynchronize = 0x00100002, TimeoutMs = 1000;
    private static readonly long Period = (Stopwatch.Frequency + FramesPerSecond - 1) / FramesPerSecond; // Rounded up, never above 60 Hz.
    private static readonly long Spin = Stopwatch.Frequency * 75 / 100000; // 0.75 ms.

    private IntPtr _timer;
    private long _started; // Actual start of the previous frame, or 0 before the first.

    public WindowsFrameClock()
    {
        _timer = CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, HighResolution, ModifyStateAndSynchronize);
        if (_timer == IntPtr.Zero)
            throw new InvalidOperationException($"No high resolution timer: error={Marshal.GetLastWin32Error()}. Windows 10 version 1803 or later is required.");
    }

    /// <summary>Returns the actual start time as a Stopwatch timestamp. A late frame starts at once and moves all later ones.</summary>
    public long WaitForNextFrame()
    {
        if (_timer == IntPtr.Zero) throw new ObjectDisposedException(nameof(WindowsFrameClock));
        long now = Stopwatch.GetTimestamp();
        if (_started != 0)
        {
            long deadline = _started + Period;
            // Sleeps again after an early wake-up, so the spin below never exceeds 0.75 ms.
            for (; now < deadline - Spin; now = Stopwatch.GetTimestamp()) Sleep(deadline - Spin - now);
            for (; now < deadline; now = Stopwatch.GetTimestamp()) Thread.SpinWait(10);
        }
        return _started = now;
    }

    public void Dispose()
    {
        if (_timer == IntPtr.Zero) return;
        CloseHandle(_timer);
        _timer = IntPtr.Zero;
    }

    private void Sleep(long ticks)
    {
        long due = -((ticks * 10000000 + Stopwatch.Frequency - 1) / Stopwatch.Frequency); // Negative means relative, in 100 ns units.
        if (!SetWaitableTimer(_timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
            throw new InvalidOperationException($"The frame timer could not be set: error={Marshal.GetLastWin32Error()}.");
        uint result = WaitForSingleObject(_timer, TimeoutMs);
        if (result != 0)
            throw new InvalidOperationException($"The frame timer wait failed: result=0x{result:X} error={Marshal.GetLastWin32Error()}.");
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, IntPtr name, uint flags, uint access);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr routine, IntPtr argument, bool resume);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
