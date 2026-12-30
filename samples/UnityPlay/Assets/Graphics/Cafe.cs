using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Npc.Unity;
using Npc.Engine;
using Newtonsoft.Json;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;
using Q = UnityEngine.Quaternion;
using U = UnityEngine.Object;
using Rng = UnityEngine.Random;

public partial class Demo
{
    void cafe()
    {
        focus(v(-.12f, 1.068f, -.248f), 10.41f, 34, -15);
        lighting(51, 31, 0x785369, 0x232836, 0x916743);
        lamp(v(0, 2.89f, 2.663f), 4.9f, 0xffcc69, .27f);
        bistro();
        T machine = group(scene, v(-2.978f, 0, -.489f), -27);
        counter(machine, V.zero, 1.714f, .81f, 1.341f, 0x245c64, 0xf9d196);
        T m = group(machine, up * .81f);
        box(m, v(0, .136f, 0), v(1.59f, .269f, 1.173f), 0x117876, .083f);
        box(m, v(0, .285f, -.149f), v(1.412f, .081f, .832f), 0x403d43);
        for (int i = 0; i < 12; i++) box(m, v(-.608f + .111f * i, .329f, -.18f), v(.047f, .027f, .751f), 0xc8c4bb);
        box(m, v(0, .798f, .298f), v(1.584f, 1.165f, .597f), 0x239d98, .156f);
        box(m, v(0, 1.09f, .031f), v(1.678f, .591f, 1.146f), 0x38c8b8, .14f);
        box(m, v(0, 1.1f, -.534f), v(1.485f, .359f, .106f), 0xffdfa9, .048f);
        box(m, v(0, 1.361f, .038f), v(1.68f, .093f, .984f), 0x1c7a78);
        for (int j = -1; j <= 1; j += 2)
        {
            cyl(m, v(j * .47f, .761f, -.241f), .166f, .18f, 0x3c3641);
            rod(m, v(j * .448f, .73f, -.248f), v(j * .669f, .73f, -.639f), .041f, 0x773c32);
            cup(m, v(j * .44f, .34f, -.281f), cream, false, .855f);
            rot(cyl(m, v(j * .594f, 1.11f, -.601f), .095f, .105f, 0x25424d), 90);
            cup(m, v(j * .464f, 1.407f, .085f), cream, false, 1.04f);
        }
        rot(cyl(m, v(0, 1.11f, -.592f), .204f, .066f, 0x194751), 90);
        rot(cyl(m, v(0, 1.11f, -.633f), .165f, .037f, 0xfff1c4), 90);
        rod(m, v(0, 1.11f, -.657f), v(.087f, 1.212f, -.657f), .024f, 0xd53725);
        T light = orb(m, v(.327f, 1.107f, -.595f), .147f, lit(0x80ff6e));
        T kettle = group(machine, v(.243f, 2.212f, -.087f), -24, .81f);
        ball(kettle, up * .244f, v(.623f, .523f, .534f), 0xffa430);
        rot(hoop(kettle, v(-.226f, .325f, 0), .193f, .048f, walnut), 90);
        rod(kettle, v(.179f, .175f, 0), v(.523f, .521f, 0), .091f, 0xffb934, .64f);
        cyl(kettle, up * .479f, .196f, .096f, 0xd86627, .65f); orb(kettle, up * .552f, .121f, ink);
        T bad = alert(machine.TransformPoint(v(.543f, 2.891f, 0)));
        T[] steam = new T[7];
        for (int i = 0; i < steam.Length; i++) steam[i] = orb(machine, V.zero, .1f, lit(0xfff1ce));
        T basin = group(scene, v(2.448f, 0, -.861f), -12);
        counter(basin, V.zero, 2.192f, .85f, 1.353f, 0x338980, 0xffd491);
        box(basin, up * .861f, v(2.117f, .111f, 1.33f), 0xe5fff2, .052f);
        box(basin, up * .924f, v(1.888f, .044f, 1.115f), 0x17475d);
        box(basin, up * .956f, v(1.776f, .056f, 1.02f), 0x57ceec);
        for (int j = -1; j <= 1; j += 2)
        {
            float z = j * .585f;
            box(basin, v(0, .975f, z), v(2.095f, .153f, .16f), milk, .053f);
            box(basin, v(j * .964f, .975f, 0), v(.165f, .154f, 1.227f), milk, .046f);
        }
        T faucet = group(basin, v(.442f, .938f, .54f));
        cyl(faucet, up * .34f, .077f, .638f, 0xffb441);
        rod(faucet, up * .622f, v(0, .622f, -.397f), .074f, 0xffb441);
        cyl(faucet, v(0, .572f, -.397f), .079f, .162f, 0xfda437);
        T water = cyl(faucet, v(0, .266f, -.397f), .042f, .503f, lit(0xc6faff));
        T[] foam = new T[19];
        for (int i = 0; i < foam.Length; i++) foam[i] = orb(basin, V.zero, rng(.094f, .207f), lit(choose(0xc0eefa, 0xfffee7, 0xf2ffff)));
        box(basin, v(.702f, 1.018f, -.211f), v(.477f, .081f, .781f), 0xc68141);
        for (int j = 0; j < 5; j++) box(basin, v(.703f, 1.057f, -.541f + .16f * j), v(.436f, .022f, .063f), 0x935e40);
        T[] stack = new T[3];
        for (int i = 0; i < 3; i++) stack[i] = cup(basin, v(.696f, 1.044f + i * .145f, -.276f), milk, false, 1.086f, 25);
        var fx = stars(basin, v(.063f, 1.364f, -.122f), 8, .734f);
        Doll barista = person(v(), 0, 0xffefcf, 0x472940, 0x254e55, 0xffb386, 0, 1.082f, true);
        barista.look = 8; barista.mark.localPosition = up * 2.59f;
        var plate = cup(barista.hand[1], v(.07f, -.077f, -.119f), 0xffffe7, false, 1.07f);
        var icon = itemBar(0x412439, 0xffd477, "커피 추출", out var text, 162); iconMug(icon, 0x462339);
        icon.parent.localPosition = v(-223, -145);
        T order = group(hud, v(240, -145));
        pad(order, 0, -2, 126, 41, 0x4e2832, 17);
        pad(order, 0, 0, 126, 40, 0xffefc6, 17, -1);
        iconMug(group(order, v(-42, 0, -3)), 0x8c4932);
        var num = label(order, v(12, 1, -4), "0 / 3", 20, 0x6f352e);
        T a = alert(v(-1.17f, 2.825f, .19f), 0xf88a40, "?");
        actorFace = barista.head;
        show(barista.mark, !withVoice);
        updateScene = () =>
        {
            show(icon.parent, !settingsOpen);
            float e = elapsed;
            bool clean = act == "wash_cups";
            float back = state.resume < 0 ? 0 : sm(0, 1.59f, now - state.resume);
            float f = changed ? sm(.44f, 2.06f, e) * (1 - back) : 0;
            bool wash = clean && e >= 2.03f && !done;
            V pos = V.Lerp(v(-1.554f, 0, -.127f), v(1.643f, 0, .132f), f) + up * .005f;
            float yaw = Lerp(Lerp(38, -67, sm(.204f, .84f, e)) + 17 * sm(1.92f, 2.34f, e), 38, sm(.0f, .35f, back));
            float scrub = Sin(e * 15);
            barista.lean = clean && e < .43f ? 16 : 0;
            barista.roll = wash ? scrub * 4 : clean && e < .4f ? 12 : 0;
            barista.look = wash ? -14 : clean ? 10 : 1;
            barista.pose(now, pos, yaw, Sin(PI * f), wash ? .044f + .018f * scrub : 0);
            if (!clean && f < .1f)
            {
                barista.palm(0, v(-.42f, .973f, -.456f));
                barista.palm(1, v(.232f, 1.099f + .064f * Sin(now * 9), -.51f));
            }
            if (wash)
            {
                barista.palm(1, v(.198f, .997f + .127f * scrub, -.554f));
                barista.palm(0, v(-.178f, 1.065f - .124f * scrub, -.551f));
            }
            show(plate, wash); show(water, wash);
            show(bad, state.broken); show(a, !withVoice && clean && e < .51f);
            scale(bad, 1 + .126f * Abs(Sin(e * 8)));
            tint(light, lit(state.broken ? 0xff2727 : 0x87ff6c));
            for (int i = 0; i < steam.Length; i++)
            {
                float q = Repeat(.137f * i + now * 1.134f, 1);
                steam[i].localPosition = v(.462f + q * .292f + .079f * Sin(q * 6), 2.661f + .923f * q, -.027f);
                scale(steam[i], (.087f + q * .129f) * Sin(q * PI));
                show(steam[i], !state.broken && state.coffee < 2);
            }
            for (int i = 0; i < foam.Length; i++)
            {
                float q = Repeat(i * .617f + e * .946f, 1); float b = i * 2.468f;
                foam[i].localPosition = v(Cos(b) * .664f * (.57f + .43f * Cos(b * 3 + q)), 1.037f + q * q * .557f, Sin(b) * .362f * (.77f + .23f * Sin(q * 4 + b)));
                show(foam[i], wash && q < .94f);
            }
            for (int i = 0; i < 3; i++) show(stack[i], i < state.cups);
            fx(clean ? (e - 3.6f) * 1.13f : -1);
            write(num, state.cups + " / 3");
            write(text, state.resume >= 0 && back < 1 ? "추출대로" : !clean ? state.coffee == 2 ? "영업 완료" : "커피 추출" : e < 1.495f ? "주전자 고장" : done ? "세척 완료" : "컵 씻기");
        };
    }
}
