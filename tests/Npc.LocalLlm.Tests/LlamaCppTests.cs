using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Npc.Autonomy;
using Npc.LocalLlm;
using Xunit;

namespace Tests;

public sealed class LlamaCppTests
{
    [Fact]
    public async Task MapsOneLetterBackToTheOriginalTextWithoutPuttingUserTextInTheGrammar()
    {
        var prompt = new DialoguePrompt("선물에 감사한다.", "반말", "고마워!", "너는 \"최고\"야.");
        var (text, json) = await Exchange(prompt, new { content = "B", stop_type = "eos", truncated = false });
        Assert.Equal("너는 \"최고\"야.", text);
        Assert.Contains(prompt.Scene, json.GetProperty("prompt").GetString());
        Assert.Contains(prompt.Voice, json.GetProperty("prompt").GetString());
        Assert.Contains("A 고마워!\nB 너는 \"최고\"야.", json.GetProperty("prompt").GetString());
        Assert.Equal("root ::= [AB]", json.GetProperty("grammar").GetString());
        Assert.True(json.GetProperty("cache_prompt").GetBoolean());
        Assert.Equal(2, json.GetProperty("n_predict").GetInt32());
    }

    [Theory]
    [InlineData("위험해!", "eos", false)]
    [InlineData("B", "eos", false)]
    [InlineData("AA", "eos", false)]
    [InlineData("A", "limit", false)]
    [InlineData("A", "eos", true)]
    [InlineData("A", null, false)]
    public async Task RejectsTruncationAndUnlistedPhrases(string content, string? stop, bool truncated)
    {
        var (text, _) = await Exchange(new("인사", "반말", "고마워!"),
            new { content, stop_type = stop, truncated });
        Assert.Null(text);
    }

    [Fact]
    public async Task UnconstrainedBanterDoesNotSendAGrammar()
    {
        var (text, json) = await Exchange(new("인사", "반말"), new { content = "반가워!", stop_type = "word", truncated = false });
        Assert.Equal("반가워!", text);
        Assert.False(json.TryGetProperty("grammar", out _));
        Assert.Equal(32, json.GetProperty("n_predict").GetInt32());
    }

    [Fact]
    public async Task RejectsIncompleteMetadata()
    {
        var (text, _) = await Exchange(new("인사", "반말"), new { content = "반가워!", stop_type = "word" });
        Assert.Null(text);
    }

    [Fact]
    public async Task RejectsRedirectAndRespectsAlreadyCancelledRequests()
    {
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            Exchange(new("인사", "반말"), new { }, "307 Temporary Redirect\r\nLocation: /elsewhere"));
        using var model = new LlamaCppModel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            model.GenerateAsync(new("hi", "polite"), new CancellationToken(true)));
    }

    private static async Task<(string? Text, JsonElement Request)> Exchange(
        DialoguePrompt prompt, object response, string status = "200 OK")
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        int port = ((IPEndPoint)server.LocalEndpoint).Port;
        using var model = new LlamaCppModel(port);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var token = timeout.Token;
        var result = model.GenerateAsync(prompt, token);
        using var client = await server.AcceptTcpClientAsync(token);
        using var stream = client.GetStream();
        // Read a byte per character so Content-Length also works for UTF-8 Korean.
        using var reader = new StreamReader(stream, Encoding.Latin1);
        Assert.Equal("POST /completion HTTP/1.1", await reader.ReadLineAsync(token));
        int length = 0;
        while (await reader.ReadLineAsync(token) is { Length: > 0 } header)
            if (header.StartsWith("Content-Length: ")) length = int.Parse(header[16..]);
        Assert.InRange(length, 1, 16384);
        var body = new char[length];
        Assert.Equal(length, await reader.ReadBlockAsync(body, token));
        var request = JsonSerializer.Deserialize<JsonElement>(Encoding.Latin1.GetBytes(body));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(response);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"), token);
        await stream.WriteAsync(bytes, token);
        return (await result, request);
    }
}
