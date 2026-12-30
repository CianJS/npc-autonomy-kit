using System.Collections.Generic;
using UnityEngine.Rendering;
using UV = UnityEngine.Vector2;
using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    readonly List<Sheet> pages = new();
    V speaker, listener;
    static V xy(float x, float y) => v(x - 320, 180 - y);
    void flatView(int color)
    {
        focus(v(), 10, 0, 0, color);
        lighting(30, 0, 0xffffff, 0, 0);
    }
    void resetLayers()
    {
        foreach (var s in pages) s.cleanup();
        pages.Clear(); speaker = listener = default;
    }
    Sheet art(int order = -20, string picture = null)
    {
        var f = new Sheet(group(hud), order, picture);
        pages.Add(f); return f;
    }
    void backdrop(string resource)
    {
        var b = art(-300, resource); b.rect(0, 0, 640, 360, 0xffffff); b.apply();
    }
    TextMesh type(float x, float y, string value, float size, int c, TextAnchor align = TextAnchor.MiddleCenter,
        int order = 0, bool bold = true)
    {
        var m = label(hud, xy(x, y), value, size, c, align, bold);
        m.GetComponent<MeshRenderer>().sortingOrder = order;
        return m;
    }
    static void at(TextMesh m, float x, float y) => m.transform.localPosition = xy(x, y);
    // Orthographic, camera-local triangle layers. Static scenery is uploaded once.
    sealed class Sheet
    {
        readonly List<V> verts = new(4096);
        readonly List<Color32> colors = new(4096);
        readonly List<UV> uvs = new(4096);
        readonly List<int> tris = new(8192);
        readonly Material ink;
        readonly Mesh m;
        public readonly T root;
        readonly bool textured;
        float tx, ty, a = 1, b, c, d = 1;
        public Sheet(T parent, int order, string picture)
        {
            root = parent;
            ink = new Material(Resources.Load<Shader>("Illustrated"));
            if (picture != null)
            {
                var tex = Resources.Load<Texture2D>(picture);
                if (!tex) throw new Exception("No background " + picture);
                ink.mainTexture = tex; textured = true;
            }
            m = new Mesh { indexFormat = IndexFormat.UInt32 }; m.MarkDynamic();
            root.gameObject.AddComponent<MeshFilter>().sharedMesh = m;
            var r = root.gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterial = ink; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            r.sortingOrder = order; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }
        public void cleanup() { Destroy(m); Destroy(ink); }
        public void pose(float x = 0, float y = 0, float sx = 1, float sy = 1, float degrees = 0)
        {
            float r = degrees * Deg2Rad, co = Cos(r), si = Sin(r); tx = x; ty = y;
            a = sx * co; b = sx * si; c = -sy * si; d = sy * co;
        }
        public void begin()
        {
            verts.Clear(); colors.Clear(); tris.Clear(); uvs.Clear(); pose();
        }
        public void apply()
        {
            m.Clear(false); m.SetVertices(verts); m.SetColors(colors);
            if (textured) m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0, false);
            m.bounds = new Bounds(V.zero, v(1300, 800, 8));
        }
        static Color32 paint(int n, float alpha = 1) => new Color32((byte)(n >> 16), (byte)(n >> 8), (byte)n, (byte)Clamp(RoundToInt(alpha * 255), 0, 255));
        void pt(float x, float y, Color32 color)
        {
            verts.Add(xy(tx + x * a + y * c, ty + x * b + y * d)); colors.Add(color);
            if (textured) uvs.Add(new UV(x / 640f, 1 - y / 360f));
        }
        void tri(int i, int j, int k) { tris.Add(i); tris.Add(j); tris.Add(k); }
        void pair(int i) { tri(i, i + 1, i + 2); tri(i, i + 2, i + 3); }
        public void rect(float x, float y, float w, float h, int color, float alpha = 1)
        {
            var q = paint(color, alpha); int i = verts.Count;
            pt(x, y, q); pt(x + w, y, q); pt(x + w, y + h, q); pt(x, y + h, q); pair(i);
        }
        public void grad(float x, float y, float w, float h, int top, int bottom, float start = 1, float end = 1)
        {
            var q = paint(top, start); var r = paint(bottom, end); int i = verts.Count;
            pt(x, y, q); pt(x + w, y, q); pt(x + w, y + h, r); pt(x, y + h, r); pair(i);
        }
        public void fill(int color, params float[] p) => poly(color, 1, p);
        public void poly(int color, float alpha, params float[] p)
        {
            var q = paint(color, alpha); int i = verts.Count;
            for (int k = 0; k < p.Length; k += 2) { pt(p[k], p[k + 1], q); if (k >= 4) tri(i, i + k / 2 - 1, i + k / 2); }
        }
        public void line(float x, float y, float x2, float y2, float w, int color, float alpha = 1, float endW = -1)
        {
            float dx = x2 - x, dy = y2 - y, scale = .5f / Max(.001f, Sqrt(dx * dx + dy * dy));
            float nx = -dy * scale, ny = dx * scale;
            if (endW < 0) endW = w;
            var q = paint(color, alpha); int i = verts.Count;
            pt(x + nx * w, y + ny * w, q); pt(x2 + nx * endW, y2 + ny * endW, q);
            pt(x2 - nx * endW, y2 - ny * endW, q); pt(x - nx * w, y - ny * w, q); pair(i);
        }
        public void oval(float x, float y, float rx, float ry, int color, float alpha = 1, int n = 28, float edge = -1)
        {
            int id = verts.Count;
            var q = paint(color, alpha); pt(x, y, q);
            if (edge >= 0) q = paint(color, edge);
            for (int i = 0; i < n; i++)
            {
                float an = i * (PI2 / n);
                pt(x + rx * Cos(an), y + ry * Sin(an), q); tri(id, id + i + 1, id + 1 + (i + 1) % n);
            }
        }
        public void glow(float x, float y, float w, float h, int color, float opacity) => oval(x, y, w, h, color, opacity, 28, 0);
        public void circle(float x, float y, float r, int color, float alpha = 1) => oval(x, y, r, r, color, alpha, 22);
        public void arc(float x, float y, float rx, float ry, float start, float degrees, float w, int color, float alpha = 1, int n = 36)
        {
            int id = verts.Count; var q = paint(color, alpha);
            for (int i = 0; i <= n; i++)
            {
                float an = (start + i * degrees / n) * Deg2Rad, dx = Cos(an), dy = Sin(an);
                pt(x + dx * (rx - w / 2), y + dy * (ry - w / 2), q); pt(x + dx * (rx + w / 2), y + dy * (ry + w / 2), q);
                if (i > 0) { int k = id + i * 2; tri(k - 2, k - 1, k); tri(k, k - 1, k + 1); }
            }
        }
        public void pill(float x, float y, float w, float h, float r, int color, float alpha = 1)
        {
            r = Min(r, Min(w, h) * .5f);
            if (r < .2f) { rect(x, y, w, h, color, alpha); return; }
            var q = paint(color, alpha); int id = verts.Count; pt(x + w / 2, y + h / 2, q);
            const int N = 7;
            for (int i = 0; i < 4; i++)
            {
                float xx = (i == 1 || i == 2) ? x + r : x + w - r, yy = (i < 2) ? y + h - r : y + r;
                for (int j = 0; j <= N; j++)
                {
                    float th = (i + j / (float)N) * PI * .5f;
                    pt(xx + Cos(th) * r, yy + Sin(th) * r, q);
                    int ix = i * (N + 1) + j;
                    tri(id, id + ix + 1, id + (ix + 1) % (4 * (N + 1)) + 1);
                }
            }
        }
        public void jewel(float x, float y, float r, int color, float alpha = 1)
        {
            poly(color, alpha, x - r, y, x, y - r, x + r, y, x, y + r);
        }
        public void spark(float x, float y, float r, int color, float alpha = 1)
        {
            for (int i = -1; i <= 1; i += 2)
            {
                poly(color, alpha, x - r, y, x, y + r * .17f * i, x + r, y, x, y - r * .17f * i);
                poly(color, alpha, x, y - 1.35f * r, x + r * .22f * i, y, x, y + 1.35f * r, x - r * .22f * i, y);
            }
        }
    }
}
