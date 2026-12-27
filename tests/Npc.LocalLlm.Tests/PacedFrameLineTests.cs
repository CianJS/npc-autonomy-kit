using System.Collections.Concurrent;
using System.Text;
using Npc.Autonomy;
using Npc.LocalLlm;
using Xunit;

namespace Tests;

// 프레임마다 보내는 줄의 바이트와 쓰기 횟수, 쓰기 스레드의 할당을 확인한다. 작업자나 모델은 실행하지 않는다.
public sealed class PacedFrameLineTests
{
    private const double Frame = 1000.0 / 60;
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(8);

    [Fact]
    public async Task EveryBatchIsOneWriteAndOneFlushWithTheSameBytesAsBefore()
    {
        using var rig = new Rig();
        using var cancel = new CancellationTokenSource();
        var turn = rig.Begin(cancel.Token);
        var opening = rig.Next();
        Assert.StartsWith("F 0\nG 1 {", opening);
        Assert.EndsWith("}\n", opening);
        Assert.Equal(2, opening.Count(c => c == '\n'));

        rig.Now += 0.3; // 오래된 단계는 처음부터 다시 정한다.
        rig.Model.ReportFrame(Frame);
        Assert.Equal("F 0\n", rig.Next());
        rig.Model.ReportFrame(Frame, gpu: 0.9);
        Assert.Equal("F 1\n", rig.Next());
        rig.Model.ReportFrame(21);
        Assert.Equal("F 2\n", rig.Next());
        rig.Model.ReportFrame(40);
        Assert.Equal("F 3\n", rig.Next());

        // 쓰기가 막힌 동안의 보고는 보낼 때의 단계 하나로 합치고, 취소는 그 뒤에 나간다.
        rig.Hold();
        rig.Now += 0.01;
        rig.Model.ReportFrame(40);
        Assert.Equal("F 3\n", rig.Next());
        rig.Now += 0.05;
        for (int i = 0; i < 5; i++) rig.Model.ReportFrame(Frame);
        cancel.Cancel();
        rig.Release();
        var rest = rig.Next();
        if (!rest.EndsWith("C 1\n", StringComparison.Ordinal)) rest += rig.Next();
        Assert.Equal("F 2\nC 1\n", rest);
        rig.WaitForFlushes(rig.Taken);
        Assert.Equal((rig.Taken, rig.Taken), (rig.Writes, rig.Flushes));
        rig.Model.Dispose();
        await Assert.ThrowsAnyAsync<Exception>(() => turn.WaitAsync(Guard));
    }

    [Fact]
    public async Task SteadyFrameReportsAllocateNothingOnTheWriterThread()
    {
        using var rig = new Rig(keepText: false);
        var turn = rig.Begin(CancellationToken.None);
        rig.WaitForFlushes(1);
        long before = 0;
        const int warmup = 200, frames = 1000;
        for (int i = 0; i < warmup + frames; i++)
        {
            if (i == warmup) before = rig.WriterBytes;
            rig.Now += Frame / 1000;
            rig.Model.ReportFrame(i % 3 == 0 ? 40 : Frame, gpu: 0.9);
            rig.WaitForFlushes(i + 2);
        }
        Assert.Equal((warmup + frames + 1, 0L), (rig.Writes, rig.WriterBytes - before));
        rig.Model.Dispose();
        await Assert.ThrowsAnyAsync<Exception>(() => turn.WaitAsync(Guard));
    }

    private sealed class Rig : Stream
    {
        private readonly BlockingCollection<string> _sent = new();
        private readonly ManualResetEventSlim _open = new(true);
        private readonly bool _keepText;
        private readonly Quiet _output = new();
        private int _writes, _flushes;
        private long _bytes;
        private double _now = 100;
        public double Now { get => Volatile.Read(ref _now); set => Volatile.Write(ref _now, value); }
        public int Writes => Volatile.Read(ref _writes);
        public int Flushes => Volatile.Read(ref _flushes);
        public long WriterBytes => Volatile.Read(ref _bytes);
        public PacedLlamaCppModel Model { get; }

        public Rig(bool keepText = true)
        {
            _keepText = keepText;
            Model = new PacedLlamaCppModel(this, _output, 33, () => { }, () => Now);
        }

        public Task Begin(CancellationToken token)
        {
            var capture = new Capture();
            using var actor = new NpcAgent("speaker");
            var chat = new Conversation(actor.Id, "player");
            chat.Hear("player", "안녕하세요?");
            _ = actor.TryBeginSpeech(chat, new SpeechScene(new("누리", "차분함", "존댓말"), "player", "민호", "아침 식사"), new DialogueService(capture));
            Assert.True(capture.Got.Wait(Guard));
            return Model.GenerateAsync(capture.Prompt!, token);
        }

        public int Taken { get; private set; }

        public string Next()
        {
            if (!_sent.TryTake(out var text, Guard)) throw new TimeoutException();
            Taken++;
            return text;
        }

        public void Hold() => _open.Reset();
        public void Release() => _open.Set();

        public void WaitForFlushes(int count)
        {
            // 프레임마다 기다리므로 1ms씩 자는 기본 대기는 쓰지 않는다.
            var spin = new SpinWait();
            for (long start = Environment.TickCount64; Flushes < count; spin.SpinOnce(-1))
                if (Environment.TickCount64 - start > Guard.TotalMilliseconds) throw new TimeoutException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_keepText) _sent.Add(Encoding.UTF8.GetString(buffer, offset, count));
            Volatile.Write(ref _writes, _writes + 1);
            _open.Wait();
        }

        public override void Flush()
        {
            Volatile.Write(ref _bytes, GC.GetAllocatedBytesForCurrentThread());
            Volatile.Write(ref _flushes, _flushes + 1);
        }

        protected override void Dispose(bool disposing)
        {
            _open.Set();
            _output.End.Set();
            Model?.Dispose();
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    // READY만 말하고 끝날 때까지 답하지 않는 작업자.
    private sealed class Quiet : Stream
    {
        public readonly ManualResetEventSlim End = new();
        private bool _said;
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!_said)
            {
                _said = true;
                return Encoding.UTF8.GetBytes("READY\n", 0, 6, buffer, offset);
            }
            End.Wait();
            return 0;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private sealed class Capture : IDialogueModel
    {
        public readonly ManualResetEventSlim Got = new();
        public DialoguePrompt? Prompt;
        public Task<string?> GenerateAsync(DialoguePrompt prompt, CancellationToken cancellationToken)
        {
            Prompt = prompt;
            Got.Set();
            return Task.FromResult<string?>(null);
        }
    }
}
