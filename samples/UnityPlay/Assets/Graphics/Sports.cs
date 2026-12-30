using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    V shotCenter, hoopCenter;
    bool ballInFlight;
    void sports()
    {
        const int home = 0x0850c1, away = 0xd7212e;
        focus(v(0, 1.21f, -.53f), 11.47f, 23, 7, 0x071432);
        lighting(52, 27, 0x493f56, 0x373750, 0x938674);
        lamp(v(.7f, 2.74f, -2.12f), 6.2f, 0xfff2db, .185f);
        lamp(v(-1, 3.2f, 2.18f), 6, 0xb4d1ff, .191f);
        court();
        var wing = athlete(7, home, 0xffca38, 0x9a5238, 0x211928);
        var guard = athlete(2, away, 0xffe2ae, 0x754237, 0x211522);
        var mate = athlete(9, home, 0xffca38, 0xd78c5b, 0x592f29);
        T ball = group(scene);
        orb(ball, V.zero, .48f, 0xf76718, 24);
        hoop(ball, V.zero, .239f, .012f, 0x2c1621);
        rot(hoop(ball, V.zero, .239f, .011f, 0x2c1621), 90);
        rot(hoop(ball, V.zero, .239f, .011f, 0x2c1621), 0, 0, 90);
        for (int i = -1; i <= 1; i += 2) hoop(ball, v(0, .16f * i, 0), .18f, .01f, 0x2c1621);
        T shade = shadow(scene, up * .074f, .694f, .579f, .68f);
        T marker = hoop(scene, V.zero, .658f, .036f, lit(0x5bffff), 54);
        var z = art(-30);
        z.grad(0, 289, 640, 71, 0x080e16, 0x030919, 0, .39f);
        z.rect(16, 306, 351, 42, 0x0a1225); z.rect(16, 306, 95, 42, home); z.rect(111, 306, 95, 42, away);
        z.rect(16, 303, 95, 3, 0x50ffff); z.rect(111, 303, 95, 3, 0xff6546);
        for (int i = 0; i < 2; i++) type(43 + i * 96, 326, i == 0 ? "BLU" : "RED", 15, 0xffffff);
        var blue = type(85, 325, "12", 24, 0xffffff); type(182, 325, "10", 24, 0xffffff);
        type(239, 326, "4Q", 16, 0x98b6d6);
        z.rect(265, 312, 1, 29, 0x626577);
        var clockText = type(316, 325, "00:19", 22, 0xffdf8e);
        z.fill(0x10192c, 460, 310, 626, 310, 626, 347, 445, 347);
        z.fill(0x4cefff, 460, 310, 466, 310, 451, 347, 445, 347);
        var action = type(539, 328, "드리블", 17, 0xe0f9ff);
        z.apply();
        V from = v(-1.56f, 2.112f, -1.15f), to = v(2.03f, 1.681f, -1.088f);
        V arc(float f) => V.Lerp(from, to, f) + up * (8.41f * f * (1 - f));
        var fx = art(-24);
        updateScene = () =>
        {
            float e = elapsed, t = now; bool pass = act == "pass";
            float run = drive;
            float prep = sm(.05f, 1.19f, e), release = sm(1.218f, 1.779f, e);
            float move = lin(1.78f, flight, e);
            float ready = sm(2.28f, 3.135f, e);
            float progress = pass ? sm(3.29f, 4.415f, e) : 0;
            float bounce = Repeat(t / .5333333f, 1), bh = 4 * bounce * (1 - bounce);
            float height = .237f + 1.108f * bh;
            V pos = v(wingX - .217f * prep, .094f, -.866f - .06f * prep);
            float jump = Sin(lin(1.343f, 2.246f, e) * PI);
            V dribble = v(pos.x + .649f, height + pos.y, pos.z - .397f);
            V windup = V.Lerp(v(pos.x + .657f, 1.241f, pos.z - .414f), v(-2.086f, 1.358f, -1.55f), prep);
            V hold = V.Lerp(windup, from, release);
            V grasp = V.Lerp(v(pos.x + .649f, .772f, pos.z - .397f), hold, sm(0, .448f, e));
            V ahead = V.Lerp(v(pos.x + .649f, .331f, pos.z - .397f), hold, sm(0, .448f, e));
            wing.pose(t, pos, -44 + 14 * prep - 19 * release, Sin(run * PI), .173f + .076f * (1 - bh) * (1 - prep) + .135f * (prep - release), jump * .24f, 12 - 6 * release, .105f, -18);
            if (!pass) wing.grab(1, v(dribble.x, Max(1f, dribble.y + .227f), dribble.z));
            if (pass && e < 1.78f)
            {
                wing.grab(1, grasp + v(-.143f, .089f, -.166f));
                wing.grab(0, grasp + v(-.167f, .071f, .142f));
            }
            else if (pass && e < 2.618f)
            {
                float u = sm(2.054f, 2.618f, e);
                wing.grab(1, V.Lerp(from + v(.073f, .082f, -.198f), pos + v(.45f, 1.177f, -.34f), u));
                wing.grab(0, V.Lerp(from + v(.068f, .028f, .133f), pos + v(.165f, 1.129f, .235f), u));
            }
            float block = Sin(lin(1.921f, 2.906f, e) * PI);
            float turn = sm(2.021f, 3.526f, e);
            var defense = v(defenderX + .69f * sm(2.718f, 4.511f, e), .094f, -.31f + .15f * turn);
            guard.pose(t, defense, 27 - 78 * turn, Sin(run * PI) + .6f * Sin(turn * PI), .23f, .428f * block, 12, .2f, 20 - 34 * turn);
            for (int i = -1; i <= 1; i += 2)
            {
                V side = v(i * (.87f - .34f * block), 1.871f + .993f * block + .048f * i * Sin(6 * t), -.45f);
                guard.grab((i + 1) / 2, defense + side);
            }
            float shooting = state.shot >= 0 ? t - state.shot : -1;
            float rise = sm(-.08f, .16f, shooting);
            float jog = Sin(state.cut * PI);
            var next = v(1.397f + 1.549f * state.cut - .195f * sm(1.189f, flight, e) + .575f * progress, .094f, -.773f - .319f * progress + .95f * (1 - state.cut));
            mate.pose(t, next, 41 - 73 * progress, jog + Sin(progress * PI), .121f + .104f * Sin(progress * PI), .21f * Sin(lin(0, .48f, shooting) * PI), 7, .127f, 22 - 43 * progress);
            float ask = Sin(PI * sm(.048f, 2.212f, t)) + .41f * Sin(PI * sm(.291f, 1.955f, e));
            V end = V.Lerp(to, next + v(.537f, 1.059f, -.629f), progress);
            var launch = next + v(.423f, 2.16f, -.272f);
            end = V.Lerp(end, launch, rise);
            if (shooting >= 0) end = V.Lerp(end, next + v(.725f, 1.189f, -.37f), sm(.38f, .86f, shooting));
            for (int i = 0; i < 2; i++)
            {
                var free = i == 0 ? next + v(-.69f, 1.76f + ask * .963f, -.337f) : next + v(.174f, 1.49f, -.712f);
                mate.grab(i, V.Lerp(free, end + v(.098f, .079f, i == 0 ? .187f : -.195f), ready));
            }
            ball.position = !pass ? dribble : e < 1.78f ? ahead : move < 1 ? arc(move) : end;
            if (shooting > .16f)
            {
                bool miss = state.shotError > .16f;
                float u = lin(.16f, basketTime, shooting);
                var goal = hoopCenter + (miss ? v(-.67f, -.06f, -.19f) : V.zero);
                ball.position = V.Lerp(launch, goal, u) + up * (5.08f * u * (1 - u));
                if (shooting > basketTime)
                {
                    float fall = shooting - basketTime;
                    float y = Max(.27f, goal.y - 4.33f * fall - 4.9f * fall * fall);
                    if (fall > .45f) y = .27f + .88f * Abs(Sin((fall - .45f) * 6.2f)) * Exp(-(fall - .45f));
                    ball.position = v(goal.x + (miss ? -1.54f : .24f) * Min(fall, 1.6f), y, goal.z - .43f * Min(fall, 1.6f));
                }
            }
            ballInFlight = pass && move > 0 && move < 1;
            var spot = screen(ball.position);
            shotCenter = v(320 + spot.x, 180 - spot.y);
            rot(ball, t * 372 * (1 - prep) + move * 408, 27, 42 + move * 140);
            shade.position = v(ball.position.x, .09f, ball.position.z);
            float k = 1 - lin(.41f, 4, ball.position.y) * .572f;
            shade.localScale = v(.795f * k, .597f * k, 1);
            marker.position = (state.owner == 9 || state.shot >= 0 ? next : pos) + up * .017f;
            write(blue, state.points.ToString());
            write(clockText, "00:" + Max(0, 19 - FloorToInt(t)).ToString("00"));
            write(action, state.shotFinished ? (state.points == 14 ? "득점" : "슛 실패") : state.shot >= 0 ? "슛" : !pass ? (state.blocked ? "돌파 차단" : "드리블") : e < 1.28f ? "돌파 차단" : done ? "패스 성공" : "동료에게 패스");
            V a = screen(wing.head.position), b = screen(mate.head.position);
            speaker = v(a.x + 278, 180 - a.y - 26); listener = v(b.x + 320, 180 - b.y - 23);
            fx.begin();
            if (move > 0 && move < 1) for (int j = 1; j < 12; j++)
            {
                float u = move - j * .014f; if (u < 0) break;
                V s = screen(arc(u));
                fx.circle(320 + s.x, 180 - s.y, (13 - j) * .6f, 0xffd841, 1 - j / 12f);
            }
            if (pass && e < .86f)
            {
                V s = screen(guard.head.position);
                float x = 320 + s.x, y = 180 - s.y - 30;
                fx.circle(x, y, 13, 0x14162d);
                fx.pill(x - 2, y - 9, 4, 11, 2, 0xff7755); fx.circle(x, y + 6, 2, 0xff7755);
            }
            if (done && e < 3.61f)
            {
                V s = screen(end); float q = lin(3.145f, 3.61f, e);
                fx.arc(s.x + 320, 180 - s.y, 14 + 28 * q, 14 + 28 * q, 0, 360, 3, 0xafffff, 1 - q);
            }
            fx.apply();
        };
    }
}
