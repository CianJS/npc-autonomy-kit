using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    static void pocketDrummer(Sheet z, float x, float y, float t, bool join, float pulse, int combo)
    {
        const int ink = 0x120e35;
        z.pose(x, y);
        z.fill(ink, -47, 32, 39, 28, 68, 130, -75, 126); z.fill(0x4c2ec4, -43, 41, 37, 35, 62, 126, -64, 121);
        z.fill(0xdf2797, -18, 37, 25, 34, 23, 103, -32, 106); z.line(-40, 58, 36, 94, 12, ink);
        z.line(-39, 58, 36, 94, 7, 0xffb039);
        float bounce = 3 * Sin(t * 13) + pulse * 6;
        z.pose(x, y + bounce, 1, 1, Sin(t * 6.54f) * 6);
        for (int side = -1; side <= 1; side += 2)
        {
            z.fill(ink, side * 59, -12, side * 51, -78, side * 4, -42);
            z.fill(side < 0 ? 0x38eff5 : 0xfb3993, side * 54, -13, side * 47, -65, side * 14, -39);
            z.fill(ink, side * 47, -20, side * 43, -53, side * 26, -39);
        }
        z.oval(0, -1, 62, 53, ink); z.oval(0, -2, 56, 46, 0x392668);
        z.arc(0, -3, 55, 45, -150, 115, 4, 0x675bd0);
        z.pill(-51, -29, 102, 62, 24, 0x9264f2); z.pill(-51, -31, 102, 61, 24, ink);
        z.pill(-45, -27, 89, 17, 8, 0x252453);
        for (int side = -1; side <= 1; side += 2)
        {
            float ex = 21 * side;
            int color = side < 0 ? fogCyan : laserPink;
            if (pulse > .3f || !join && Repeat(t, 2.05f) < .14f)
            {
                z.line(ex - 8, -3, ex, -12, 5, color); z.line(ex, -12, ex + 8, -3, 5, color);
            }
            else
            {
                z.pill(ex - 5, -17, 10, 22, 5, color); z.pill(ex - 3, -14, 4, 7, 2, 0xffffff);
            }
            for (int i = 0; i < 3; i++) z.line(ex + side * (13 - i * 5), 10, ex + side * (11 - i * 5), 14, 2.5f, 0xff709e);
            z.pill(side * 57 - 13, -24, 26, 54, 11, ink);
            z.pill(side * 57 - 9, -19, 18, 43, 9, color); z.pill(side * 57 - 6, -14, 12, 33, 6, 0x3b2b86);
            z.line(side * 60, -8, side * 60, 12, 3, lemon);
        }
        z.arc(-5, 7, 5, 5, 0, 180, 2.5f, 0xffffff); z.arc(5, 7, 5, 5, 0, 180, 2.5f, 0xffffff);
        z.fill(lemon, -5, 3, 5, 3, 0, 7); z.fill(ink, -46, 30, -3, 46, -26, 73, 9, 57, 40, 64, 47, 29);
        z.fill(lemon, -42, 36, -6, 45, -21, 64, 11, 51, 37, 60, 42, 36);
        z.pose(x, y);
        for (int side = -1; side <= 1; side += 2)
        {
            int edge = side == -1 ? fogCyan : laserPink;
            bool strike = join && combo > 0 && side == (combo % 2 == 1 ? -1 : 1);
            float s = strike ? pulse : 0;
            float wx = side * (61 + 12 * s), wy = 56 + Sin(t * 13 + side) * 4 + s * 16;
            float dx = side * (95 + 13 * s), dy = -3 + 84 * s + Cos(t * 7) * 9;
            z.line(34 * side, 46, wx, wy, 25, ink); z.line(34 * side, 46, wx, wy, 15, edge);
            z.line(wx, wy, dx, dy, 9, ink); z.line(wx, wy, dx, dy, 5, 0xffbb72);
            z.circle(dx, dy, 5.5f, 0xffe899); z.circle(wx, wy, 15, ink); z.circle(wx, wy, 11, 0xfbfaff);
            z.line(wx - 6, wy + 4, wx + 4, wy + 7, 3, 0xa1c7ea);
            float cx = side * 114, h = 81 + 5 * s;
            z.line(cx, 87, cx, 141, 9, ink); z.line(cx, 87, cx, 141, 4, 0x8c84ff);
            z.oval(cx, h, 46, 11, ink); z.oval(cx, h - 1, 41, 6, lemon); z.oval(cx, h - 4, 18, 4, 0xf5a625); z.circle(cx, h - 8, 4, ink);
            z.pill(65 * side - 32, 95, 64, 37, 9, ink); z.pill(65 * side - 27, 98, 54, 31, 5, edge);
            z.oval(65 * side, 96, 31, 9, ink); z.oval(65 * side, 96, 27, 5, 0xffffff);
            for (int k = -1; k <= 1; k++) z.line(65 * side + 17 * k, 104, 65 * side + 17 * k, 124, 4, ink);
            if (strike && s > .02f)
            {
                pop(z, dx, h - 6, 40 * Sqrt(s), lemon, t * .9f); pop(z, dx, h - 6, 24 * Sqrt(s), 0xfffdf4, t * .9f);
                for (int i = 0; i < 6; i++)
                {
                    float r = i * PI / 5 + .13f, l = 39 + (1 - s) * 27;
                    z.line(dx + l * Cos(r), h - 7 - l * Sin(r), dx + (l + s * 14) * Cos(r), h - 7 - (l + s * 14) * Sin(r), 4, lemon);
                }
            }
        }
        z.circle(0, 134, 63, ink); z.circle(0, 134, 58, 0x453795); z.circle(0, 134, 52, laserPink);
        z.circle(0, 134, 48, ink); z.arc(0, 134, 42, 42, -170, 130, 2, 0x7058c5);
        z.fill(lemon, 2, 99, -21, 136, -5, 132, -15, 161, 19, 123, 2, 126, 18, 99);
        z.pose();
    }
    void rhythm()
    {
        flatView(midnight); var title = synthBackdrop();
        var player = art(-81); var rhythmBar = art(-30);
        var comboLabel = type(562, 302, "00", 37, lemon);
        comboLabel.fontStyle = FontStyle.BoldAndItalic;
        type(562, 333, "COMBO", 14, 0xffffff);
        var feedback = type(121, 272, "", 18, lemon);
        feedback.fontStyle = FontStyle.BoldAndItalic;
        updateScene = () =>
        {
            float e = elapsed, t = now; bool join = act == "join_beat";
            show(title.transform, !withVoice || join);
            int combo = state.combo;
            float hit = 1 - lin(0, .26f, t - state.lastTap);
            float drum = join ? 1 - lin(0, .24f, Repeat(e, beat)) : 0;
            var z = player; z.begin();
            for (int i = 0; i < 16; i++)
            {
                float u = 47 + i * 36; int color = i % 2 == 1 ? fogCyan : laserPink;
                float amp = 30 + 28 * (1 + Sin(t * 7 + i * .7f)) * (join ? 1 : .31f);
                z.rect(u, 245 - amp, 15, amp, color, .6f);
            }
            sixString(z, 123, 207 + 2 * Cos(t * 6.54f), t, hit);
            pocketDrummer(z, 393, 166, t, join, drum, state.judged);
            z.apply();
            z = rhythmBar; z.begin();
            z.fill(midnight, 0, 263, 640, 278, 640, 360, 0, 360);
            z.fill(0x281755, 0, 272, 640, 288, 640, 354, 0, 354);
            z.rect(0, 294, 495, 42, 0x100b2d); z.rect(0, 293, 508, 2, 0xa44ed7); z.rect(0, 336, 495, 2, 0x7544be);
            for (int i = 0; i < 25; i++) z.rect(i * 20, 314, 10, 2, 0x8041a2);
            z.fill(0xfa4493, 508, 269, 640, 269, 640, 353, 472, 353); z.fill(0x191131, 513, 273, 640, 273, 640, 349, 480, 349);
            z.line(524, 278, 498, 338, 3, fogCyan);
            float target = 124;
            for (int i = 1; i <= 8; i++)
            {
                if (join && i <= state.judged) continue;
                float dist = beat * i - (join ? e : Max(0, t - state.lead) % beat);
                if (!join && state.lead < 0) dist = beat * i;
                if (dist < -.15f) continue;
                float u = target + dist * 177;
                if (u > 463) continue;
                int c = i % 2 == 1 ? fogCyan : laserPink;
                z.pill(u - 13, 302, 27, 26, 6, c); z.line(u - 6, 316, u, 309, 4, midnight); z.line(u - 1, 309, u + 6, 316, 4, midnight);
                z.rect(u - 2, 311, 4, 10, midnight);
            }
            z.arc(target, 315, 25 + hit * 6, 25 + hit * 6, 0, 360, 5, 0xffffff);
            z.arc(target, 315, 30 + hit * 11, 30 + hit * 11, 0, 360, 2, lemon);
            if (hit > 0) pop(z, target, 315, 22, lemon, t);
            z.apply();
            write(comboLabel, combo.ToString("00")); scale(comboLabel.transform, 1 + .22f * hit);
            write(feedback, done ? (state.combo == 8 ? "FULL COMBO" : "FINISH") : !join ? "COUNT IN" : t - state.feedback < .32f ? state.grade : "");
            at(feedback, hit > 0 && !done ? 54 : 124, 276 - hit * 2);
            speaker = v(393, 95); listener = v(127, 107);
        };
    }
}
