using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    static void villager(Pasture p, int x, int y, bool ara, int side, int phase, int held, float pour, bool blink)
    {
        const int outline = 0x382334, skin = 0xffc487;
        int cap = ara ? 0xffd957 : 0x49a6bf, under = ara ? 0xe88843 : 0x176891;
        int hair = ara ? 0x953d32 : 0x433355, dress = ara ? 0xed6452 : 0x506aba;
        void q(int a, int b, int w, int h, int c) => p.block(x + (side < 0 ? 1 - a - w : a), y + b, w, h, c);
        void stamp(int a, int b, int c) => q(a, b, 1, 1, c);
        p.flat(x, y, 11, 2, 0x6a8238);
        int stride = phase % 2 == 1 ? phase == 1 ? 3 : -3 : 0;
        for (int i = -1; i <= 1; i += 2)
        {
            int stretch = i > 0 ? stride : -stride, xx = i * 3 - 2 + stretch;
            int yy = stretch < 0 ? -2 : 0;
            q(i * 3 - 2, -9, 5, 6, outline); q(xx, -6 + yy, 5, 5, outline); q(xx, -3 + yy, 6, 4, outline);
            q(xx + 1, -5 + yy, 3, 3, 0xaf5d39); q(xx + 2, -2 + yy, 3, 1, 0xf59a53);
        }
        if (phase % 2 == 1) y--;
        if (ara) { q(-9, -20, 5, 12, outline); q(-11, -13, 6, 5, outline); q(-10, -12, 5, 3, hair); q(-8, -20, 4, 11, hair); }
        q(-6, -16, 13, 10, outline); q(-7, -11, 15, 6, outline); q(-6, -10, 13, 4, dress);
        q(-5, -15, 11, 8, dress); q(-4, -14, 8, 5, 0xffe7b3);
        q(-3, -9, 8, 3, ara ? 0x318888 : 0x3f4a81); q(-2, -11, 6, 5, ara ? 0x54b69d : 0x234779);
        q(-2, -14, 1, 4, 0x4e968b); q(3, -14, 1, 4, 0x4e968b); stamp(2, -10, 0xffe795);
        q(-7, -14, 4, 7, outline); q(-6, -13, 2, 3, 0xffecb0); q(-6, -10, 2, 2, skin);
        q(-7, -26, 16, 12, outline); q(-8, -24, 18, 8, outline); q(-6, -24, 15, 8, hair);
        q(-3, -22, 12, 6, skin); q(-1, -17, 9, 3, outline); q(-1, -17, 8, 2, skin);
        q(-6, -25, 7, 7, hair); q(0, -23, 4, 2, hair); q(0, -23, 2, 3, hair);
        q(-5, -20, 2, 3, 0xf79c68); q(-7, -25, 2, 5, 0xba5b3a);
        for (int j = 0; j < 2; j++)
        {
            q(2 + 5 * j, blink ? -18 : -20, 1, blink ? 1 : 3, outline);
            if (!blink) q(1 + 5 * j, -20, 1, 2, 0xfff4c9);
        }
        q(-1, -17, 2, 1, 0xf87a6d); q(4, -16, 1, 1, 0x9b4e43);
        if (ara)
        {
            q(-11, -28, 22, 6, outline); q(-13, -26, 26, 3, outline);
            q(-12, -26, 24, 2, cap); q(-10, -25, 20, 2, under);
            q(-8, -32, 16, 7, outline); q(-6, -34, 12, 7, outline);
            q(-7, -31, 14, 5, cap); q(-5, -33, 10, 6, cap);
            q(-6, -30, 2, 1, 0xfff29d); q(-4, -32, 5, 1, 0xfff9b0);
            q(-7, -28, 14, 2, 0xbd4537); q(-8, -26, 17, 1, 0xfff198);
            q(-8, -29, 3, 5, outline); q(-9, -28, 5, 3, 0xfffbe7); q(-8, -29, 3, 5, 0xfffbe7); stamp(-7, -27, 0xe87027);
        }
        else
        {
            q(-8, -29, 15, 6, outline); q(-6, -32, 11, 5, outline);
            q(-7, -28, 14, 4, cap); q(-5, -31, 9, 5, cap); q(-7, -25, 18, 3, outline); q(-6, -25, 16, 2, under); q(-4, -30, 5, 1, 0x86e8d8);
        }
        if (held == 1)
        {
            q(9, -13, 9, 10, outline); q(10, -12, 7, 8, 0xffe4a3); q(10, -12, 7, 2, 0xe75c43);
            q(12, -8, 3, 2, 0x69a243); q(14, -9, 2, 1, 0x4d853e);
        }
        if (held == 2)
        {
            int lift = RoundToInt(4 * pour);
            void can(int xx, int yy, int w, int h, int c) => q(xx, yy - lift, w, h, c);
            can(7, -12, 7, 7, outline); can(8, -11, 5, 5, 0x76d7e2); can(9, -10, 3, 3, outline);
            can(11, -12, 11, 11, outline); can(12, -11, 9, 9, 0x3b8da6); can(12, -10, 7, 6, 0x4cbdd1);
            can(12, -10, 2, 5, 0xb1ffff); can(12, -11, 9, 1, 0xc2ffff);
            for (int i = 0; i < 8; i++)
            {
                int h = -7 + RoundToInt(i * (1.20f * pour - .78f));
                can(21 + i, h, 1, 4, outline); can(21 + i, h + 1, 1, 2, 0x8cddec);
            }
            can(27, -14 + RoundToInt(9 * pour), 4, 7, outline);
            can(28, -13 + RoundToInt(9 * pour), 2, 5, 0x76d9d9);
        }
        int hand = held > 0 ? 9 : 5;
        q(4, -13, hand - 2, 5, outline); q(5, -12, hand - 3, 3, 0xffdea2);
        q(hand - 1, -12, 4, 5, outline); q(hand, -11, 2, 3, skin);
    }
    static void petals(Pasture p, int x, int y, int col, float bloom)
    {
        int ly = y - 5 - RoundToInt(6 * bloom);
        p.block(x - 1, ly, 2, y - ly, 0x305c3e); p.block(x - 4, y - 5, 3, 3, 0x27643b);
        p.block(x + 1, y - 4, 4, 3, 0x296440); p.block(x - 1, y - 3, 3, 2, 0x348239);
        p.block(x - 4, y - 5, 3, 1, 0xa5d750); p.block(x + 2, y - 4, 3, 1, 0x97d053);
        if (bloom < .25f) { p.chip(x - 2, ly - 3, 4, 4, 0x537b29); p.block(x - 1, ly - 3, 2, 2, 0xc2e360); return; }
        int k = RoundToInt(2 * bloom) + 2;
        p.flat(x, ly, k, k, 0x913648);
        p.chip(x - k + 1, ly - 2, 2 * k - 1, 5, col); p.chip(x - 2, ly - k, 5, 2 * k, col);
        p.block(x - 1, ly - 1, 3, 3, 0xf49532); p.block(x - 1, ly - 1, 2, 2, 0xffef75); p.px(x - 2, ly - 2, 0xffffef);
    }
    void life()
    {
        flatView(0x88ca4d);
        var farm = new Pasture(art(-180)); farm.ground();
        var plot = new Pasture(art(-110));
        var bits = new Pasture(art(-80)); var ui = new Pasture(art(-21));
        void panel(int x, int y, int w, int h)
        {
            ui.chip(x - 1, y - 1, w + 2, h + 3, 0x4d2b36); ui.chip(x, y, w, h, 0xd77b42);
            ui.chip(x + 1, y + 1, w - 2, h - 3, 0xffdda0); ui.block(x + 2, y + 2, w - 4, h - 5, 0xffedb7);
        }
        panel(254, 5, 61, 17);
        for (int i = 0; i < 8; i++)
        {
            float th = i * PI / 4;
            ui.block(264 + RoundToInt(6 * Cos(th)), 12 + RoundToInt(6 * Sin(th)), 2, 2, 0xfc8b38);
        }
        ui.flat(265, 13, 4, 4, 0xfc8b38); ui.flat(265, 13, 3, 3, 0xffde4e);
        type(585, 25, "봄  12일", 16, 0x693736); panel(7, 154, 79, 20);
        ui.s.apply();
        var task = type(106, 326, "씨앗 준비", 17, 0x512934);
        var loss = type(0, 0, "−30", 18, 0xffeee1);
        var moist = type(0, 0, "", 16, 0xdbfaff);
        int last = 0;
        updateScene = () =>
        {
            float e = elapsed; bool garden = act == "water_flowers";
            float handover = changed && !garden ? sm(seedDuration - .46f, seedDuration, e) : 0;
            float giving = changed && !garden ? sm(0, seedDuration - .36f, e) : 0;
            if (!garden) e = -4;
            float f = garden ? sm(.651f, 2.076f, e) : 0;
            float pour = sm(2.06f, 2.32f, e) - sm(3.80f, 4.04f, e);
            int x = garden ? 102 + RoundToInt(f * 79) : RoundToInt(Lerp(state.water == 100 ? 181 : 102, 82, giving));
            int y = 117 + RoundToInt(garden ? f * 2 + Sin(f * PI) * 8 : state.water == 100 ? 2 * (1 - giving) + Sin(giving * PI) * 8 : 0);
            float stride = garden ? f : giving;
            int cycle = stride > 0 && stride < 1 ? FloorToInt(stride * (garden ? 24 : state.water == 100 ? 30 : 7)) % 4 : 0;
            plot.reset();
            for (int j = 0; j < 3; j++) for (int i = 0; i < 5; i++)
            {
                int xx = 208 + 15 * i, yy = 110 + 14 * j;
                float k = state.water >= 100 ? 1 : sm(2.36f + i * .225f + j * .108f, 2.81f + i * .225f + j * .108f, e);
                if (k > 0) plot.chip(xx - 6, yy - 5, 12, 10, 0x784334);
                petals(plot, xx, yy, new[] { 0xff797f, 0xffd740, 0xffede2, 0xee4f74, 0xe49de3 }[(2 * j + i) % 5], k);
            }
            villager(plot, 62, 117, false, 1, 0, 0, 0, Repeat(now + .83f, 3.3f) < .15f);
            villager(plot, x, y, true, e < .57f ? -1 : 1, cycle, !garden ? 1 : e < 1.91f ? 0 : 2, pour, Repeat(now + 1.53f, 3) < .17f);
            plot.s.apply(); bits.reset();
            if (pour > .2f) for (int j = 0; j < 16; j++)
            {
                float t = Repeat(e * 2 + j * .3141f, 1);
                int xx = x + 30 + RoundToInt(t * 22) + j % 6, yy = y - 6 + RoundToInt(t * t * 19) - j % 7;
                bits.block(xx, yy, 2, 3, 0x258ac6); bits.block(xx, yy, 1, 2, 0xc5ffff);
                if (t > .77f) bits.block(xx + 3, yy + 2, 1, 1, 0xbffffd);
            }
            for (int i = 0; i < 15; i++)
            {
                int xx = RoundToInt(Repeat(i * 69 + now * (6 + i % 4) + 3 * Sin(i + now * 2), 329)) - 4;
                int yy = RoundToInt(Repeat(i * 37 + now * (7 + i % 4), 180));
                bits.block(xx, yy, 2, 1, 0xff92aa); bits.block(xx + 1, yy - 1, 2, 1, 0xffdfdf);
            }
            if (handover > 0)
            {
                int seed = 78 - RoundToInt(13 * handover), h = 95 - RoundToInt(12 * Sin(handover * PI));
                bits.chip(seed - 4, h, 9, 11, 0x873736); bits.chip(seed - 3, h + 1, 7, 9, 0xffd984);
                bits.block(seed - 1, h + 5, 3, 3, 0x4f9356);
            }
            for (int i = 0; i < 11; i++)
            {
                float q = (e - 2.87f - i * .138f) / .81f;
                if (q >= 0 && q < 1)
                {
                    int a = 207 + i * 6, b = 105 + 12 * (i % 3) - FloorToInt(12 * q);
                    bits.block(a - 2, b, 5, 1, 0xfff2a0); bits.block(a, b - 2, 1, 5, 0xffffee);
                }
            }
            if (e < .7f)
            {
                bits.block(13, 159, 10, 11, 0x873736); bits.block(14, 160, 8, 9, 0xf4d792); bits.block(14, 160, 8, 2, 0xe94b45); bits.block(16, 164, 4, 3, 0x709f37);
            }
            else
            {
                bits.chip(12, 161, 11, 9, 0x254b69); bits.chip(13, 162, 9, 7, 0x3db6b6);
                bits.block(15, 162, 2, 5, 0x93f7fd); bits.block(21, 162, 4, 2, 0x337fa7); bits.block(24, 159, 2, 4, 0x31739b);
            }
            bool angry = garden && e < 1.49f;
            show(loss.transform, angry);
            if (angry)
            {
                int h = 89 - RoundToInt(10 * e);
                bits.chip(18, h, 32, 12, 0x823448);
                bits.chip(21, h + 2, 5, 4, 0xff958a); bits.chip(26, h + 2, 5, 4, 0xff958a);
                for (int k = 0; k < 5; k++) bits.block(21 + k, h + 5 + k, 10 - 2 * k, 1, 0xff958a);
                at(loss, 78, h * 2 + 11);
            }
            show(moist.transform, garden && e > 2.14f);
            if (garden && e > 2.14f)
            {
                bits.chip(212, 144, 55, 12, 0x125c64); at(moist, 479, 299);
                int num = state.water;
                write(moist, done ? "물 주기 완료" : $"수분  {num}%");
            }
            bits.s.apply();
            listener = v(124, 166); speaker = v(x * 2, 2 * (y - 35));
            int mode = state.seeds > 0 ? 4 : done ? 3 : !garden ? 0 : f < 1 ? 1 : 2;
            if (last != mode) { last = mode; write(task, mode == 4 ? "나눔 완료" : mode == 0 ? (changed ? "씨앗 나누기" : "씨앗 준비") : mode == 1 ? "꽃밭으로" : mode == 2 ? "물 주기" : "활짝 핀 꽃"); }
        };
    }
}
