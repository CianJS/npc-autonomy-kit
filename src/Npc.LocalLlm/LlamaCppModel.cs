using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Npc.Autonomy;

namespace Npc.LocalLlm;

/// <summary>같은 PC에서 실행하는 llama.cpp와 Qwen3의 짧은 대사 전용 클라이언트.</summary>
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

    public async Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken)
    {
        if (prompt == null) throw new ArgumentNullException(nameof(prompt));
        cancellationToken.ThrowIfCancellationRequested();
        var selection = prompt.Choices.Count > 0;
        var options = selection ? string.Concat(prompt.Choices.Select((line, i) => $"\n{(char)('A' + i)} {line}")) : "";
        var request = new Request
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
        using var response = await _http.PostAsync("completion", body, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var content = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        var result = (Response?)new DataContractJsonSerializer(typeof(Response)).ReadObject(content);
        cancellationToken.ThrowIfCancellationRequested();
        var text = result?.Content?.Trim();
        if (result?.StopType is not ("eos" or "word") || result.Truncated != false) return null;
        if (!selection) return prompt.Accepts(text) ? text : null;
        if (text?.Length != 1) return null;
        int index = text[0] - 'A';
        return index >= 0 && index < prompt.Choices.Count ? prompt.Choices[index] : null;
    }

    private const string Labels = "ABCDEFGHIJKLMNOP";

    public void Dispose() => _http.Dispose();

    [DataContract]
    private sealed class Request
    {
        [DataMember(Name = "prompt")] public string Prompt { get; set; } = "";
        [DataMember(Name = "grammar", EmitDefaultValue = false)] public string? Grammar { get; set; }
        [DataMember(Name = "n_predict")] public int Limit { get; set; }
        [DataMember(Name = "temperature")] public double Temperature { get; set; }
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
