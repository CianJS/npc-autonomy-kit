using System;
using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;

public partial class Demo
{
    // The host owns movement, weapons and damage. Only the pilot chooses through the kit.
    sealed class BattleReport
    {
        public int hq = 100, armor = 3, enemies = 6, orders, strikes, airKills, tankKills;
        public string firstCover, outcome = "fighting";
        public int handoffs;
    }

    enum Side { Player, Invader, Pilot, Base }
    sealed class Unit
    {
        public readonly Side side;
        public readonly bool howitzer;
        public readonly int lane, number, maximum;
        public int health, volley;
        public V pos, destination, velocity;
        public float yaw, aim, readyAt, fired = -10, deadAt = -10, moved;
        public Unit focus;
        public bool selected;
        public bool alive => health > 0;
        public Unit(Side side, int number, float x, float z, int hp, bool howitzer = false)
        {
            this.side = side;
            this.howitzer = howitzer;
            this.number = number;
            pos = destination = v(x, 0, z);
            health = maximum = hp;
            lane = z > 0 ? 1 : -1;
            if (side == Side.Invader) yaw = aim = 180;
        }
    }
    enum Ammo { Shell, Rocket, Barrage }
    sealed class Projectile
    {
        public V start, end;
        public Unit shooter, target;
        public Ammo kind;
        public float launched, travel;
    }
    struct Blast
    {
        public V point;
        public float at;
        public bool big;
    }
    sealed class Battle
    {
        public readonly Unit hq = new(Side.Base, 0, -9.35f, 0, 100);
        public readonly Unit pilot = new(Side.Pilot, 0, -7.37f, -2.65f, 1);
        public readonly Unit[] tanks = {
            new(Side.Player,0,-5.55f,1.68f,112),
            new(Side.Player,1,-4.13f,0,112),
            new(Side.Player,2,-5.55f,-1.68f,112),
            new(Side.Invader,3,7.46f,2.72f,78),
            new(Side.Invader,4,8.96f,1.48f,72),
            new(Side.Invader,5,9.86f,3.84f,72,howitzer:true),
            new(Side.Invader,6,7.46f,-2.72f,78),
            new(Side.Invader,7,8.96f,-1.48f,72),
            new(Side.Invader,8,9.86f,-3.84f,72,howitzer:true)
        };
        public readonly List<Projectile> shells = new(24);
        public readonly List<Blast> hits = new(24);
        public int steps, cover;
        public float t, radio, barrage, marked = -5;
        public V order, pointer, drag;
        public Unit priority;
        public bool dragging;
        public int selectedCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < 3; i++) if (tanks[i].selected && tanks[i].alive) count++;
                return count;
            }
        }
    }
    Battle battle;
    const float simStep = 1f / 60;
    static float bearing(V d) => -Atan2(d.z, d.x) * Rad2Deg;
    static V headingOf(float yaw) => v(Cos(yaw * Deg2Rad), 0, -Sin(yaw * Deg2Rad));
    static V battleground(V p) => v(Clamp(p.x, -7.05f, 9.5f), 0, Clamp(p.z, -4.62f, 4.42f));

    void battleOrder(KeyCode key)
    {
        if (done || settingsOpen) return;
        if (key == KeyCode.W || key == KeyCode.S)
        {
            for (int i = 0; i < 3; i++) battle.tanks[i].selected = battle.tanks[i].alive;
            march(v(-.7f, 0, key == KeyCode.W ? 2.81f : -2.81f), null);
        }
        else if (key == KeyCode.Space) callBarrage();
    }

    void march(V point, Unit target)
    {
        var b = battle;
        int n = b.selectedCount;
        if (n == 0) return;
        b.priority = target;
        b.order = battleground(point);
        b.marked = b.t;
        state.battle.orders++;
        int slot = 0;
        for (int i = 0; i < 3; i++)
        {
            var u = b.tanks[i];
            if (!u.selected || !u.alive) continue;
            float row = (n - 1) * .5f - slot++;
            u.destination = battleground(b.order + v(-Abs(row) * 1.46f, 0, row * 1.52f));
            u.focus = target;
        }
        Debug.Log(FormattableString.Invariant($"ORDER strategy count={n} x={point.x:F2} z={point.z:F2} target={target?.number} t={b.t:F2}"));
    }

    void battlePointer()
    {
        V pt = cam.ScreenToViewportPoint(Input.mousePosition);
        Vector2 point = new(pt.x * 640, (1 - pt.y) * 360);
        if (Input.GetMouseButtonDown(0)) issuePointer(PointerInput.Down, point);
        if (Input.GetMouseButtonUp(0)) issuePointer(PointerInput.Up, point);
        else if (battle.dragging) issuePointer(PointerInput.Move, point);
        if (Input.GetMouseButtonDown(1)) issuePointer(PointerInput.Right, point);
    }

    void issuePointer(PointerInput action, Vector2 point)
    {
        var b = battle;
        if (done || settingsOpen || b == null) return;
        if (autoplay) Debug.Log(FormattableString.Invariant($"POINTER {game} {now:F3} {action}@{point.x},{point.y} frame={step}"));
        b.pointer = point;
        bool ground = point.x >= 0 && point.x < 640 && point.y >= 76 && point.y < 292;
        if (action == PointerInput.Down)
        {
            if (point.y >= 297 && point.y < 353 && point.x >= 352 && point.x < 624)
            {
                battleOrder(point.x < 442 ? KeyCode.W : point.x < 534 ? KeyCode.S : KeyCode.Space);
                return;
            }
            if (ground) { b.dragging = true; b.drag = b.pointer; }
        }
        if (b.dragging && action == PointerInput.Up)
        {
            b.dragging = false;
            b.marked = -5;
            b.priority = null;
            bool click = (b.drag - b.pointer).sqrMagnitude < 36;
            Unit closest = null;
            float best = 28 * 28;
            for (int i = 0; i < 3; i++)
            {
                var u = b.tanks[i];
                var p = mapPoint(u.pos + up * .35f);
                float sq = (p - b.pointer).sqrMagnitude;
                if (u.alive && sq < best) { best = sq; closest = u; }
                u.selected = !click && u.alive && p.x >= Min(b.drag.x, b.pointer.x) && p.x <= Max(b.drag.x, b.pointer.x)
                    && p.y >= Min(b.drag.y, b.pointer.y) && p.y <= Max(b.drag.y, b.pointer.y);
            }
            if (click && closest != null) closest.selected = true;
            if (autoplay) Debug.Log($"SELECT strategy count={b.selectedCount}");
        }
        if (!ground || action != PointerInput.Right) return;
        var ray = cam.ViewportPointToRay(v(point.x / 640, 1 - point.y / 360));
        V goal = ray.GetPoint(-ray.origin.y / ray.direction.y);
        Unit focus = null;
        float nearest = 25 * 25;
        foreach (var u in b.tanks)
        {
            if (!u.alive || u.side != Side.Invader) continue;
            float sq = (mapPoint(u.pos + up * .35f) - b.pointer).sqrMagnitude;
            if (sq < nearest) { nearest = sq; focus = u; }
        }
        march(focus?.pos ?? goal, focus);
    }

    int pressure(int side)
    {
        float score = 0;
        foreach (var u in battle.tanks)
        {
            if (!u.alive) continue;
            if (u.side == Side.Invader && u.lane == side)
                score += (9 + 2.2f * Max(0, 7 - u.pos.x)) * (.55f + .45f * u.health / u.maximum);
            if (u.side == Side.Player)
                score -= 17 * Clamp01((side * u.pos.z + .15f) / 1.68f) * (.45f + .55f * u.health / u.maximum);
        }
        return Clamp(RoundToInt(score), 0, 100);
    }

    void directAirSupport()
    {
        var b = battle;
        int north = pressure(1), south = pressure(-1);
        bool contact = false, stillThreat = false;
        foreach (var u in b.tanks)
        {
            if (u.side != Side.Invader || !u.alive) continue;
            if (u.pos.x < 5.65f) contact = true;
            if (u.lane == b.cover) stillThreat = true;
        }
        if (b.cover == 0 && (!contact || Max(north, south) <= 8)) return;
        if (b.cover != 0 && stillThreat)
        {
            // Reconsider a moving front only after a sustained change. Do not restart for each hit.
            int urgency = b.cover > 0 ? south - north : north - south;
            if (b.t - b.radio < 2.4f || urgency < 22) return;
        }
        if (b.cover == 0) require(finish(), "patrol ended");
        else
        {
            if (stillThreat) require(npc.Cancel(active), "redirect support");
            else require(finish(), "sector cleared");
            if (pending != null) voice.CancelPending();
        }
        require(npc.SetPriority("cover_north", north) && npc.SetPriority("cover_south", south), "front assessment");
        // Patrolling also remains an option while both lanes have adequate cover.
        decide(npc.Tick + 1);
        b.cover = act == "cover_north" ? 1 : act == "cover_south" ? -1 : 0;
        b.radio = b.t;
        if (b.cover != 0)
        {
            if (state.battle.firstCover == null) state.battle.firstCover = act;
            else state.battle.handoffs++;
        }
        Debug.Log(FormattableString.Invariant($"RADAR strategy north={north} south={south} pilot={act} t={b.t:F3}"));
    }

    Unit acquire(Unit from)
    {
        if (from.howitzer) return battle.hq;
        if (from.focus?.alive == true) return from.focus;
        Unit choice = null;
        float best = float.MaxValue;
        bool red = from.side == Side.Invader;
        foreach (var u in battle.tanks)
        {
            if (!u.alive || (u.side == Side.Invader) == red) continue;
            if (from.side == Side.Pilot && u.lane != battle.cover) continue;
            float value = (u.pos - from.pos).sqrMagnitude;
            if (from.side == Side.Pilot) value += u.pos.x * 3;
            if (value < best) { best = value; choice = u; }
        }
        if (red && (choice == null || (battle.hq.pos - from.pos).sqrMagnitude < best)) choice = battle.hq;
        return choice;
    }

    void vehicleStep(Unit u)
    {
        var b = battle;
        bool air = u.side == Side.Pilot, red = u.side == Side.Invader;
        if (u.focus is { alive: false })
        {
            u.focus = null;
            u.destination = u.pos;
        }
        var target = acquire(u);
        float range = air ? 6.65f : u.howitzer ? 13.3f : red ? 5.4f : 6.35f;
        V dest = u.destination;
        if (air)
        {
            if (target != null) dest = v(Clamp(target.pos.x - 4.7f, -5, 1.3f), 0, b.cover * 2.95f);
        }
        else if (red || u.focus?.alive == true)
        {
            if (target != null && (target.pos - u.pos).sqrMagnitude > range * range)
            {
                dest = red ? v(-5.4f, 0, u.lane * 2.6f) : target.pos;
                if (red && u.pos.x <= -5.3f) dest = b.hq.pos;
            }
            else dest = u.pos;
        }

        V delta = dest - u.pos, old = u.pos;
        float speed = air ? 3.25f : red ? (1.17f + .09f * (u.number % 3)) : 2.84f;
        if (delta.sqrMagnitude > .005f)
        {
            float angle = bearing(delta);
            if (!air) u.yaw = MoveTowardsAngle(u.yaw, angle, 210 * simStep);
            if (air || Abs(DeltaAngle(u.yaw, angle)) < 57)
                u.pos = V.MoveTowards(u.pos, dest, speed * simStep);
        }
        u.velocity = (u.pos - old) / simStep;
        u.moved += (u.pos - old).magnitude;
        if (target == null) return;
        V toward = target.pos - u.pos;
        u.aim = MoveTowardsAngle(u.aim, bearing(toward), (air ? 170 : 240) * simStep);
        if (b.t < u.readyAt || toward.sqrMagnitude > range * range || Abs(DeltaAngle(u.aim, bearing(toward))) > 6) return;
        V heading = headingOf(u.aim);
        float fly = Max(.19f, (toward.magnitude - 1) / (air ? 11.7f : 17.5f));
        V start = u.pos + heading * (air ? .54f : 1.47f) + up * (air ? 1.67f : u.howitzer ? 1.08f : .64f);
        if (air) start += V.Cross(up, heading) * ((u.volley & 1) == 0 ? .63f : -.63f);
        b.shells.Add(new Projectile
        {
            shooter = u,
            target = target,
            kind = air ? Ammo.Rocket : Ammo.Shell,
            start = start,
            end = target.pos + up * (target == b.hq ? 1.25f : .41f) + (air ? V.zero : target.velocity * fly),
            launched = b.t,
            travel = fly
        });
        u.fired = b.t;
        u.volley++;
        u.readyAt = b.t + (air ? (u.volley % 3 == 0 ? 1.16f : .22f) : u.howitzer ? 2.8f : red ? 1.62f : .98f + .096f * u.number);
    }

    void callBarrage()
    {
        var b = battle;
        if (b.barrage > b.t || b.selectedCount == 0) return;
        Unit target = null;
        float nearest = float.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            var u = b.tanks[i];
            if (!u.alive || !u.selected) continue;
            Unit enemy = acquire(u);
            if (enemy == null) continue;
            float d = (enemy.pos - u.pos).sqrMagnitude;
            if (d < nearest) { nearest = d; target = enemy; }
        }
        if (target == null) return;
        b.barrage = b.t + 8;
        state.battle.strikes++;
        V center = target.pos + target.velocity * .6f;
        for (int i = -1; i <= 1; i++)
        {
            V p = center + v(i * 1.02f, 0, i * .63f);
            b.shells.Add(new Projectile { shooter = b.hq, kind = Ammo.Barrage, start = p + v(-3, 10), end = p, launched = b.t, travel = .84f + i * .16f });
        }
        Debug.Log(FormattableString.Invariant($"FIRE strategy barrage x={center.x:F2} z={center.z:F2} t={b.t:F2}"));
    }

    void hit(Unit target, int damage, Unit shooter)
    {
        if (!target.alive) return;
        var tally = state.battle;
        target.health = Max(0, target.health - damage);
        if (target.side == Side.Base)
        {
            tally.hq = target.health;
            Debug.Log(FormattableString.Invariant($"HIT strategy hq={tally.hq} by={shooter.number} t={battle.t:F2}"));
        }
        if (target.alive) return;
        target.deadAt = battle.t;
        if (target.side == Side.Invader)
        {
            tally.enemies--;
            if (shooter.side == Side.Pilot) tally.airKills++;
            if (shooter.side == Side.Player) tally.tankKills++;
        }
        if (target.side == Side.Player) tally.armor--;
        Debug.Log(FormattableString.Invariant($"DESTROYED strategy side={target.side} id={target.number} by={shooter.side} t={battle.t:F2}"));
    }

    void resolveFire()
    {
        var b = battle;
        for (int i = b.shells.Count - 1; i >= 0; i--)
        {
            var p = b.shells[i];
            if (p.kind == Ammo.Rocket) p.end = p.target.pos + up * .42f;
            if (b.t - p.launched < p.travel) continue;
            bool big = p.kind == Ammo.Barrage;
            if (big)
            {
                foreach (var u in b.tanks)
                    if (u.side == Side.Invader && (u.pos - p.end).sqrMagnitude < 2.72f) hit(u, 46, p.shooter);
            }
            else if (p.target.alive && (p.target == b.hq || (p.target.pos - p.end).sqrMagnitude < 1.04f))
            {
                hit(p.target, p.kind == Ammo.Rocket ? 27 : p.shooter.howitzer ? 35 : p.shooter.side == Side.Invader ? 22 : 28, p.shooter);
                big = !p.target.alive || p.shooter.howitzer;
            }
            b.hits.Add(new Blast { point = p.end, at = b.t, big = big });
            b.shells.RemoveAt(i);
        }
    }

    void advanceBattle(float until)
    {
        var b = battle;
        var tally = state.battle;
        int steps = FloorToInt(until * 60);
        while (b.steps < steps)
        {
            b.t = ++b.steps * simStep;
            while (b.hits.Count > 0 && b.t - b.hits[0].at > 1.5f) b.hits.RemoveAt(0);
            if (done) continue;
            if (tally.enemies > 0 && b.steps % 12 == 0) directAirSupport();
            foreach (var u in b.tanks)
                if (u.alive) vehicleStep(u);
            vehicleStep(b.pilot);
            // Hull spacing is separate from turret tracking.
            for (int i = 0; i < b.tanks.Length; i++)
            {
                var a = b.tanks[i];
                if (!a.alive) continue;
                for (int j = 0; j < i; j++)
                {
                    var c = b.tanks[j];
                    if (!c.alive) continue;
                    V offset = a.pos - c.pos;
                    float gap = offset.magnitude;
                    if (gap >= 1.34f) continue;
                    V push = (gap < .001f ? right : offset / gap) * ((1.34f - gap) * .5f);
                    a.pos = battleground(a.pos + push);
                    c.pos = battleground(c.pos - push);
                }
            }
            resolveFire();
            // Even the last enemy's round can still reach the command post.
            if (tally.hq > 0 && (tally.enemies > 0 || b.shells.Count > 0)) continue;
            b.dragging = false;
            tally.outcome = tally.hq > 0 ? "held" : "lost";
            b.shells.Clear();
            if (tally.hq > 0) complete("HQ held");
            else
            {
                require(finish(false), "command post lost");
                done = true;
                Debug.Log("EFFECT strategy HQ lost");
            }
            if (pending != null) voice.CancelPending();
        }
    }
}
