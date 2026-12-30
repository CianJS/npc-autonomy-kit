using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;

public partial class Demo
{
    const int cold = 0x61e6ff, scarlet = 0xff5751, mint = 0x56f5bc, signalGold = 0xffcf60;
    static V trajectory(Projectile shot, float progress)
    {
        float arc = shot.shooter.howitzer ? 2.6f : shot.kind == Ammo.Rocket ? .50f : shot.kind == Ammo.Shell ? .215f : 0;
        return V.Lerp(shot.start, shot.end, progress) + up * (arc * 4 * progress * (1 - progress));
    }
    void tracer(Sheet f, Projectile shot)
    {
        float fraction = Clamp01((battle.t - shot.launched) / shot.travel);
        V pos = mapPoint(trajectory(shot, fraction));
        bool rocket = shot.kind == Ammo.Rocket, big = shot.kind == Ammo.Barrage;
        int fire = rocket ? 0x71ffff : shot.shooter.side == Side.Invader ? 0xff7a36 : 0xffdd6b;
        if (rocket || big || shot.shooter.howitzer)
        {
            V prior = pos;
            for (int k = 1; k <= 9; k++)
            {
                float at = fraction - k * .077f;
                if (at < 0) break;
                V q = mapPoint(trajectory(shot, at));
                q += v(1.4f * Sin(k * 5 + battle.t * 4), .86f * Cos(k * 3));
                f.line(prior.x, prior.y, q.x, q.y, 2 + k * .52f, 0xf2f0db, .72f - k * .074f);
                prior = q;
            }
            if (big)
            {
                V mark = mapPoint(shot.end);
                float r = 31 - 14 * fraction;
                f.arc(mark.x, mark.y, r, .64f * r, 0, 360, 1.6f, 0xff9922, .95f);
                f.circle(mark.x, mark.y, 2.7f, 0xffba40);
            }
        }
        var tail = mapPoint(trajectory(shot, Clamp01(fraction - .122f)));
        f.glow(pos.x, pos.y, 12, 12, fire, .63f);
        f.line(tail.x, tail.y, pos.x, pos.y, 2, fire, .91f, 6);
        f.line(tail.x, tail.y, pos.x, pos.y, .78f, 0xfff8cd, 1, 2.88f);
        f.circle(pos.x, pos.y, big ? 3.45f : 2, 0xffffff);
    }

    void detonation(Sheet f, Blast hit)
    {
        V p = mapPoint(hit.point);
        float t = battle.t - hit.at, size = hit.big ? 1 : .57f;
        float r = Clamp01(t / (hit.big ? 1.36f : .68f));
        if (r >= 1) return;
        float x = p.x, y = p.y;
        float burn = Clamp01(1 - 2.15f * r);
        float flare = Mathf.Sqrt(r) * size;
        if (burn > 0)
        {
            f.arc(x, y, 82 * flare, 53 * flare, 0, 360, 1 + 3 * burn, 0xffed9b, burn * .85f);
            f.glow(x, y, 69 * size, 55 * size, 0xff7228, burn);
        }
        for (int k = 0; k < 10; k++)
        {
            float a = k * 2.4f + hit.at * 2, dist = flare * (20 + 5 * (k % 4));
            float u = x + Cos(a) * dist, vv = y + Sin(a) * dist * .72f - r * 38 * size;
            float radius = (11 + 7 * (k % 3)) * size * (.76f + r);
            f.circle(u, vv, radius, k % 2 == 0 ? 0x333845 : 0x50515b, (1 - r) * .62f);
            if (burn > 0)
            {
                f.circle(u, vv, radius * .91f, 0x952b14, burn);
                f.circle(u - 1, vv - 2, radius * .782f, k % 2 == 0 ? 0xff8523 : 0xffbc33, burn);
                float len = flare * (82 + k % 5 * 16);
                float dx = Cos(a) * len, dy = Sin(a) * len * .78f + r * r * 100 * size;
                f.line(x + dx * .75f, y + dy * .75f, x + dx, y + dy, 1, 0xffd052, burn, 2.8f);
            }
        }
        if (burn > 0)
        {
            f.glow(x, y - 6 * size, 37 * size, 41 * size, 0xffbb2e, burn);
            f.circle(x, y - 6 * size, 19 * size * burn, 0xfffde6);
        }
    }

