using Npc.Decision;
using Npc.Execution;

namespace Npc.Autonomy;

/// <summary>이름이 문장에서 쓰이는 꼴. Task는 “설거지를 하다”, Place는 “온천에 가다”다.</summary>
public enum SpeechLabelForm { Task, Place }

/// <summary>
/// 이 상대에게 공개할 이름. 문장이 아닌 명사로 한글, 숫자, 공백 20자까지 적는다.
/// Because는 욕구나 하는 일의 사정을 나타내는 명사다. 부탁에 대한 답의 이유는 실제 판단에서만 오므로 쓰지 않는다.
/// </summary>
public sealed record SpeechLabel
{
    public string Name { get; }
    public SpeechLabelForm Form { get; }
    public string? Because { get; }

    public SpeechLabel(string name, SpeechLabelForm form = SpeechLabelForm.Task, string? because = null)
    {
        Check(name, nameof(name));
        if (because != null) Check(because, nameof(because));
        if (!Enum.IsDefined(form)) throw new ArgumentOutOfRangeException(nameof(form));
        (Name, Form, Because) = (name, form, because);
    }

    // 문장 부호가 들어가면 이름 하나가 다른 주장이 될 수 있다.
    internal static void Check(string value, string name)
    {
        DialoguePrompt.Validate(value, 20);
        if (value.Any(c => c is not (>= '가' and <= '힣' or >= '0' and <= '9' or ' ')))
            throw new ArgumentException("Expected a short Korean noun.", name);
    }
}

/// <summary>
/// Time은 PromiseBook이 제안하거나 약속한 시각이며 Id는 그 틱이다. “저녁”, “3시”처럼 “~에”가 붙는 이름을 준다.
/// Memory와 Partner는 SpeechFacts.Partner에만 쓴다. 각각 Experience.Kind와 먼저 찾은 상대의 ID이며 “부탁을 지나친 일”, “다미” 같은 이름을 준다.
/// Memory의 TargetId는 그 일을 한 사람이다. EventId가 없으면 되풀이된 일이므로 “어제”처럼 한 번을 가리키는 이름을 주지 않는다.
/// </summary>
public enum SpeechSubjectKind { Action, Need, Emotion, Circumstance, Time, Memory, Partner }

/// <summary>
/// 이름을 물어보는 대상. Id는 행동, 욕구, 감정의 ID이거나 판단이 돌려준 Reason이다. 모델에는 보내지 않는다.
/// RequesterId가 있으면 다른 사람이 부탁했거나 주최한 일이고, ActivityId가 있으면 일정이다. 공개해도 되는지 게임이 정한다.
/// </summary>
public sealed record SpeechSubject(SpeechSubjectKind Kind, string Id, string? TargetId = null)
{
    /// <summary>먼저 꺼낼 동기를 고르는 중이면 그 종류다. 부탁에 대한 답이면 null이다.</summary>
    public SpeechCueKind? Cue { get; init; }
    public string? RequesterId { get; init; }
    public long? ActivityId { get; init; }
    /// <summary>Memory에서 그 사건 하나가 이유일 때의 Experience.Id다.</summary>
    public long? EventId { get; init; }
}

/// <summary>
/// 말로 전할 실제 답. TryAnswer나 WeighRequest가 돌려준 decision과 그때 쓴 인자를 그대로 넣는다.
/// 요청과 표시 때마다 다시 견준다. 답이나 이유가 달라졌거나, Accept인데 TryAnswer가 그때 시작한 일을 하고 있지 않으면 말하지 않는다.
/// </summary>
public sealed record SpeechAnswer(RequestDecision Decision, SharedAgenda Agenda, AgendaRequest Request, IReadOnlyList<Opportunity> Known)
{
    public RequestTuning? Tuning { get; init; }
    public IReadOnlyDictionary<string, int>? Facts { get; init; }

