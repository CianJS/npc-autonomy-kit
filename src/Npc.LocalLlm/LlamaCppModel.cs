using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Npc.Autonomy;

namespace Npc.LocalLlm;

/// <summary>같은 PC의 llama.cpp에 선택형 대사 또는 대화를 요청한다.</summary>
public sealed class LlamaCppModel : IDialogueModel, IDisposable
{
    private readonly HttpClient _http;

    public LlamaCppModel(int port = 18083)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        _http = new HttpClient(new HttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false
        })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
            MaxResponseContentBufferSize = 32768,
            Timeout = TimeSpan.FromSeconds(15)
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
        var request = prompt.Messages != null ? ConversationRequest(prompt) : new Request
        {
            Prompt = selection ? $"대사 선택\n{prompt.Voice}\n{prompt.Scene}{options}\n답:"
                : $"<|im_start|>system\n짧은 한국어 한 문장으로 대답해. {prompt.Voice}.<|im_end|>\n" +
                  $"<|im_start|>user\n{prompt.Scene} /no_think<|im_end|>\n" +
                  "<|im_start|>assistant\n<think>\n\n</think>\n\n",
            Temperature = selection ? 1.0 : 0.7,
            Grammar = selection ? $"root ::= [{Labels.Substring(0, prompt.Choices.Count)}]" : null,
            Limit = selection ? 2 : 32
        };
        using var buffer = new MemoryStream();
        new DataContractJsonSerializer(typeof(Request)).WriteObject(buffer, request);
        using var body = new ByteArrayContent(buffer.ToArray());
        body.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        cancellationToken.ThrowIfCancellationRequested();
        using var response = await _http.PostAsync("completion", body, transportToken).ConfigureAwait(false);
        // 취소된 호출은 끝까지 받은 응답도 쓰지 않는다.
        cancellationToken.ThrowIfCancellationRequested();
        response.EnsureSuccessStatusCode();
        using var content = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        var result = (Response?)new DataContractJsonSerializer(typeof(Response)).ReadObject(content);
        var text = result?.Content?.Trim();
        if (result?.StopType is not ("eos" or "word") || result.Truncated != false) return null;
        if (!selection) return prompt.Accepts(text) ? text : null;
        if (text?.Length != 1) return null;
        int index = text[0] - 'A';
        return index >= 0 && index < prompt.Choices.Count ? prompt.Choices[index] : null;
    }

    private const string Labels = "ABCDEFGHIJKLMNOP";

    private static Request ConversationRequest(DialoguePrompt dialogue)
    {
        var prompt = new System.Text.StringBuilder();
        foreach (var message in dialogue.Messages!)
            prompt.Append("<|start_header_id|>").Append(message.Role).Append("<|end_header_id|>\n\n")
                .Append(message.Content).Append("<|eot_id|>");
        prompt.Append("<|start_header_id|>assistant<|end_header_id|>\n\n");
        bool polite = dialogue.Voice.Contains("존댓말", StringComparison.Ordinal);
        string line = polite
            ? "[가-힣] [가-힣0-9 ,]* (\"요\" | \"죠\" | \"니다\" | \"니까\") [.!?~]"
            : "[가-힣] ([가-힣0-9 ,…~-]* [가-힣])? [.!?~]";
        // 게임이 이미 처리한 요청에만 동의·거절의 말머리를 제한한다. 사용자 입력은 문법에 넣지 않는다.
        string root = dialogue.RequestAccepted switch
        {
            true => polite ? "(\"네, \" | \"좋아요, \" | \"물론이죠, \") line"
                : "(\"응, \" | \"좋아, \" | \"그럼, \") line",
            false => polite
                ? "(\"아니요, \" | \"미안하지만 \" | \"죄송하지만 \") line" : "(\"아니, \" | \"미안하지만 \" | \"미안, \") line",
            _ => dialogue.IsAutomatic ? "line" : "line (\" \" line)?"
        };
        return new Request
        {
            Prompt = prompt.ToString(),
            Grammar = "root ::= " + root + "\nline ::= " + line,
            Temperature = 0,
            RepeatPenalty = 1.06,
            Stop = new[] { "\n", "<|eot_id|>" },
            Limit = 64
        };
    }

    public void Dispose() => _http.Dispose();

    [DataContract]
    private sealed class Request
    {
        [DataMember(Name = "prompt")] public string Prompt { get; set; } = "";
        [DataMember(Name = "grammar", EmitDefaultValue = false)] public string? Grammar { get; set; }
        [DataMember(Name = "n_predict")] public int Limit { get; set; }
        [DataMember(Name = "temperature")] public double Temperature { get; set; }
        [DataMember(Name = "repeat_penalty", EmitDefaultValue = false)] public double RepeatPenalty { get; set; }
        [DataMember(Name = "cache_prompt")] public bool CachePrompt { get; set; } = true;
        [DataMember(Name = "stop")] public string[] Stop { get; set; } = new[] { "\n", "<|im_end|>" };
    }

    [DataContract]
    private sealed class Response
    {
        [DataMember(Name = "content")] public string? Content { get; set; }
        [DataMember(Name = "stop_type")] public string? StopType { get; set; }
        [DataMember(Name = "truncated")] public bool? Truncated { get; set; }
    }
}
