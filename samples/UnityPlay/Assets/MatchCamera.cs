using System;
using System.IO;
using UnityEngine;

// Passive capture of the gameplay camera. The render target is also usable without a visible window.
public sealed class MatchCamera : MonoBehaviour
{
    RenderTexture target;
    Texture2D copy;
    StreamWriter timestamps;
    FileStream frames;
    double origin, next;
    public int Count { get; private set; }
    public void Prepare(string path, int width)
    {
        if (width < 320 || width > 1920 || width % 16 != 0) throw new ArgumentException("Choose a 16:9 capture width.");
        Directory.CreateDirectory(path);
        frames = new FileStream(Path.Combine(path, "camera.rgb"), FileMode.CreateNew, FileAccess.Write, FileShare.Read, 512 * 1024);
        timestamps = new StreamWriter(new FileStream(Path.Combine(path, "clock.csv"), FileMode.CreateNew));
        int height = width * 9 / 16;
        target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        target.Create();
        GetComponent<Camera>().targetTexture = target;
        copy = new Texture2D(width, height, TextureFormat.RGB24, false);
        Count = 0;
        next = origin = 0;
    }
    void LateUpdate()
    {
        // A batch player has no display and does not automatically present cameras.
        if (frames != null && Application.isBatchMode && Time.realtimeSinceStartupAsDouble >= next)
            GetComponent<Camera>().Render();
    }
    void OnPostRender()
    {
        if (frames == null) return;
        double stamp = Time.realtimeSinceStartupAsDouble;
        if (stamp < next) return;
        if (Count == 0) origin = stamp;
        var old = RenderTexture.active;
        try
        {
            RenderTexture.active = target;
            copy.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
            var rgb = copy.GetRawTextureData();
            frames.Write(rgb, 0, rgb.Length);
        }
        finally { RenderTexture.active = old; }
        timestamps.WriteLine(FormattableString.Invariant($"{Count},{Time.frameCount},{Time.unscaledTimeAsDouble:F6},{stamp - origin:F6}"));
        Count++;
        next = origin + (Math.Floor((stamp - origin) / .08) + 1) * .08;
    }
    public void Stop()
    {
        frames?.Dispose(); frames = null;
        timestamps?.Dispose(); timestamps = null;
        if (target != null)
        {
            GetComponent<Camera>().targetTexture = null;
            target.Release(); Destroy(target); Destroy(copy); target = null;
        }
    }
    void OnDisable() => Stop();
}
