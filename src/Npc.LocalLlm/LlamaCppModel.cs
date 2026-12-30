using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using Npc.Autonomy;

namespace Npc.LocalLlm;

/// <summary>같은 PC의 llama.cpp에 선택형 대사 또는 대화를 요청한다.</summary>
public sealed class LlamaCppModel : IPreparableDialogueModel, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _singleSentence;
    private readonly bool _adaptToBudget;
    private readonly SpeechCost _cost = new();

    /// <summary>측정한 속도와 남은 기한 때문에 자유 대화의 선택적 두 번째 문장을 요청하지 않은 횟수.</summary>
    public int BudgetedReplies => _cost.Limited;

    public LlamaCppModel(int port = 18083) : this(port, false) { }

    /// <summary>singleSentence를 켜면 사용자 말에 대한 일반 생성 대답을 완결된 한 문장으로 제한한다. 다른 형식은 그대로다.</summary>
    public LlamaCppModel(int port, bool singleSentence) : this(port, singleSentence, true) { }

    /// <summary>adaptToBudget을 끄면 느린 서버에서도 한두 문장 형식을 유지한다. singleSentence가 우선한다.</summary>
    public LlamaCppModel(int port, bool singleSentence, bool adaptToBudget)
    {
        _singleSentence = singleSentence;
        _adaptToBudget = adaptToBudget;
        _http = Connect(port, TimeSpan.FromSeconds(15));
    }

    // 같은 PC의 서버에만 연결한다. 프록시, 리디렉션, 쿠키를 쓰지 않고 응답 크기와 시간을 제한한다.
    internal static HttpClient Connect(int port, TimeSpan limit)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        return new HttpClient(new HttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false
        })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
            MaxResponseContentBufferSize = 32768,
            Timeout = limit
        };
    }

    /// <summary>직접 호출용. 취소하면 연결을 끊고 바로 끝낸다.</summary>
    public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken) =>
        SendAsync(prompt, cancellationToken, cancellationToken);

    // DialogueService는 이 작업이 끝날 때까지 슬롯을 유지한다. 1슬롯 llama.cpp는 연결이 끊겨도 생성을 몇 초 더
    // 계속하므로, 보낸 요청은 HttpClient 제한 시간 안에서 응답을 끝까지 받아 서버가 실제로 빌 때까지 슬롯을 쥔다.
    Task<string?> IDialogueModel.GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken) =>
        SendAsync(prompt, CancellationToken.None, cancellationToken);

    private async Task<string?> SendAsync(DialoguePrompt prompt, CancellationToken transportToken,
        CancellationToken cancellationToken)
    {
        if (prompt == null) throw new ArgumentNullException(nameof(prompt));
        cancellationToken.ThrowIfCancellationRequested();
        var selection = prompt.Choices.Count > 0;
        var options = selection ? string.Concat(prompt.Choices.Select((line, i) => $"\n{(char)('A' + i)} {line}")) : "";
        var request = prompt.Messages != null ? ConversationRequest(prompt, _singleSentence || _adaptToBudget && _cost.Limit(prompt)) : new Request
        {
            Prompt = selection ? $"대사 선택\n{prompt.Voice}\n{prompt.Scene}{options}\n답:"
                : $"<|im_start|>system\n짧은 한국어 한 문장으로 대답해. {prompt.Voice}.<|im_end|>\n" +
                  $"<|im_start|>user\n{prompt.Scene} /no_think<|im_end|>\n" +
                  "<|im_start|>assistant\n<think>\n\n</think>\n\n",
            Temperature = selection ? 1.0 : 0.7,
            Grammar = selection ? $"root ::= [{Labels.Substring(0, prompt.Choices.Count)}]" : null,
            Limit = selection ? 2 : 32
        };
        var result = await PostAsync(_http, request, transportToken, cancellationToken).ConfigureAwait(false);
        if (_adaptToBudget && !_singleSentence && prompt.Messages != null && result?.Timing is { } timing) _cost.Observe(timing);
        return Accept(prompt, request, result);
    }

    // transportToken은 연결을 끊고, cancellationToken은 응답을 버리기만 한다.
    internal static async Task<Response?> PostAsync(HttpClient http, Request request, CancellationToken transportToken,
        CancellationToken cancellationToken)
    {
        using var body = new ByteArrayContent(Serialize(request));
        body.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        cancellationToken.ThrowIfCancellationRequested();
        using var response = await http.PostAsync("completion", body, transportToken).ConfigureAwait(false);
        // 취소된 호출은 끝까지 받은 응답도 쓰지 않는다.
        cancellationToken.ThrowIfCancellationRequested();
        response.EnsureSuccessStatusCode();
        using var content = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        return (Response?)new DataContractJsonSerializer(typeof(Response)).ReadObject(content);
    }

    // 서버는 프롬프트 묶음을 읽는 도중에는 취소를 받지 못한다. 조금씩 늘려 보내면 실제 요청이 조각 하나만 기다린다.
    // 각 조각은 실제 프롬프트의 앞부분 그대로다. 고정한 b13368은 n_predict 0에도 토큰 하나를 뽑으므로 처음부터 1로 요청한다.
    // 그 토큰은 플레이어의 말도 NPC의 답도 아니다. 응답 본문을 해석하지 않고 버리며 어디에도 넘기지 않는다.
    async Task IPreparableDialogueModel.PrepareAsync(IReadOnlyList<SpeechMessage> messages, CancellationToken cancellationToken)
    {
        if (messages == null) throw new ArgumentNullException(nameof(messages));
        foreach (var prefix in Prefixes(Transcript(messages) + "<|start_header_id|>user<|end_header_id|>\n\n"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var body = new ByteArrayContent(Serialize(new Request { Prompt = prefix, Limit = 1 }));
            body.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            // 보낸 조각은 끝까지 받는다. 연결만 끊으면 서버가 비었는지 알 수 없다.
            using var response = await _http.PostAsync("completion", body, CancellationToken.None).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
        }
    }

    private const int PrefixStep = 96;

    // 줄이 끝난 자리에서만 나누어 다음 조각에서 다시 읽을 토큰을 줄인다.
    internal static IEnumerable<string> Prefixes(string text)
    {
        int sent = 0;
        for (int i = PrefixStep; i < text.Length; i++)
        {
            if (i - sent < PrefixStep || text[i - 1] != '\n' || text[i] == '\n') continue;
            sent = i;
            yield return text.Substring(0, i);
        }
        yield return text;
    }

    private static string Transcript(IReadOnlyList<SpeechMessage> messages, string? recallQuestion = null)
    {
        var prompt = new System.Text.StringBuilder();
        for (int i = 0; i < messages.Count; i++)
        {
            var message = messages[i];
            prompt.Append("<|start_header_id|>").Append(message.Role).Append("<|end_header_id|>\n\n")
                .Append(recallQuestion != null && i == messages.Count - 1 ? recallQuestion : message.Content);
            prompt.Append("<|eot_id|>");
        }
        return prompt.ToString();
    }

    internal static byte[] Serialize(Request request)
    {
        using var buffer = new MemoryStream();
        new DataContractJsonSerializer(typeof(Request)).WriteObject(buffer, request);
        return buffer.ToArray();
    }

    internal static string? Accept(DialoguePrompt prompt, Request request, Response? result)
    {
        var text = result?.Content?.Trim();
        if (result?.StopType is not ("eos" or "word") || result.Truncated != false) return null;
        if (prompt.Choices.Count == 0)
            return prompt.Accepts(text) && (request.OnlyLine == null || MatchesLine(text!, request.OnlyLine)) ? text : null;
        if (text?.Length != 1) return null;
        int index = text[0] - 'A';
        return index >= 0 && index < prompt.Choices.Count ? prompt.Choices[index] : null;
    }

    private const string Labels = "ABCDEFGHIJKLMNOP";

    // line 규칙은 따옴표와 공백을 빼면 정규식과 같다. 문법을 어긴 응답은 자르지 않고 버린다.
    private static bool MatchesLine(string text, string line) =>
        Regex.IsMatch(text, "^" + line.Replace("\"", "") + @"\z", RegexOptions.IgnorePatternWhitespace);

    internal static bool CanLimit(DialoguePrompt dialogue) => !dialogue.IsAutomatic && dialogue.Focus == null &&
        dialogue.RequestAccepted == null && dialogue.Lines == null;

    internal const int ConversationTokens = 64;

    internal static Request ConversationRequest(DialoguePrompt dialogue, bool singleSentence)
    {
        bool single = singleSentence && CanLimit(dialogue);
        bool polite = dialogue.Voice.Contains("존댓말", StringComparison.Ordinal);
        string line = polite
            ? "[가-힣] [가-힣0-9 ,]* (\"요\" | \"죠\" | \"니다\" | \"니까\") [.!?~]"
            : "[가-힣] ([가-힣0-9 ,…~-]* [가-힣])? [.!?~]";
        if (dialogue.Focus?.Form == SpeechForm.Question)
            line = polite ? "[가-힣] [가-힣0-9 ]* (\"요\" | \"죠\" | \"니까\") [?]" : "[가-힣] [가-힣0-9 ]* [?]";
        if (dialogue.Focus?.Form == SpeechForm.Request)
            line = "[가-힣] [가-힣0-9 ]* " + (polite
                ? "(\"주세요.\" | \"주시겠어요?\" | \"주실래요?\" | \"주실 수 있을까요?\" | \"부탁드려요.\")"
                : "(\"줘.\" | \"줘!\" | \"줄래?\" | \"부탁해.\")");
        // 게임이 이미 처리한 요청에만 동의·거절의 말머리를 제한한다. 사용자 입력은 문법에 넣지 않는다.
        string root = dialogue.RequestAccepted switch
        {
            true => polite ? "(\"네, \" | \"좋아요, \" | \"물론이죠, \") line"
                : "(\"응, \" | \"좋아, \" | \"그럼, \") line",
            false => polite
                ? "(\"아니요, \" | \"미안하지만 \" | \"죄송하지만 \") line" : "(\"아니, \" | \"미안하지만 \" | \"미안, \") line",
            _ when dialogue.Focus?.FirstPerson == true => polite ? "\"제가 \" line" : "\"내가 \" line",
            _ => single || dialogue.IsAutomatic || dialogue.Focus != null ? "line" : "line (\" \" line)?"
        };
        // 실제 답을 전하는 말은 키트가 만든 틀만 생성할 수 있다. 한글, 숫자, 문장 부호뿐이라 문법의 따옴표를 벗어나지 않는다.
        if (dialogue.Lines != null) (root, line) = ("line", string.Join(" | ", dialogue.Lines.Select(l => $"\"{l}\"")));
        return new Request
        {
            Prompt = Transcript(dialogue.Messages!, dialogue.RecallQuestion) + "<|start_header_id|>assistant<|end_header_id|>\n\n",
            Grammar = "root ::= " + root + "\nline ::= " + line,
            Temperature = 0,
            RepeatPenalty = 1.06,
            Stop = new[] { "\n", "<|eot_id|>" },
            Limit = dialogue.Focus == null ? ConversationTokens : 40,
            OnlyLine = single ? line : null
        };
    }

    public void Dispose() => _http.Dispose();

    [DataContract]
    internal sealed class Request
    {
        [DataMember(Name = "prompt")] public string Prompt { get; set; } = "";
        [DataMember(Name = "grammar", EmitDefaultValue = false)] public string? Grammar { get; set; }
        [DataMember(Name = "n_predict")] public int Limit { get; set; }
        [DataMember(Name = "temperature")] public double Temperature { get; set; }
        [DataMember(Name = "repeat_penalty", EmitDefaultValue = false)] public double RepeatPenalty { get; set; }
        [DataMember(Name = "cache_prompt")] public bool CachePrompt { get; set; } = true;
        [DataMember(Name = "stop")] public string[] Stop { get; set; } = new[] { "\n", "<|im_end|>" };
        // DataMember가 아니므로 전송하지 않는다. 응답이 이 규칙 한 번과 정확히 맞아야 할 때만 채운다.
        public string? OnlyLine { get; set; }
    }

    [DataContract]
    internal class Response
    {
        [DataMember(Name = "content")] public string? Content { get; set; }
        [DataMember(Name = "stop_type")] public string? StopType { get; set; }
        [DataMember(Name = "truncated")] public bool? Truncated { get; set; }
        [DataMember(Name = "timings")] public SpeechTiming? Timing { get; set; }
    }

    [DataContract]
    internal sealed class SpeechTiming
    {
        [DataMember(Name = "prompt_ms")] public double ReadMs { get; set; }
        [DataMember(Name = "predicted_n")] public int Tokens { get; set; }
        [DataMember(Name = "predicted_ms")] public double WriteMs { get; set; }
    }
}
