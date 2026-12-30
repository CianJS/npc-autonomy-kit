using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    // Art grid: 320 x 180. All sprite anchors and tile edges are integer pixels.
    sealed class Pasture
    {
        public Sheet s;
        readonly System.Random r = new(6168);
        public Pasture(Sheet layer) { s = layer; s.pose(0, 0, 2, 2); }
        public void reset() { s.begin(); s.pose(0, 0, 2, 2); }
        public int between(int a, int b) => r.Next(a, b + 1);
        public void block(int x, int y, int w, int h, int c) => s.rect(x, y, w, h, c);
        public void px(int x, int y, int c) => s.rect(x, y, 1, 1, c);
        public void flat(int x, int y, int a, int b, int c)
        {
            for (int j = -b; j <= b; j++)
            {
                int w = RoundToInt(a * Sqrt(Max(0, 1 - j * j / ((b + .4f) * (b + .4f)))));
                block(x - w, y + j, 2 * w + 1, 1, c);
            }
        }
        public void chip(int x, int y, int w, int h, int c)
        {
            block(x + 1, y, w - 2, h, c); block(x, y + 1, w, h - 2, c);
        }
        const int woodline = 0x613c38, light = 0xffdc88, wood = 0xc48047;
        public void fence(int x, int y, int n)
        {
            for (int j = 0; j < 2; j++)
            {
                int z = y - 10 + j * 6;
                block(x, z, 16 * n, 5, woodline); block(x, z + 1, 16 * n, 3, wood); block(x, z + 1, 16 * n, 1, 0xffc671);
                for (int i = x; i < x + 16 * n; i += 4) if (between(0, 2) == 1) block(i, z + 3, 2, 1, 0x874535);
            }
            for (int i = 0; i <= n; i++)
            {
                int xx = x + i * 16;
                chip(xx - 3, y - 14, 7, 17, woodline); block(xx - 2, y - 13, 4, 15, wood);
                block(xx - 1, y - 12, 2, 9, 0xf4a44d); block(xx + 2, y - 12, 1, 13, 0x965034);
                block(xx - 2, y - 13, 5, 2, light); px(xx, y - 8, woodline); px(xx, y - 3, woodline);
            }
        }
        public void bunch(int x, int y, int k, bool pink = false)
        {
            int[] colors = pink ? new[] { 0x8b454f, 0xbf5b67, 0xec7c83, 0xff9b97, 0xffc6ac, 0xffe9d5 } :
                              new[] { 0x275447, 0x357349, 0x4a924b, 0x78b44b, 0xa5cb51, 0xd8e965 };
            flat(x, y, k, k * 3 / 4, colors[0]); flat(x, y - 2, k - 1, k * 3 / 4, colors[1]);
            for (int j = 0; j < 10; j++)
            {
                int dx = RoundToInt((k - 1) * Cos(j * PI / 5)), dy = RoundToInt((k - 2) * .67f * Sin(j * PI / 5));
                flat(x + dx, y + dy, 3, 2, colors[0]); flat(x + dx, y + dy - 1, 2, 2, colors[dy > 0 ? 1 : 3]);
            }
            for (int j = 0; j < 55; j++)
            {
                int dx = between(1 - k, k - 1), dy = between(-k * 3 / 4, k / 2);
                if (dx * dx + dy * dy * 1.6 > k * k) continue;
                int a = Clamp(RoundToInt(2.4f - (dy + dx * .25f) * 2 / k) + between(-1, 1), 1, 4);
                block(x + dx - 1, y + dy, between(2, 4), 2, colors[a]);
                if (a > 2 || j % 4 == 0) block(x + dx, y + dy - 1, 2, 1, colors[a + 1]);
            }
        }
        public void tree(int x, int y, bool pink)
        {
            flat(x + 2, y + 1, 18, 4, 0x6ca74e);
            block(x - 5, y - 36, 12, 35, woodline); block(x - 4, y - 23, 6, 21, 0x9a5945);
            block(x - 3, y - 20, 2, 17, 0xd37f4b); block(x - 2, y - 21, 2, 9, 0x783e3b);
            for (int j = -1; j <= 1; j += 2) for (int i = 0; i < 8; i++)
            {
                block(x + j * (3 + i) - 2, y - 8 + i, 5, 2, woodline);
                block(x + j * (3 + i) - 1, y - 9 + i, 3, 2, 0xa65338);
                block(x + j * (5 + i) - 2, y - 18 - i, 4, 3, woodline);
            }
            bunch(x - 10, y - 28, 12, pink); bunch(x + 12, y - 27, 13, pink); bunch(x, y - 33, 14, pink);
            bunch(x - 16, y - 37, 9, pink); bunch(x + 11, y - 43, 12, pink);
            bunch(x - 5, y - 50, 14, pink); bunch(x - 4, y - 33, 9, pink);
            if (!pink) for (int j = 0; j < 10; j++)
            {
                int dx = x + between(-16, 15), dy = y + between(-47, -21);
                block(dx, dy - 2, 1, 3, 0x5f3831); chip(dx - 2, dy, 5, 5, 0x972e35);
                chip(dx - 2, dy, 4, 4, 0xef4e38); px(dx - 1, dy + 1, 0xffdf8a);
            }
        }
        public void cottage(int x, int y)
        {
            flat(x + 42, y, 53, 6, 0x87b44e);
            block(x, y - 45, 83, 47, woodline);
            for (int i = 0; i < 7; i++)
            {
                block(x + 1, y - 6 - i * 5, 80, 4, 0xfac47c); block(x + 1, y - 3 - i * 5, 80, 2, 0xe29451);
            }
            for (int i = 0; i < 6; i++)
            {
                int xx = x + i * 16; block(xx, y - 34, 3, 32, 0x7a4140); block(xx, y - 33, 1, 30, 0xbd6534);
            }
            block(x + 28, y - 26, 20, 27, woodline); block(x + 29, y - 25, 18, 25, 0x205454);
            for (int j = 0; j < 4; j++) block(x + 30 + 4 * j, y - 14, 3, 13, 0x3b907e);
            chip(x + 32, y - 22, 12, 8, 0x96e2db); block(x + 31, y - 18, 15, 1, 0x327881); block(x + 37, y - 23, 1, 10, 0x327881);
            chip(x + 42, y - 9, 3, 3, 0xffde74);
            block(x + 26, y, 24, 3, woodline); block(x + 27, y, 22, 1, light); block(x + 23, y + 3, 30, 2, 0xbb8054);
            for (int j = 0; j < 2; j++)
            {
                int xx = x + 6 + j * 51;
                block(xx, y - 26, 19, 16, woodline); block(xx + 1, y - 25, 17, 14, 0xfff4c8);
                block(xx + 2, y - 24, 15, 12, 0x347183); block(xx + 3, y - 23, 14, 11, 0x8adbe0);
                block(xx + 2, y - 23, 3, 10, 0xe5f5d5); block(xx + 9, y - 25, 1, 14, 0xfdf1b9);
                block(xx + 1, y - 18, 17, 1, 0xffe8ac);
                block(xx - 1, y - 11, 21, 5, woodline); block(xx, y - 10, 19, 3, 0xe88b49);
                for (int k = 0; k < 8; k++) tinyBloom(xx + 2 + k * 2, y - 11 - between(1, 4), k % 2 == 0 ? 0xf5534a : 0xffffe0);
            }
            block(x - 6, y - 33, 95, 5, 0x87443c);
            for (int j = 0; j < 7; j++)
            {
                int len = 95 - 4 * j;
                int a = x - 6 + 2 * j, b = y - 36 - 4 * j;
                block(a - 1, b, len + 2, 6, 0x732e37);
                block(a, b, len, 4, 0xc0403c);
                for (int i = 0; i < len - 4; i += 5)
                {
                    block(a + i, b + 1, 4, 4, between(0, 1) == 1 ? 0xf57243 : 0xe8593a);
                    block(a + i, b + 3, 3, 1, 0xff9d5f);
                }
                block(a - 1, b, 3, 5, 0xffae64); block(a + len - 2, b, 3, 5, 0xa33a35);
            }
        }
        void tinyBloom(int x, int y, int c)
        {
            block(x - 1, y + 1, 3, 2, 0x37824d); block(x - 1, y, 3, 1, c); block(x, y - 1, 1, 3, c); px(x, y, 0xffad32);
        }
        public void ground()
        {
            block(0, 0, 320, 180, 0xaed855);
            for (int i = 0; i < 220; i++)
            {
                int x = between(0, 319), y = between(0, 179); flat(x, y, between(4, 19), between(2, 5), i % 2 == 1 ? 0xbcdc59 : 0x99cf57);
            }
            for (int i = 0; i < 1750; i++)
            {
                int x = between(0, 319), y = between(0, 179); int grass = i % 4 == 0 ? 0x81b64c : 0xd7e96e;
                block(x, y, 2, 1, grass); if (i % 3 == 1) { px(x - 1, y - 1, grass); px(x + 2, y - 2, grass); }
            }
            for (int i = 0; i < 70; i++) tinyBloom(between(0, 319), between(43, 178), i % 3 == 0 ? 0xff9870 : 0xfff8ce);
            for (int y = 35; y < 180; y++)
            {
                int x = 134 + RoundToInt(13 * Sin(y * .063f)) + between(-3, 3), w = 25 + between(-3, 5);
                if (y >= 97 && y <= 120) { x = 0; w = 201 + between(-5, 4); }
                block(x - 1, y, w + 2, 1, 0xdcb661); block(x + 2, y, w - 2, 1, 0xf3d579);
                for (int j = 0; j < w / 10; j++) block(x + between(1, w - 2), y, between(1, 3), 1, j % 3 == 0 ? 0xe7b362 : 0xffeb9c);
            }
            for (int x = -6; x < 330; x += 21) bunch(x, 19, 18);
            for (int x = 10; x < 331; x += 37) tree(x, 44, x % 3 != 0);
            fence(10, 65, 6); fence(173, 68, 9);
            cottage(104, 48);
            tree(40, 81, true); tree(209, 61, false); tree(285, 82, true); tree(5, 89, false);
            for (int i = 0; i < 13; i++)
            {
                int x = i * 25 + between(-2, 2); if (x > 96 && x < 176) continue;
                bunch(x, 72 + between(0, 6), between(6, 10));
            }
            for (int y = 68; y < 180; y++)
            {
                int x = 302 + RoundToInt(10 * Sin(y * .096f)) + between(-2, 1);
                block(x - 5, y, 56, 1, 0x448c62); block(x - 2, y, 56, 1, 0xc68c5d); block(x, y, 56, 1, 0xad644d);
                block(x + 2, y, 56, 1, 0xd6ffdf); block(x + 4, y, 56, 1, 0x66d9ce); block(x + 9, y, 56, 1, 0x39bac3);
                if (y % 3 == 2) block(x + between(5, 24), y, between(2, 6), 1, 0x87f4d5);
            }
            for (int j = 0; j < 3; j++) for (int i = 0; i < 5; i++)
            {
                int x = 201 + 15 * i, y = 103 + 14 * j;
                chip(x, y, 16, 16, 0xb57940); chip(x + 1, y + 1, 13, 12, 0xd5964e);
                chip(x + 1, y + 2, 11, 8, 0x985233); chip(x + 3, y + 5, 8, 3, 0x804131);
                px(x + 2, y + 2, 0xf7bc60); px(x + 12, y + 10, 0xad6e35);
            }
            fence(200, 88, 5); fence(16, 140, 5);
            for (int i = 0; i < 6; i++) bunch(i * 16, 150 + between(-4, 3), 8);
            tree(7, 175, true); tree(62, 198, false); tree(295, 205, false);
            for (int i = 0; i < 14; i++)
            {
                int x = between(5, 300); if (x < 105 || x > 165) bunch(x, 177, between(6, 13), i % 4 == 1);
            }
            s.apply();
        }
    }
}
