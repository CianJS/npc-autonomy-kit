using System;
using System.Collections.Generic;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;
using UnityEngine;

/// <summary>A miniature inn. Every pose is a function of the tick and of real NpcAgent actions, never of wall time.</summary>
public sealed class Cafe : IDisposable
{
    private const int DrinkTicks = 200;
    private const int HandleTicks = 24;
    private const float Pace = 0.05f;
    private static readonly Goal Duty = new Goal("work", 0);
    private static readonly Vector3[] TableAt =
    {
        new Vector3(-3.2f, 0, -1f), new Vector3(-0.6f, 0, -2.4f), new Vector3(2.3f, 0, -1f), new Vector3(4.4f, 0, 0.9f)
    };

    private readonly Material _material;
    private readonly WorkBoard _board = new WorkBoard();
    private readonly Dictionary<string, Vector3> _spots = new Dictionary<string, Vector3>
    {
        ["machine"] = new Vector3(-3.4f, 0, 3.4f), ["counter"] = new Vector3(-1.1f, 0, 3.4f), ["tray"] = new Vector3(-0.6f, 0, 1.4f)
    };
    private readonly Staff[] _staff;
    private readonly List<Figure> _guests = new List<Figure>();
    private readonly List<int> _guestTable = new List<int>();
    private readonly GameObject[] _served = new GameObject[TableAt.Length];
    private readonly GameObject[] _poured = new GameObject[3];
    private readonly long[] _servedAt = { -1, -1, -1, -1 };
    private readonly long[] _emptySince = new long[TableAt.Length];
    private readonly Transform _flame;
    private bool _brewed;
    private int _ready;

    public int Completed { get; private set; }
    /// <summary>Agents executing an action after the latest tick.</summary>
    public int Working { get; private set; }
    /// <summary>Order, place and tick of every completed action. Equal runs give equal values.</summary>
    public long Trace { get; private set; } = 17;

    public Cafe(Shader shader)
    {
        _material = new Material(shader);
        for (int i = 0; i < TableAt.Length; i++) _spots["table-" + i] = TableAt[i] + new Vector3(0, 0, 0.95f);

        BuildRoom();
        for (int i = 0; i < _served.Length; i++) _served[i] = Mug(null, TableAt[i] + new Vector3(0.1f, 0.78f, 0.1f));
        for (int i = 0; i < _poured.Length; i++) _poured[i] = Mug(null, new Vector3(-0.9f + i * 0.3f, 1.02f, 2.25f));
        var fire = new Blocks();
        fire.Ball(new Vector3(0, 0.22f, 0), new Vector3(0.2f, 0.55f, 0.6f), new Color(1f, 0.42f, 0.08f), Blocks.Glow);
        fire.Ball(new Vector3(0.06f, 0.16f, 0.05f), new Vector3(0.18f, 0.32f, 0.3f), new Color(1f, 0.82f, 0.3f), Blocks.Glow);
        _flame = fire.Build("Flame", _material, null, new Vector3(-5.05f, 0.18f, -1.2f)).transform;

        var skins = new[] { new Color(0.96f, 0.76f, 0.6f), new Color(0.75f, 0.52f, 0.36f), new Color(0.9f, 0.66f, 0.48f) };
        var shirts = new[]
        {
            new Color(0.24f, 0.46f, 0.56f), new Color(0.76f, 0.4f, 0.22f), new Color(0.45f, 0.35f, 0.6f),
            new Color(0.35f, 0.52f, 0.3f), new Color(0.72f, 0.55f, 0.2f), new Color(0.6f, 0.25f, 0.32f)
        };
        var hairs = new[] { new Color(0.16f, 0.1f, 0.08f), new Color(0.5f, 0.24f, 0.1f), new Color(0.8f, 0.68f, 0.45f) };
        for (int seat = 0; seat < TableAt.Length * 2; seat++)
        {
            if (seat == 3 || seat == 6) continue;
            int side = seat % 2 == 0 ? -1 : 1, n = _guests.Count;
            var guest = new Figure(_material, shirts[n], hairs[n % 3], skins[n % 3], false);
            guest.Root.position = TableAt[seat / 2] + new Vector3(side * 0.95f, 0.05f, 0);
            guest.Root.rotation = Quaternion.Euler(0, -90 * side, 0);
            guest.LeftLeg.localRotation = guest.RightLeg.localRotation = Quaternion.Euler(-88, 0, 0);
            _guests.Add(guest);
            _guestTable.Add(seat / 2);
        }

        _staff = new[]
        {
            new Staff("barista", _board, _spots["machine"], new Figure(_material, new Color(0.93f, 0.9f, 0.82f), hairs[1], skins[0], true)),
            new Staff("waiter-a", _board, new Vector3(-1.8f, 0, 0.7f), new Figure(_material, new Color(0.2f, 0.42f, 0.4f), hairs[0], skins[1], true)),
            new Staff("waiter-b", _board, new Vector3(1f, 0, 0.7f), new Figure(_material, new Color(0.7f, 0.3f, 0.26f), hairs[2], skins[2], true))
        };
        for (int i = 1; i < _staff.Length; i++)
        {
            var tray = new Blocks();
            tray.Tube(Vector3.zero, new Vector3(0.5f, 0.015f, 0.5f), new Color(0.35f, 0.2f, 0.1f));
            _staff[i].Tray = tray.Build("Tray", _material, _staff[i].Body.Root, new Vector3(0, 0.9f, 0.42f));
            Mug(_staff[i].Tray.transform, new Vector3(0, 0.02f, 0));
        }
    }

