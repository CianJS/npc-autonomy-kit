using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>게임이 허용한 반응. 같은 Id의 개인 선호를 Score에 더한다. 0점 이하면 반응하지 않는다.</summary>
public sealed record Reaction(string Id, int Score, bool MaySpeak = false);
public sealed record ReactionSpeaker(NpcAgent Agent, Reaction Reaction);

/// <summary>현장 사건 하나의 반응과 발언 순서. 장면을 끝내거나 건너뛸 때 Dispose한다.</summary>
public sealed class ReactionScene : IDisposable
{
    private readonly long _eventId;
    private readonly int _limit;
    private readonly long _spacing;
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly List<ReactionSpeaker> _speakers = new();
    private CancellationTokenSource? _stop;
    private (NpcAgent Actor, SpeechTurn Turn)? _current;
    private long? _lastStart;
    private long _position;
    private bool _closed;
    private bool _started;

    public ReactionScene(long eventId, int maxSpeakers = 1, long spacing = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventId);
        ArgumentOutOfRangeException.ThrowIfNegative(maxSpeakers);
        ArgumentOutOfRangeException.ThrowIfNegative(spacing);
        _eventId = eventId;
        _limit = maxSpeakers;
        _spacing = spacing;
    }

    /// <summary>Observe 또는 Remember로 사건을 전달한 뒤 한 번 호출한다. 몸짓은 대사를 기다리지 않는다.</summary>
    public Reaction? Consider(NpcAgent agent, IReadOnlyList<Reaction> options)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentNullException.ThrowIfNull(options);
        if (_closed || _started || !agent.Perceived(_eventId) || !_seen.Add(agent.Id)) return null;

        Reaction? best = null;
        int score = 0;
        for (int i = 0; i < options.Count; i++)
        {
            var option = options[i];
            ArgumentNullException.ThrowIfNull(option);
            ArgumentException.ThrowIfNullOrWhiteSpace(option.Id);
            int total = checked(option.Score + agent.PreferenceFor(option.Id));
            if (total > score || total == score && best != null && string.CompareOrdinal(option.Id, best.Id) < 0)
                (best, score) = (option, total);
        }
        if (best == null) return null;
        var result = best.Score == score ? best : best with { Score = score };
        if (!result.MaySpeak || _limit == 0) return result;

        // 전체 군중을 정렬하지 않고 실제로 발언 가능한 상위 인원만 유지한다.
        int index = 0;
        while (index < _speakers.Count)
        {
            var other = _speakers[index];
            if (score > other.Reaction.Score ||
                score == other.Reaction.Score && string.CompareOrdinal(agent.Id, other.Agent.Id) < 0) break;
            index++;
        }
        if (index < _limit)
        {
            if (_speakers.Count == _limit) _speakers.RemoveAt(_limit - 1);
            _speakers.Insert(index, new ReactionSpeaker(agent, result));
        }
        return result;
    }

    /// <summary>게임 시계와 독립된 장면 진행값을 사용한다. 첫 호출 전에 모든 관찰자를 등록한다.</summary>
    public ReactionSpeaker? NextSpeaker(long position)
    {
        if (_closed) return null;
        ArgumentOutOfRangeException.ThrowIfLessThan(position, _position);
        _position = position;
        _started = true;
        if (_current is { } active && active.Actor.Awaiting(active.Turn)) return null;
        _current = null;
        if (_lastStart is long start && position - start < _spacing) return null;
        while (_speakers.Count > 0 && !_speakers[0].Agent.Perceived(_eventId)) _speakers.RemoveAt(0);
        return _speakers.Count == 0 ? null : _speakers[0];
    }

    /// <summary>현재 차례에 한 번만 요청한다. 상대가 떠났을 때는 CanTalk=false로 차례를 넘긴다.</summary>
    public SpeechTurn? TryBeginSpeech(long position, ReactionSpeaker speaker, Conversation chat, SpeechScene scene,
        DialogueService service, Func<Experience, string?>? describe = null, int timeoutMilliseconds = 12000)
    {
        ArgumentNullException.ThrowIfNull(speaker);
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(service);
        if (!ReferenceEquals(speaker, NextSpeaker(position))) return null;
        _speakers.RemoveAt(0);
        if (!scene.CanTalk || !service.CanGenerate) return null;
        _stop ??= new CancellationTokenSource();
        var actor = speaker.Agent;
        var turn = actor.TryBeginSpeech(chat, scene, service, describe, timeoutMilliseconds, _stop.Token);
        if (turn != null)
        {
            turn.ReactionEvent = _eventId;
            _current = (actor, turn);
            _lastStart = position;
        }
        return turn;
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _stop?.Cancel();
        _stop?.Dispose();
        if (_current is { } active) active.Actor.DiscardReaction(active.Turn);
        _current = null;
        _speakers.Clear();
        _seen.Clear();
    }
}

public sealed partial class NpcAgent
{
    internal void DiscardReaction(SpeechTurn turn)
    {
        if (_pendingSpeech == turn) _pendingSpeech = null;
    }

    internal bool Perceived(long eventId)
    {
        if (_disposed) return false;
        var rows = Journal.History;
        for (int i = rows.Count - 1; i >= 0; i--)
        {
            var row = rows[i];
            if (row.Event.Id < eventId) break;
            if (row.Event.Id == eventId)
                return row.ResolvedBy == null && row.Event.Perception != PerceptionType.Hearsay && !IsFeedback(row.Event);
        }
        return false;
    }
}
