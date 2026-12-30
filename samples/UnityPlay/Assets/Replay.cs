using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

enum PointerInput { Down, Move, Up, Right }

// Replays contain only timed player inputs. Positions use the same 640 x 360 view as the HUD.
sealed class Replay
{
    readonly Queue<(float at, KeyCode key, PointerInput mouse, Vector2 point)> events = new();
    public readonly string scene;
    public readonly float seconds;
    public Replay(string line)
    {
        var fields = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        scene = fields[0];
        seconds = float.Parse(fields[1], CultureInfo.InvariantCulture);
        if (!(seconds > 0 && seconds <= 120)) throw new FormatException(line);
        float last = 0;
        for (int i = 2; i < fields.Length; i++)
        {
            var entry = fields[i].Split('/');
            float at = float.Parse(entry[0], CultureInfo.InvariantCulture);
            if (entry.Length != 2 || !(at >= last && at < seconds)) throw new FormatException(line);
            last = at;
            int sep = entry[1].IndexOf('@');
            if (scene == "strategy" && sep >= 0)
            {
                var parts = entry[1].Substring(sep + 1).Split(',');
                if (parts.Length != 2 || !int.TryParse(parts[0], out int x) || x < 0 || x >= 640 ||
                    !int.TryParse(parts[1], out int y) || y < 0 || y >= 360)
                    throw new FormatException(entry[1]);
                var mouse = entry[1].Substring(0, sep) switch
                {
                    "Down" => PointerInput.Down,
                    "Move" => PointerInput.Move,
                    "Up" => PointerInput.Up,
                    "Right" => PointerInput.Right,
                    _ => throw new FormatException(entry[1])
                };
                events.Enqueue((at, KeyCode.None, mouse, new Vector2(x, y)));
                continue;
            }
            var key = entry[1] switch
            {
                "A" => KeyCode.A,
                "D" => KeyCode.D,
                "W" => KeyCode.W,
                "S" => KeyCode.S,
                "Space" => KeyCode.Space,
                "F1" => KeyCode.F1,
                "T" => KeyCode.T,
                "I" => KeyCode.I,
                _ => throw new FormatException("Unknown control " + entry[1])
            };
            events.Enqueue((at, key, default, default));
        }
    }
    public bool TryRead(float elapsed, out (float at, KeyCode key, PointerInput mouse, Vector2 point) input)
    {
        input = default;
        if (events.Count == 0 || events.Peek().at > elapsed) return false;
        input = events.Dequeue();
        return true;
    }
    public static Replay[] Load(string filename)
    {
        var result = new List<Replay>();
        foreach (var raw in File.ReadAllLines(filename))
        {
            var row = raw.Trim();
            if (row.Length > 0 && !row.StartsWith("#")) result.Add(new Replay(row));
        }
        if (result.Count == 0) throw new FormatException("Empty replay");
        return result.ToArray();
    }
}
