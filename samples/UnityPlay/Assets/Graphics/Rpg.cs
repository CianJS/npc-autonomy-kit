using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    static V medic(Sheet z, float x, float y, float t, float dir, float stroll, float stepPhase, float lift, float crouch)
    {
        const int hem = 0x291330, velvet = 0x721937, red = 0xcd3844, sun = 0xf8b95c, cream = 0xffecb7, skin = 0xffc589, pine = 0x1d6165;
        float u = Sin(stepPhase), sway = Sin(t * 3.2f), heel = Abs(u) * 4 * stroll;
        float lean = crouch * 12;
        float h = y + lean - heel;
        z.glow(x, y, 62, 11, 0x28203e, .64f); z.oval(x, y, 31, 4, 0x37233a, .35f);
        for (int side = -1; side <= 1; side += 2)
        {
            float foot = side * 10 + stroll * side * 17 * u;
            float footY = -stroll * Max(0, side * Cos(stepPhase)) * 12;
            float knee = foot * .5f + stroll * 6 * Max(0, side * Cos(stepPhase)) + 13 * crouch;
            z.pose(x, y, dir, 1);
            z.line(0, -55 + lean, knee, -30 + footY, 13, hem); z.line(knee, -30 + footY, foot, footY - 6, 13, hem);
            z.line(knee, -30 + footY, foot, footY - 6, 9, 0x774134);
            z.fill(hem, foot - 6, footY - 9, foot + 4, footY - 12, foot + 12, footY - 5, foot + 12, footY, foot - 7, footY);
            z.line(foot - 5, footY - 4, foot + 9, footY - 4, 3, 0x9d5a35); z.line(foot - 7, footY - 10, foot + 5, footY - 10, 2, sun);
        }
        z.pose(x, h, dir, 1);
        float tail = -37 - 17 * stroll + 6 * sway; float xx = 5 * stroll + 10 * crouch;
        z.fill(hem, -11, -93, -28, -78, tail, -40, tail - 16, -34 + stroll * -17, -30, -24, -16, -30, 3, -52);
        z.fill(velvet, -11, -91, -24, -76, tail + 3, -38, tail - 9, -34 - stroll * 15, -29, -27, -13, -37);
        z.fill(red, -14, -90, -27, -59, tail + 12, -38, -20, -58); z.line(tail - 6, -35 - stroll * 15, -31, -28, 2, sun);
        z.fill(hem, -17, -63, 12, -60, 30, -28, 17, -19, -10, -16, -40, -26);
        z.fill(cream, -14, -63, 9, -59, 25, -27, 14, -22, -8, -19, -34, -27);
        z.fill(pine, -13, -68, 11, -65, 24, -32, 15, -27, -10, -24, -34, -30);
        z.fill(0x363054, -9, -63, -12, -26, -30, -32);
        z.fill(0x238586, 0, -61, 11, -64, 17, -29, 5, -30); z.line(-26, -33, 17, -31, 1.5f, sun);
        z.fill(hem, -14 + xx, -98, 14 + xx, -91, 13, -59, -16, -55, -25, -83);
        z.fill(velvet, -15 + xx, -94, 11 + xx, -88, 10, -60, -13, -59, -20, -82);
        z.fill(cream, -3 + xx, -90, 10 + xx, -86, 8, -62, -5, -62);
        z.line(-14, -62, 11, -65, 6, hem); z.line(-15, -63, 10, -65, 2, sun); z.jewel(3, -65, 5, sun);
        z.pill(-25, -65, 17, 19, 4, hem); z.pill(-23, -63, 13, 15, 3, 0x99532b); z.line(-23, -57, -11, -57, 2, sun);
        float nx = xx + 5, ny = -110 + 1.1f * sway + crouch * 4;
        z.oval(xx, ny + 4, 23, 28, hem);
        z.fill(hem, xx - 16, ny, tail + 1, -76, tail - 6, -77, -26, -65, -4, -72, -2, ny);
        z.fill(0xdbc6c3, xx - 15, ny, tail + 4, -77, tail + 1, -75, -24, -68, -5, -76, -2, ny);
        z.fill(cream, xx - 13, ny, tail + 7, -78, -16, -78, xx, ny + 9);
        z.line(xx - 14, ny, tail + 6, -80, 2, 0xffffff);
        z.oval(nx, ny, 18, 20, hem); z.oval(nx + 1, ny, 16, 18, skin);
        z.fill(skin, nx + 9, ny - 5, nx + 20, ny + 4, nx + 12, ny + 8);
        z.oval(nx + 9, ny + 2, 2.6f, 4, hem); z.circle(nx + 10, ny + 1, 1, 0xf9f4d9);
        z.line(nx + 8, ny + 11, nx + 13, ny + 10, 1.3f, 0x7b3330);
        z.line(nx + 2, ny + 8, nx + 8, ny + 8, 2.6f, 0xf68268);
        z.fill(0xfff2cb, nx - 20, ny - 17, nx + 16, ny - 15, nx + 2, ny + 1, nx + 2, ny - 6, nx - 9, ny + 6, nx - 10, ny + 21, nx - 18, ny + 11);
        z.line(nx - 9, ny + 1, nx - 13, ny + 22, 3, 0xc59397); z.jewel(nx - 9, ny + 12, 4, sun);
        z.pose(x + dir * xx, h + ny - 12, dir, 1, (sway * 2 + u * 3 * stroll + 8 * crouch) * dir);
        // Wide wine-red hat. The trailing ribbon moves independently of the brim.
        z.oval(-4, -1, 49, 11, hem); z.oval(-4, -3, 45, 8, red);
        z.fill(hem, -34, -7, -20, -45, -31, -55, -2, -49, 24, -7);
        z.fill(velvet, -31, -8, -17, -45, -25, -52, -4, -46, 20, -7);
        z.fill(red, -15, -12, -8, -39, -4, -44, 19, -7);
        z.fill(0xee6d46, 0, -35, 17, -8, 10, -8);
        z.line(-28, -13, 16, -15, 6, hem); z.line(-25, -11, 18, -13, 2, sun);
        z.jewel(6, -15, 7, sun); z.jewel(6, -15, 4, 0x16c4b2); z.circle(5, -16, 1, cream);
        z.fill(cream, -23, -11, -40, -33, -47, -39, -43, -25, -33, -19); z.line(-22, -13, -41, -31, 1.5f, sun);
        z.arc(-4, -2, 45, 8, 0, 165, 2, sun);
        z.pose(x, h, dir, 1);
        z.fill(hem, xx - 18, -96, xx + 13, -89, xx + 18, -80, xx - 11, -77, xx - 28, -88);
        z.fill(red, xx - 18, -94, xx + 11, -88, xx + 16, -83, xx - 10, -80, xx - 24, -88); z.jewel(xx + 8, -84, 5, sun);
        float wx = 16 + 23 * lift - 14 * u * stroll, wy = -60 - 14 * lift + 3 * sway + crouch * 21;
        float elbow = xx - 3 - u * stroll * 6;
        z.line(xx - 11, -83, elbow, -62, 20, hem); z.line(xx - 11, -83, elbow, -62, 15, red);
        z.oval(xx - 11, -82, 11, 10, hem); z.oval(xx - 11, -83, 9, 8, red);
        z.line(elbow, -61, wx, wy, 17, hem, 1, 11); z.line(elbow, -61, wx, wy, 13, velvet, 1, 8);
        z.line(wx - 9, wy - 6, wx - 6, wy + 5, 4, sun);
        z.oval(wx, wy, 6, 5, hem); z.oval(wx + 1, wy, 5, 3, skin);
        z.pose();
        return v(x + dir * wx, h + wy);
    }
    void rpg()
    {
        flatView(0x875065); backdrop("Hesper");
        const int gold = 0xfac367, cream = 0xffedbf;
        var ui = art(-15); var z = art(-63);
        ui.grad(0, 295, 640, 65, 0x191320, 0x100c21, 0, .93f);
        ui.line(51, 345, 196, 345, 4, 0x1a1832); ui.line(51, 345, 197, 345, 1, gold);
        ui.pill(41, 328, 160, 13, 2, 0x15132a); ui.rect(45, 330, 153, 9, 0x52273c);
        ui.jewel(36, 329, 27, 0x241630); ui.jewel(36, 329, 24, gold); ui.jewel(36, 329, 21, 0x241630);
        ui.jewel(36, 329, 13, 0xda294c); ui.fill(0xfa9b74, 36, 316, 36, 329, 23, 329); ui.spark(33, 323, 4, cream);
        ui.pill(454, 312, 161, 35, 3, 0x22162c, .94f);
        for (int i = 0; i < 2; i++)
        {
            int y = 315 + i * 29;
            ui.line(451, y, 618, y, 1.4f, gold);
            ui.jewel(451, y, 4, cream); ui.jewel(618, y, 4, cream);
        }
        ui.apply();
        var hp = type(128, 315, "", 17, cream);
        var lifeBar = art(-14);
        var label = type(534, 328, "동의 대기", 17, cream);
        updateScene = () =>
        {
            float e = elapsed, t = now;
            bool fetch = act == "fetch_supplies";
            if (!fetch) e = -4;
            write(hp, $"HP   {state.hp} / 40");
            lifeBar.begin();
            float hpWidth = 153f * state.hp / 40;
            int tint = state.hp > 17 ? 0x48e2a8 : 0xc8324c;
            lifeBar.rect(45, 330, hpWidth, 9, tint);
            lifeBar.rect(45, 330, hpWidth, 2, 0xffefbc);
            lifeBar.apply();
            float f = fetch ? sm(.533f, 1.966f, e) : 0, back = fetch ? sm(2.506f, 4.018f, e) : 0;
            float open = sm(1.81f, 2.233f, e), grab = sm(2.08f, 2.388f, e), drop = sm(4.022f, 4.28f, e);
            float dist = f - back, x = 274 + 194 * dist, dir = fetch && e > .47f && e < 2.48f ? 1 : -1;
            float run = Sin(f * PI) + Sin(back * PI);
            float h = Min(1, sm(1.6f, 1.9f, e) - sm(2.18f, 2.43f, e) + sm(3.86f, 4.13f, e) - sm(4.20f, 4.62f, e));
            z.begin();
            var accept = fetch ? Sin(lin(0, .96f, e) * PI) : 0;
            Aster.knight(z, t, accept);
            Aster.supplyChest(z, open);
            var hand = medic(z, x, 289, t, dir, run, (f + back) * PI * 5, 1 - sm(.03f, .56f, e) + sm(1.67f, 1.93f, e) - sm(4.16f, 4.59f, e), h);
            if (fetch && open > .64f && state.used == 0)
            {
                V bottle = V.Lerp(v(534, 246), hand + v(dir * 4, 11), grab);
                float angle = lin(2.38f, 2.63f, e);
                if (angle > 0 && angle < 1) bottle = v(x + Cos(PI * angle) * 43, 223 + 26 * Sin(PI * angle));
                bottle = V.Lerp(bottle, v(220, 274), drop); Aster.potion(z, bottle.x, bottle.y, t);
            }
            if (!fetch && !done)
            {
                float u = Abs(Sin(t * 3));
                z.glow(hand.x - 13, hand.y - 7, 24 + u * 10, 24 + u * 10, 0x8fffba, .69f);
                z.spark(hand.x - 10, hand.y - 8, 7 + u * 4, 0xc8fddd);
            }
            if (state.heal >= 0)
            {
                float life = lin(0, 1.25f, t - state.heal);
                z.glow(139, 231, 74, 74, 0x6affac, .66f * (1 - life));
                for (int k = 0; k < 9; k++) z.spark(142 + 55 * Cos(k * 2.38f), 254 - 76 * life + 23 * Sin(k * 2.38f), 10 * (1 - life), 0xe6ffba);
            }
            for (int k = 0; k < 27; k++)
            {
                float u = Repeat(t * .22f + k * .41f, 1), dx = Repeat(k * 143.7f, 640) + 9 * Sin(t + k);
                float yy = 274 - 143 * u - 23 * (k % 3); float s = Sin(u * PI);
                z.glow(dx, yy, 6, 6, 0xffce55, s * .81f); z.circle(dx, yy, s * 1.4f, 0xfff9bd);
            }
            z.apply();
            listener = v(136, 130); speaker = v(x, 114 + h * 10 - 5 * run);
            write(label, state.used > 0 ? "물약 사용" : !fetch ? (done ? "치료 완료" : changed ? "치료 수락" : "동의 대기") : e < .87f ? "치료 거절" : done ? "물약 전달" : grab >= 1 ? "물약 운반" : "보급품 찾기");
        };
    }
}
