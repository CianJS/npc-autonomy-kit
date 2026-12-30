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
    Action<float> fire(T parent, V at, float k, int tint = 0xff7734)
    {
        T g = group(parent, at, 0, k);
        var flames = new T[6]; var embers = new T[8];
        for (int j = 0; j < flames.Length; j++)
        {
            T a = flames[j] = group(g);
            cyl(a, up * .236f, .173f, .443f, lit(j % 2 == 0 ? tint : 0xffb436), .056f, 7);
            orb(a, up * .087f, .327f, lit(j % 2 == 0 ? tint : 0xffc445), 10);
        }
        for (int j = 0; j < embers.Length; j++) embers[j] = orb(g, V.zero, .053f, lit(0xffdf73), 6);
        T glow = halo(g, v(0, .354f, -.041f), 2.095f, 2.458f, tint, .453f);
        return time =>
        {
            for (int i = 0; i < flames.Length; i++)
            {
                float a = i * 2.397f;
                flames[i].localPosition = v(Cos(a) * .139f, .057f, Sin(a) * .112f);
                flames[i].localScale = v(.936f, 1.179f + .652f * Sin(time * 8 + a) + .158f * Sin(time * 17 + a), .976f);
                rot(flames[i], 0, 0, Cos(time * 6 + i) * 16);
            }
            for (int j = 0; j < embers.Length; j++)
            {
                float f = Repeat(j * .6256f + time * .764f, 1);
                embers[j].localPosition = v(.212f * Sin(j * 5 + f * 4), .23f + f * 1.248f, Cos(j * 6) * .21f);
                scale(embers[j], .052f * (1 - f * .73f));
            }
            glow.localScale = v(2.095f + Sin(8 * time) * .135f, 2.429f, 1);
        };
    }
    T crystal(T parent, V at, float k, int c)
    {
        T g = group(parent, at, 0, k);
        cyl(g, up * .331f, .149f, .673f, c, 1.643f, 5, true);
        cyl(g, up * .838f, .244f, .348f, c, .02f, 5, true);
        rod(g, v(.243f, .669f, 0), up * 1.012f, .018f, lit(0xeaffff), .59f, 6);
        return g;
    }
    T potion(T g, V at, float scale = 1, int liquid = 0x64eee4)
    {
        T b = group(g, at, 0, scale);
        orb(b, up * .183f, .394f, lit(liquid));
        cyl(b, up * .37f, .096f, .124f, 0xc7f9ff);
        cyl(b, up * .411f, .121f, .064f, 0xffca4b);
        cyl(b, up * .491f, .078f, .109f, 0xc27434, 1.15f);
        orb(b, v(-.057f, .282f, -.144f), .091f, lit(cream), 10);
        halo(b, up * .147f, .893f, .893f, liquid, .29f);
        return b;
    }
}
