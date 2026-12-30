using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    const int midnight = 0x170f3f, fogCyan = 0x58fbf7, laserPink = 0xff368e;
    static void pop(Sheet z, float x, float y, float rad, int color, float t = 0)
    {
        for (int i = 0; i < 10; i++)
        {
            float k = PI * .2f * i + t;
            z.fill(color, x + Cos(k - .62f) * rad * .34f, y + Sin(k - .62f) * rad * .34f, x + Cos(k) * rad * (i % 2 == 0 ? 1 : .74f), y + Sin(k) * rad * (i % 2 == 0 ? 1 : .74f), x + Cos(k + .62f) * rad * .34f, y + Sin(k + .62f) * rad * .34f);
        }
        z.circle(x, y, rad * .34f, color);
    }
    TextMesh synthBackdrop()
    {
        var z = art(-160);
        z.grad(0, 0, 640, 300, 0x160943, 0x8121ba);
        for (int i = -6; i < 8; i++)
        {
            z.poly(i % 2 == 0 ? 0xc237ed : 0x504ed1, .28f, 341, 205, i * 81 + 114, -10, i * 81 + 145, -10);
        }
        for (int i = 0; i < 4; i++)
        {
            int edge = i % 2 == 0 ? 0x733fc4 : 0xcb25b3;
            z.arc(393, 175, 125 + 31 * i, 125 + 31 * i, 15, 351, 7 - i * .8f, edge, 1, 92);
            z.arc(393, 175, 117 + 31 * i, 117 + 31 * i, 0, 358, 2, edge, .8f, 92);
        }
        z.glow(404, 157, 206, 160, 0x3bb8ff, .6f);
        z.arc(396, 177, 112, 112, 0, 360, 7, 0x4dfff7, 1, 72);
        z.arc(396, 177, 122, 122, 0, 360, 2, 0x64e5ef, 1, 72);
        z.arc(397, 177, 172, 172, -70, 112, 5, 0xfc4cce, 1, 57);
        for (int i = 0; i < 77; i++)
        {
            float a = i * PI2 / 77;
            float n = i % 4 == 0 ? 147 : 137;
            z.line(393 + Cos(a) * 126, 175 + Sin(a) * 126, 393 + Cos(a) * n, 175 + Sin(a) * n, i % 4 == 0 ? 6 : 2, 0xa698ff, .65f);
        }
        for (int i = 0; i < 165; i++)
        {
            int u = i % 15, j = i / 15;
            z.circle(28 + u * 11 - j * 3, 141 - j * 10, 2 + j * .05f, 0xff48b2, .6f);
            z.circle(506 + u * 10 + j * 4, 175 - j * 10, 2, 0xfa45c1, .4f);
        }
        for (int a = -1; a <= 1; a += 2)
        {
            float x = a < 0 ? 0 : 640;
            z.line(x, 240, x - a * 92, 9, 17, 0x24185b);
            z.line(x, 240, x - a * 92, 9, 4, a < 0 ? laserPink : fogCyan);
            z.line(x, 217, x - a * 154, 12, 3, 0xbb6cdc);
            z.rect(a < 0 ? -32 : 551, 165, 118, 129, midnight);
            z.pill(a < 0 ? -27 : 556, 170, 108, 139, 7, 0x372471);
            z.pill(a < 0 ? -23 : 560, 174, 100, 138, 7, 0x160d36);
            for (int k = 0; k < 2; k++)
            {
                float u = a < 0 ? 26 : 610, y = 200 + k * 57, r = k == 0 ? 18 : 35;
                z.circle(u, y, r + 3, 0x641cad); z.circle(u, y, r, 0x191037);
                z.arc(u, y, r * .8f, r * .8f, 0, 360, 3, 0x493092); z.circle(u, y, r * .4f, 0x482772);
            }
        }
        for (int i = 0; i < 26; i++)
        {
            float x = (i * 91 + 32) % 630, y = (i * 43 + 7) % 175;
            if (i % 3 > 0) z.spark(x, y, 3 + i % 5, 0xffb3e1, .92f); else z.jewel(x, y, 3, lemon);
        }
        z.fill(midnight, 0, 5, 162, 5, 151, 34, -8, 34);
        z.fill(laserPink, 5, 5, 18, 5, 10, 34, -3, 34);
        z.fill(fogCyan, 22, 5, 28, 5, 20, 34, 14, 34);
        z.apply();
        var title = type(90, 18, "NIGHT  /  125", 16, 0xffffff);
        title.fontStyle = FontStyle.BoldAndItalic;
        return title;
    }
    static void sixString(Sheet z, float x, float y, float t, float hit)
    {
        const int outline = 0x160f39;
        z.pose(x, y, 1, 1, 4 * Sin(t * 6.54f));
        z.fill(outline, -43, -3, 25, -9, 45, 68, -43, 78); z.fill(0xc22184, -38, 1, 21, -4, 39, 66, -36, 70);
        z.fill(0xff43af, -36, 6, -17, 11, -21, 64, -45, 61);
        z.fill(outline, -16, -3, 21, 1, 14, 50); z.fill(lemon, -11, 8, 15, 8, 11, 37);
        z.line(6, 28, 105, -31, 16, outline); z.line(6, 28, 105, -31, 10, 0x623594);
        for (int i = 1; i <= 7; i++) z.line(i * 10 + 14, 17 - i * 6, i * 10 + 19, 26 - i * 6, 2, 0xa888ff);
        z.fill(outline, 84, -29, 124, -52, 128, -28, 92, -17);
        z.fill(fogCyan, 90, -28, 120, -46, 124, -33, 93, -21);
        for (int i = 0; i < 3; i++) { z.line(95 + 8 * i, -32 - 4 * i, 90 + 8 * i, -40 - 4 * i, 4, outline); z.circle(90 + 8 * i, -40 - 4 * i, 3, lemon); }
        z.circle(57, -2, 11, outline); z.circle(57, -2, 8, fogCyan);
        z.fill(outline, -73, 43, -5, 7, 43, 0, 16, 39, 35, 71, -40, 80);
        z.fill(fogCyan, -65, 46, -5, 12, 35, 6, 11, 40, 25, 66, -36, 77);
        z.fill(0x1ebecd, -61, 48, 9, 40, 25, 66, -35, 77);
        z.line(-29, 59, 96, -25, 3, outline); z.line(-28, 58, 96, -26, 1, 0xfff8b2);
        z.line(-22, 45, -13, 59, 4, outline);
        float a = 39 + 9 * Sin(t * 13);
        z.line(-33, 7, -11, a, 22, outline); z.line(-33, 7, -11, a, 15, laserPink);
        z.circle(-11, a, 11, outline); z.circle(-11, a, 8, 0x4df6e6);
        float y1 = -32 + hit * 5;
        z.fill(outline, -39, y1 - 9, -64, y1 - 72, -9, y1 - 36); z.fill(outline, 1, y1 - 34, 39, y1 - 77, 42, y1);
        z.fill(0x45eadd, -36, y1 - 15, -57, y1 - 61, -15, y1 - 36); z.fill(0x45eadd, 12, y1 - 29, 34, y1 - 64, 36, y1 - 1);
        z.fill(0xf744aa, -39, y1 - 26, -48, y1 - 48, -18, y1 - 31); z.fill(0xf744aa, 17, y1 - 25, 31, y1 - 50, 33, y1 - 13);
        z.oval(-1, y1, 45, 38, outline); z.oval(-1, y1, 40, 34, 0x2aced4);
        z.fill(0x1c99c7, -39, y1 - 9, -59, y1 - 1, -36, y1 + 13, -15, y1 + 6);
        z.fill(0xb7ffff, -36, y1 + 5, -10, y1 + 7, 12, y1 + 16, 52, y1 + 6, 29, y1 + 29, -4, y1 + 32);
        z.fill(outline, 1, y1 + 6, 38, y1, 52, y1 + 4, 35, y1 + 15); z.circle(46, y1 + 5, 5, outline);
        z.line(-21, y1 - 4, 39, y1 - 12, 7, outline);
        for (int i = 0; i < 2; i++)
        {
            float u = -2 + 28 * i;
            z.pill(u - 11, y1 - 14, 26, 19, 7, outline); z.line(u - 7, y1 - 2, u, y1 - 10, 3, lemon);
            z.line(u, y1 - 1, u + 7, y1 - 9, 2, laserPink);
        }
        z.fill(outline, -35, y1 - 27, -23, y1 - 49, 21, y1 - 51, 35, y1 - 33);
        z.fill(lemon, -29, y1 - 31, -20, y1 - 46, 16, y1 - 47, 30, y1 - 34);
        z.line(-32, y1 - 26, 55, y1 - 36, 7, outline);
        z.circle(-31, y1 - 3, 14, outline); z.circle(-31, y1 - 3, 10, laserPink); z.circle(-31, y1 - 3, 5, lemon);
        z.pose();
    }
}