    public void Step(long tick)
    {
        for (int i = 0; i < _servedAt.Length; i++)
            if (_servedAt[i] >= 0 && tick - _servedAt[i] >= DrinkTicks)
            {
                _servedAt[i] = -1;
                _emptySince[i] = tick;
            }

        Working = 0;
        foreach (var worker in _staff)
        {
            worker.Agent.AdvanceTo(tick);
            if (worker.Agent.Execution.Current != null && tick >= worker.Start + worker.Walk + HandleTicks) Complete(worker, tick);
            if (worker.Agent.Execution.Current == null) Choose(worker, tick);
            bool active = worker.Agent.Execution.Current != null;
            if (active) Working++;
            Pose(worker, tick, active);
        }

        for (int i = 0; i < _served.Length; i++) Show(_served[i], _servedAt[i] >= 0);
        for (int i = 0; i < _poured.Length; i++) Show(_poured[i], i < _ready);
        for (int i = 0; i < _guests.Count; i++)
        {
            float beat = Mathf.Sin(tick * 0.045f + i * 1.7f);
            _guests[i].Torso.localRotation = Quaternion.Euler(3 + beat * 3, beat * 6, 0);
            float reach = _servedAt[_guestTable[i]] >= 0 ? -75 + beat * 28 : -48 + beat * 5;
            _guests[i].RightArm.localRotation = Quaternion.Euler(reach, 0, 0);
            _guests[i].LeftArm.localRotation = Quaternion.Euler(-48, 0, 0);
        }
        _flame.localScale = new Vector3(1, 1 + 0.16f * Mathf.Sin(tick * 0.31f), 1 + 0.09f * Mathf.Sin(tick * 0.19f));
    }

    private void Choose(Staff worker, long tick)
    {
        var options = new List<Opportunity>();
        void Offer(string id, string target, bool open, int score) => options.Add(new Opportunity(id, target, Duty,
            _ => open ? Evaluation.Allow(score, "ready") : Evaluation.Block("waiting"),
            new ActionPolicy(WalkTicks(worker.At, _spots[target]) + HandleTicks)));

        if (worker.Tray == null)
        {
            Offer("brew", "machine", !_brewed && _ready < _poured.Length, 20);
            Offer("pour", "counter", _brewed, 20);
        }
        else
        {
            Offer("collect", "tray", !worker.Carrying && _ready > 0, 20);
            for (int i = 0; i < _servedAt.Length; i++)
                Offer("serve-" + i, "table-" + i, worker.Carrying && _servedAt[i] < 0, 20 + (int)Math.Min(50, (tick - _emptySince[i]) / 10));
        }
        if (worker.Agent.Pursue(options, _ => true).Step != PursuitStep.Started) return;

        worker.Target = worker.Agent.Execution.Current.TargetId;
        worker.To = _spots[worker.Target];
        worker.Walk = WalkTicks(worker.At, worker.To);
        worker.Start = tick;
    }

