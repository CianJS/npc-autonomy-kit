using System.Collections.ObjectModel;
using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>
/// 성격 하나. Description은 말할 때 모델에 전하고, 나머지는 같은 성격이 행동에 주는 점수(-100~100)다.
/// Work는 Opportunity.Qualities의 성질별 점수, Feelings와 Memories는 함께하거나 부탁한 바로 그 상대에 대한 감정과 직접 겪은 미해결 기억별 점수다.
/// 각각 성질의 정도, 감정의 강도, 기억의 중요도가 100일 때의 값이며 낮으면 비례해 줄어든다.
/// </summary>
public sealed class Trait
{
    public string Description { get; }
    public IReadOnlyDictionary<string, int> Work { get; }
    public IReadOnlyDictionary<string, int> Feelings { get; }
    public IReadOnlyDictionary<string, int> Memories { get; }

    /// <summary>Feelings나 Memories에 적은 것이 남아 있는 상대에게 말할 때만 덧붙이는 태도. 그 상대에게 공개해도 되는 문장만 넣는다.</summary>
    public string? Manner { get; }

    public Trait(string description, IReadOnlyDictionary<string, int>? work = null, IReadOnlyDictionary<string, int>? feelings = null,
        IReadOnlyDictionary<string, int>? memories = null, string? manner = null)
    {
        DialoguePrompt.Validate(description, Persona.PersonalityLimit);
        (Description, Work, Feelings, Memories) = (description, Copy(work, nameof(work)), Copy(feelings, nameof(feelings)), Copy(memories, nameof(memories)));
        if (manner == null) return;
        DialoguePrompt.Validate(manner, Persona.MannerLimit);
        if (Feelings.Count + Memories.Count == 0) throw new ArgumentException("A manner needs a feeling or a memory to show it.", nameof(manner));
        Manner = manner;
    }

    private static IReadOnlyDictionary<string, int> Copy(IReadOnlyDictionary<string, int>? source, string argument)
    {
        var copy = new Dictionary<string, int>(StringComparer.Ordinal);
        if (source != null)
            foreach (var pair in source)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(pair.Key);
                if (pair.Value is 0 or < -100 or > 100) throw new ArgumentOutOfRangeException(argument);
                copy.Add(pair.Key, pair.Value);
            }
        return new ReadOnlyDictionary<string, int>(copy);
    }
}

/// <summary>
/// 한 인물의 정의. 행동 점수와 대사 프롬프트가 같은 Traits를 읽는다. 바뀌지 않으므로 여러 NPC가 함께 써도 된다.
/// 저장하지 않는다. 게임의 인물 자료에 두고, NpcAgent를 만들거나 복원한 직후 Persona에 넣는다.
/// </summary>
public sealed class Persona
{
    internal const int PersonalityLimit = 80, MannerLimit = 120;

    public IReadOnlyList<Trait> Traits { get; }

    /// <summary>SpeechScene.Speaker에 그대로 쓴다. Personality는 Traits의 Description을 쉼표로 이은 것이다.</summary>
    public SpeechProfile Profile { get; }

    public Persona(string name, string voice, params Trait[] traits)
    {
        ArgumentNullException.ThrowIfNull(traits);
        if (traits.Length == 0 || traits.Contains(null)) throw new ArgumentException("Expected at least one trait.", nameof(traits));
        Traits = Array.AsReadOnly((Trait[])traits.Clone());
        Profile = new(name, string.Join(", ", traits.Select(t => t.Description)), voice);
        // 대화 도중이 아니라 인물을 만들 때 알린다.
        DialoguePrompt.Validate(name, 32);
        DialoguePrompt.Validate(Profile.Personality, PersonalityLimit);
        DialoguePrompt.Validate(voice, 40);
        var manners = string.Join(", ", traits.Where(t => t.Manner != null).Select(t => t.Manner));
        if (manners.Length != 0) DialoguePrompt.Validate(manners, MannerLimit);
    }
}

/// <summary>성격이 더하거나 뺀 점수 한 줄. Trait는 성격의 Description, Source는 성질·감정·기억의 이름이다. 내부 설명용이며 대사에 넣지 않는다.</summary>
public sealed record PersonaReason(string Trait, string Source, int Points);

public sealed partial class NpcAgent
{
    private Persona? _persona;

    /// <summary>
    /// 선택 사항. 넣으면 Score.Persona가 총점에 더해지고, 이 NPC의 대사는 장면에 적힌 성격 대신 이 성격을 쓴다. 없으면 기존과 같다.
    /// 저장본에는 없으므로 Restore 뒤에 다시 넣는다. 바꾸면 아직 시작하지 않은 판단과 표시하지 않은 대사를 버린다. 하던 일은 이어진다.
    /// </summary>
    public Persona? Persona
    {
        get => _persona;
        set
        {
            EnsureAlive();
            if (ReferenceEquals(_persona, value)) return;
            _persona = value;
            _last = null;
            DiscardDialogue();
        }
    }

    private IReadOnlyList<PersonaReason>? Lean(Persona persona, Opportunity option, string? partner)
    {
        List<PersonaReason>? reasons = null;
        void Add(Trait trait, string source, int points, int amount)
        {
            int value = points * amount / 100;
            if (value != 0) (reasons ??= new()).Add(new(trait.Description, source, value));
        }
        foreach (var trait in persona.Traits)
        {
            if (option.Qualities is { } qualities)
                foreach (var pair in trait.Work)
                    if (qualities.TryGetValue(pair.Key, out int amount)) Add(trait, pair.Key, pair.Value, amount);
            if (partner == null) continue;
            foreach (var pair in trait.Feelings) Add(trait, pair.Key, pair.Value, Emotions.Get(partner, pair.Key));
            foreach (var pair in trait.Memories) Add(trait, pair.Key, pair.Value, Weight(partner, pair.Key));
        }
        return reasons?.AsReadOnly();
    }

    // 말할 수 있는 기억과 같은 기준이다. 소문, 목격, 해결되거나 만료된 일은 행동에도 쓰지 않는다. 되풀이된 일은 가장 큰 것만 센다.
    private int Weight(string partner, string kind)
    {
        int most = 0;
        foreach (var e in SpeakableMemories(partner))
            if (e.Kind == kind) most = Math.Max(most, e.Importance);
        return most;
    }

    private string? MannerToward(string listener)
    {
        if (_persona == null) return null;
        var shown = _persona.Traits.Where(t => t.Manner != null &&
            (t.Feelings.Keys.Any(kind => Emotions.Get(listener, kind) > 0) || t.Memories.Keys.Any(kind => Weight(listener, kind) > 0)))
            .Select(t => t.Manner).ToArray();
        return shown.Length == 0 ? null : string.Join(", ", shown);
    }
}