    // PromiseBook이 붙인다. At은 지금이 아닌 그때를 견주었을 때의 시각이고, Deal은 말하는 동안 그대로 남아 있어야 하는 제안이나 약속이다.
    internal long? At { get; init; }
    // Speaker는 그 약속을 한 객체다. 불러온 뒤에는 이전 장부에 남은 제안을 새 NPC가 말하지 않는다.
    internal PromiseBook? Book { get; init; }
    internal Deal? Deal { get; init; }
    internal NpcAgent? Speaker { get; init; }
}

/// <summary>
/// 선택 사항. 게임이 이름만 주면 키트가 실제 동기와 판단으로 사실을 만든다. Label이 null을 돌려주면 숨긴다.
/// 여러 번 불리므로 상태를 읽기만 한다. SpeechScene.Motive가 있으면 동기의 문장은 그쪽을 따른다.
/// </summary>
public sealed record SpeechFacts(Func<SpeechSubject, SpeechLabel?> Label)
{
    /// <summary>있으면 이번 말은 이 답을 전하는 정해진 틀의 문장이어야 한다.</summary>
    public SpeechAnswer? Answer { get; init; }
    /// <summary>“왜”라는 낱말 없이 이유를 물었다고 게임이 판단했을 때 켠다. 선택지 버튼 등에 쓴다.</summary>
    public bool AskedWhy { get; init; }
    /// <summary>
    /// 있으면 상대가 “왜”라고 물었을 때 다른 사람을 먼저 찾은 실제 이유를 정해진 틀로 답한다. 이 대화에서 방금 전한 답이나 동기의 이유가 먼저다.
    /// 이유가 확인되지 않으면 턴을 만들지 않는다. 다른 말에는 영향이 없다.
    /// </summary>
    public PartnerQuestion? Partner { get; init; }
}

/// <summary>
/// 이름이 같아도 다른 판단이면 달라지는 값. Work는 답을 가른 일의 순번이고 Started는 수락하고 시작한 일의 순번이다. 모델에는 보내지 않는다.
/// </summary>
internal sealed record AnswerBasis(string ActionId, string? TargetId, int Urgency, string Reason, SpeechSubject? Cause, long? Work, long? Started)
{
    public (long Offer, long StartsAt)? Deal { get; init; }
}

/// <summary>공개한 이름으로 바꾼 답과 그 근거. 표시할 때와 이유를 이어 말할 때 이 값이 같아야 한다.</summary>
internal sealed record SpeechFact(AnswerBasis Basis, RequestAnswer Answer, SpeechLabel Order, SpeechLabel? Reason, bool Planned, bool Unwilling)
{
    public bool Why { get; init; }
    /// <summary>있으면 그때 하겠다고 제안했거나 약속했다.</summary>
    public string? When { get; init; }
    /// <summary>지금이 아니라 부탁받은 그때를 두고 한 답이다.</summary>
    public bool Then { get; init; }
    /// <summary>부탁에 대한 답이 아니라 다른 사람을 먼저 찾은 이유다. Instead는 공개한 그 사람의 이름이다.</summary>
    public bool Choice { get; init; }
    public string? Instead { get; init; }
    private bool Place => Order.Form == SpeechLabelForm.Place;
    private string Now => Then ? "그때는" : "지금은";

    // 모델에 줄 구조화된 사실. 숨긴 이유는 있다는 것도 알리지 않는다.
    public string Statement => Choice ? $"[상대의 질문] 왜 다른 사람을 먼저 찾았는지\n[이유] {Reason!.Name}" : $"[상대의 부탁] {Doing(Order)}\n[내 답] " + Answer switch
    {
        RequestAnswer.Accept => When == null ? "수락" : $"{When}에 하기로 약속",
        RequestAnswer.Decline => "거절",
        RequestAnswer.Defer => Now + " 거절, " + (When == null ? "나중에 다시 부탁받기" : $"{When}에 하겠다고 제안"),
        _ => Now + " 할 수 없음"
    } + (Reason == null ? "" : $"\n[{(Answer == RequestAnswer.Accept ? "대신 접은 일" : "이유")}] {(Planned ? Doing(Reason) : Reason.Name)}");

