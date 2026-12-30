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
    void bread(T g, V p, int kind, float r = 1)
    {
        T t = group(g, p, rng(-18, 18), r);
        if (kind == 0)
        {
            ball(t, up * .143f, v(.723f, .31f, .416f), 0xf5a539);
            for (int j = -1; j <= 1; j++) rot(ball(t, v(j * .16f, .281f, 0), v(.051f, .041f, .189f), 0xffdf80), 0, 24, -j * 12);
        }
        else if (kind == 1)
        {
            for (int j = -2; j <= 2; j++)
            {
                float f = .305f - Abs(j) * .061f;
                rot(ball(t, v(j * .119f, .12f - j * j * .01f, -.023f * j * j), v(f * .8f, f, f * 1.32f), j % 2 == 0 ? 0xe8852f : 0xfcb349), 0, j * 14);
            }
        }
        else
        {
            cyl(t, up * .11f, .236f, .22f, 0xffb85c);
            cyl(t, up * .139f, .24f, .044f, cream);
            cyl(t, up * .248f, .247f, .078f, milk);
            for (int j = 0; j < 6; j++)
            {
                float a = PI2 * j / 6;
                orb(t, v(.163f * Sin(a), .291f, .164f * Cos(a)), .131f, milk);
            }
            for (int j = -1; j <= 1; j++) ball(t, v(j * .098f, .37f, j == 0 ? -.08f : .035f), v(.129f, .17f, .138f), 0xf3313c, 12);
        }
    }
    void hanging(T p, V loc)
    {
        T g = group(p, loc); rod(g, up * .32f, up * 2.6f, .022f, 0x38243b);
        cyl(g, up * .256f, .112f, .233f, walnut);
        cyl(g, up * .098f, .401f, .284f, 0xbc403c, .302f);
        hoop(g, v(0, -.038f, 0), .393f, .029f, 0xffb63b);
        orb(g, v(0, -.073f, 0), .247f, lit(0xfff6c5));
        halo(g, V.zero, 1.2f, 1.2f, 0xffc457, .318f);
    }
    void bistro()
    {
        box(scene, v(0, -.24f, 0), v(18, .426f, 14), 0xb75d41, 0);
        for (int x = -8; x <= 8; x++) for (int z = -6; z <= 4; z++)
        {
            int c = (x + z) % 2 == 0 ? 0xffe2a8 : 0xfbc88f;
            box(scene, v(x, -.079f, z), v(.996f, .158f, .996f), c, .01f);
            rot(box(scene, v(x + .5f, .006f, z + .5f), v(.147f, .009f, .147f), 0xd98756, 0), 0, 45);
        }
        box(scene, v(0, 2.1f, 4.242f), v(18, 5, .33f), 0xffbd83);
        box(scene, v(-5.739f, 2.19f, -.74f), v(.21f, 4.68f, 10), 0xf79563);
        for (int j = -5; j < 7; j++)
        {
            box(scene, v(j, .802f, 4.012f), v(.977f, 1.636f, .131f), 0xb36939);
            box(scene, v(-5.6f, .815f, j), v(.131f, 1.625f, .965f), 0x8b493e);
        }
        box(scene, v(0, 1.678f, 4), v(17, .181f, .234f), 0x733d34);
        for (int s = 0; s < 2; s++)
        {
            T window = group(scene, v(-.89f + 3.4f * s, 2.242f, 3.83f));
            box(window, V.zero, v(3.49f, 2.81f, .23f), 0xb15a39);
            box(window, v(0, 0, -.128f), v(3.205f, 2.567f, .062f), lit(0xffeed3));
            for (int i = 0; i < 12; i++) orb(window, v(rng(-1.29f, 1.29f), rng(-.81f, -.19f), -.154f), rng(.33f, .64f), lit(choose(0xc1e586, 0x91d882, 0xffec97)));
            for (int x = -1; x <= 1; x++) box(window, v(x * 1.554f, 0, -.285f), v(.103f, 2.765f, .154f), cream);
            box(window, v(0, .235f, -.282f), v(3.275f, .096f, .16f), cream);
            box(window, v(0, -1.034f, -.32f), v(3.371f, .137f, .471f), 0xf69854);
        }
        for (int i = -6; i < 8; i++)
        {
            int c = i % 2 == 0 ? 0xfff1be : 0xee6047; float x = i * .505f + .25f;
            rot(box(scene, v(x, 3.496f, 3.412f), v(.506f, .16f, 1.31f), c), -23);
            box(scene, v(x, 3.123f, 2.803f), v(.506f, .443f, .196f), c, .091f);
            ball(scene, v(x, 2.948f, 2.816f), v(.499f, .29f, .18f), c);
        }
        for (int i = 0; i < 3; i++)
        {
            float y = 1.594f + i * .815f;
            box(scene, v(-4.12f, y, 3.671f), v(2.671f, .122f, .76f), 0x874234);
            for (int x = 0; x < 5; x++) jar(scene, v(-5.1f + x * .481f, y + .061f, 3.511f), choose(0xb35430, 0x216656, 0xda5041, 0xe78239), rng(.94f, 1.26f), 0x542534);
        }
        counter(scene, v(-.49f, 0, 2.737f), 9.867f, .951f, 1.272f, 0x438577, 0x924a29);
        for (int i = 0; i < 4; i++)
        {
            box(scene, v(-2.1f + i * 1.63f, 1.008f, 2.668f), v(1.46f, .112f, .909f), 0xe2a65f);
            for (int j = 0; j < 4; j++) bread(scene, v(-2.46f + i * 1.63f + j % 2 * .673f, 1.06f, 2.437f + .45f * (j / 2)), i % 3, .832f);
        }
        plant(scene, v(-3.268f, .957f, 2.859f), 1.238f, cream);
        plant(scene, v(3.798f, .957f, 2.824f), 1.04f, 0xeb7153);
        for (int i = -2; i < 3; i++) hanging(scene, v(i * 2.774f, 2.946f, 1.97f));
        for (int j = 0; j < 2; j++)
        {
            float x = 4.868f + j * .97f;
            plant(scene, v(x, 0, 1.677f), 1.736f, 0xd86140);
        }
        T table = group(scene, v(4.53f, 0, -1.424f));
        shadow(table, V.zero, 2.4f, 1.98f); cyl(table, up * .45f, .152f, .92f, wood);
        cyl(table, up * .89f, .826f, .145f, 0xe39054); hoop(table, up * .879f, .811f, .024f, cream);
        cup(table, v(-.256f, .967f, -.226f), cream, true);
        bread(table, v(.143f, .97f, .175f), 2);
        plant(scene, v(4.44f, 0, -3.25f), 1.471f, 0xfda23d);
        var patron = person(v(4.655f, .107f, -.292f), 26, 0xff922d, 0x9c4630, 0x846280, 0xffb386, 5, .90f);
        patron.look = 5;
        otherFace = patron.head;
        shadow(scene, v(-.12f, .002f, 1.969f), 13.5f, 1.942f, .392f);
        shadow(scene, v(-.62f, .002f, -3.039f), 9.337f, 2.674f, .442f);
        shadow(scene, v(-4.241f, .002f, -.494f), 3.57f, 7.656f, .31f);
        T bar = group(scene, v(-1.23f, 0, -3.477f));
        counter(bar, V.zero, 7.133f, 1.049f, 1.154f, 0x317372, 0x955032);
        planks(bar, up * 1.096f, 7.253f, .088f, 1.19f, 0xd77540, 4, 0xde8042);
        for (int i = 0; i < 3; i++)
        {
            cyl(bar, v(-.521f + i * 1.006f, 1.19f, .013f), .408f, .082f, cream);
            bread(bar, v(-.521f + i * 1.006f, 1.228f, .013f), i, 1.1f);
        }
        T till = group(bar, v(-1.738f, 1.144f, .086f));
        box(till, up * .138f, v(1.203f, .279f, .671f), 0xffcd8c);
        rot(box(till, v(0, .38f, 0), v(1.087f, .29f, .591f), 0x3c4944), -16);
        for (int j = 0; j < 2; j++) for (int i = 0; i < 6; i++) box(till, v(-.39f + .151f * i, .457f + .035f * j, -.297f + j * .112f), v(.103f, .091f, .102f), i == 5 ? rose : cream);
        box(till, v(0, .679f, .202f), v(1.122f, .346f, .156f), 0x173640);
        label(till, v(0, .696f, .11f), "6.50", .271f, 0xa4ffb4);
        plant(bar, v(-2.954f, 1.151f, .06f), 1.001f, cream);
        plant(bar, v(2.876f, 1.151f, -.083f), 1.14f, 0xffd18b);
    }
}
