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
    const int cream = 0xfff2cf, milk = 0xfff6e4, lemon = 0xffce49, wood = 0xb9693d, walnut = 0x683844, rose = 0xf86367, teal = 0x32c4bd, ink = 0x26223c;
    T cup(T g, V p, int c = milk, bool filled = false, float k = 1, float yaw = 0)
    {
        T t = group(g, p, yaw, k);
        cyl(t, up * .122f, .129f, .229f, c, 1.26f);
        hoop(t, up * .241f, .151f, .022f, c);
        cyl(t, up * .241f, .132f, .011f, filled ? 0x602d20 : 0xd5c0aa);
        if (filled)
        {
            ball(t, v(.01f, .25f, 0), v(.123f, .017f, .146f), cream);
            ball(t, v(-.02f, .253f, .021f), v(.103f, .016f, .067f), 0xa15837);
        }
        rot(hoop(t, v(.165f, .143f, 0), .078f, .025f, c, 16), 90);
        return t;
    }
    T plant(T g, V p, float k = 1, int color = 0xdb6948, bool light = false)
    {
        T t = group(g, p, 0, k);
        shadow(t, V.zero, .86f, .76f, .4f);
        cyl(t, up * .214f, .206f, .42f, color, 1.39f);
        cyl(t, up * .365f, .306f, .11f, color);
        cyl(t, up * .42f, .257f, .026f, 0x6d3441);
        hoop(t, up * .232f, .251f, .018f, 0xffd590);
        for (int i = 0; i < 11; i++)
        {
            float a = i * 137.51f;
            T leaf = group(t, v(0, .409f, 0), a);
            float f = .21f + .23f * i / 11;
            rot(ball(leaf, v(0, f, -(.20f - .013f * i)), v(.168f, f * 2.521f, .132f), light ? choose(0xc9e66a, 0x4bce89, 0x279579) : choose(0x10766a, 0x308e52, 0xa2c74c, 0x4fba6e), 10), -68 + i * 5);
        }
        return t;
    }
    T spark(T g, V p, float r, int c = 0xfff5a6)
    {
        T a = group(g, p); a.rotation = cam.transform.rotation;
        ball(a, V.zero, v(r * .32f, r * 2, r * .31f), lit(c), 8, true);
        ball(a, V.zero, v(r * 1.56f, r * .32f, r * .31f), lit(c), 8, true); return a;
    }
    Action<float> stars(T root, V p, int count, float range, int color = 0xfff3aa)
    {
        T[] a = new T[count]; V[] vel = new V[count];
        for (int i = 0; i < count; i++)
        {
            float k = i * 2.4f;
            vel[i] = v(Cos(k) * range, (.55f + Sin(k) * .55f) * range, Sin(k) * range * .35f);
            a[i] = spark(root, p, rng(.083f, .182f), color);
        }
        return t =>
        {
            for (int i = 0; i < count; i++)
            {
                float f = lin(0, 1, t - i * .045f);
                show(a[i], f > 0 && f < 1);
                a[i].localPosition = p + vel[i] * (.5f + .6f * f) + up * f * .53f;
                scale(a[i], Sin(f * PI));
            }
        };
    }
    T alert(V world, int color = 0xff613f, string text = "!")
    {
        var a = group(hud, screen(world, -4));
        rot(pad(a, 0, -12, 12, 12, 0xfff6d6, 1), 0, 0, 45);
        dot(a, 0, 0, 16, 0xfff6d6, -1); dot(a, 0, 0, 13, color, -2);
        label(a, v(0, 2, -3), text, 20, 0xffffff);
        return a;
    }
    T jar(T g, V p, int c, float k = 1, int lid = 0xd39868)
    {
        T a = group(g, p, 0, k);
        cyl(a, up * .229f, .173f, .44f, c); cyl(a, up * .462f, .185f, .07f, lid);
        cyl(a, up * .209f, .177f, .143f, cream);
        ball(a, v(0, .204f, -.178f), v(.084f, .087f, .014f), c);
        return a;
    }
    T planks(T g, V at, float w, float h, float dep, int color, int boards = 5, int edge = 0)
    {
        var t = group(g, at);
        float q = dep / boards;
        for (int j = 0; j < boards; j++) box(t, v(0, 0, -dep * .5f + q * (j + .5f)), v(w, h, q - .012f), j % 2 == 0 || edge == 0 ? color : edge, .022f);
        return t;
    }
    T counter(T g, V p, float w, float h, float dep, int color, int top)
    {
        T a = group(g, p);
        shadow(a, V.zero, w * 1.34f, dep * 1.67f);
        box(a, up * (h * .5f), v(w - .09f, h - .1f, dep - .045f), color, .07f);
        box(a, up * (h - .059f), v(w, .12f, dep), top, .038f);
        box(a, up * .084f, v(w - .025f, .154f, dep - .017f), walnut, .024f);
        int n = Max(1, (int)(w / .85f));
        for (int i = 0; i < n; i++)
        {
            float x = -w * .5f + w * (i + .5f) / n;
            box(a, v(x, h * .5f, -dep * .5f), v(w / n - .09f, h - .415f, .051f), color);
            box(a, v(x, h * .69f, -dep * .5f - .05f), v(.221f, .048f, .066f), 0xf8b451);
        }
        return a;
    }
    T itemBar(int tint, int accent, string name, out TextMesh status, int width = 156)
    {
        T a = group(hud, v(-304 + width * .5f, 145, 0));
        pad(a, 1, -2, width + 3, 43, 0x331f34, 18);
        pad(a, 0, 0, width, 42, tint, 18, -1);
        dot(a, -width * .5f + 22, 0, 17, accent, -2);
        status = label(a, v(17, 1, -4), name, 19, cream);
        return group(a, v(-width * .5f + 22, 0, -3));
    }
    void iconMug(T g, int c)
    {
        pad(g, -2, -1, 15, 12, c, 4, -1);
        for (int i = 0; i < 2; i++) rot(pad(g, -6 + 6 * i, 8, 2, 5, c, 1, -1), 0, 0, 17);
        pad(g, 0, -9, 21, 2, c, 1, -1); dot(g, 6, -1, 5, c, -1); dot(g, 6, -1, 2, cream, -2);
    }
}
