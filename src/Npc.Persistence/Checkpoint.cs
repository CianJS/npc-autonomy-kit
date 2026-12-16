using System.Text.Json;
using System.Text.Json.Serialization;
using Npc.Execution;

namespace Npc.Persistence;

/// <summary>게임 상태와 실행 상태가 같은 NPC의 같은 시점을 가리키도록 한다.</summary>
public interface INpcState
{
    string Id { get; }
    long Tick { get; }
}

/// <summary>전체 저장 단위. 파일 경로와 실제 세계의 저장 시점은 호출자가 관리한다.</summary>
public sealed record Checkpoint<T>(int Version, string Game, T State, ExecutionState Execution)
    where T : class, INpcState
{
    private const int Schema = 1;
    private static readonly JsonSerializerOptions Options = new()
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static string Save(string game, T state, ActionRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        var data = new Checkpoint<T>(Schema, game, state, runner.State);
        data.Validate(game);
        return JsonSerializer.Serialize(data, Options);
    }

    public static Checkpoint<T> Load(string game, string json)
    {
        var data = JsonSerializer.Deserialize<Checkpoint<T>>(json, Options)
            ?? throw new InvalidDataException("Empty checkpoint.");
        data.Validate(game);
        return data;
    }

    private void Validate(string game)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(game);
        if (Version != Schema || Game != game || State == null || Execution == null)
            throw new InvalidDataException("Unsupported checkpoint.");
        Execution.Validate();
        if (State.Id != Execution.NpcId || State.Tick != Execution.Tick)
            throw new InvalidDataException("NPC or clock mismatch.");
    }
}
