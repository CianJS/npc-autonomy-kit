using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Npc.Autonomy;
using Npc.Decision;
using Npc.LocalLlm;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

/// <summary>
/// Only with -strategyPort. Tests a single blocked goal while rendering, with a model or a bounded search when configured.
/// The budget is told only frame times and real loads, never the pass count, schedule or frame number. The answer is logged, not used.
/// </summary>
[DefaultExecutionOrder(1000)] // After RenderProbe, so the cost of asking falls into the same row of its frames.csv.
public sealed class StrategyProbe : MonoBehaviour
{
    private const string GoalId = "storeroom";

    private int _port, _warmup, _frames, _event;
    private bool _always, _failed;
    private string _mode, _results;
    private StrategyBudget _budget;
    private WindowsInferenceLoad _load;
    private Recorder _model;
    private StrategyAdvisor _advisor;
    private NpcAgent _npc;
    private Plan _plan;
    private StrategyRequest _request;

    private int _first = -1; // Unity's frame number of RenderProbe's first warm-up frame.
    private long _last, _eventAt, _askedAt;
    private int _rows, _deferred, _refused, _pending, _loadSamples;
    private int _sentFrame = -1, _doneFrame = -1;
    private double _answerMs = -1, _sinceEventMs = -1;
    private double _decisionMs = -1, _enqueueMs = -1;
    private Task<double> _preparation;
    private double _dispatchMs = -1;
    private bool _preparedAtEvent;
    private bool _spareAtEvent;
    private Sample _sample, _atEvent, _atSend; // _sample is replaced whole by the sampler thread.
    private bool[] _spare;
    private string[] _state;
    private Sample[] _seen;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Launch()
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-strategyPort") >= 0)
            new GameObject("Strategy probe").AddComponent<StrategyProbe>();
    }

    private void Start()
    {
        try
        {
            _port = Number("-strategyPort");
            _mode = Argument("-strategyMode");
            _event = Number("-strategyFrame");
            _warmup = Number("-renderWarmup");
            _frames = Number("-renderFrames");
            _results = Argument("-renderResults");
            if (_mode != "always" && _mode != "guarded" && _mode != "adaptive" || _event < 0 || _event >= _frames)
                throw new ArgumentException("Invalid strategy settings.");
            _always = _mode == "always";
            _spare = new bool[_frames];
            _state = new string[_frames];
            _seen = new Sample[_frames];
            _budget = new StrategyBudget();
            // All modes measure and report the same way.
            _load = WindowsInferenceLoad.Start((cpu, gpu) =>
            {
                Volatile.Write(ref _sample, new Sample(cpu, gpu));
                Interlocked.Increment(ref _loadSamples);
                _budget.ReportLoad(cpu, gpu);
            });
            _model = new Recorder(_port);
            _advisor = new StrategyAdvisor(_model, planWhenDeferred: _mode == "adaptive");
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-warmUpStrategy") >= 0)
            {
                var begin = Stopwatch.GetTimestamp();
                _preparation = Prepare(begin);
                _dispatchMs = Milliseconds(Stopwatch.GetTimestamp() - begin);
            }
            Camera.onPreRender += FirstRender;
        }
        catch (Exception error) { Fail(error); }
    }

    private static async Task<double> Prepare(long begin)
    {
        await StrategyAdvisor.PrepareAsync().ConfigureAwait(false);
        return Milliseconds(Stopwatch.GetTimestamp() - begin);
    }

    // RenderProbe draws only from its first frame on, so this aligns the frame numbers without touching it.
    private void FirstRender(Camera _)
    {
        Camera.onPreRender -= FirstRender;
        _first = Time.frameCount;
    }

    private void Update()
    {
        if (_first < 0 || _failed) return;
        try { Step(Time.frameCount - _first - _warmup, Stopwatch.GetTimestamp()); }
        catch (Exception error) { Fail(error); }
    }

    private void Step(int index, long now)
    {
        if (index >= _frames) return; // RenderProbe has already saved its results in this Update.
        if (_last != 0) _budget.ReportFrame(Milliseconds(now - _last));
        _last = now;
        if (index < 0) return;

        bool spare = _budget.HasSpareTime;
        var sample = Volatile.Read(ref _sample);
        if (index == _event)
        {
            _eventAt = now;
            _spareAtEvent = spare;
            _atEvent = sample;
            _preparedAtEvent = _preparation?.Status == TaskStatus.RanToCompletion;
            long begin = Stopwatch.GetTimestamp();
            GetStuck();
            _decisionMs = Milliseconds(Stopwatch.GetTimestamp() - begin);
        }
        string state = "";
        if (index >= _event)
        {
            if (_request == null)
            {
                // The cheap check comes first. A deferred frame builds nothing for the question.
                if (_always || spare || _mode == "adaptive")
                {
                    long begin = Stopwatch.GetTimestamp();
                    Ask(index, sample, _always || spare);
                    _enqueueMs = Milliseconds(Stopwatch.GetTimestamp() - begin);
                }
                else
                {
                    _deferred++;
                    state = "deferred";
                }
            }
            else if (_doneFrame < 0 && _request.Ready.IsCompleted)
            {
                _doneFrame = index;
                _answerMs = Milliseconds(now - _askedAt);
                _sinceEventMs = Milliseconds(now - _eventAt);
            }
            if (_request != null && _doneFrame < 0)
            {
                _pending++;
                state = "pending";
            }
        }
        _spare[index] = spare;
        _state[index] = state;
        _seen[index] = sample;
        _rows = index + 1;
    }

    private static readonly PlanStep PryStep = Does("bar", "open"), UnlockStep = Does("key", "open");

    // The door needs a tool the NPC does not hold, and its known duties do not say how to get one.
    private void GetStuck()
    {
        var goal = new Goal(GoalId, 0) { Aim = new Aim(new[] { new FactRange("open") }) };
        _npc = new NpcAgent("keeper");
        _plan = _npc.Decide(new[]
        {
            new Opportunity("pry", "door", goal, _ => Evaluation.Allow(1, "locked out")) { Step = PryStep },
            new Opportunity("unlock", "door", goal, _ => Evaluation.Allow(1, "locked out")) { Step = UnlockStep }
        }, new Dictionary<string, int> { ["bar"] = 0, ["key"] = 0, ["open"] = 0, ["dust"] = 3 });
        if (!_plan.Impasses.ContainsKey(GoalId)) throw new Exception("The goal is not blocked.");
    }

    // Two different tools open the same door in two steps each. Sweeping does not help.
    private void Ask(int index, Sample sample, bool spareTime)
    {
        var offered = new[]
        {
            new StrategyPrimitive("take-bar", "shed", "지렛대 가져오기", Does(null, "bar")),
            new StrategyPrimitive("pry", "door", "지렛대로 문 열기", PryStep),
            new StrategyPrimitive("take-key", "office", "열쇠 가져오기", Does(null, "key")),
            new StrategyPrimitive("unlock", "door", "열쇠로 문 열기", UnlockStep),
            new StrategyPrimitive("sweep", "hall", "복도 쓸기", new PlanStep(new FactRange[0], new[] { new FactChange("dust", -1) }))
        };
        _askedAt = Stopwatch.GetTimestamp();
        _request = _advisor.TryRequest(_npc, _plan, GoalId, offered, Label, spareTime);
        if (_request == null)
        {
            _refused++;
            return;
        }
        _sentFrame = index;
        _atSend = sample;
    }

    private static PlanStep Does(string needs, string gives) =>
        new PlanStep(needs == null ? new FactRange[0] : new[] { new FactRange(needs) }, new[] { new FactChange(gives, 1) });

    private static string Label(string fact) => fact switch
    {
        "bar" => "지렛대", "key" => "열쇠", "open" => "문 열림", "dust" => "먼지", _ => throw new ArgumentException(fact)
    };

    // RenderProbe quits right after the last measured frame. A request that is still running then is reported as Pending.
    private void OnApplicationQuit()
    {
        if (_failed || _state == null) return;
        try { Save(); }
        catch (Exception error) { Fail(error); }
    }

    private void Save()
    {
        bool done = _doneFrame >= 0;
        var summary = new Summary
        {
            mode = _mode, port = _port, eventFrame = _event, rows = _rows,
            sentFrame = _sentFrame, doneFrame = _doneFrame, deferredFrames = _deferred, refusedFrames = _refused, pendingFrames = _pending,
            modelCalls = Volatile.Read(ref _model.Calls), loadSamples = Volatile.Read(ref _loadSamples), spareAtEvent = _spareAtEvent,
            fromPlanner = _request?.FromPlanner == true,
            decisionMs = _decisionMs, enqueueMs = _enqueueMs,
            warmUpStrategy = _preparation != null, preparedAtEvent = _preparedAtEvent, dispatchMs = _dispatchMs,
            preparationMs = _preparation != null && _preparation.IsCompleted ? _preparation.GetAwaiter().GetResult() : -1,
            cpuAtEvent = _atEvent?.Cpu ?? -1, gpuAtEvent = _atEvent?.Gpu ?? -1,
            cpuAtSend = _atSend?.Cpu ?? -1, gpuAtSend = _atSend?.Gpu ?? -1,
            eventToSendMs = _sentFrame < 0 ? -1 : Milliseconds(_askedAt - _eventAt),
            modelStartMs = done && _model.Started != 0 ? Milliseconds(_model.Started - _askedAt) : -1,
            modelMs = done && _model.Ended != 0 ? Milliseconds(_model.Ended - _model.Started) : -1,
            sendToAnswerMs = _answerMs, eventToAnswerMs = _sinceEventMs,
            outcome = _request == null ? "NotAsked" : done ? _request.Outcome.ToString() : "Pending",
            answer = done ? _model.Answer : "",
            steps = done ? string.Join(" > ", _request.Steps.Select(s => s.Id)) : ""
        };
        var csv = new StringBuilder("frame,spare,state,cpu,gpu\n");
        for (int i = 0; i < _rows; i++)
            csv.AppendFormat(CultureInfo.InvariantCulture, "{0},{1},{2},{3:F4},{4:F4}\n",
                i, _spare[i] ? 1 : 0, _state[i], _seen[i]?.Cpu ?? -1, _seen[i]?.Gpu ?? -1);
        File.WriteAllText(Path.Combine(_results, "strategy.csv"), csv.ToString());
        File.WriteAllText(Path.Combine(_results, "strategy.json"), JsonUtility.ToJson(summary, true));
        Debug.Log(FormattableString.Invariant($"RENDER_STRATEGY mode={_mode} event={_event} sent={_sentFrame} done={_doneFrame} ") +
            FormattableString.Invariant($"deferred={_deferred} refused={_refused} pending={_pending} model_calls={summary.modelCalls} ") +
            FormattableString.Invariant($"answer_ms={_answerMs:F1} outcome={summary.outcome} answer=[{summary.answer}] steps=[{summary.steps}]"));
    }

    private void Fail(Exception error)
    {
        _failed = true;
        Debug.LogError("RENDER_ERROR strategy " + error);
    }

    private void OnDestroy()
    {
        Camera.onPreRender -= FirstRender;
        _load?.Dispose(); // First, so nothing is reported any more.
        _advisor?.Dispose();
        _model?.Dispose();
        _npc?.Dispose();
    }

    private static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    private static int Number(string name) => int.Parse(Argument(name), CultureInfo.InvariantCulture);

    private static string Argument(string name)
    {
        var args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : throw new ArgumentException("Missing " + name);
    }

    // Passes everything through and notes when the real model worked and what it returned. Runs on the thread pool.
    // An answer is published only after this has ended. After a timeout it may still run, and then Ended stays 0.
    private sealed class Recorder : IStrategyModel, IDisposable
    {
        private readonly LlamaCppStrategyModel _inner;
        public int Calls;
        public long Started, Ended;
        public string Answer = ""; // Positions in StrategyProblem.Primitives, which is sorted by ID.

        public Recorder(int port) => _inner = new LlamaCppStrategyModel(port);

        public async Task<IReadOnlyList<int>> ProposeAsync(StrategyProblem problem, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            Started = Stopwatch.GetTimestamp();
            try
            {
                var order = await _inner.ProposeAsync(problem, cancellationToken).ConfigureAwait(false);
                Answer = order == null ? "invalid" : string.Join(" ", order);
                return order;
            }
            catch (Exception error)
            {
                Answer = "error " + error.GetType().Name;
                throw;
            }
            finally { Ended = Stopwatch.GetTimestamp(); }
        }

        public void Dispose() => _inner.Dispose();
    }

    // Immutable, so the game thread never sees half a sample.
    private sealed class Sample
    {
        public readonly double Cpu, Gpu;

        public Sample(double cpu, double gpu)
        {
            Cpu = cpu;
            Gpu = gpu;
        }
    }

    // Frames are measured frames, as in frames.csv. -1 means it did not happen or was not measured.
    [Serializable]
    private sealed class Summary
    {
        public string mode, outcome, answer, steps;
        public int port, eventFrame, rows, sentFrame, doneFrame, deferredFrames, refusedFrames, pendingFrames, modelCalls, loadSamples;
        public bool spareAtEvent, fromPlanner;
        public double decisionMs, enqueueMs;
        public bool warmUpStrategy, preparedAtEvent;
        public double dispatchMs, preparationMs;
        public double cpuAtEvent, gpuAtEvent, cpuAtSend, gpuAtSend;
        public double eventToSendMs, modelStartMs, modelMs, sendToAnswerMs, eventToAnswerMs;
    }
}