    private static int WalkTicks(Vector3 from, Vector3 to) => Math.Max(1, (int)Math.Ceiling(Vector3.Distance(from, to) / Pace));

    private void Complete(Staff worker, long tick)
    {
        var target = worker.Target;
        if (!worker.Agent.TryComplete(worker.Agent.CurrentToken, a => a.TargetId == target))
            throw new Exception($"{worker.Agent.Id} lost its work at {target}, tick {tick}.");
        worker.At = worker.To;
        switch (target)
        {
            case "machine": _brewed = true; break;
            case "counter": _brewed = false; _ready++; break;
            case "tray": _ready--; worker.Carrying = true; break;
            default: worker.Carrying = false; _servedAt[target[target.Length - 1] - '0'] = tick; break;
        }
        Completed++;
        unchecked
        {
            Trace = Trace * 31 + tick;
            foreach (char c in worker.Agent.Id + target) Trace = Trace * 31 + c;
        }
    }

    private static void Pose(Staff worker, long tick, bool active)
    {
        var body = worker.Body;
        float progress = active ? Mathf.Clamp01((tick - worker.Start) / (float)worker.Walk) : 1;
        var path = worker.To - worker.At;
        bool walking = active && progress < 1 && path.sqrMagnitude > 0.01f;
        body.Root.position = active ? Vector3.Lerp(worker.At, worker.To, Mathf.SmoothStep(0, 1, progress)) : worker.At;
        var face = walking ? path : worker.Target == "tray" ? Vector3.forward : Vector3.back;
        body.Root.rotation = Quaternion.Slerp(body.Root.rotation, Quaternion.LookRotation(face), 0.18f);

        float stride = walking ? Mathf.Sin(tick * 0.27f) * 32 : 0;
        float reach = walking ? 0 : active ? -62 + Mathf.Sin(tick * 0.4f) * 18 : Mathf.Sin(tick * 0.05f) * 4;
        body.LeftLeg.localRotation = Quaternion.Euler(stride, 0, 0);
        body.RightLeg.localRotation = Quaternion.Euler(-stride, 0, 0);
        body.LeftArm.localRotation = Quaternion.Euler(worker.Carrying ? -72 : -stride + reach, 0, 0);
        body.RightArm.localRotation = Quaternion.Euler(worker.Carrying ? -72 : stride + reach, 0, 0);
        body.Torso.localPosition = new Vector3(0, walking ? Mathf.Abs(Mathf.Sin(tick * 0.27f)) * 0.04f : 0, 0);
        if (worker.Tray != null) Show(worker.Tray, worker.Carrying);
    }

    private static void Show(GameObject item, bool visible)
    {
        if (item.activeSelf != visible) item.SetActive(visible);
    }

    private GameObject Mug(Transform parent, Vector3 at)
    {
        var mug = new Blocks();
        mug.Tube(new Vector3(0, 0.08f, 0), new Vector3(0.17f, 0.08f, 0.17f), new Color(0.95f, 0.93f, 0.87f));
        mug.Tube(new Vector3(0, 0.161f, 0), new Vector3(0.14f, 0.003f, 0.14f), new Color(0.3f, 0.15f, 0.07f));
        mug.Box(new Vector3(0.11f, 0.08f, 0), new Vector3(0.07f, 0.08f, 0.03f), new Color(0.95f, 0.93f, 0.87f));
        return mug.Build("Mug", _material, parent, at);
    }

