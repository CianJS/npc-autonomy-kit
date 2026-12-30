using static Npc.Autonomy.SpeechFact;

namespace Npc.Autonomy;

/// <summary>게임이 확인한 약속 또는 일의 상태. 취소와 미착수를 구별한다.</summary>
public enum ActivityState { Scheduled, Cancelled, NotStarted, InProgress, Completed }

/// <summary>
/// 현재 상대에게 공개할 수 있는 확정 사실 한 건. 이름은 SpeechLabel과 같은 짧은 명사로 준다.
/// 이 값은 게임의 장부를 바꾸지 않으며 NPC의 대사나 플레이어의 추측에서 만들지 않는다.
/// </summary>
public sealed record SpeechRecord
{
    private readonly string _stem;
    private readonly bool _noun;
    internal string Topics { get; private init; } = "";

    private SpeechRecord(string stem, bool noun = false)
    {
        (_stem, _noun) = (stem, noun);
        if (!Conversation.ValidSpeech(Say(true)))
            throw new ArgumentException("Record exceeds the speech limit. Use shorter names.");
    }

    /// <summary>이 NPC는 사실을 확인하지 못했다. 비공개인 정보는 이 값 대신 null로 숨긴다.</summary>
    public static SpeechRecord Unknown { get; } = new("그건 정확히 모르겠어");

    /// <summary>사건의 별칭이나 시점 등 공개 가능한 검색어를 추가한다. 대사나 모델 입력에 덧붙이지 않는다.</summary>
    public SpeechRecord WithTopics(params string[] topics)
    {
        ArgumentNullException.ThrowIfNull(topics);
        foreach (var topic in topics) SpeechLabel.Check(topic, nameof(topics));
        var all = (Topics + " " + string.Join(" ", topics)).Trim();
        if (all.Length > 120) throw new ArgumentException("Use fewer search terms.", nameof(topics));
        return this with { Topics = all };
    }

    /// <summary>장소나 역할처럼 게임에서 이름으로 관리하는 사실을 한 번에 전한다.</summary>
    public static SpeechRecord Details(params (string Name, string Value)[] fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.Length is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(fields));
        string stem = "";
        foreach (var (name, value) in fields)
        {
            SpeechLabel.Check(name, nameof(fields));
            SpeechLabel.Check(value, nameof(fields));
            if (stem.Length != 0) stem += "이고 ";
            stem += $"{name}{Topic(name)} {value}";
        }
        return new(stem, noun: true) { Topics = string.Join(" ", fields.Select(f => f.Name)) };
    }

    public static SpeechRecord Activity(string name, ActivityState state)
    {
        SpeechLabel.Check(name, nameof(name));
        string result = state switch
        {
            ActivityState.Scheduled => "그대로 잡혀 있어",
            ActivityState.Cancelled => "취소됐어",
            ActivityState.NotStarted => "아직 시작하지 않았어",
            ActivityState.InProgress => "아직 진행하고 있어",
            ActivityState.Completed => "이미 끝났어",
            _ => throw new ArgumentOutOfRangeException(nameof(state))
        };
        return new($"{name}{Topic(name)} {result}") { Topics = name };
    }

    public static SpeechRecord Owner(string item, string owner)
    {
        SpeechLabel.Check(item, nameof(item));
        SpeechLabel.Check(owner, nameof(owner));
        return new($"{item}{Topic(item)} {owner} 소유", noun: true) { Topics = item };
    }

    /// <summary>수량이나 금액. 대상 이름에 주체를 넣을 수 있다. 예를 들어 “민호의 잔액”, 320, “원”.</summary>
    public static SpeechRecord Quantity(string name, int amount, string unit)
    {
        SpeechLabel.Check(name, nameof(name));
        SpeechLabel.Check(unit, nameof(unit));
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        return new(FormattableString.Invariant($"{name}{Topic(name)} {amount}{unit}"), noun: true) { Topics = name };
    }

    /// <summary>누가 누구에게 무엇을 얼마나 전했는지 한 사건으로 묶는다.</summary>
    public static SpeechRecord Transfer(string from, string to, string item, int count, string unit = "개")
    {
        SpeechLabel.Check(from, nameof(from));
        SpeechLabel.Check(to, nameof(to));
        SpeechLabel.Check(item, nameof(item));
        SpeechLabel.Check(unit, nameof(unit));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        return new(FormattableString.Invariant($"{from}{Subject(from)} {to}에게 {item} {count}{unit}{Object(unit)} 건넸어"))
            { Topics = item };
    }

    private string Say(bool polite) => _stem + (_noun ? Be(_stem, polite) : polite ? "요." : ".");

    internal DialogueResult Reply(SpeechProfile profile) =>
        new(Say(NpcAgent.Polite(profile)), DialogueSource.Record);
}