    /// <summary>
    /// 이 사실로 할 수 있는 말 전부. 부탁과 이유의 자리, 수락과 거절의 서술어가 고정되므로 뒤바뀐 말은 여기 없다.
    /// </summary>
    public IReadOnlyList<string> Lines(bool polite)
    {
        string End(string stem) => stem + (polite ? "요." : ".");
        var lines = new List<string>();
        string name = Order.Name, reason = Reason?.Name ?? "";
        string against = name + (Place ? "에는" : Topic(name));
        string wish = Place ? "가고" : "하고", cannot = Place ? "못 가" : "못 해", unable = (Place ? "갈" : "할") + " 수 없어";
        if (Why)
        {
            if (Answer == RequestAnswer.Accept)
            {
                if (Reason != null)
                {
                    lines.Add($"{reason}보다 {name}{Subject(name)} 먼저{Be("먼저", polite)}");
                    lines.Add(End($"{reason}보다 {name}{Subject(name)} 먼저라서 그래"));
                    lines.Add(End($"{reason}보다 {name}{(Place ? "에 먼저 가기로" : Object(name) + " 먼저 하기로")} 했어"));
                }
                else
                {
                    lines.Add(End("부탁받은 일이라서 그래"));
                    lines.Add(End("부탁을 받아서 그래"));
                    lines.Add(End("부탁을 받았으니까"));
                }
            }
            else if (Reason != null)
            {
                // 최근 대화에는 자기 말이 둘까지 남는다. 거듭 물어도 되풀이하지 않을 말이 하나는 있게 셋 이상 둔다.
                lines.Add($"{reason} 때문{Be("때문", polite)}");
                lines.Add(End($"{reason} 때문에 그래"));
                lines.Add($"이유는 {reason}{Be(reason, polite)}");
                if (Planned) lines.Add(End($"{Doing(Reason)[..^1]}기로 해서 그래"));
                if (Instead != null) lines.Add(End($"{reason} 때문에 {Instead}에게 먼저 부탁하기로 했어"));
            }
            else
            {
                if (Unwilling) lines.Add(End(wish + " 싶지 않아서 그래"));
                lines.Add(End("이유는 말하기 어려워"));
                lines.Add(End("그건 말하기 어려워"));
                lines.Add(End("이유는 말할 수 없어"));
            }
            return lines;
        }

        if (Answer == RequestAnswer.Accept)
        {
            string instead = When != null ? When + "에 " : Reason == null ? "" : reason + " 대신 ", toward = name + (Place ? "에" : Object(name));
            foreach (var lead in new[] { "", polite ? "네, " : "그래, ", polite ? "좋아요, " : "좋아, " })
            {
                lines.Add(End($"{lead}{instead}{toward} {(Place ? "갈게" : "할게")}"));
                if (polite) lines.Add($"{lead}{instead}{toward} {(Place ? "가겠습니다" : "하겠습니다")}.");
            }
            return lines;
        }

        var verbs = Answer != RequestAnswer.Decline ? new[] { Answer == RequestAnswer.Defer ? cannot : unable }
            : Unwilling ? new[] { Place ? "안 갈래" : "안 할래", wish + " 싶지 않아" } : new[] { cannot, unable };
        string now = Answer == RequestAnswer.Decline ? "" : Now + " ";
        // 미룰 때도 한 문장으로 말한다. 다른 시각을 실제로 제안했으면 그 시각까지 말한다.
        string Close(string stem) => Answer != RequestAnswer.Defer ? End(stem)
            : When == null ? stem + "니까 나중에 다시 말해 " + (polite ? "주세요." : "줘.")
            : End($"{(Place ? stem : stem[..^1] + "하")}지만 {When}에는 {(Place ? "갈" : "할")} 수 있어");
        foreach (var lead in new[] { "", polite ? "죄송하지만 " : "미안하지만 ", "아쉽지만 " })
            foreach (var verb in verbs)
            {
                if (Reason == null) lines.Add(Close($"{lead}{now}{against} {verb}"));
                else
                {
                    lines.Add(Close($"{lead}{now}{reason} 때문에 {against} {verb}"));
                    lines.Add(Close($"{lead}{now}{against} {reason} 때문에 {verb}"));
                }
            }
        return lines;
    }

