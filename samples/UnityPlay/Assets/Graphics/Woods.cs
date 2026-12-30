using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    static void fir(Sheet z, float x, float y, float height, int ink, int frost, int seed)
    {
        float lean = Sin(seed) * height * .048f;
        z.line(x, y, x + lean, y - height, .044f * height, ink, 1, 1);
        for (int row = 0; row < 14; row++)
        {
            float q = row / 14f, peak = y - height + q * height * .76f;
            float width = (.03f + q * .165f) * height, spot = x + lean * (1 - q);
            for (int j = -1; j <= 1; j += 2)
            {
                float edge = spot + j * width * (.98f + .17f * Cos(row * 3.04f + j * 7 + seed));
                float tip = peak + (.122f + q * .064f) * height;
                z.fill(ink, spot, peak, edge, tip, spot + j * width * .31f, tip - .021f * height, spot, tip + .031f * height);
                z.fill(ink, spot, peak + .048f * height, edge + j * width * .11f, tip - .046f * height, spot, tip - .033f * height);
                if ((seed + row) % 3 != 0 && j > 0) z.poly(frost, .68f, spot, peak + .015f * height, edge, tip - .045f * height, spot + .22f * width, tip - .055f * height);
            }
        }
    }
    void tundra()
    {
        var z = art(-200);
        z.grad(0, 0, 640, 185, 0x0c2038, 0x52949d);
        z.grad(0, 165, 640, 72, 0x52949d, 0xf0c0a8);
        z.glow(293, 125, 257, 157, 0xb8ffc9, .47f);
        for (int i = 0; i < 87; i++)
        {
            float x = Repeat(i * 174.283f, 640), y = Repeat(i * 91.7f, 134);
            z.circle(x, y, 1.2f - .21f * (i % 4), 0xc7ffff, .28f + .13f * (i % 4));
        }
        for (int i = 0; i < 100; i++)
        {
            float x = 6.4f * i, y = 83 + 26 * Sin(x * .011f) + 17 * Cos(x * .023f);
            z.grad(x, y - 87, 6.48f, 88, 0x11d5e4, 0x4ffacf, 0, .108f + .068f * Sin(x * .115f));
            z.grad(x, y, 6.48f, 36, 0x4ffacf, 0x12cfba, .101f, 0);
        }
        z.glow(348, 83, 124, 124, 0xcbf8ee, .52f);
        z.circle(348, 83, 38, 0xd3f5e7);
        z.circle(345, 84, 35, 0xe5fff1);
        for (int k = 0; k < 17; k++)
        {
            float x = k * 40 - 12, y = 83 + 42 * Sin(k * 4.3f);
            z.glow(x, y, 136, 16, 0x5ea3ac, .34f);
        }
        for (int level = 0; level < 2; level++)
        {
            int shade = level == 0 ? 0x438397 : 0x295975;
            int lit = level == 0 ? 0x9dd2d0 : 0x6ba1ae;
            for (int i = -1; i < 8; i++)
            {
                float x = i * 107 + 65 * level + 23 * Sin(i * 3.7f);
                float y = 106 + 44 * level + 27 * Cos(i * 4.21f + level) - 38 * Abs(x - 320) / 320;
                float right = x + 118, left = x - 110;
                z.fill(shade, x, y, right, 212, x, 250, left, 212);
                z.fill(lit, x, y, x - 5, y + 19, left + 60, 192, left, 210);
                for (int k = 0; k < 6; k++)
                {
                    float xx = x + 12 * k;
                    z.fill(lit, x, y, xx, y + 56 + 10 * Sin(k * 4.7f), xx - 21, y + 32 + k * 6);
                }
                z.fill(shade, x, y, x + 10, y + 27, x + 21, y + 38);
                z.poly(shade, .85f, x, y + 7, x - 6, y + 58, x - 26, y + 64);
                z.fill(shade, x + 10, y + 15, x + 119, 211, x + 64, 192);
            }
        }
        for (int j = 0; j < 6; j++)
        {
            z.glow(80 + 100 * j, 187, 160, 44, 0xafd8dd, .73f);
        }
        for (int i = 0; i < 93; i++)
        {
            float x = i * 7 + 5 * Sin(i * 3);
            fir(z, x, 225, 39 + 12 * Cos(i * 4.2f) + 53 * Abs(x / 320 - 1), 0x28516a, 0x447789, i);
        }
        z.grad(0, 182, 640, 55, 0x8dc7cd, 0x9fd0d4, 0, .88f);
        for (int i = 0; i < 39; i++)
        {
            float x = i * 17, unit = Abs(1 - x / 320);
            fir(z, x, 246, 24 + 104 * unit + 17 * Sin(i * 7.9f), 0x14334e, 0x26536c, i);
        }
        z.grad(0, 227, 640, 133, 0x6c9cb6, 0x172e4b);
        for (int i = 0; i < 175; i++)
        {
            float x = i * 19.73f % 683, y = 230 + (i * 12.35f) % 122;
            z.line(x, y, x + 21 + 18 * Sin(i * 3.9f), y, .45f + i % 3 * .3f, i % 2 == 1 ? 0xb4f2f9 : 0x102438, .24f);
        }
        z.oval(131, 258, 326, 27, 0x96bdca); z.oval(315, 260, 165, 16, 0x7ca2b6);
        z.oval(176, 274, 302, 23, 0x17324b); z.oval(68, 266, 295, 17, 0xb4d9df);
        z.fill(0x0c1a2d, 0, 282, 231, 276, 448, 283, 460, 292, 332, 313, 0, 337);
        z.poly(0x1a3a54, .8f, 0, 280, 294, 291, 462, 284, 387, 298, 0, 327);
        z.fill(0xadc9d6, 153, 263, 401, 266, 478, 272, 459, 283, 410, 288, 211, 284, 0, 299);
        z.fill(0x436781, 517, 261, 662, 241, 662, 359, 461, 359, 592, 320);
        z.fill(0xa0c7d7, 517, 261, 654, 240, 648, 266, 561, 289);
        for (int i = 0; i < 22; i++)
        {
            float x = 532 + Repeat(i * 31.51f, 130), y = 243 + Repeat(i * 17.9f, 27);
            z.oval(x, y, 6 + i % 6 * 3, 5 + i % 6, 0x1c364b); z.oval(x - 3, y - 3, 6 + i % 6 * 3, 2 + i % 4, 0x8fb3c4);
        }
        fir(z, 8, 294, 327, 0x071b2c, 0x154056, 11); fir(z, 51, 232, 210, 0x0b2031, 0x153c51, 5);
        fir(z, 623, 269, 332, 0x0a1b2b, 0x194154, 17); fir(z, 582, 248, 223, 0x0b273e, 0x23465b, 16);
        z.glow(115, 240, 148, 77, 0xff9e44, .47f);
        // Lean-to: snow on the finished half, unfastened rafters at the saw horse.
        z.fill(0x152032, 48, 179, 133, 162, 197, 257, 7, 268);
        z.fill(0x632e28, 47, 181, 115, 179, 164, 255, 8, 261);
        z.fill(0x2a2431, 46, 190, 112, 189, 155, 256, 19, 260);
        z.line(126, 162, 184, 260, 8, 0x171e2c); z.line(126, 166, 178, 260, 3, 0xc27340);
        for (int j = 0; j < 5; j++)
        {
            float x = 54 + 20 * j, y = 166 - j * 3;
            z.line(x, y, x - 39, 247, 7, 0x142030);
            z.line(x, y + 2, x - 36, 250, 1, 0x8a4c35);
        }
        z.fill(0x122b3d, 34, 171, 113, 159, 71, 252, -14, 269);
        z.fill(0x86b6c4, 29, 167, 114, 155, 109, 164, 38, 180, 4, 226);
        z.line(30, 166, 110, 154, 3, 0xb5d7d8);
        z.line(34, 172, 146, 154, 7, 0x0b1628);
        z.line(149, 151, 197, 258, 6, 0x121e2b);
        z.line(148, 153, 99, 267, 9, 0x1d2230);
        z.line(148, 153, 99, 267, 2, 0xb06a43);
        z.line(179, 205, 166, 274, 7, 0x1b212e); z.line(165, 213, 211, 274, 7, 0x1b212e);
        z.line(89, 224, 217, 202, 10, 0x2a2126); z.line(90, 221, 218, 199, 2, 0xf2b062);
        for (int j = 0; j < 3; j++)
        {
            z.line(128, 265 + j * 5, 212, 261 + j * 5, 7, 0x372627);
            z.circle(212, 261 + j * 5, 3, 0xc47643);
        }
        z.apply();
    }
    static void stove(Sheet z, float t, float fire, int planks)
    {
        for (int i = 0; i < planks; i++)
        {
            float x = 142 + i * 9, y = 158 + i * 18;
            z.line(114 - i * 4, y, x, y - 6, 7, 0x1e2330);
            z.line(114 - i * 4, y - 2, x, y - 8, 2, 0xf3b67b);
        }
        if (planks >= 5)
        {
            z.fill(0x52372e, 149, 154, 112, 162, 79, 255, 191, 252);
            for (int j = 0; j < 6; j++) z.line(116 - j * 6, 167 + j * 17, 151 + j * 7, 160 + j * 17, 2, 0x281f25);
            z.line(115, 159, 149, 152, 4, 0xdff1ea); z.line(148, 154, 194, 252, 5, 0x152032);
        }
        z.oval(92, 273, 33, 6, 0x5a312d, .91f);
        for (int i = 0; i < 5; i++)
        {
            float a = Cos(i * 4.5f);
            z.line(70 + 15 * a, 279, 107 - 9 * a, 261, 5, 0x291e27);
        }
        if (fire <= 0) return;
        float heat = .44f + .56f * fire / 100;
        z.glow(94, 265, 108, 37, 0xff7925, .62f * heat);
        for (int i = 0; i < 12; i++)
        {
            float u = Repeat(t * 1.2f + i * .17f, 1), dx = 94 + 12 * Sin(i * 8.17f);
            float y = 277 - u * (30 + 16 * Sin(i * 7)) * heat;
            z.fill(i % 2 == 0 ? 0xff5310 : 0xff9a21, dx - 7, 275, dx + 8 * Sin(t * 9 + i), y, dx + 7, 276);
            z.fill(0xfff9b4, dx - 4, 273, dx + 5 * Sin(t * 9 + i), Lerp(277, y, .73f), dx + 3, 273);
            z.circle(dx + 17 * u * u, 255 - u * 57, 1.4f - u, 0xffc66c);
        }
        z.glow(94, 250, 85, 105, 0xff7b22, .53f + .063f * Sin(t * 22));
        z.glow(94, 271, 38, 50, 0xffc640, .53f);
    }
}
