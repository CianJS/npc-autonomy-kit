using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;

public partial class Demo
{
    const int panel = 0x0d1d2a, outline = 0x476476, radioText = 0xc9e8ed;
    static void plate(Sheet f, float x, float y, float w, float h, int bg, int edge)
    {
        f.fill(edge, x, y, x + w - 8, y, x + w, y + 8, x + w, y + h, x + 8, y + h, x, y + h - 8);
        f.fill(bg, x + 1, y + 1, x + w - 8, y + 1, x + w - 1, y + 8, x + w - 1, y + h - 1, x + 8, y + h - 1, x + 1, y + h - 8);
    }
    static void airCrew(Sheet f)
    {
        const int dark = 0x101f2a, frame = 0x37637a, skin = 0xe7a569;
        f.pose(44, 41);
        plate(f, -37, -34, 74, 69, panel, mint);
        f.fill(0x167778, -34, -31, 25, -31, 34, -23, 34, 32, -26, 32, -34, 24);
        for (int i = -1; i < 5; i++) f.line(-32 + i * 10, 18, -13 + i * 9, -27, 1.6f, 0x3eac9e, .71f);
        f.fill(dark, -33, 24, -25, 15, -9, 9, 11, 11, 26, 16, 32, 23, 32, 32, -25, 32);
        f.fill(0x264b5e, -29, 23, -21, 16, -18, 22, 0, 31, -23, 31);
        f.fill(0x8aaeb7, -21, 17, -16, 17, -6, 29, -12, 29);
        f.fill(0xffb041, -28, 22, -24, 19, -20, 24, -23, 26);
        f.oval(0, -4, 23, 26, dark);
        f.oval(-2, -5, 21, 24, 0x81abb9);
        f.fill(frame, -22, -10, -13, -23, 2, -28, -4, -16, -10, -7, -17, 8, -21, 3);
        f.fill(0xe9f4ed, 1, -28, 8, -26, 16, -19, 21, -10, 16, -13, 6, -17);
        f.fill(0xf5bc43, -8, -27, -3, -29, -6, -14, -13, -8);
        f.oval(6, 1, 15, 19, skin);
        f.fill(0x914e37, -9, 3, 1, 9, 16, 12, 13, 19, 2, 21, -8, 10);
        f.fill(dark, -17, -12, 13, -18, 22, -11, 24, 0, 17, 7, -1, 7, -10, 1);
        f.fill(0x0b455b, -11, -8, 12, -14, 20, -10, 21, 0, 16, 4, 0, 4, -7, -1);
        f.fill(0x20a6c5, -10, -7, 11, -13, 17, -10, -6, 0);
        f.fill(0x8de7ef, -10, -8, 6, -12, -4, -4, -8, -4);
        f.line(13, -11, 19, -8, 1.8f, 0xe4feff);
        f.line(0, 3, 10, -1, 2, 0x4a96b4);
        f.fill(dark, -3, 8, 9, 3, 22, 7, 21, 17, 14, 23, 1, 22, -6, 15);
        f.fill(0x396070, 0, 9, 11, 6, 19, 9, 17, 16, 9, 19, 2, 16);
        for (int i = 0; i < 3; i++) f.line(8, 10 + i * 2.5f, 15, 10 + i * 2.5f, 1.3f, dark);
        f.circle(-14, 2, 9, 0x182a39);
        f.circle(-14, 2, 7, 0x4e7684);
        f.circle(-14, 2, 4, dark);
        f.circle(-14, 2, 2, mint);
        f.line(-15, 6, -11, 15, 3.6f, dark);
        f.line(-12, 15, 3, 16, 3.6f, dark);
        f.line(1, 15, 5, 16, 2.2f, mint);
        f.line(-19, -2, -25, -24, 2, dark);
        f.pose();
    }