    /// <summary>키트가 아는 단서에 게임이 준 이름을 끼운 사실. 다른 사람이 부탁한 일이어도 그 사람은 밝히지 않는다.</summary>
    public static string Describe(SpeechCue cue, SpeechLabel label, SpeechScene scene)
    {
        string name = label.Name, who = scene.ListenerName, because = label.Because == null ? "" : label.Because + " 때문에 ";
        bool place = label.Form == SpeechLabelForm.Place;
        return cue.Kind switch
        {
            SpeechCueKind.Conflict => who + Subject(who) + (place ? $" {name}에 가기로 하고도 가지 않았다" : $" {name}{Object(name)} 맡고도 끝내지 않았다"),
            SpeechCueKind.Goal => $"나는 {because}{name}{Subject(name)} 필요하다",
            _ => $"나는 {because}{(cue.RequesterId == scene.Listener ? who + " 부탁으로 " : "")}" +
                (place ? $"{name}에 다녀오는 중이다" : $"{name}{Object(name)} 하고 있다")
        };
    }

    private static string Doing(SpeechLabel label) =>
        label.Form == SpeechLabelForm.Place ? label.Name + "에 가기" : label.Name + Object(label.Name) + " 하기";

    internal static string Be(string name, bool polite) => Closed(name) == true ? polite ? "이에요." : "이야." : polite ? "예요." : "야.";
    internal static string Subject(string word) => Closed(word) is { } closed ? closed ? "이" : "가" : "이(가)";
    internal static string Object(string word) => Closed(word) is { } closed ? closed ? "을" : "를" : "을(를)";
    internal static string Topic(string word) => Closed(word) is { } closed ? closed ? "은" : "는" : "은(는)";

    // 받침이 있는지. 숫자는 읽는 소리를 따르고 한글과 숫자가 아니면 모른다.
    private static bool? Closed(string word) => word[^1] switch
    {
        >= '가' and <= '힣' and var c => (c - '가') % 28 != 0,
        >= '0' and <= '9' and var c => c is '0' or '1' or '3' or '6' or '7' or '8',
        _ => null
    };
}

public sealed partial class NpcAgent
{
    internal static bool Polite(SpeechProfile profile) => profile.Voice.Contains("존댓말", StringComparison.Ordinal);

    // 감정의 ID도 게임이 공개한 이름으로만 말한다.
    private SpeechContext PublicContext(SpeechScene scene, Func<Npc.Memory.Experience, string?>? describe, string? topic)
    {
        if (scene.HasRecords && topic != null && !HasOwnPurpose(scene) && scene.Facts == null &&
            scene.Motive == null && IsRecordQuestion(topic))
            return DescribeForSpeech(scene.Listener, scene.Speaker) with { Record = FindRecord(scene, topic) };
        var context = DescribeForSpeech(scene.Listener, scene.Speaker, describe, topic);
        if (scene.ReadRecord != null) return context with { Record = scene.ReadRecord() };
        if (scene.Facts is not { } facts || context.Emotion is not { } kind) return context;
        var label = facts.Label(new(SpeechSubjectKind.Emotion, kind));
        return label == null ? context with { Emotion = null, Intensity = 0, MoodHidden = true } : context with { Emotion = label.Name };
    }

    private static string? Explain(SpeechScene scene, SpeechCue cue)
    {
        if (scene.Motive != null) return scene.Motive(cue)?.Trim();
        var kind = cue.Kind == SpeechCueKind.Goal ? SpeechSubjectKind.Need : SpeechSubjectKind.Action;
        var label = scene.Facts?.Label(new(kind, cue.Id, cue.TargetId) { Cue = cue.Kind, RequesterId = cue.RequesterId });
        return label == null ? null : SpeechFact.Describe(cue, label, scene);
    }

