using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    static void winterHiker(Sheet z, float x, float y, float t, float facing, float stride, float lean, float walk, float size, bool player,
        bool hammer, float stroke, float pump, float tap, float reach, bool holding, float lift, float gait = 0)
    {
        const int line = 0x09182a, fabric = 0x162c42, canvas = 0x32475a, coats = 0xbd442b, gold = 0xffb771;
        float bob = Sin(t * 3) * 1.26f - 3 * Abs(stride) * walk;
        float dx = 5 + lean * 21, dy = lean * 13 + bob;
        float xc = dx + 2 - 9 * lift, yc = -110 + dy - 4 * lift;
        int jacket = player ? coats : canvas, shadow = player ? 0x742e2c : 0x1b2c3c;
        z.oval(x, y + 1, 34 * size, 4 * size, 0x162a47, .74f);
        z.pose(x, y, facing * size, size);
        for (int side = -1; side <= 1; side += 2)
        {
            int color = side < 0 ? line : fabric;
            float foot = side * (10 + stride * walk * 22), fy = -Max(0, side * Cos(gait)) * 12 * walk;
            float knee = foot * .48f + 4 + 7 * lean + 8 * walk * (side * stride + 1);
            z.line(-2, -54 + bob, knee, -30 + fy, 15, color, 1, 12);
            z.circle(knee, -31 + fy, 6.3f, color);
            z.line(knee, -31 + fy, foot, fy - 6, 12, color, 1, 9);
            z.line(knee - 3, -27 + fy, foot - 4, fy - 7, 2, canvas);
            z.fill(line, foot - 6, fy - 12, foot + 5, fy - 13, foot + 7, fy - 7, foot + 13, fy - 5, foot + 13, fy, foot - 7, fy);
            z.line(foot - 6, fy - 2, foot + 13, fy - 2, 1.5f, 0x617689);
            z.line(foot - 5, fy - 11, foot + 4, fy - 12, 2, 0x77453a);
        }
        z.fill(line, dx - 20, dy - 99, dx + 12, dy - 94, 16, -48 + bob, -13, -41 + bob, -24, -58 + bob);
        z.fill(jacket, dx - 16, dy - 98, dx + 9, dy - 91, 12, -50 + bob, -13, -47 + bob, -19, -54 + bob);
        z.fill(shadow, dx - 13, dy - 80, 6, -66 + bob, -1, -46 + bob, -17, -51 + bob);
        for (int i = 0; i < 3; i++) z.line(-13 + i, -62 + i * 6 + bob, 11, -64 + i * 6 + bob, 1, line, .5f);
        z.line(-13, -51 + bob, 12, -54 + bob, 4, line);
        z.pose(x + (dx - 22) * facing * size, y + (-76 + dy) * size, facing * size, size, facing * (9 + lean * 19));
        z.pill(-22, -17, 24, 46, 6, line); z.pill(-19, -15, 16, 42, 4, 0x1e3646);
        z.rect(-20, -13, 5, 34, 0x375570); z.pill(-28, -21, 33, 9, 4, line); z.rect(-23, -20, 24, 2, 0x647788);
        z.rect(-21, -7, 23, 4, line); z.rect(-21, 14, 23, 4, line); z.rect(-21, 14, 5, 3, gold);
        z.pose(x, y, facing * size, size);
        z.fill(line, xc - 18, yc - 2, xc - 11, yc - 16, xc + 2, yc - 20, xc + 14, yc - 16, xc + 19, yc, xc + 10, yc + 17, xc - 17, yc + 13);
        z.fill(shadow, xc - 17, yc + 4, xc - 9, yc - 15, xc + 3, yc - 18, xc + 13, yc - 13, xc + 5, yc - 4, xc - 3, yc + 7);
        z.fill(jacket, xc - 16, yc, xc - 7, yc - 15, xc + 3, yc - 17, xc + 9, yc - 15, xc - 5, yc - 10);
        z.fill(0xe2a070, xc + 7, yc - 9, xc + 14, yc - 9, xc + 18, yc + 1, xc + 14, yc + 1, xc + 14, yc + 7, xc + 6, yc + 4);
        z.fill(0x384353, xc + 1, yc - 3, xc + 17, yc + 5, xc + 9, yc + 12, xc, yc + 8);
        z.line(xc + 4, yc - 6, xc + 15, yc - 5, 5, line);
        z.line(xc + 8, yc - 7, xc + 15, yc - 7, 1.4f, 0xb5d5d4);
        z.line(xc - 17, yc + 7, xc + 13, yc + 12, 11, 0x112030);
        z.line(xc - 13, yc + 6, xc + 13, yc + 10, 2, 0x51606d);
        z.line(xc - 12, yc + 8, xc - 26, yc + 14, 8, 0x102231);
        z.pill(xc + 5, yc - 16, 10, 7, 2, line); z.rect(xc + 11, yc - 15, 4, 4, 0xffdda4);
        z.glow(xc + 16, yc - 13, 10, 9, 0xffc589, .77f);
        z.poly(0xffdda6, .11f, xc + 15, yc - 13, xc + 95, yc - 17, xc + 101, yc + 29);
        float h = hammer ? stroke : pump > 0 ? tap : 0;
        float ax = dx - 7, ay = -88 + dy;
        float wx = 19 - 13 * stride * walk, wy = -53 + bob;
        if (hammer) { wx = 32 - 5 * h; wy = -63 - 40 * h; }
        if (pump > 0) { wx = Lerp(wx, 41, pump); wy = Lerp(wy, -91 + 19 * tap, pump); }
        if (holding) { wx = 34 - 9 * lift; wy = -71 - 34 * lift; }
        wx = Lerp(wx, 47, reach); wy = Lerp(wy, -22, reach);
        float kx = (ax + wx) * .5f - 6, ky = (ay + wy) * .5f + 12;
        z.line(ax, ay, kx, ky, 19, line); z.line(ax, ay, kx, ky, 15, shadow);
        z.line(ax + 2, ay, kx + 3, ky, 10, jacket);
        z.circle(kx, ky, 9, line);
        z.line(kx, ky, wx, wy, 16, line, 1, 12); z.line(kx + 1, ky - 2, wx, wy - 2, 12, jacket, 1, 9);
        z.line(ax - 4, ay - 1, ax + 5, ay - 5, 3, player ? 0xffb96a : 0x809ea7);
        z.circle(wx, wy, 6, line);
        if (hammer)
        {
            z.line(wx - 2, wy + 4, wx + 12 - 6 * h, wy - 8 - 10 * h, 4.3f, 0x432435);
            z.line(wx + 6 - 5 * h, wy - 11 - 9 * h, wx + 19 - 5 * h, wy - 5 - 13 * h, 7, line);
            z.line(wx + 15 - 5 * h, wy - 4 - 9 * h, wx + 22 - 5 * h, wy - 2 - 13 * h, 3, 0xb2c4c5);
        }
        if (holding) flask(z, wx + 3, wy + 3, -96 * lift, 1);
        z.pose();
    }
    static void flask(Sheet z, float x, float y, float a, float fill)
    {
        float sine = Sin(a * Deg2Rad), cosine = Cos(a * Deg2Rad);
        void stripe(float k, float len, float w, int hue)
        {
            z.line(x - k * sine, y + k * cosine, x - (k + len) * sine, y + (k + len) * cosine, w, hue);
        }
        stripe(-6, 23, 14, 0x071629); stripe(-10, 6, 7, 0x102033); stripe(-4, 19, 10, 0x4e6271);
        stripe(14, -17 * fill, 10, 0x3ac5df); stripe(-4, 2, 11, 0xd2eff7); stripe(14, 2, 13, 0xb0ecff);
    }
    static void winterPump(Sheet z, float tap, bool working, float e, bool held)
    {
        z.oval(477, 276, 28, 3, 0x244865, .8f);
        z.pill(458, 263, 33, 12, 2, 0x111c2d); z.rect(466, 185, 18, 84, 0x09192c);
        z.rect(469, 193, 9, 68, 0x2e5268); z.rect(470, 196, 3, 60, 0x6793a3);
        z.rect(463, 195, 24, 7, 0x182f49); z.rect(462, 237, 25, 6, 0x0e192e);
        z.line(474, 212, 448, 212, 11, 0x142739); z.line(449, 211, 449, 223, 9, 0x142739);
        z.rect(449, 207, 26, 2, 0x7dafb0); z.rect(444, 219, 10, 3, 0x9fcad1);
        z.line(475, 190, 444, 182 + 19 * tap, 7, 0x0a1d2a);
        z.line(446, 180 + 19 * tap, 432, 178 + 19 * tap, 8, 0x973f2a);
        z.circle(475, 190, 6, 0x294358); z.circle(475, 190, 3, 0x85a1a6);
        z.line(475, 262, 521, 286, 5, 0x182c3b); z.line(521, 286, 551, 296, 5, 0x162b38);
        z.oval(547, 298, 29, 3, 0x1d3d55);
        if (working)
        {
            for (int i = 0; i < 3; i++)
            {
                float k = Repeat(e * 1.6f + i / 3f, 1);
                z.arc(548, 298, 34 * k, 8 * k, 0, 360, 1.35f, 0xbcffff, 1 - k);
            }
            z.line(449, 223, 449, 246, 3, 0x80ffff, .87f);
            z.circle(449, 223 + Repeat(e * 65, 18), 2, 0xf1ffff);
        }
        if (!held) flask(z, 449, 254, 0, lin(2.077f, 3.914f, e));
    }
    void survival()
    {
        flatView(0x0c2038); tundra();
        var z = art(-106); var flakes = art(-80);
        var pulse = art(-30);
        var level = type(53, 322, "갈증  40", 17, 0xf3fffa, TextAnchor.MiddleLeft);
        var job = type(616, 325, "쉼터 짓기", 19, 0xf2f8ff, TextAnchor.MiddleRight);
        updateScene = () =>
        {
            float e = elapsed, t = now;
            bool filter = act == "filter_water";
            if (!filter) e = -4;
            float returning = state.back < 0 ? 0 : sm(.26f, 1.8f, t - state.back);
            float f = filter ? sm(.426f, 2.023f, e) : 0;
            bool work = filter && e > 2.055f && e < 3.941f;
            float retreat = sm(3.927f, 4.384f, e), stroll = Sin(f * PI);
            float raise = .5f + .5f * Cos(t * 11);
            float tap = work ? (.5f + .5f * Cos((e - 2.07f) * 10)) * (1 - sm(3.58f, 3.71f, e)) : 0;
            float hand = sm(1.876f, 2.08f, e) - sm(3.63f, 3.935f, e);
            float reach = sm(3.59f, 3.93f, e) - sm(3.93f, 4.294f, e);
            float sip = sm(4.066f, 4.344f, e) - sm(4.625f, 5.06f, e);
            float px = Lerp(Lerp(246, 399, f) - retreat * 30, 246, returning);
            if (returning > 0) stroll = Sin(returning * PI);
            z.begin();
            winterHiker(z, 55, 275, t, 1, 0, .15f, 0, .712f, false, false, 0, 0, 0, 0, false, 0);
            stove(z, t, state.fire, state.wood);
            float bend = !filter && state.wood < 5 ? .27f * (1 - raise) : work ? .33f + .3f * tap : .15f * stroll;
            winterPump(z, tap, work, e, e >= 3.93f);
            float gait = f * PI * 6 + retreat * PI * 2 + returning * PI * 5;
            winterHiker(z, px, 273, t, e < .29f || returning > .02f ? -1 : 1, Sin(gait), Lerp(bend, 1.4f, reach), stroll + .4f * Sin(retreat * PI), .99f, true, !filter && state.wood < 5, raise, hand, tap, reach, e >= 3.93f, sip, gait);
            z.apply();
            flakes.begin();
            for (int j = 0; j < 74; j++)
            {
                float xx = Repeat(j * 63.5f - t * (26 + j % 9) + 4 * Cos(j + t * 1.4f), 662) - 10;
                float yy = Repeat(j * 131.871f + t * (22 + j % 8 * 2.5f), 350) - 10;
                flakes.line(xx, yy, xx - 2 - j % 4, yy + 2 + j % 4, .52f + .2f * (j % 3), 0xe3ffff, .39f + .11f * (j % 5));
            }
            for (int j = 0; j < 24; j++)
            {
                float x = RepeatingCreek(j, t);
                float y = 280 + Repeat(13.19f * j, 59);
                if (x > 502 && x < 607) flakes.line(x, y, x + 11 + j % 9, y, 1.1f, 0xb2edff, .42f);
            }
            flakes.grad(0, 267, 640, 93, 0x081221, 0x050b16, 0, .94f);
            flakes.apply();
            int need = npc.NeedLevel;
            pulse.begin();
            for (int i = 0; i < 2; i++)
            {
                int c = i == 0 ? 0xc4f7ff : 0x061125;
                pulse.fill(c, 33, 310 + i * 5, 42 - i * 3, 328, 24 + i * 3, 328); pulse.circle(33, 328, 9 - 3 * i, c);
            }
            pulse.line(54, 339, 153, 339, 3, 0x3c586c); pulse.line(54, 339, 54 + need * .99f, 339, 3, need > 40 ? 0xffad64 : 0xbdeffc);
            pulse.line(533, 341, 616, 341, 1, 0xd2f6ff);
            if (filter) pulse.line(533, 341, 533 + lin(2.077f, 3.914f, e) * 83, 341, 3, 0x5fecf5);
            pulse.apply();
            write(level, "갈증  " + need);
            write(job, state.wood >= 5 ? "야영 준비 끝" : state.back >= 0 && filter ? "쉼터로 복귀" : !filter ? "쉼터 짓기" : e < 1.27f ? "갈증 상승" : done ? "정수 완료" : "물 정수");
            listener = v(59, 177); speaker = v(px, 138);
        };
    }
    static float RepeatingCreek(int i, float t) => Repeat(i * 61.368f - t * 8, 120) + 500;
}
