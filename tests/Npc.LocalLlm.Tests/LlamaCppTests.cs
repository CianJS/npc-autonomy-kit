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

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(true, "함께 갈 이유도 전한다", false)]
    [InlineData(false, null, false)]
    public async Task SlowServerLimitsOnlyTheOptionalSentenceThenRecovers(bool adapt, string? intent, bool limit)
    {
        using var server = Listen(out int port);
        using var model = new LlamaCppModel(port, singleSentence: false, adaptToBudget: adapt);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var service = new DialogueService(model);
        async Task<JsonElement> ExchangeTurn(int responseLimit, double read, double write, string answer)
        {
            using var actor = new NpcAgent("speaker");
            var chat = new Conversation(actor.Id, "player");
            chat.Hear("player", "아침에 뭐 했어?");
            var scene = new SpeechScene(new("누리", "수줍은 직원", "존댓말"), "player", "주인", "아침 식사", Intent: intent);
            var turn = actor.TryBeginSpeech(chat, scene, service, timeoutMilliseconds: responseLimit)!;
            using var client = await server.AcceptTcpClientAsync(guard.Token);
            using var stream = client.GetStream();
            var request = await ReadRequest(stream, guard.Token);
            await Respond(stream, new { content = answer, stop_type = "eos", truncated = false,
                timings = new { prompt_ms = read, predicted_n = 21, predicted_ms = write } }, guard.Token);
            await turn.Ready.WaitAsync(guard.Token);
            Assert.True(actor.TryPresentSpeech(turn, chat, scene, out var shown));
            Assert.Equal(answer, shown!.Text);
            return request;
        }
        const string two = "아침을 먹었어요. 맛있었어요.";
        var first = await ExchangeTurn(12000, 5000, 3000, two);
        var slow = await ExchangeTurn(12000, 300, 120, limit ? "아침을 먹었어요." : two);
        var fast = await ExchangeTurn(12000, 300, 120, two);
        Assert.Equal(first.GetRawText(), fast.GetRawText());
        Assert.StartsWith("root ::= line (", first.GetProperty("grammar").GetString());
        if (!limit)
        {
            Assert.Equal(first.GetRawText(), slow.GetRawText());
            Assert.Equal(0, model.BudgetedReplies);
            return;
        }
        Assert.StartsWith("root ::= line\n", slow.GetProperty("grammar").GetString());
        Assert.Equal(first.GetProperty("prompt").GetString(), slow.GetProperty("prompt").GetString());
        Assert.Equal(64, slow.GetProperty("n_predict").GetInt32());
        Assert.Equal(1, model.BudgetedReplies);
        // 장면 전환으로 전처리만 오래 걸린 경우에도 직전의 짧은 입력과 평균 내 과소평가하지 않는다.
        await ExchangeTurn(12000, 5700, 2200, two);
        var changed = await ExchangeTurn(12000, 300, 100, "아침을 먹었어요.");
        Assert.StartsWith("root ::= line\n", changed.GetProperty("grammar").GetString());
        Assert.Equal(2, model.BudgetedReplies);
        // 직전 한 건은 기한 안에 끝나도 입력 재사용 여부에 따라 처리 시간이 크게 달라졌다.
        await ExchangeTurn(12000, 4500, 2100, "아침을 먹었어요.");
        var uncertain = await ExchangeTurn(12000, 300, 120, "아침을 먹었어요.");
        Assert.StartsWith("root ::= line\n", uncertain.GetProperty("grammar").GetString());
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

    [Fact]
    public async Task AGroundedAnswerCanOnlyBeGeneratedInItsOwnWords()
    {
        using var server = Listen(out int port);
        using var model = new LlamaCppModel(port);
        using var actor = new NpcAgent("speaker");
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var chat = new Conversation(actor.Id, "player");
        chat.Hear("player", "창고에 와 주세요.");
        var agenda = new SharedAgenda();
        var request = new AgendaRequest(new("storage", null, new("order", 0), _ => Evaluation.Block("flooded")), "player");
        var answer = new SpeechAnswer(actor.WeighRequest(agenda, request, []), agenda, request, []);
        var scene = new SpeechScene(new("누리", "수줍은 직원", "존댓말"), "player", "민호", "늦은 저녁")
        {
            Facts = new(s => s.Id == "storage" ? new("창고", SpeechLabelForm.Place) : s.Id == "flooded" ? new("침수") : null) { Answer = answer }
        };
        const string line = "지금은 침수 때문에 창고에는 갈 수 없어요.";
        var turn = actor.TryBeginSpeech(chat, scene, new DialogueService(model))!;
        using var client = await server.AcceptTcpClientAsync(guard.Token);
        using var stream = client.GetStream();
        var grammar = (await ReadRequest(stream, guard.Token)).GetProperty("grammar").GetString()!;
        Assert.StartsWith($"root ::= line\nline ::= \"{line}\" | \"", grammar);
        Assert.DoesNotContain("[", grammar);
        await Respond(stream, new { content = line, stop_type = "eos", truncated = false }, guard.Token);
        await turn.Ready.WaitAsync(guard.Token);
        Assert.True(actor.TryPresentSpeech(turn, chat, scene, out var shown));
        Assert.Equal(line, shown!.Text);
    }

    [Theory]
    [InlineData(8L, "온천 때문에 창고에는 못 가요.", true)]
    [InlineData(null, "지금은 온천 때문에 창고에는 못 가니까 나중에 다시 말해 주세요.", true)]
    [InlineData(8L, "창고 때문에 온천에는 못 가요.", false)]
    [InlineData(8L, "온천 때문에 창고에 갈게요.", false)]
    [InlineData(8L, "온천때문에창고에는못가요.", false)]
    public async Task ARealAnswerPassesTheAdapterWithAndWithoutSingleSentence(long? until, string line, bool accepted)
    {
        var requests = new List<string>();
        foreach (bool single in new[] { false, true })
        {
            using var server = Listen(out int port);
            using var model = new LlamaCppModel(port, single);
            using var actor = new NpcAgent("speaker");
            using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var chat = new Conversation(actor.Id, "player");
            chat.Hear("player", "창고에 와 주세요.");
            var agenda = new SharedAgenda();
            Assert.True(agenda.TryPlan(1, "spa", actor.Id, 2, 12));
            Opportunity[] known = [new("spa", null, new("rest", 0), _ => Evaluation.Allow(60, "open"))];
            var request = new AgendaRequest(new("storage", null, new("order", 0, Until: until), _ => Evaluation.Allow(30, "boxes"),
                new Npc.Execution.ActionPolicy(4)), "player");
            var decision = actor.WeighRequest(agenda, request, known);
            Assert.Equal((until == null ? RequestAnswer.Defer : RequestAnswer.Decline, "own_plan"), (decision.Answer, decision.Reason));
            var scene = new SpeechScene(new("누리", "수줍은 직원", "존댓말"), "player", "민호", "늦은 저녁")
            {
                Facts = new(s => new(s.Id == "spa" ? "온천" : "창고", SpeechLabelForm.Place)) { Answer = new(decision, agenda, request, known) }
            };
            var turn = actor.TryBeginSpeech(chat, scene, new DialogueService(model))!;
            using var client = await server.AcceptTcpClientAsync(guard.Token);
            using var stream = client.GetStream();
            requests.Add((await ReadRequest(stream, guard.Token)).GetRawText());
            await Respond(stream, new { content = line, stop_type = "eos", truncated = false }, guard.Token);
            await turn.Ready.WaitAsync(guard.Token);
            Assert.True(accepted == actor.TryPresentSpeech(turn, chat, scene, out var shown), $"single={single}");
            Assert.Equal(accepted ? line : null, shown?.Text);
        }
        Assert.Equal(requests[0], requests[1]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public async Task PreparationSendsGrowingPrefixesAndLeavesTheRealRequestByteForByteTheSame(int history)
    {
        var requests = new List<string>();
        foreach (bool prepare in new[] { false, true })
        {
            using var server = Listen(out int port);
            using var model = new LlamaCppModel(port);
            using var actor = new NpcAgent("speaker");
            using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var (chat, scene, service) = (Past(history), Counter, new DialogueService(model));
            string prefix = "";
            if (prepare)
            {
                Assert.True(actor.TryPrepareSpeech(chat, scene, service));
                int pieces = 0;
                for (; !prefix.EndsWith("<|start_header_id|>user<|end_header_id|>\n\n"); pieces++)
                {
                    using var piece = await server.AcceptTcpClientAsync(guard.Token);
                    using var part = piece.GetStream();
                    var sent = await ReadRequest(part, guard.Token);
                    var text = sent.GetProperty("prompt").GetString()!;
                    Assert.StartsWith(prefix, text, StringComparison.Ordinal);
                    Assert.True(text.Length > prefix.Length);
                    Assert.Equal(1, sent.GetProperty("n_predict").GetInt32());
                    Assert.True(sent.GetProperty("cache_prompt").GetBoolean());
                    Assert.False(sent.TryGetProperty("grammar", out _));
                    prefix = text;
                    // The warm-up token is discarded even if it looks like a finished line.
                    await Respond(part, new { content = "네.", stop_type = "eos", truncated = false, tokens_predicted = 1 }, guard.Token);
                }
                Assert.True(pieces > 1);
                Assert.Equal(history, chat.Lines.Count);
            }
            chat.Hear("player", "귤은 어디에 둘까요?");
            var turn = actor.TryBeginSpeech(chat, scene, service)!;
            using var client = await server.AcceptTcpClientAsync(guard.Token);
            using var stream = client.GetStream();
            var request = await ReadRequest(stream, guard.Token);
            requests.Add(request.GetRawText());
            Assert.StartsWith(prefix + (prepare ? "귤은 어디에 둘까요?" : ""), request.GetProperty("prompt").GetString(), StringComparison.Ordinal);
            await Respond(stream, new { content = "창고에 두면 돼요.", stop_type = "eos", truncated = false }, guard.Token);
            await turn.Ready.WaitAsync(guard.Token);
            Assert.True(actor.TryPresentSpeech(turn, chat, scene, out var shown));
            Assert.Equal("창고에 두면 돼요.", shown!.Text);
            Assert.DoesNotContain(chat.Lines, l => l.Text == "네.");
        }
        Assert.Equal(requests[0], requests[1]);
    }

    [Fact]
    public async Task ARealRequestWaitsForOnePieceOnlyAndSkipsTheRest()
    {
        using var server = Listen(out int port);
        using var model = new LlamaCppModel(port);
        using var actor = new NpcAgent("speaker");
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var (chat, service) = (Past(0), new DialogueService(model));
        Assert.True(actor.TryPrepareSpeech(chat, Counter, service));
        SpeechTurn turn;
        using (var piece = await server.AcceptTcpClientAsync(guard.Token))
        using (var part = piece.GetStream())
        {
            Assert.Equal(1, (await ReadRequest(part, guard.Token)).GetProperty("n_predict").GetInt32());
            chat.Hear("player", "귤은 어디에 둘까요?");
            turn = actor.TryBeginSpeech(chat, Counter, service)!;
            await Task.Delay(150, guard.Token);
            Assert.False(server.Pending()); // Nothing overlaps the piece in flight.
            Assert.False(turn.Ready.IsCompleted);
            await Respond(part, new { content = "네.", stop_type = "eos", truncated = false, tokens_predicted = 1 }, guard.Token);
        }
        using var client = await server.AcceptTcpClientAsync(guard.Token);
        using var stream = client.GetStream();
        var request = await ReadRequest(stream, guard.Token);
        Assert.Equal(64, request.GetProperty("n_predict").GetInt32());
        Assert.EndsWith("귤은 어디에 둘까요?<|eot_id|><|start_header_id|>assistant<|end_header_id|>\n\n", request.GetProperty("prompt").GetString());
        await Respond(stream, new { content = "창고에 두면 돼요.", stop_type = "eos", truncated = false }, guard.Token);
        await turn.Ready.WaitAsync(guard.Token);
        Assert.True(actor.TryPresentSpeech(turn, chat, Counter, out var shown));
        Assert.Equal("창고에 두면 돼요.", shown!.Text);
    }

    private static readonly SpeechScene Counter = new(new("누리", "수줍은 직원", "존댓말"), "player", "민호", "여관 계산대를 정리하고 있다");

    private static Conversation Past(int count)
    {
        SpeechLine[] lines = [new("player", "안녕하세요?"), new("speaker", "어서 오세요."), new("player", "귤을 가져왔어요."), new("speaker", "정말 고마워요.")];
        return Conversation.Restore("speaker", "player", new("speaker", "player", lines[..count], 0));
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

    internal static TcpListener Listen(out int port)
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        port = ((IPEndPoint)server.LocalEndpoint).Port;
        return server;
    }

    internal static async Task<JsonElement> ReadRequest(NetworkStream stream, CancellationToken token)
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

    internal static async Task Respond(NetworkStream stream, object response, CancellationToken token,
        string status = "200 OK")
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(response);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"), token);
        await stream.WriteAsync(bytes, token);
    }
}