    // 뜻을 풀이하지 않는다. 바로 앞에서 사실을 말한 상대가 이 낱말을 썼을 때만 그 이유를 묻는 말로 본다.
    private static bool AsksWhy(string text) => WordsOf(text).Any(w => w is "왜" or "왜요" or "왜죠");

    private bool AsksWhy(Conversation conversation, SpeechScene scene) => scene.Facts is { } facts &&
        (facts.AskedWhy || conversation.ToldBy(Id) != null && AsksWhy(conversation.Last!.Text));

    // 게임이 할 말을 따로 정했으면 앞의 말을 이어 가지 않는다.
    private static bool HasOwnPurpose(SpeechScene scene) =>
        scene.Intent != null || scene.Focus != null || scene.RequestOutcome != CommandResult.None;

    // 이번 말이 답을 전해야 하면 true다. 이때 fact가 null이면 말하지 않는다.
    // 게임이 새로 준 답이 먼저이고, 없으면 이 대화에서 방금 전한 답의 이유를 이어 간다.
    private bool TryGround(Conversation conversation, SpeechScene scene, out SpeechAnswer? answer, out SpeechFact? fact)
    {
        (answer, fact) = (scene.Facts?.Answer, null);
        bool why = AsksWhy(conversation, scene);
        var told = why ? conversation.ToldBy(Id) : null;
        var said = told?.Context.Fact is { } spoken ? spoken with { Why = false } : null;
        if (answer != null)
        {
            // 이름이 같아도 다른 판단이면 앞서 말한 이유를 물은 것이 아니므로 새 답부터 전한다.
            fact = Ground(answer, scene);
            if (fact != null && (scene.Facts!.AskedWhy || why && fact == said)) fact = fact with { Why = true };
            return true;
        }
        if (said == null && told?.Context.Cue == null && scene.Facts?.Partner is { } question && !HasOwnPurpose(scene) &&
            (scene.Facts.AskedWhy || conversation.Last is { } last && last.Speaker == scene.Listener && AsksWhy(last.Text)))
        {
            fact = GroundChoice(question, scene);
            return true;
        }
        if (said == null || HasOwnPurpose(scene)) return false;
        answer = told!.Answer!;
        fact = Ground(answer, scene);
        fact = fact == said ? said with { Why = true } : null;
        return true;
    }

