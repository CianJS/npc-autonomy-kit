using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Npc.Autonomy;
using Npc.Decision;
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
    public async Task ConversationWritesRealRolesAndPlainKoreanWithoutAnyChoices()
    {
        using var server = Listen(out int port);
        using var model = new LlamaCppModel(port);
        using var actor = new NpcAgent("hidden-actor");
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var chat = new Conversation(actor.Id, "hidden-player");
        var scene = new SpeechScene(new("누리", "수줍은 직원", "존댓말"), chat.Second, "주인", "아침 식사");
        var service = new DialogueService(model);
        foreach (var (input, answer) in new[] { ("아침 먹었어?", "죽을 먹었어요."), ("어땠어?", "맛있었어요.") })
        {
            chat.Hear(chat.Second, input);
            var turn = actor.TryBeginSpeech(chat, scene, service)!;
            using var client = await server.AcceptTcpClientAsync(guard.Token);
            using var stream = client.GetStream();
            var request = await ReadRequest(stream, guard.Token);
            var prompt = request.GetProperty("prompt").GetString()!;
            Assert.DoesNotContain("hidden-", prompt);
            Assert.Contains(input, prompt);
            Assert.DoesNotContain(input, request.GetProperty("grammar").GetString());
            Assert.Equal(64, request.GetProperty("n_predict").GetInt32());
            Assert.DoesNotContain("대사 선택", prompt);
            if (chat.Lines.Count > 1)
            {
                Assert.True(prompt.IndexOf("죽을 먹었어요.", StringComparison.Ordinal) <
                    prompt.IndexOf(input, StringComparison.Ordinal));
                Assert.Contains("assistant<|end_header_id|>\n\n죽을 먹었어요.<|eot_id|><|start_header_id|>user<|end_header_id|>\n\n어땠어?", prompt);
            }
            await Respond(stream, new { content = answer, stop_type = "eos", truncated = false }, guard.Token);
            await turn.Ready.WaitAsync(guard.Token);
            Assert.True(actor.TryPresentSpeech(turn, chat, scene, out var shown));
            Assert.Equal(answer, shown!.Text);
        }
    }

    [Fact]
    public async Task FocusedRequestUsesShortGrammarWithoutAddingGameOrPlayerText()
    {
        using var server = Listen(out int port);
        using var model = new LlamaCppModel(port);
        using var actor = new NpcAgent("speaker");
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var chat = new Conversation(actor.Id, "player");
        chat.Hear("player", "무엇이 불편하니?");
        var scene = new SpeechScene(new("현", "이른 출근", "존댓말"), "player", "민호", "늦은 저녁")
            { Focus = new("소리", SpeechForm.Request, firstPerson: true) };
        var turn = actor.TryBeginSpeech(chat, scene, new DialogueService(model))!;
        using var client = await server.AcceptTcpClientAsync(guard.Token);
        using var stream = client.GetStream();
        var request = await ReadRequest(stream, guard.Token);
        var grammar = request.GetProperty("grammar").GetString()!;
        Assert.Contains("제가 ", grammar);
        Assert.Contains("주세요.", grammar);
        Assert.DoesNotContain("소리", grammar);
        Assert.DoesNotContain("불편", grammar);
        Assert.Equal(40, request.GetProperty("n_predict").GetInt32());
        await Respond(stream, new { content = "저는 피곤해서 소리를 줄여 주세요.", stop_type = "eos", truncated = false }, guard.Token);
        await turn.Ready.WaitAsync(guard.Token);
        Assert.True(actor.TryPresentSpeech(turn, chat, scene, out _));
    }

    [Theory]
    [InlineData("존댓말", "죽을 먹었어요.", "죽을 먹었어요. 맛있었어요!")]
    [InlineData("반말", "와~ 죽을 먹었어!", "죽을 먹었어. 맛있었어!")]
    public async Task SingleSentenceOnlyDropsTheOptionalSecondLineFromTheGrammar(string voice, string one, string two)
    {
        var usual = await Talk(false, two, voice: voice);
        var single = await Talk(true, one, voice: voice);
        Assert.Equal(two, usual.Shown);
        Assert.Equal(one, single.Shown);
        var grammar = usual.Request.GetProperty("grammar").GetString()!;
        Assert.StartsWith("root ::= line (\" \" line)?\nline ::= ", grammar);
        Assert.Equal(grammar.Replace("line (\" \" line)?", "line"), single.Request.GetProperty("grammar").GetString());
        Assert.Equal(64, single.Request.GetProperty("n_predict").GetInt32());
        Assert.Equal(Others(usual.Request), Others(single.Request));

        static string[] Others(JsonElement request) => request.EnumerateObject()
            .Where(p => p.Name != "grammar").Select(p => p.ToString()).ToArray();
    }

    [Theory]
    [InlineData("존댓말", "죽을 먹었어요. 맛있었어요.", "eos")]
    [InlineData("존댓말", "죽을 먹었어요~ 맛있었어요.", "eos")]
    [InlineData("반말", "죽을 먹었어. 맛있었어!", "eos")]
    [InlineData("존댓말", "죽을 먹었.", "eos")]
    [InlineData("존댓말", "죽을 먹었어요", "eos")]
    [InlineData("존댓말", "죽을 먹었어요.", "limit")]
    public async Task SingleSentenceDiscardsOtherRepliesWithoutChoppingOrStoringThem(string voice, string answer, string stop)
    {
        var (shown, _, lines) = await Talk(true, answer, stop, voice);
        Assert.Null(shown);
        Assert.Equal(1, lines); // Only the player's line.
    }

    [Fact]
    public async Task SingleSentenceLeavesEveryOtherRequestAndReplyAlone()
    {
        const string answer = "제가 소리를 확인했어요. 소리를 줄여 주실래요?";
        foreach (var (hear, change) in new (bool, Func<SpeechScene, SpeechScene>)[]
        {
            (false, s => s),
            (true, s => s with { RequestOutcome = CommandResult.Accepted }),
            (true, s => s with { RequestOutcome = CommandResult.Refused }),
            (true, s => s with { Focus = new("소리", SpeechForm.Question) }),
            (true, s => s with { Focus = new("소리", SpeechForm.Request, firstPerson: true) })
        })
        {
            var usual = await Talk(false, answer, hear: hear, change: change);
            var single = await Talk(true, answer, hear: hear, change: change);
            Assert.Equal(answer, usual.Shown);
            Assert.Equal(answer, single.Shown);
            Assert.Equal(usual.Request.GetRawText(), single.Request.GetRawText());
        }
        foreach (var (prompt, content, expected) in new[]
        {
            (new DialoguePrompt("인사", "반말", "고마워!", "반가워. 어서 와!"), "B", "반가워. 어서 와!"),
            (new DialoguePrompt("인사", "반말"), "반가워. 어서 와!", "반가워. 어서 와!")
        })
        {
            var response = new { content, stop_type = "eos", truncated = false };
            var usual = await Exchange(prompt, response);
            var single = await Exchange(prompt, response, singleSentence: true);
            Assert.Equal(expected, usual.Text);
            Assert.Equal(expected, single.Text);
            Assert.Equal(usual.Request.GetRawText(), single.Request.GetRawText());
        }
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

    [Fact]
    public async Task DirectCancellationStopsBeforeTheDelayedResponseAndNeverReturnsIt()
    {
        using var server = Listen(out int port);
        using var model = new LlamaCppModel(port);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var cancel = new CancellationTokenSource();
        var result = model.GenerateAsync(new("인사", "반말", "고마워!"), cancel.Token);
        using var client = await server.AcceptTcpClientAsync(guard.Token);
        using var stream = client.GetStream();
        await ReadRequest(stream, guard.Token);
        cancel.Cancel();
        // 직접 호출자는 서버가 응답하기 전에 바로 취소로 끝난다.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.WaitAsync(TimeSpan.FromSeconds(2)));
        try { await Respond(stream, new { content = "A", stop_type = "eos", truncated = false }, guard.Token); }
        catch (IOException) { } // 클라이언트가 이미 연결을 끊었을 수 있다.
        await Task.Delay(100, guard.Token);
        Assert.True(result.IsCanceled || result.IsFaulted);
    }

    [Fact]
    public async Task TimedOutLineKeepsTheSlotBusyUntilTheServerFinishesThenRecovers()
    {
        using var server = Listen(out int port);
        using var model = new LlamaCppModel(port);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var service = new DialogueService(model, timeoutMilliseconds: 400);
        var prompt = new DialoguePrompt("인사", "반말", "고마워!", "반가워.");
        var first = service.ReplyAsync(prompt, "기본");
        using (var client = await server.AcceptTcpClientAsync(guard.Token))
        using (var stream = client.GetStream())
        {
            await ReadRequest(stream, guard.Token);
            Assert.Equal(new DialogueResult("기본", DialogueSource.Timeout), await first.WaitAsync(guard.Token));
            await Task.Delay(17, guard.Token);
            var clock = Stopwatch.StartNew();
            var second = await service.ReplyAsync(prompt, "기본");
            Assert.True(clock.ElapsedMilliseconds < 100, $"The second line took {clock.ElapsedMilliseconds}ms.");
            Assert.Equal(new DialogueResult("기본", DialogueSource.Busy), second);
            await Respond(stream, new { content = "A", stop_type = "eos", truncated = false }, guard.Token);
        }

        // 늦은 응답은 캐시되지 않고, 서버가 비면 다음 요청이 같은 모델로 정상 처리된다.
        var accept = server.AcceptTcpClientAsync(guard.Token).AsTask();
        Task<DialogueResult> next;
        while (true)
        {
            next = service.ReplyAsync(prompt, "기본");
            if (!next.IsCompleted || (await next).Source != DialogueSource.Busy) break;
            await Task.Delay(5, guard.Token);
        }
        using var again = await accept;
        using var replyStream = again.GetStream();
        await ReadRequest(replyStream, guard.Token);
        await Respond(replyStream, new { content = "B", stop_type = "eos", truncated = false }, guard.Token);
        Assert.Equal(new DialogueResult("반가워.", DialogueSource.Model), await next.WaitAsync(guard.Token));
    }

    // One generated turn from the request to the presented line, using the original constructor unless single.
    private static async Task<(string? Shown, JsonElement Request, int Lines)> Talk(bool single, string content,
        string stop = "eos", string voice = "존댓말", bool hear = true, Func<SpeechScene, SpeechScene>? change = null)
    {
        using var server = Listen(out int port);
        using var model = single ? new LlamaCppModel(port, true) : new LlamaCppModel(port);
        using var actor = new NpcAgent("speaker");
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var chat = new Conversation(actor.Id, "player");
        if (hear) chat.Hear("player", "아침 먹었어?");
        var scene = new SpeechScene(new("누리", "수줍은 직원", voice), "player", "민호", "아침 식사");
        if (change != null) scene = change(scene);
        var turn = actor.TryBeginSpeech(chat, scene, new DialogueService(model))!;
        using var client = await server.AcceptTcpClientAsync(guard.Token);
        using var stream = client.GetStream();
        var request = await ReadRequest(stream, guard.Token);
        await Respond(stream, new { content, stop_type = stop, truncated = false }, guard.Token);
        await turn.Ready.WaitAsync(guard.Token);
        actor.TryPresentSpeech(turn, chat, scene, out var shown);
        return (shown?.Text, request, chat.Lines.Count);
    }

    private static async Task<(string? Text, JsonElement Request)> Exchange(
        DialoguePrompt prompt, object response, string status = "200 OK", bool singleSentence = false)
    {
        using var server = Listen(out int port);
        using var model = new LlamaCppModel(port, singleSentence);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var token = timeout.Token;
        var result = model.GenerateAsync(prompt, token);
        using var client = await server.AcceptTcpClientAsync(token);
        using var stream = client.GetStream();
        var request = await ReadRequest(stream, token);
        await Respond(stream, response, token, status);
        return (await result, request);
    }

    private static TcpListener Listen(out int port)
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        port = ((IPEndPoint)server.LocalEndpoint).Port;
        return server;
    }

    private static async Task<JsonElement> ReadRequest(NetworkStream stream, CancellationToken token)
    {
        // Read a byte per character so Content-Length also works for UTF-8 Korean.
        using var reader = new StreamReader(stream, Encoding.Latin1, false, 1024, leaveOpen: true);
        Assert.Equal("POST /completion HTTP/1.1", await reader.ReadLineAsync(token));
        int length = 0;
        while (await reader.ReadLineAsync(token) is { Length: > 0 } header)
            if (header.StartsWith("Content-Length: ")) length = int.Parse(header[16..]);
        Assert.InRange(length, 1, 16384);
        var body = new char[length];
        Assert.Equal(length, await reader.ReadBlockAsync(body, token));
        return JsonSerializer.Deserialize<JsonElement>(Encoding.Latin1.GetBytes(body));
    }

    private static async Task Respond(NetworkStream stream, object response, CancellationToken token,
        string status = "200 OK")
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(response);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"), token);
        await stream.WriteAsync(bytes, token);
    }
}