    void exhaust(Sheet f, Unit u)
    {
        float age = battle.t - u.deadAt;
        V p = mapPoint(u.pos + up * .38f);
        float smoke = Clamp01(1.1f - age / 7);
        for (int k = 0; k < 6 && smoke > 0; k++)
        {
            float t = Repeat(age * .86f + k / 6f, 1);
            if (t > age) continue;
            float x = p.x + t * (7 + 5 * Sin(u.number * 3 + k)), y = p.y - t * 44f;
            f.circle(x, y, 3 + t * 10, 0x222630, (1 - t) * smoke * .69f);
        }
        float flicker = 1 + .22f * Sin(22 * age + u.number * 5f);
        f.glow(p.x, p.y, 17 * flicker, 15 * flicker, 0xff8021, smoke);
        for (int i = -1; i <= 1; i++)
        {
            float dx = i * 5, dy = (i == 0 ? 12 : 7) * flicker * smoke;
            f.line(p.x + dx, p.y, p.x + dx * 1.3f + Sin(age * 15 + i), p.y - dy, 6, 0xff6725, smoke, 1);
            f.line(p.x + dx, p.y, p.x + dx - 1, p.y - dy * .64f, 4, 0xffde55, smoke, .9f);
        }
    }

    void reticle(Sheet f, V p, int color, float size)
    {
        for (int i = -1; i <= 1; i += 2)
            for (int j = -1; j <= 1; j += 2)
            {
                V edge = p + v(i * size, j * size * .72f);
                f.line(edge.x, edge.y, edge.x - 7 * i, edge.y, 2, color);
                f.line(edge.x, edge.y, edge.x, edge.y - j * 6, 2, color);
            }
    }

    void paintCombat(Sheet f)
    {
        var b = battle;
        f.begin();
        foreach (var u in b.tanks)
        {
            if (!u.alive) { exhaust(f, u); continue; }
            V foot = mapPoint(u.pos);
            bool hostile = u.side == Side.Invader;
            if (u.selected && !done)
            {
                f.arc(foot.x, foot.y, 27, 18, 0, 360, 3.2f, 0x043a33);
                f.arc(foot.x, foot.y, 27, 18, 0, 360, 1.7f, mint);
            }
            if (u.velocity.sqrMagnitude > .85f)
            {
                for (int i = 0; i < 4; i++)
                {
                    float k = Repeat(u.moved * .91f + i * .25f, 1);
                    V dust = mapPoint(u.pos - headingOf(u.yaw) * (.84f + k * .86f) + v(0, k * .23f, (i % 2 == 0 ? 1 : -1) * .34f));
                    f.glow(dust.x, dust.y, 9 + k * 9, 7 + k * 10, 0xd6e1eb, .36f * (1 - k));
                }
            }
            V center = mapPoint(u.pos + up * .55f);
            if (u == b.priority && !done) reticle(f, center, scarlet, 29);
            if (b.t - u.fired < .118f)
            {
                V fire = mapPoint(u.pos + headingOf(u.aim) * 1.52f + up * (u.howitzer ? 1.08f : .67f));
                f.glow(fire.x, fire.y, 26, 27, 0xffb725, .92f);
                f.spark(fire.x, fire.y, 12, 0xffde5a);
                f.circle(fire.x, fire.y, 5, 0xffffdf);
            }
            float x = center.x - 17, y = center.y - 20;
            f.rect(x, y, 34, 6, 0x111e2a, .96f);
            f.rect(x + 1, y + 1, 32f * u.health / u.maximum, 3.6f, hostile ? scarlet : cold);
            for (int i = 1; i <= 3; i++) f.rect(x + 8 * i, y + 1, 1, 4, 0x1e2c3c, .7f);
        }
        if (!done && b.t - b.marked < 1.37f)
        {
            float k = (b.t - b.marked) / 1.37f;
            V spot = mapPoint(b.order);
            int color = b.priority != null ? scarlet : mint;
            f.arc(spot.x, spot.y, 16 + 23 * k, 11 + 16 * k, 0, 360, 2.5f, color, 1 - k);
            reticle(f, spot, color, Max(8, 21 - k * 18));
            foreach (var u in b.tanks)
            {
                if (!u.alive || !u.selected) continue;
                V start = mapPoint(u.pos);
                float length = (start - spot).magnitude;
                for (float i = 26 + Repeat(b.t * 26, 12); i < length - 12; i += 12)
                {
                    V q = V.Lerp(start, spot, i / length);
                    f.circle(q.x, q.y, 2.2f, color, (1 - k) * .9f);
                }
            }
        }
        if (b.dragging)
        {
            V a = b.drag, c = b.pointer;
            f.rect(Min(a.x, c.x), Min(a.y, c.y), Abs(a.x - c.x), Abs(a.y - c.y), mint, .18f);
            f.line(a.x, a.y, c.x, a.y, 1.3f, mint); f.line(c.x, a.y, c.x, c.y, 1.3f, mint);
            f.line(c.x, c.y, a.x, c.y, 1.3f, mint); f.line(a.x, c.y, a.x, a.y, 1.3f, mint);
        }
        foreach (var p in b.shells) tracer(f, p);
        foreach (var hit in b.hits) detonation(f, hit);
        f.apply();
    }
}
