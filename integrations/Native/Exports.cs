using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Npc.Adapters;
using Npc.Autonomy;
using Npc.Engine;

namespace Npc.Native;

// The C ABI only exposes value types, UTF-8 and opaque IDs. Never pass managed pointers to an engine.
internal static unsafe class Exports
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct State
    {
        public long Ticket, Tick, LastEvent;
        public int Phase, Index, Need, Reserved;
    }

    private sealed class Board
    {
        public readonly WorkBoard Claims = new();
        public int Users;
    }

    private static readonly Dictionary<long, (EngineAgent Actor, long Board)> Actors = new();
    private static readonly Dictionary<long, Board> Boards = new();
    private static long serial;

    private static string Read(byte* value) => value == null ? "" : Marshal.PtrToStringUTF8((nint)value)!;

    private static State Snapshot(EngineAgent actor) => new()
    {
        Ticket = actor.Ticket, Tick = actor.Tick, LastEvent = actor.LastEventId, Phase = (int)actor.Phase,
        Index = actor.ActionIndex, Need = actor.NeedLevel,
        // ABI v1: goals, configurable depth, last idle plan in bits 2–3, character settings in bit 4.
        Reserved = 3 | ((int)actor.LastPlanBlock << 2) | 16
    };

    [UnmanagedCallersOnly(EntryPoint = "nak_abi", CallConvs = [typeof(CallConvCdecl)])]
    public static int Abi() => 1;

    [UnmanagedCallersOnly(EntryPoint = "nak_open", CallConvs = [typeof(CallConvCdecl)])]
    public static long Open(byte* profile, byte* saved, long boardId, State* state)
    {
        if (state == null) return 0;
        *state = default;
        try
        {
            var config = ProfileJson.ReadProfile(Read(profile));
            var json = Read(saved);
            var save = json == "" ? null : ProfileJson.ReadSave(json);
            lock (Actors)
            {
                Board? board = null;
                if (boardId != 0 && !Boards.TryGetValue(boardId, out board)) board = new Board();
                var actor = new EngineAgent(config, board?.Claims, save);
                if (board != null)
                {
                    Boards[boardId] = board;
                    board.Users++;
                }
                *state = Snapshot(actor);
                Actors.Add(++serial, (actor, boardId));
                return serial;
            }
        }
        catch (Exception) { return 0; } // No managed exception can cross the C boundary.
    }

    private static bool Interaction(EngineAgent actor, long eventId, int trust, int intensity, string data)
    {
        using var json = JsonDocument.Parse(data);
        var item = json.RootElement;
        return actor.ObserveInteraction(eventId, item.GetProperty("Partner").GetString()!,
            item.GetProperty("Kind").GetString()!, trust, item.GetProperty("Emotion").GetString(),
            intensity, item.GetProperty("DecayPerTick").GetInt32(), item.GetProperty("MemoryKey").GetString());
    }

    [UnmanagedCallersOnly(EntryPoint = "nak_apply", CallConvs = [typeof(CallConvCdecl)])]
    public static int Apply(long handle, int command, long number, int value, int rating, byte* key, State* state)
    {
        if (state == null) return -1;
        *state = default;
        try
        {
            lock (Actors)
            {
                if (!Actors.TryGetValue(handle, out var item)) return -1;
                var actor = item.Actor;
                var ok = command switch
                {
                    0 => true,
                    1 => actor.Step(number),
                    2 => value is 0 or 1 && actor.Consent(number, value == 1),
                    3 => value is 0 or 1 && actor.Finish(number, value == 1, rating),
                    4 => actor.Cancel(number),
                    5 => value is 0 or 1 && actor.SetAvailable(Read(key), value == 1),
                    6 => actor.SetPriority(Read(key), value),
                    7 => actor.AllowRetry(Read(key)),
                    8 => actor.Observe(number, Read(key), value),
                    9 => value is 0 or 1 && actor.SetFact(Read(key), value == 1),
                    10 => Interaction(actor, number, value, rating, Read(key)),
                    _ => false
                };
                *state = Snapshot(actor);
                return ok ? 1 : 0;
            }
        }
        catch (Exception) { return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "nak_save", CallConvs = [typeof(CallConvCdecl)])]
    public static int Save(long handle, byte* buffer, int capacity)
    {
        try
        {
            string text;
            lock (Actors)
            {
                if (!Actors.TryGetValue(handle, out var item)) return -1;
                text = ProfileJson.Save(item.Actor);
            }
            int length = Encoding.UTF8.GetByteCount(text);
            if (buffer != null && capacity > length)
            {
                Encoding.UTF8.GetBytes(text.AsSpan(), new Span<byte>(buffer, length));
                buffer[length] = 0;
            }
            return length + 1;
        }
        catch (Exception) { return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "nak_close", CallConvs = [typeof(CallConvCdecl)])]
    public static int Close(long handle)
    {
        try
        {
            lock (Actors)
            {
                if (!Actors.Remove(handle, out var item)) return 0;
                item.Actor.Dispose();
                if (item.Board != 0 && --Boards[item.Board].Users == 0) Boards.Remove(item.Board);
                return 1;
            }
        }
        catch (Exception) { return -1; }
    }
}
