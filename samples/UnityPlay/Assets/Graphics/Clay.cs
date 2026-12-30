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
    const float PI2 = 2 * PI;
    static V v(float x = 0, float y = 0, float z = 0) => new V(x, y, z);
    static V up => V.up;
    static V right => V.right;
    static V front => V.back;
    static float sm(float lo, float hi, float time) => SmoothStep(0, 1, Mathf.InverseLerp(lo, hi, time));
    static float lin(float lo, float hi, float time) => Mathf.InverseLerp(lo, hi, time);
    static float rng(float lo, float hi) => Rng.Range(lo, hi);
    static int choose(params int[] c) => c[Rng.Range(0, c.Length)];
    static Color col(int c, float a = 1) => new Color(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f, a);
    static int lit(int c) => c | 0x1000000;
    static T group(T parent, V p = default, float yaw = 0, float scale = 1)
    {
        T g = new GameObject("part").transform;
        g.SetParent(parent, false);
        g.localPosition = p;
        if (yaw != 0) g.localRotation = Q.Euler(0, yaw, 0);
        if (scale != 1) g.localScale = V.one * scale;
        return g;
    }
    static T rot(T g, float pitch, float yaw = 0, float roll = 0) { g.localRotation = Q.Euler(pitch, yaw, roll); return g; }
    static void show(T g, bool b) { if (g.gameObject.activeSelf != b) g.gameObject.SetActive(b); }
    static void scale(T g, float k) { g.localScale = V.one * Max(.0001f, k); }
    readonly Dictionary<int, Material> mats = new();
    readonly Dictionary<(int, float, float), Material> alphas = new();
    readonly Dictionary<string, Mesh> meshes = new();
    Material material(int c)
    {
        if (mats.TryGetValue(c, out var m)) return m;
        m = new Material(Resources.Load<Shader>("Clay"));
        m.color = col(c); m.SetFloat("_Flat", (c >> 24) & 1); mats[c] = m; return m;
    }
    Mesh mesh(string key, Func<Mesh> make)
    {
        if (!meshes.TryGetValue(key, out var m)) { m = make(); m.name = key; meshes[key] = m; }
        return m;
    }
    T piece(T parent, V p, V size, Mesh m, int c, bool shadows = true)
    {
        T t = group(parent, p); t.localScale = size;
        t.gameObject.AddComponent<MeshFilter>().sharedMesh = m;
        var r = t.gameObject.AddComponent<MeshRenderer>(); r.sharedMaterial = material(c);
        r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        if (!shadows || c >= 0x1000000) r.shadowCastingMode = ShadowCastingMode.Off;
        return t;
    }
    void tint(T t, int c) { t.GetComponent<MeshRenderer>().sharedMaterial = material(c); }
    static Mesh geo(List<V> verts, List<V> norms, List<int> faces)
    {
        var m = new Mesh(); m.SetVertices(verts); m.SetTriangles(faces, 0);
        if (norms == null) m.RecalculateNormals(); else m.SetNormals(norms);
        m.RecalculateBounds(); return m;
    }
    static Mesh rounded(V size, float b)
    {
        var vs = new List<V>(); var ns = new List<V>(); var ts = new List<int>();
        V half = size * .5f, core = half - V.one * b;
        for (int f = 0; f < 6; f++)
        {
            int a = f / 2, i = (a + 1) % 3, j = (a + 2) % 3; float sign = f % 2 == 0 ? 1 : -1;
            int n = b <= 0 ? 2 : 6;
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                V u = V.zero; u[a] = sign * half[a];
                u[i] = (x < n / 2 ? -1 : 1) * (half[i] - Min(x, n - 1 - x) * b * .5f);
                u[j] = sign * (y < n / 2 ? -1 : 1) * (half[j] - Min(y, n - 1 - y) * b * .5f);
                V c = V.Max(-core, V.Min(core, u)), normal = (u - c).normalized;
                if (b == 0) normal[a] = sign;
                int k = vs.Count; vs.Add(c + normal * b); ns.Add(normal);
                if (x > 0 && y > 0) ts.AddRange(new[] { k - 1 - n, k - n, k, k - 1 - n, k, k - 1 });
            }
        }
        return geo(vs, ns, ts);
    }
    T box(T g, V p, V size, int c, float b = .035f)
    {
        if (b <= 0) return piece(g, p, size, mesh("cube", () => rounded(V.one, 0)), c);
        b = Min(b, .499f * Min(size.x, Min(size.y, size.z)));
        return piece(g, p, V.one, mesh($"b{size.x}/{size.y}/{size.z}/{b}", () => rounded(size, b)), c);
    }
    static Mesh lathe(int steps, List<Vector2> path, bool flat = false)
    {
        var vs = new List<V>(); var ns = new List<V>(); var ts = new List<int>();
        for (int j = 0; j < path.Count; j++)
        {
            var a = path[j]; var tangent = (path[Min(j + 1, path.Count - 1)] - path[Max(0, j - 1)]).normalized;
            for (int x = 0; x < steps; x++)
            {
                float angle = PI2 * x / steps;
                V h = v(Cos(angle), 0, Sin(angle));
                int k = vs.Count;
                vs.Add(h * a.x + up * a.y);
                ns.Add(h * tangent.y - up * tangent.x);
                if (j > 0)
                {
                    int w = x == steps - 1 ? k + 1 - steps : k + 1;
                    ts.AddRange(new[] { k - steps, k, w, w, w - steps, k - steps });
                }
            }
        }
        if (flat)
        {
            var dup = new List<V>(); var idx = new List<int>();
            foreach (int i in ts) { idx.Add(dup.Count); dup.Add(vs[i]); }
            return geo(dup, null, idx);
        }
        return geo(vs, ns, ts);
    }
    T ball(T g, V p, V size, int c, int n = 18, bool flat = false)
    {
        return piece(g, p, size, mesh($"o{n}_{flat}", () =>
        {
            var path = new List<Vector2>();
            for (int k = 0; k <= n / 2; k++) { float phi = (k / (float)(n / 2) - .5f) * PI; path.Add(new Vector2(.5f * Cos(phi), .5f * Sin(phi))); }
            return lathe(n, path, flat);
        }), c);
    }
    T orb(T g, V p, float diameter, int c, int n = 16) => ball(g, p, V.one * diameter, c, n);
    T cyl(T g, V p, float radius, float h, int c, float top = 1, int n = 20, bool flat = false)
    {
        return piece(g, p, v(radius, h, radius), mesh($"c{top}_{n}_{flat}", () => lathe(n, new List<Vector2>{
            new(0,-.5f),new(1,-.5f),new(1,-.5f),new(top,.5f),new(top,.5f),new(0,.5f)}, flat)), c);
    }
    T hoop(T g, V p, float radius, float tube, int c, int n = 32)
    {
        float k = tube / radius;
        return piece(g, p, V.one * radius, mesh($"h{n}/{k}", () =>
        {
            var path = new List<Vector2>();
            for (int j = 0; j <= 10; j++) { float phi = (float)j / 10 * PI2; path.Add(new Vector2(1 + k * Cos(phi), k * Sin(phi))); }
            return lathe(n, path);
        }), c);
    }
    static T span(T t, V a, V b, float radius)
    {
        t.localPosition = (a + b) * .5f;
        t.localRotation = Q.FromToRotation(up, b - a);
        t.localScale = v(radius, (b - a).magnitude, radius);
        return t;
    }
    T rod(T g, V a, V b, float radius, int c, float top = 1, int n = 12) => span(cyl(g, V.zero, radius, 1, c, top, n), a, b, radius);
    T slat(T g, V a, V b, float width, float depth, int c, float bevel = .02f)
    {
        T t = box(g, (a + b) * .5f, v(width, (b - a).magnitude, depth), c, bevel);
        t.localRotation = Q.FromToRotation(up, b - a); return t;
    }
    T halo(T g, V p, float width, float height, int c, float opacity, float curve = 2, bool floor = false)
    {
        var key = (c, opacity, curve);
        if (!alphas.TryGetValue(key, out var mat))
        {
            mat = new Material(Resources.Load<Shader>("Halo")); mat.color = col(c, opacity); mat.SetFloat("_Curve", curve); alphas[key] = mat;
        }
        var m = mesh("Quad", () => new Mesh
        {
            vertices = new V[] { v(-.5f, -.5f), v(-.5f, .5f), v(.5f, .5f), v(.5f, -.5f) },
            uv = new Vector2[] { new(0, 0), new(0, 1), new(1, 1), new(1, 0) },
            triangles = new[] { 0, 1, 2, 0, 2, 3 }
        });
        T t = piece(g, p, v(width, height, 1), m, lit(0), false);
        t.GetComponent<MeshRenderer>().sharedMaterial = mat;
        t.rotation = floor ? Q.Euler(90, 0, 0) : cam.transform.rotation;
        return t;
    }
    T shadow(T g, V p, float size, float depth, float strength = .50f) => halo(g, p + up * .012f, size, depth, 0x301831, strength, 1.5f, true);
    Vector4[] bulbs = new Vector4[6], glows = new Vector4[6];
    int idx;
    int lamp(V pos, float range, int c, float k = 1)
    {
        int i = idx++; bulbs[i] = new Vector4(pos.x, pos.y, pos.z, 1 / (range * range));
        glows[i] = (Vector4)col(c) * k; return i;
    }
    void focus(V pivot, float width, float pitch, float yaw, int bg = 0x88d5f2)
    {
        float height = 360;
        cam.orthographic = true; cam.orthographicSize = width * height / 1280;
        cam.transform.rotation = Q.Euler(pitch, yaw, 0);
        float offset = width * (height - 360) / 1280;
        cam.transform.position = pivot - cam.transform.forward * 25 - cam.transform.up * offset;
        cam.nearClipPlane = .1f; cam.farClipPlane = 70;
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = col(bg);
        hud = group(cam.transform, v(0, offset, 5), 0, width / 640);
    }
    void lighting(float angle, float yaw, int ambient, int sky, int key, int haze = 0xffffff, float amount = 0, V gradient = default, float offset = 0)
    {
        sun.transform.rotation = Q.Euler(angle, yaw, 0);
        Shader.SetGlobalVector("_Moon", col(ambient)); Shader.SetGlobalVector("_Sky", col(sky));
        Shader.SetGlobalVector("_Warm", col(key)); Shader.SetGlobalVector("_Haze", col(haze, amount));
        Shader.SetGlobalVector("_FogParams", new Vector4(gradient.x, gradient.y, gradient.z, offset));
    }
}