    private void BuildRoom()
    {
        Color oak = new Color(0.62f, 0.39f, 0.2f), walnut = new Color(0.36f, 0.2f, 0.11f), plaster = new Color(0.9f, 0.8f, 0.64f),
            stone = new Color(0.45f, 0.44f, 0.43f), leaf = new Color(0.22f, 0.44f, 0.23f), clay = new Color(0.72f, 0.36f, 0.22f),
            iron = new Color(0.12f, 0.12f, 0.14f), red = new Color(0.62f, 0.17f, 0.15f);
        var room = new Blocks();

        room.Box(new Vector3(0, -0.6f, 0), new Vector3(80, 0.4f, 80), new Color(0.23f, 0.36f, 0.3f));
        room.Box(new Vector3(0, -0.27f, 0), new Vector3(12.7f, 0.3f, 8.7f), stone);
        for (int i = 0; i < 12; i++)
            room.Box(new Vector3(0, -0.06f, -4 + (i + 0.5f) * 8 / 12f), new Vector3(12, 0.12f, 0.65f),
                Color.Lerp(oak, walnut, i % 3 * 0.16f), Blocks.Wood);
        room.Box(new Vector3(0, 2, 4.1f), new Vector3(12.4f, 4, 0.2f), plaster);
        room.Box(new Vector3(-6.1f, 2, 0), new Vector3(0.2f, 4, 8.4f), plaster);
        room.Box(new Vector3(0, 0.45f, 3.97f), new Vector3(12, 0.9f, 0.08f), oak, Blocks.Wood);
        room.Box(new Vector3(-5.97f, 0.45f, 0), new Vector3(0.08f, 0.9f, 8), oak, Blocks.Wood);
        room.Box(new Vector3(0, 0.94f, 3.94f), new Vector3(12, 0.09f, 0.16f), walnut, Blocks.Wood);
        room.Box(new Vector3(-5.94f, 0.94f, 0), new Vector3(0.16f, 0.09f, 8), walnut, Blocks.Wood);
        room.Box(new Vector3(0, 4.05f, 4.05f), new Vector3(12.7f, 0.22f, 0.36f), walnut, Blocks.Wood);
        room.Box(new Vector3(-6.05f, 4.05f, 0), new Vector3(0.36f, 0.22f, 8.6f), walnut, Blocks.Wood);
        foreach (float x in new[] { -5.9f, 0.9f, 5.95f })
            room.Box(new Vector3(x, 2, 3.95f), new Vector3(0.2f, 4, 0.2f), walnut, Blocks.Wood);
        room.Box(new Vector3(-5.95f, 2, -3.95f), new Vector3(0.2f, 4, 0.2f), walnut, Blocks.Wood);

        // Window, curtains and sill plants.
        room.Box(new Vector3(3.5f, 2.35f, 3.95f), new Vector3(2.7f, 1.9f, 0.14f), walnut, Blocks.Wood);
        for (int i = 0; i < 4; i++)
            room.Box(new Vector3(2.9f + i % 2 * 1.2f, 1.95f + i / 2 * 0.82f, 3.87f), new Vector3(1.08f, 0.72f, 0.04f),
                i < 2 ? new Color(0.62f, 0.72f, 0.66f) : new Color(0.5f, 0.68f, 0.78f), Blocks.Glow);
        foreach (float x in new[] { 2.05f, 4.95f }) room.Box(new Vector3(x, 2.4f, 3.8f), new Vector3(0.36f, 2, 0.12f), red);
        room.Box(new Vector3(3.5f, 1.36f, 3.8f), new Vector3(3, 0.09f, 0.4f), oak, Blocks.Wood);
        foreach (float x in new[] { 2.8f, 4.2f }) Plant(new Vector3(x, 1.4f, 3.75f), 0.55f);

        // Counter, coffee machine and a stocked shelf.
        room.Box(new Vector3(-1.6f, 0.45f, 2.5f), new Vector3(5.8f, 0.9f, 0.8f), oak, Blocks.Wood);
        for (int i = 0; i < 6; i++)
            room.Box(new Vector3(-4 + i * 0.96f, 0.45f, 2.08f), new Vector3(0.76f, 0.62f, 0.05f), walnut, Blocks.Wood);
        room.Box(new Vector3(-1.6f, 0.95f, 2.5f), new Vector3(6.1f, 0.12f, 1.08f), walnut, Blocks.Wood);
        room.Box(new Vector3(-3.4f, 1.3f, 2.5f), new Vector3(0.95f, 0.58f, 0.55f), red);
        room.Box(new Vector3(-3.4f, 1.63f, 2.5f), new Vector3(1.05f, 0.09f, 0.65f), new Color(0.75f, 0.74f, 0.7f));
        foreach (float x in new[] { -3.62f, -3.18f }) room.Tube(new Vector3(x, 1.24f, 2.2f), new Vector3(0.12f, 0.07f, 0.12f), iron);
        var glass = new[] { new Color(0.2f, 0.45f, 0.32f), new Color(0.75f, 0.5f, 0.15f), new Color(0.3f, 0.45f, 0.62f), red };
        for (int row = 0; row < 2; row++)
        {
            room.Box(new Vector3(-2.6f, 2 + row * 0.8f, 3.8f), new Vector3(4.4f, 0.09f, 0.42f), walnut, Blocks.Wood);
            for (int i = 0; i < 11; i++)
            {
                float x = -4.5f + i * 0.38f, tall = 0.13f + (i * 5 + row * 3) % 4 * 0.025f, y = 2.05f + row * 0.8f;
                room.Tube(new Vector3(x, y + tall, 3.78f), new Vector3(0.19f, tall, 0.19f), glass[(i + row) % 4]);
                room.Tube(new Vector3(x, y + tall * 2 + 0.05f, 3.78f), new Vector3(0.08f, 0.05f, 0.08f), oak);
            }
        }

        // Fireplace.
        room.Box(new Vector3(-5.6f, 0.75f, -1.2f), new Vector3(0.85f, 1.5f, 2), stone);
        room.Box(new Vector3(-5.72f, 2.75f, -1.2f), new Vector3(0.6f, 2.5f, 1.3f), stone * 0.9f);
        room.Box(new Vector3(-5.18f, 0.55f, -1.2f), new Vector3(0.05f, 0.85f, 1.15f), iron);
        room.Box(new Vector3(-5.5f, 1.56f, -1.2f), new Vector3(1.15f, 0.14f, 2.3f), walnut, Blocks.Wood);
        room.Box(new Vector3(-5, 0.12f, -1.2f), new Vector3(0.3f, 0.14f, 0.95f), walnut, Blocks.Wood);

        // Beam and lamps.
        room.Box(new Vector3(0, 3.9f, -0.6f), new Vector3(12, 0.17f, 0.17f), walnut, Blocks.Wood);
        foreach (float x in new[] { -3f, 2.3f })
        {
            room.Box(new Vector3(x, 3.5f, -0.6f), new Vector3(0.03f, 0.7f, 0.03f), iron);
            room.Tube(new Vector3(x, 3.12f, -0.6f), new Vector3(0.62f, 0.07f, 0.62f), iron);
            room.Ball(new Vector3(x, 2.98f, -0.6f), Vector3.one * 0.32f, new Color(1f, 0.78f, 0.42f), Blocks.Glow);
        }

        // Tables and chairs.
        room.Box(new Vector3(-0.6f, 0.01f, -2.4f), new Vector3(3.5f, 0.02f, 2.2f), red);
        room.Box(new Vector3(-0.6f, 0.02f, -2.4f), new Vector3(3.2f, 0.02f, 1.9f), plaster * 0.85f);
        foreach (var at in TableAt)
        {
            room.Tube(at + new Vector3(0, 0.74f, 0), new Vector3(1.2f, 0.04f, 1.2f), oak, Blocks.Wood);
            room.Tube(at + new Vector3(0, 0.37f, 0), new Vector3(0.16f, 0.35f, 0.16f), walnut, Blocks.Wood);
            room.Tube(at + new Vector3(0, 0.05f, 0), new Vector3(0.6f, 0.03f, 0.6f), walnut, Blocks.Wood);
            foreach (int side in new[] { -1, 1 })
            {
                var chair = at + new Vector3(side * 0.98f, 0, 0);
                room.Box(chair + new Vector3(0, 0.42f, 0), new Vector3(0.52f, 0.08f, 0.52f), walnut, Blocks.Wood);
                room.Box(chair + new Vector3(side * 0.25f, 0.78f, 0), new Vector3(0.07f, 0.62f, 0.5f), oak, Blocks.Wood);
                for (int leg = 0; leg < 4; leg++)
                    room.Box(chair + new Vector3(leg % 2 * 0.42f - 0.21f, 0.2f, leg / 2 * 0.42f - 0.21f),
                        new Vector3(0.07f, 0.4f, 0.07f), walnut, Blocks.Wood);
            }
        }

        // Corner dressing and a few trees outside.
        foreach (var at in new[] { new Vector3(5.1f, 0, -3), new Vector3(4.3f, 0, -3.3f) })
        {
            room.Tube(at + new Vector3(0, 0.42f, 0), new Vector3(0.7f, 0.42f, 0.7f), oak, Blocks.Wood);
            foreach (float y in new[] { 0.18f, 0.66f }) room.Tube(at + new Vector3(0, y, 0), new Vector3(0.73f, 0.03f, 0.73f), iron);
        }
        Plant(new Vector3(-5.3f, 0, 1.6f), 1.1f);
        Plant(new Vector3(-5.3f, 0, -3.3f), 1f);
        foreach (var at in new[] { new Vector3(7.8f, -0.4f, 4.4f), new Vector3(-8.8f, -0.4f, -3), new Vector3(-9.5f, -0.4f, 1), new Vector3(6, -0.4f, 8) })
        {
            room.Tube(at + new Vector3(0, 0.5f, 0), new Vector3(0.3f, 0.5f, 0.3f), walnut);
            for (int i = 0; i < 3; i++)
                room.Ball(at + new Vector3(0, 1.2f + i * 0.6f, 0), new Vector3(1.8f - i * 0.5f, 1.1f, 1.8f - i * 0.5f), leaf * (0.8f + i * 0.15f));
        }
        room.Build("Room", _material, null, Vector3.zero);

        void Plant(Vector3 at, float size)
        {
            room.Tube(at + new Vector3(0, 0.16f, 0) * size, new Vector3(0.4f, 0.16f, 0.4f) * size, clay);
            room.Ball(at + new Vector3(0, 0.55f, 0) * size, new Vector3(0.6f, 0.65f, 0.6f) * size, leaf);
            room.Ball(at + new Vector3(0.18f, 0.75f, -0.08f) * size, Vector3.one * (0.36f * size), leaf * 1.25f);
        }
    }

