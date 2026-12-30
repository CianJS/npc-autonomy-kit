using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    void court()
    {
        const int chalk = 0xfff6dc, lapis = 0x124196, navy = 0x071436;
        const float radius = 3.14f;
        T floor = group(scene);
        box(floor, v(0, -.19f, 0), v(23, .3f, 18), lapis, 0);
        for (int j = -18; j <= 18; j++)
        {
            float z = j * .24f; float len = 1.76f;
            for (int i = -5; i <= 5; i++)
            {
                float x = i * len + (j % 3) * .42f;
                int c = choose(0xfece88, 0xf8c380, 0xeeb274, 0xe8aa6b, 0xecb16c, 0xfbd099, 0xf1b56b);
                box(floor, v(x, -.037f, z), v(len - .008f, .071f, .237f), c, 0);
                if (j % 3 == 1) box(floor, v(x + .2f, .001f, z + .07f), v(.544f, .002f, .01f), 0xe6a55f, 0);
            }
        }
        box(floor, v(7.7f, .023f, 0), v(2.8f, .028f, 9), lapis, 0);
        for (int j = -1; j <= 1; j += 2)
        {
            box(floor, v(0, .029f, j * 4.12f), v(20, .037f, .7f), lapis, 0);
            box(floor, v(0, .055f, j * 3.76f), v(16, .01f, .054f), chalk, 0);
            box(floor, v(4.8f, .015f, j * 1.72f), v(3.23f, .025f, .065f), chalk, 0);
            for (int i = 0; i < 4; i++) box(floor, v(4.12f + i * .45f, .024f, j * 1.84f), v(.048f, .021f, .21f), chalk, 0);
        }
        box(floor, v(4.86f, .012f, 0), v(3.13f, .014f, 3.39f), 0x1651ac, 0);
        box(floor, v(6.304f, .052f, 0), v(.051f, .012f, 7.55f), chalk, 0);
        box(floor, v(3.259f, .029f, 0), v(.063f, .025f, 3.48f), chalk, 0);
        hoop(floor, v(3.25f, .044f, 0), 1.26f, .026f, chalk, 48);
        for (int i = -24; i < 24; i++)
        {
            float a = i * PI / 48, b = (i + 1) * PI / 48;
            rod(floor, v(4.72f - Cos(a) * 4.15f, .038f, Sin(a) * radius), v(4.72f - Cos(b) * 4.15f, .038f, Sin(b) * radius), .026f, chalk);
            if (i % 2 == 0) rod(floor, v(4.72f - Cos(a), .046f, Sin(a)), v(4.72f - Cos(b), .046f, Sin(b)), .023f, chalk);
        }
        box(scene, v(-4.727f, .02f, 0), v(.059f, .025f, 7.54f), chalk, 0);
        cyl(scene, v(-4.727f, .031f, 0), 1.514f, .018f, lapis, 1, 60);
        hoop(scene, v(-4.727f, .056f, 0), 1.506f, .028f, chalk, 60);
        for (int j = -1; j <= 1; j += 2)
        {
            var monogram = group(scene, v(-4.72f, .05f, .30f * j), j > 0 ? -32 : 148);
            for (int k = 0; k < 3; k++) box(monogram, v(.15f * k, .018f, k * .25f), v(1.94f - .47f * k, .022f, .182f), k == 0 ? 0xf34e24 : chalk, 0);
        }
        // Courtside seats and the LED ribbon.
        for (int j = 0; j < 4; j++)
        {
            float z = 5.07f + j * .635f, y = .43f + j * .36f;
            box(scene, v(0, y - .25f, z + .15f), v(21, .7f, .8f), navy, 0);
            for (int i = 0; i < 30; i++)
            {
                var g = group(scene, v(i * .626f - 9 + .17f * (j % 2), y, z), rng(-20, 20), rng(.81f, 1.08f));
                int cloth = choose(0x0c193c, 0x1f4191, 0x28367a, 0x28345a, 0x263771, 0x74a3dd, 0x852932, 0x2b3675);
                var coat = cyl(g, up * .421f, .161f, .555f, cloth, 1.35f, 8, true);
                coat.localScale = v(.187f, .548f, .143f);
                ball(g, up * .816f, v(.274f, .351f, .287f), choose(0x7a4a3e, 0xc18360, 0x623733, 0x92584a), 8, true);
                ball(g, v(0, .916f, .033f), v(.312f, .23f, .309f), 0x111531, 8, true);
                if (i % 4 == 2) rod(g, v(-.19f, .58f, 0), v(-.34f, 1.17f, -.11f), .064f, cloth, .65f);
            }
        }
        for (int i = -4; i < 5; i++)
        {
            float x = 2.47f * i;
            box(scene, v(x, .51f, 4.27f), v(2.459f, 1.02f, .18f), navy, 0);
            box(scene, v(x, .51f, 4.152f), v(2.4f, .84f, .071f), lit(i % 2 == 1 ? 0x142a5a : 0x0b234c), 0);
            for (int j = -1; j <= 1; j += 2)
                box(scene, v(x, .54f + .36f * j, 4.101f), v(2.4f, .033f, .03f), lit(0x469df4), 0);
            for (int k = 0; k < 3; k++)
                rot(box(scene, v(x - .91f + k * .183f, .49f, 4.089f), v(.11f, .415f, .063f), lit(k == 0 ? 0xffffff : 0x3ea9ff), 0), 0, 0, -24);
            for (int k = 0; k < 7; k++)
                rot(box(scene, v(x - .218f + k * .198f, .509f, 4.084f), v(.12f, .094f + .275f * Abs(Sin(.991f * k + i)), .061f), lit(k == 0 ? 0x5587c6 : 0x2467b3), 0), 0, 0, -24);
        }
        T stand = group(scene, v(6.37f, 0, .25f), 51);
        box(stand, up * 1.388f, v(.255f, 2.78f, .23f), navy, 0);
        box(stand, up * .817f, v(.67f, 1.638f, .632f), lapis, .07f);
        slat(stand, v(0, 1.915f, 0), v(0, 3.822f, -1.389f), .158f, .21f, 0x24365c);
        box(stand, v(0, 3.571f, -1.036f), v(2.01f, 1.36f, .19f), navy, .035f);
        box(stand, v(0, 3.57f, -1.139f), v(1.89f, 1.23f, .062f), 0xc9e3ff, .022f);
        box(stand, v(0, 3.524f, -1.183f), v(.95f, .69f, .047f), lapis, 0);
        box(stand, v(0, 3.542f, -1.229f), v(.83f, .574f, .044f), 0xe7f6fc, 0);
        box(stand, v(0, 3.136f, -1.275f), v(.28f, .126f, .325f), 0xc82720, 0);
        var rim = group(stand, v(0, 3.173f, -1.759f));
        hoop(rim, V.zero, .418f, .043f, 0xff350e);
        hoopCenter = rim.position;
        for (int j = 0; j < 15; j++)
        {
            float an = j * PI2 / 15;
            for (int i = -1; i <= 1; i += 2)
                rod(rim, v(Cos(an) * .411f, 0, Sin(an) * .411f), v(Cos(an + i * .85f) * .24f, -.59f, Sin(an + i * .85f) * .24f), .012f, lit(0xf9fdff));
        }
        hoop(rim, v(0, -.59f, 0), .24f, .016f, 0xffffff);
    }
}
