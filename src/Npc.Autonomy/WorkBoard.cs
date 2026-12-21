namespace Npc.Autonomy;

/// <summary>같은 세계에서 공유한다. 게임 스레드에서 먼저 시작한 주체가 해당 대상을 맡는다.</summary>
public sealed class WorkBoard
{
    private readonly Dictionary<string, Reservation> _claims = new(StringComparer.Ordinal);

    public string? OwnerOf(string target) => _claims.TryGetValue(target, out var claim) ? claim.Owner : null;

    /// <summary>플레이어도 같은 방식으로 맡을 수 있다. 완료·포기 시 반환한 예약을 Dispose한다.</summary>
    public IDisposable? TryReserve(string target, string owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (_claims.ContainsKey(target)) return null;
        var claim = new Reservation(this, target, owner);
        _claims.Add(target, claim);
        return claim;
    }

    private sealed class Reservation(WorkBoard board, string target, string owner) : IDisposable
    {
        public string Owner { get; } = owner;
        public void Dispose()
        {
            if (board._claims.TryGetValue(target, out var current) && current == this)
                board._claims.Remove(target);
        }
    }
}