    public void Dispose()
    {
        foreach (var worker in _staff) worker.Agent.Dispose();
    }

    private sealed class Staff
    {
        public readonly NpcAgent Agent;
        public readonly Figure Body;
        public GameObject Tray;
        public Vector3 At, To;
        public string Target;
        public long Start;
        public int Walk = 1;
        public bool Carrying;

        public Staff(string id, WorkBoard board, Vector3 at, Figure body)
        {
            Agent = new NpcAgent(id, board: board);
            Body = body;
            At = To = at;
        }
    }

    private sealed class Figure
    {
        public readonly Transform Root, Torso, LeftArm, RightArm, LeftLeg, RightLeg;

        public Figure(Material material, Color shirt, Color hair, Color skin, bool apron)
        {
            Root = new GameObject("Figure").transform;
            Color trousers = new Color(0.2f, 0.21f, 0.28f), ink = new Color(0.06f, 0.05f, 0.05f);
            var torso = new Blocks();
            torso.Box(new Vector3(0, 0.76f, 0), new Vector3(0.46f, 0.54f, 0.3f), shirt);
            if (apron) torso.Box(new Vector3(0, 0.66f, 0.16f), new Vector3(0.37f, 0.5f, 0.04f), new Color(0.3f, 0.19f, 0.13f));
            torso.Box(new Vector3(0, 1.24f, 0), new Vector3(0.42f, 0.4f, 0.38f), skin);
            torso.Box(new Vector3(0, 1.47f, -0.01f), new Vector3(0.47f, 0.14f, 0.43f), hair);
            torso.Box(new Vector3(0, 1.32f, -0.19f), new Vector3(0.47f, 0.36f, 0.09f), hair);
            foreach (float x in new[] { -0.1f, 0.1f })
            {
                torso.Box(new Vector3(x, 1.27f, 0.19f), new Vector3(0.05f, 0.08f, 0.02f), ink);
                torso.Box(new Vector3(x * 1.45f, 1.17f, 0.19f), new Vector3(0.07f, 0.04f, 0.02f), new Color(0.9f, 0.45f, 0.38f));
            }
            Torso = torso.Build("Torso", material, Root, Vector3.zero).transform;

            var arm = new Blocks();
            arm.Box(new Vector3(0, -0.1f, 0), new Vector3(0.15f, 0.28f, 0.19f), shirt);
            arm.Box(new Vector3(0, -0.32f, 0), new Vector3(0.12f, 0.18f, 0.15f), skin);
            LeftArm = arm.Build("Arm", material, Torso, new Vector3(-0.31f, 0.96f, 0)).transform;
            RightArm = arm.Build("Arm", material, Torso, new Vector3(0.31f, 0.96f, 0)).transform;

            var leg = new Blocks();
            leg.Box(new Vector3(0, -0.22f, 0), new Vector3(0.18f, 0.44f, 0.2f), trousers);
            leg.Box(new Vector3(0, -0.45f, 0.04f), new Vector3(0.2f, 0.1f, 0.29f), ink);
            LeftLeg = leg.Build("Leg", material, Root, new Vector3(-0.12f, 0.5f, 0)).transform;
            RightLeg = leg.Build("Leg", material, Root, new Vector3(0.12f, 0.5f, 0)).transform;
        }
    }