    // 지금도 사실이고 공개해도 되는 답만 돌려준다.
    private SpeechFact? Ground(SpeechAnswer source, SpeechScene scene)
    {
        var (decision, agenda, request) = (source.Decision, source.Agenda, source.Request);
        var order = request.Order;
        if (request.Requester != scene.Listener || agenda.Tick != Tick) return null;
        bool accepted = decision.Answer == RequestAnswer.Accept;
        // 제안과 약속은 장부에 그대로 있을 때만 말한다. 거두거나 만료되거나 시작하면 이미 만든 말도 버린다.
        if (source.Deal is { } deal && (source.Speaker != this || source.Book!.Find(deal.Offer.Id) != deal)) return null;
        if (accepted && source.Deal is { Stage: DealStage.Booked })
        {
            if (agenda.Find(source.Deal.ActivityId!.Value) == null) return null;
        }
        else if (accepted)
        {
            // 따르겠다는 말은 이 답으로 시작한 그 일을 아직 하고 있고 접었다는 일정에서도 빠졌을 때만 한다.
            if (Execution.Current is not { Command: CommandResult.Accepted } job || job.ActionId != order.Id || job.TargetId != order.TargetId ||
                decision.Started != (Id, job.Order.Id) || job.Order.RequesterId != scene.Listener || decision.Held.Any(h => h.ActivityId is { } id && agenda.Find(id)?.Includes(Id) == true))
                return null;
        }
        else
        {
            var now = source.At is { } at ? WeighLater(agenda, request, at, source.Known, source.Tuning, source.Facts)
                : WeighRequest(agenda, request, source.Known, source.Tuning, source.Facts);
            var (before, after) = (Cause(decision), Cause(now));
            if (now.Answer != decision.Answer || now.Reason != decision.Reason ||
                (before?.ActionId, before?.ActivityId, before?.OrderId) != (after?.ActionId, after?.ActivityId, after?.OrderId)) return null;
        }

        var label = scene.Facts!.Label;
        if (label(new(SpeechSubjectKind.Action, order.Id, order.TargetId)) is not { } asked) return null;
        var cause = Cause(decision);
        var subject = cause == null ? null : SubjectOf(cause, source);
        var reason = subject != null ? label(subject)
            : accepted ? null : label(new(SpeechSubjectKind.Circumstance, decision.Reason));
        // 같은 이름이면 무엇 때문에 무엇을 못 하는지 구별되지 않는다.
        if (reason?.Name == asked.Name) reason = null;
        // 시각의 이름을 숨겨도 나중에 하겠다는 것까지는 사실이다.
        var when = source.Deal == null ? null : label(new(SpeechSubjectKind.Time,
            source.Deal.StartsAt.ToString(System.Globalization.CultureInfo.InvariantCulture)))?.Name ?? "나중";
        return new(new(order.Id, order.TargetId, request.Urgency, decision.Reason, subject, cause?.OrderId, decision.Started?.Order)
            { Deal = source.Deal == null ? null : (source.Deal.Offer.Id, source.Deal.StartsAt) },
            decision.Answer, asked, reason, reason != null && cause?.ActivityId != null, decision.Reason == "unwilling") { When = when, Then = source.At != null };
    }

    // 답을 가른 일 하나. WeighRequest가 견준 기준과 같다. 수락할 때 값을 견주지 않은 일은 누구의 일인지 알 수 없어 내세우지 않는다.
    private static HeldWork? Cause(RequestDecision decision)
    {
        if (decision.Answer == RequestAnswer.Accept)
            return decision.Held.Where(h => h.Score != null).OrderByDescending(h => h.Total).FirstOrDefault();
        if (decision.Reason is not ("committed" or "own_plan" or "own_work")) return null;
        return decision.Held.FirstOrDefault(h => h.Total == null) ?? decision.Held.OrderByDescending(h => h.Total).FirstOrDefault();
    }

    private SpeechSubject SubjectOf(HeldWork held, SpeechAnswer source)
    {
        if (held.ActivityId is not { } id)
            return new(SpeechSubjectKind.Action, held.ActionId, held.TargetId) { RequesterId = held.RequesterId };
        // 부탁받아 비운 시간이면 누구의 어떤 일인지 일정에 있다. 일정이 이미 사라졌어도 그 사람의 일이라고 게임에 알린다.
        if (held.RequesterId != null)
            return new(SpeechSubjectKind.Action, held.ActionId, held.TargetId) { ActivityId = id, RequesterId = held.RequesterId };
        // 그 밖의 일정에는 대상이 없다. 같은 ID의 후보가 여러 대상에 있으면 어느 것인지 모르므로 비워 둔다.
        var targets = source.Known.Where(o => o.Id == held.ActionId).Select(o => o.TargetId).Distinct().ToArray();
        var organizer = source.Agenda.Find(id)?.Organizer;
        return new(SpeechSubjectKind.Action, held.ActionId, targets.Length == 1 ? targets[0] : null)
            { ActivityId = id, RequesterId = organizer == Id ? null : organizer };
    }

    private bool FactHolds(Conversation conversation, SpeechScene scene, SpeechContext context, string line, out SpeechAnswer? answer)
    {
        answer = null;
        return context.Fact is not { } fact || TryGround(conversation, scene, out answer, out var now) && now == fact &&
            fact.Lines(Polite(context.Profile)).Contains(line, StringComparer.Ordinal);
    }
}
