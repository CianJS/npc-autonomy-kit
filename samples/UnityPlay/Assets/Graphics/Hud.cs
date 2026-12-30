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
    Font font;
    TextMesh label(T parent, V p, string value, float px, int color, TextAnchor align = TextAnchor.MiddleCenter, bool bold = true)
    {
        if (!font) font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Arial" }, 60);
        var text = group(parent, p).gameObject.AddComponent<TextMesh>();
        text.font = font; text.fontSize = 60;
        text.color = col(color); text.anchor = align; text.alignment = TextAlignment.Center;
        text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        text.characterSize = 10 * px / 60;
        text.richText = false; text.text = value;
        var r = text.GetComponent<MeshRenderer>(); r.sharedMaterial = font.material; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
        return text;
    }
    T pad(T g, float x, float y, float w, float h, int c, float b = 6, float z = 0)
    {
        var a = box(g, v(x, y, z), v(w, h, 2 * b + .2f), lit(c), b);
        a.localScale = v(1, 1, .02f);
        return a;
    }
    T dot(T g, float x, float y, float radius, int c, float z = -1)
    {
        var xg = rot(cyl(g, v(x, y, z), radius, .1f, lit(c), 1, 36), 90);
        return xg;
    }
    static void write(TextMesh m, string s) { if (m.text != s) m.text = s; }
    void heart(T g, float x, float y, float r, int c)
    {
        for (int j = -1; j <= 1; j += 2) rot(pad(g, x + r * j * .31f, y, r, 1.55f * r, c, r * .48f, -2), 0, 0, -j * 42);
    }
    T pointer(T g, float y, int c)
    {
        T t = group(g, up * y);
        cyl(t, V.zero, .003f, .205f, lit(0x219395), 56, 4);
        cyl(t, up * .159f, .17f, .119f, lit(c), .021f, 4);
        return t;
    }
    void star(T g, float x, float y, float rad, int c)
    {
        rot(pad(g, x, y, rad * .46f, rad * 1.8f, c, rad * .16f, -3), 0, 0, 0);
        pad(g, x, y, rad * 1.8f, rad * .46f, c, rad * .16f, -3);
    }
    V screen(V world, float z = 0) { V pt = hud.InverseTransformPoint(world); return v(pt.x, pt.y, z); }
    T badge(V at, string line, int color = 0xffdb69, int ink = 0x43273d, int width = 160)
    {
        T g = group(hud, at);
        pad(g, 0, -2, width + 4, 38, ink, 14);
        pad(g, 0, 0, width, 36, color, 14, -1);
        label(g, v(0, 1, -3), line, 20, ink);
        return g;
    }
}