    /// <summary>Merges coloured primitives into one mesh.</summary>
    private sealed class Blocks
    {
        public const float Plain = 1, Wood = 0.5f, Glow = 0;
        private static readonly Mesh Cube = Primitive(PrimitiveType.Cube);
        private static readonly Mesh Sphere = Primitive(PrimitiveType.Sphere);
        private static readonly Mesh Cylinder = Primitive(PrimitiveType.Cylinder);
        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Vector3> _normals = new List<Vector3>();
        private readonly List<Color> _colors = new List<Color>();
        private readonly List<int> _triangles = new List<int>();

        public void Box(Vector3 at, Vector3 size, Color color, float finish = Plain) => Add(Cube, at, size, color, finish);
        public void Ball(Vector3 at, Vector3 size, Color color, float finish = Plain) => Add(Sphere, at, size, color, finish);
        /// <summary>Unity cylinders are two units tall, so size.y is half the height.</summary>
        public void Tube(Vector3 at, Vector3 size, Color color, float finish = Plain) => Add(Cylinder, at, size, color, finish);

        private void Add(Mesh shape, Vector3 at, Vector3 size, Color color, float finish)
        {
            int first = _vertices.Count;
            var tint = color.linear;
            tint.a = finish;
            foreach (var v in shape.vertices)
            {
                _vertices.Add(at + Vector3.Scale(v, size));
                _colors.Add(tint);
            }
            foreach (var n in shape.normals) _normals.Add(new Vector3(n.x / size.x, n.y / size.y, n.z / size.z).normalized);
            foreach (int index in shape.triangles) _triangles.Add(first + index);
        }

        public GameObject Build(string name, Material material, Transform parent, Vector3 at)
        {
            var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(_vertices);
            mesh.SetNormals(_normals);
            mesh.SetColors(_colors);
            mesh.SetTriangles(_triangles, 0);
            var item = new GameObject(name);
            item.transform.SetParent(parent, false);
            item.transform.localPosition = at;
            item.AddComponent<MeshFilter>().sharedMesh = mesh;
            item.AddComponent<MeshRenderer>().sharedMaterial = material;
            return item;
        }

        private static Mesh Primitive(PrimitiveType type)
        {
            var item = GameObject.CreatePrimitive(type);
            var mesh = item.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.DestroyImmediate(item);
            return mesh;
        }
    }
}