    System.Action commandDisplay()
    {
        var hudBoard = art(-4);
        var head = type(99, 29, "서린   /   공격 헬기", 16, 0xb7fdf4, TextAnchor.MiddleLeft);
        var order = type(99, 53, "", 15, 0xffffff, TextAnchor.MiddleLeft);
        var baseHP = type(561, 23, "", 16, radioText);
        var hostile = type(560, 47, "", 15, 0xffae96);
        var outcome = type(320, 144, "", 22, 0xe3fbff, TextAnchor.MiddleCenter, 5);
        var reset = type(320, 170, "R   다시 시작", 13, 0xc1d7df, TextAnchor.MiddleCenter, 5);
        type(397, 336, "북쪽", 15, radioText, order: 18);
        type(489, 336, "남쪽", 15, radioText, order: 18);
        var bomb = type(582, 336, "포격", 15, 0xffe0a2, order: 18);
        type(397, 314, "W", 14, mint, order: 18);
        type(489, 314, "S", 14, mint, order: 18);
        type(582, 314, "SPACE", 13, signalGold, order: 18);
        var pilotName = type(0, 0, "서린", 14, mint);
        speaker = v(161, 84);
        return () =>
        {
            var b = battle;
            var r = state.battle;
            bool radio = withVoice && (reply != null || pending != null && timing.ShowModelIndicator && ticketForSpeech == active);
            show(head.transform, !radio); show(order.transform, !radio);
            write(order, done ? "교전 종료" : b.cover == 0 ? "본부 상공 순찰" : b.cover > 0 ? "북쪽 전선 지원" : "남쪽 전선 지원");
            write(baseHP, $"본부  {r.hq}%");
            write(hostile, $"적 기갑   {r.enemies}");
            write(bomb, b.t >= b.barrage ? "포격" : $"{CeilToInt(b.barrage - b.t)}초");
            show(reset.transform, done); show(outcome.transform, done);
            if (done) write(outcome, r.hq > 0 ? "본부 방어 성공" : "본부 함락");
            var f = hudBoard;
            f.begin();
            f.grad(0, 0, 640, 100, 0x061223, 0x0c202f, .61f, 0);
            f.grad(0, 252, 640, 108, 0x071c2b, 0x07141e, 0, 1);
            if (!radio)
            {
                plate(f, 40, 12, 219, 58, panel, outline);
                f.rect(99, 41, 136, 1, mint, .5f);
            }
            airCrew(f);
            show(pilotName.transform, b.cover != 0 && !done);
            if (b.cover != 0 && !done)
            {
                V p = mapPoint(b.pilot.pos + up * flightHeight(b.t));
                float y = Min(280, p.y + 34);
                f.fill(mint, p.x, y - 17, p.x - 5, y - 10, p.x + 5, y - 10);
                f.pill(p.x - 21, y - 10, 42, 20, 4, panel);
                at(pilotName, p.x, y);
            }
            plate(f, 481, 8, 151, 56, panel, outline);
            f.fill(cold, 493, 16, 506, 16, 506, 25, 500, 30, 493, 25);
            f.line(499, 19, 499, 25, 2, panel); f.line(496, 22, 502, 22, 2, panel);
            f.rect(490, 34, 131, 2.3f, outline);
            if (r.hq > 0) f.rect(490, 34, 1.31f * r.hq, 2.3f, cold);
            f.jewel(500, 48, 7, scarlet); f.jewel(500, 48, 3, panel);
            if (done)
            {
                plate(f, 205, 121, 230, 67, panel, r.hq > 0 ? mint : scarlet);
                f.rect(223, 124, 194, 2.2f, r.hq > 0 ? mint : scarlet);
            }
            f.apply();
        };
    }

    void drawBattleOrders()
    {
        var b = battle;
        bool incoming = withVoice && ticketForSpeech != 0 && !done && turnTimer.Elapsed.TotalSeconds < 1.6;
        show(callout.transform, incoming);
        show(help.transform, !incoming);
        string where = Abs(b.order.z) < .7f ? "중앙" : b.order.z > 0 ? "북쪽" : "남쪽";
        if (incoming)
        {
            write(callout, story.other + "   " + story.input);
            callout.characterSize = 16f / 6f;
            float width = callout.GetComponent<MeshRenderer>().localBounds.size.x;
            if (width > 206) callout.characterSize *= 206 / width;
            at(callout, 228, 314);
        }
        else
        {
            int count = b.selectedCount;
            string status = count == 0 ? "드래그 선택  ·  우클릭 이동" :
                b.marked < 0 ? $"전차 {count}대   /   우클릭 이동" :
                b.priority?.alive == true ? "집중 사격" : $"전차 {count}대   /   {where} 전선";
            if (done) status = $"생존 전차    {state.battle.armor} / 3";
            write(help, status);
            at(help, 228, 314);
        }
        var f = hints;
        f.begin();
        plate(f, 8, 292, 101, 61, panel, outline);
        f.rect(13, 297, 91, 51, 0x254455);
        for (int i = 0; i < 5; i++) f.rect(21 + i * 19, 297, 1, 51, 0x557788, .44f);
        for (int i = 0; i < 3; i++) f.rect(13, 306 + i * 15, 91, 1, 0x557788, .44f);
        f.line(16, 322, 102, 308, 7, panel, .59f);
        f.line(16, 322, 102, 337, 7, panel, .59f);
        f.rect(15, 318, 8, 9, cold);
        foreach (var u in b.tanks)
            if (u.alive) f.rect(56 + u.pos.x * 4, 320 - u.pos.z * 3.96f, 5, 5, u.side == Side.Invader ? scarlet : cold);
        f.jewel(58 + b.pilot.pos.x * 4, 322 - b.pilot.pos.z * 3.96f, 4.4f, mint);
        plate(f, 114, 297, 232, 56, panel, incoming ? mint : outline);
        for (int i = 0; i < 3; i++)
        {
            var tank = b.tanks[i];
            float x = 128 + 68 * i;
            f.rect(x, 328, 62, 18, tank.alive && tank.selected ? 0x1c5264 : 0x233543);
            int tint = tank.alive ? cold : 0x476877;
            f.rect(x + 4, 334, 16, 7, tint);
            f.rect(x + 8, 331, 8, 6, tint); f.rect(x + 15, 332, 10, 2, tint);
            f.rect(x + 28, 335, 29, 5, 0x0d202d);
            if (tank.alive) f.rect(x + 28, 335, 29f * tank.health / tank.maximum, 5, mint);
        }
        for (int i = 0; i < 3; i++)
        {
            float x = 352 + 92 * i;
            bool on = !done && (i < 2 ? b.marked >= 0 && Abs(b.order.z) >= .7f && (b.order.z > 0) == (i == 0) : b.selectedCount > 0 && b.t >= b.barrage);
            int edge = i == 2 ? signalGold : mint;
            plate(f, x, 297, 88, 56, on ? (i == 2 ? 0x443829 : 0x13463e) : panel, on ? edge : outline);
            if (on) f.rect(x + 10, 349, 69, 2, edge);
            if (i < 2)
            {
                float d = i == 0 ? 1 : -1;
                f.line(x + 15, 313 + 4 * d, x + 20, 313 - 3 * d, 2, edge);
                f.line(x + 20, 313 - 3 * d, x + 25, 313 + 4 * d, 2, edge);
            }
        }
        f.apply();
    }
}
