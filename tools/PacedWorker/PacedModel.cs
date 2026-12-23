using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Npc.PacedWorker;

/// <summary>고정된 문구만 담는다. 경로나 사용자 문장을 넣지 않는다.</summary>
internal sealed class WorkerException(string message) : Exception(message);

// 이름은 LlamaCppModel이 보내는 completion 본문과 같다. cache_prompt는 항상 켠 것으로 다룬다.
internal sealed record Request(string prompt, string grammar, int n_predict, double temperature,
    double repeat_penalty, string[] stop);

internal sealed class Reply
{
    public string content { get; set; } = "";
    public string stop_type { get; set; } = "error";
    public bool truncated { get; set; }
    public int tokens { get; set; }
    public int steps { get; set; }
    public int waits { get; set; }
    public double wait_ms { get; set; }
}

/// <summary>설치된 Kanana 모델 하나를 프로세스 안에서 돌린다. 한 스레드에서만 쓴다.</summary>
internal sealed unsafe class PacedModel : IDisposable
{
    private const int ContextSize = 2048, Chunk = 128, SmallestChunk = 32, PenaltyTokens = 64, Decode = 1;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    // b13368의 CPU판과 Vulkan판 압축 파일에 든 CPU 백엔드는 서로 같다.
    private static readonly (string Name, string Sha256)[] CpuBackends =
    [
        ("ggml-cpu-alderlake.dll", "3BCF7F7D7F01101E189CBB5758FC33AC9E0F3241D6F9134C1EE792B47077CF90"),
        ("ggml-cpu-cannonlake.dll", "F9FB5C4033E0655CF11586CBA2D3D0100592260E96FCB7351B20AC14FA837537"),
        ("ggml-cpu-cascadelake.dll", "CBF18D2DD1F2A394C1351AE9ECAEB2B0CCF62592C7120D94B697ACD9104B5C64"),
        ("ggml-cpu-cooperlake.dll", "F8E5D7440010AA6EBE6D0D0FCEE4E3C0B53D6C395CE1C6C25227FFF769A893FD"),
        ("ggml-cpu-haswell.dll", "F172CFFA8600ADE4D46D8C0EA403C5F3159B48D589202CFB058A6BEFD2355C77"),
        ("ggml-cpu-icelake.dll", "CDAD66B5ED5AD8AD16E63F5A77EDA192029DAC2B1E9808E0810ABA174531AADB"),
        ("ggml-cpu-ivybridge.dll", "2192762A2DDF644C67635D2916422BE1488A19D84E6DE20BC9B142E59D3AEB90"),
        ("ggml-cpu-piledriver.dll", "10C72C810179201B4A6F801A37593F724580F833CDE7BE6C827BD50DF1EDB479"),
        ("ggml-cpu-sandybridge.dll", "7FD77DA17D81509EDE9978177F95D8590E3157BB9D2FB00AE7F71B38A3614EC0"),
        ("ggml-cpu-sapphirerapids.dll", "0C736ECE3CD7D1C9B53D41A0CAA2D8BEEE5D6AB927582585E3439F1A5CAA6C3C"),
        ("ggml-cpu-skylakex.dll", "D71160CDB034B017C238B352CBBBBE6750D7A9358245183E608FF55DF2C843E5"),
        ("ggml-cpu-sse42.dll", "4B80A936290EF3A493569C122AE7B0751CB56FD721640C9D70592A9F83A771D8"),
        ("ggml-cpu-x64.dll", "D23CD00A3FE8EED14F99B91A73187F2D1E900D0DDFB8673780159D14E223D416"),
        ("ggml-cpu-zen4.dll", "E72F464E72AA0F2CEB876BBC33EFAB741E7DE67A62C02FB94160CAC5653F5EAF")
    ];

    private readonly nint[] _devices = GC.AllocateArray<nint>(2, pinned: true); // NULL로 끝나는 장치 목록
    private readonly List<int> _cached = new(ContextSize); // KV에 실제로 들어 있는 토큰
    private readonly byte[] _piece = new byte[512];
    private readonly TokenData[] _candidates = [];
    private bool _backend;
    private nint _model, _context, _batch, _memory, _vocab;

    public PacedModel(int gpuLayers, int threads)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CianJS", "NpcAutonomy");
        if (!Path.IsPathFullyQualified(root)) throw new WorkerException("no local application data folder");
        var folder = Path.Combine(root, "speech-gguf");
        var modelPath = Path.Combine(folder, "kanana-1.5-2.1b-instruct-2505-Q4_K_M.gguf");
        bool gpu = gpuLayers > 0;
        var runtime = gpu ? Path.Combine(root, "vulkan-b13368") : Path.Combine(folder, "cpu");
        var verified = new List<FileStream>(); // 확인한 파일이 로드 전에 바뀌지 않도록 연 채로 둔다.
        try
        {
            verified.Add(Verify(Path.Combine(runtime, "llama.dll"), "626C7A7D36AF55E49EAFAFA7027006D3ACCE3514330BE559D9C49376D7251D8E"));
            verified.Add(Verify(Path.Combine(runtime, "ggml.dll"), "7E929A23A5C800668D81862AAD853286CF23C828651BF8ADFEF38567C85FD3D7"));
            verified.Add(Verify(Path.Combine(runtime, "ggml-base.dll"), "71ECE3F497486A5CD3C08893039B0AE44A8EAE3833C157B7EF55E475BA3892C1"));
            verified.Add(Verify(Path.Combine(runtime, "libomp.dll"), "1E4222F195D84E7355109D778E751DFE3C085E42C947F7FE3D7853181329DD40"));
            foreach (var (name, sha256) in CpuBackends) verified.Add(Verify(Path.Combine(runtime, name), sha256));
            if (gpu) verified.Add(Verify(Path.Combine(runtime, "ggml-vulkan.dll"), "9EED4CC83F20C1D04F8085B8A2FB0AA6F33AB3EEC24DE43B8A4F1EFBACBDC3FD"));
            verified.Add(Verify(modelPath, "63CFF72B7E963EE34E2E26DF0D95441F30C3A15BF53A17EF3E4C2E16DCEB9F14"));

            Native.Load(runtime, gpu, CpuBackends.Select(backend => backend.Name));
            Native.llama_backend_init();
            _backend = true;
            if (gpu)
            {
                _devices[0] = Native.ggml_backend_dev_by_name("Vulkan0");
                if (_devices[0] == 0 || Native.ggml_backend_dev_type(_devices[0]) is not (1 or 2)) // GPU, IGPU
                    throw new WorkerException("no active Vulkan device");
            }
            var model = Native.llama_model_default_params();
            model.Devices = Marshal.UnsafeAddrOfPinnedArrayElement(_devices, 0);
            model.GpuLayers = gpuLayers;
            model.LoadMode = 0; // NONE
            _model = Require(Native.llama_model_load_from_file(modelPath, model), "model load failed");
            Native.StopReadingLog();
            if (gpu && (Native.Offloaded == 0 || Native.Offloaded != Math.Min(gpuLayers, Native.Layers)))
                throw new WorkerException("requested GPU layers were not loaded");

            var context = Native.llama_context_default_params();
            context.Ctx = ContextSize;
            context.Batch = context.Ubatch = Chunk;
            context.SeqMax = 1;
            context.Threads = context.ThreadsBatch = threads;
            _context = Require(Native.llama_init_from_model(_model, context), "context creation failed");
            if (Native.llama_n_ctx(_context) != ContextSize || Native.llama_n_batch(_context) != Chunk ||
                Native.llama_n_ubatch(_context) != Chunk) throw new WorkerException("unexpected context size");
            _memory = Require(Native.llama_get_memory(_context), "context has no memory");
            _vocab = Require(Native.llama_model_get_vocab(_model), "model has no vocabulary");
            _candidates = new TokenData[Native.llama_vocab_n_tokens(_vocab)];
            _batch = Require(Native.llama_batch_ext_init(_context), "batch creation failed");
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            foreach (var file in verified) file.Dispose();
        }
    }

    /// <summary>항상 응답 하나를 돌려준다. 내용은 eos와 word일 때만 채운다.</summary>
    public Reply Generate(string json)
    {
        var reply = new Reply();
        try
        {
            Run(JsonSerializer.Deserialize<Request>(json) ?? throw new WorkerException("empty request"), reply);
            return reply;
        }
        catch (OperationCanceledException)
        {
            reply.stop_type = "cancelled";
        }
        catch (Exception error)
        {
            reply.stop_type = "error";
            Program.Report("generation", error);
        }
        ClearMemory();
        return reply;
    }

    private void Run(Request request, Reply reply)
    {
        if (string.IsNullOrEmpty(request.prompt) || string.IsNullOrEmpty(request.grammar) || request.n_predict < 1 ||
            request.temperature != 0 || !(request.repeat_penalty > 0) || request.stop == null ||
            request.stop.Any(string.IsNullOrEmpty)) throw new WorkerException("unsupported request");
        int[] prompt = Tokenize(request.prompt);
        if (request.n_predict > ContextSize - prompt.Length) throw new WorkerException("prompt does not fit the context");
        var stops = request.stop.Select(Encoding.UTF8.GetBytes).ToArray();

        // 마지막 토큰은 logits를 얻기 위해 항상 다시 계산한다.
        int pos = 0;
        while (pos < prompt.Length - 1 && pos < _cached.Count && _cached[pos] == prompt[pos]) pos++;
        if (pos > 0 && Native.llama_memory_seq_rm(_memory, 0, pos, -1) != 0)
            _cached.RemoveRange(pos, _cached.Count - pos);
        else
        {
            ClearMemory();
            pos = 0;
        }

        nint grammar = 0, chain = 0;
        try
        {
            grammar = Require(Native.llama_sampler_init_grammar(_vocab, request.grammar, "root"), "grammar rejected");
            chain = Require(Native.llama_sampler_chain_init(Native.llama_sampler_chain_default_params()), "sampler failed");
            Native.llama_sampler_chain_add(chain, Require(Native.llama_sampler_init_penalties(
                _candidates.Length, PenaltyTokens, (float)request.repeat_penalty, 0, 0), "sampler failed"));
            Native.llama_sampler_chain_add(chain, Require(Native.llama_sampler_init_greedy(), "sampler failed"));
            var seen = new SortedSet<int>();
            foreach (int token in prompt.AsSpan(Math.Max(0, prompt.Length - PenaltyTokens)))
                Accept(chain, seen, token);

            while (pos < prompt.Length)
            {
                int level = Program.Pace(reply);
                // CPU와 GPU 모두 부하 단계가 오를 때마다 단위를 절반으로 줄이되 가장 작은 단위 아래로는 내리지 않는다.
                int size = Math.Max(SmallestChunk, Chunk >> level);
                size = Math.Min(size, prompt.Length - pos);
                Process(prompt.AsSpan(pos, size), pos, pos + size == prompt.Length, reply);
                pos += size;
            }

            var text = new List<byte>();
            while (true)
            {
                float* logits = Native.llama_get_logits_ith(_context, -1);
                if (logits == null) throw new WorkerException("missing logits");
                int token = Sample(chain, grammar, logits, _candidates, seen);
                reply.tokens++;
                if (Native.llama_vocab_is_eog(_vocab, token) != 0)
                {
                    reply.content = StrictUtf8.GetString(CollectionsMarshal.AsSpan(text));
                    reply.stop_type = "eos";
                    return;
                }
                Native.llama_sampler_accept(grammar, token);
                Accept(chain, seen, token);
                fixed (byte* piece = _piece)
                {
                    int length = Native.llama_token_to_piece(_vocab, token, piece, _piece.Length, 0, 0);
                    if (length < 0) throw new WorkerException("token text is too long");
                    text.AddRange(_piece.AsSpan(0, length));
                }
                int end = -1;
                foreach (var stop in stops)
                {
                    int found = CollectionsMarshal.AsSpan(text).IndexOf(stop);
                    if (found >= 0 && (end < 0 || found < end)) end = found;
                }
                if (end >= 0)
                {
                    reply.content = StrictUtf8.GetString(CollectionsMarshal.AsSpan(text)[..end]);
                    reply.stop_type = "word";
                    return;
                }
                if (reply.tokens >= request.n_predict)
                {
                    reply.stop_type = "limit";
                    return;
                }
                Program.Pace(reply);
                Process([token], pos++, true, reply);
            }
        }
        finally
        {
            if (chain != 0) Native.llama_sampler_free(chain);
            if (grammar != 0) Native.llama_sampler_free(grammar);
        }
    }

    private int[] Tokenize(string text)
    {
        byte[] bytes = StrictUtf8.GetBytes(text);
        fixed (byte* source = bytes)
        {
            int count = -Native.llama_tokenize(_vocab, source, bytes.Length, null, 0, 1, 1);
            if (count <= 0) throw new WorkerException("tokenization failed");
            var tokens = new int[count];
            fixed (int* target = tokens)
                if (Native.llama_tokenize(_vocab, source, bytes.Length, target, count, 1, 1) != count)
                    throw new WorkerException("tokenization failed");
            return tokens;
        }
    }

    private void Process(ReadOnlySpan<int> tokens, int start, bool logits, Reply reply)
    {
        Native.llama_batch_ext_clear(_batch);
        for (int i = 0; i < tokens.Length; i++)
        {
            int position = start + i;
            int index = Native.llama_batch_ext_add_token(_batch, 0, tokens[i]);
            if (index < 0 || Native.llama_batch_ext_set_pos(_batch, index, &position) == 0)
                throw new WorkerException("batch rejected");
        }
        if (logits && Native.llama_batch_ext_set_output_logits(_batch, tokens.Length - 1, 1) == 0)
            throw new WorkerException("batch rejected");
        reply.steps++;
        if (Native.llama_process(_context, Decode, _batch) != 0) throw new WorkerException("decode failed");
        // GPU 작업이 실제로 끝난 뒤에 쉬어야 게임에 시간이 돌아간다.
        Native.llama_synchronize(_context);
        _cached.AddRange(tokens);
    }

    // 전체 어휘에 문법을 적용하는 비용이 크므로 먼저 고른 토큰만 검사하고, 어긋날 때만 전체에 적용한다.
    // temperature 0에서는 두 방법의 결과가 같다.
    internal static int Sample(nint chain, nint grammar, float* logits, TokenData[] candidates, SortedSet<int> seen)
    {
        fixed (TokenData* data = candidates)
        {
            var all = FillContenders(data, logits, candidates.Length, seen);
            Native.llama_sampler_apply(chain, &all);
            var one = new TokenData { Id = Selected(all).Id, Logit = 1 };
            var single = new TokenDataArray { Data = &one, Size = 1, Selected = -1 };
            Native.llama_sampler_apply(grammar, &single);
            if (!float.IsNegativeInfinity(one.Logit)) return one.Id;

            all = Fill(data, logits, candidates.Length);
            Native.llama_sampler_apply(grammar, &all);
            Native.llama_sampler_apply(chain, &all);
            var pick = Selected(all);
            return float.IsNegativeInfinity(pick.Logit) ? throw new WorkerException("no token fits the grammar") : pick.Id;
        }
    }

    private static TokenDataArray Fill(TokenData* data, float* logits, int count)
    {
        for (int i = 0; i < count; i++) data[i] = new TokenData { Id = i, Logit = logits[i] };
        return new TokenDataArray { Data = data, Size = (nuint)count, Selected = -1 };
    }

    /// <summary>반복 벌점이 바꿀 수 있는 토큰은 seen에 모두 들어 있어야 한다. 더 들어 있어도 결과는 같다.</summary>
    internal static void Accept(nint chain, SortedSet<int> seen, int token)
    {
        Native.llama_sampler_accept(chain, token);
        seen.Add(token);
    }

    // 벌점은 이미 나온 토큰의 값만 바꾸고 greedy는 번호 순서로 처음 만난 최댓값을 고른다. 그래서 전체 어휘 대신
    // 나온 토큰과 나머지 중 처음 만난 최댓값만 번호 순서로 넘겨도 고르는 토큰이 같다.
    private static TokenDataArray FillContenders(TokenData* data, float* logits, int count, SortedSet<int> seen)
    {
        seen.Add(0); // greedy가 비교를 시작하는 토큰. 값이 NaN이거나 모두 -inf일 때도 전체를 넘긴 것과 같게 한다.
        // 아래는 범위 검사가 없는 포인터 접근이다. seen에는 0이 있으므로 어휘가 비어 있어도 여기서 걸린다.
        if (seen.Min < 0 || seen.Max >= count) throw new WorkerException("token id outside the vocabulary");
        int best = HighestUnseen(logits, count, seen);
        if (best >= 0) seen.Add(best);
        int size = 0;
        foreach (int id in seen) data[size++] = new TokenData { Id = id, Logit = logits[id] };
        return new TokenDataArray { Data = data, Size = (nuint)size, Selected = -1 };
    }

    // 응답 몇 개로는 단계별 JIT가 끝나지 않으므로 처음부터 최적화한다.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int HighestUnseen(float* logits, int count, SortedSet<int> seen)
    {
        int best = -1;
        float highest = float.NegativeInfinity;
        for (int start = 0; start < count; start += Vector<float>.Count)
        {
            int end = Math.Min(count, start + Vector<float>.Count);
            if (end - start == Vector<float>.Count &&
                !Vector.GreaterThanAny(Vector.Load(logits + start), new Vector<float>(highest))) continue;
            for (int i = start; i < end; i++)
                if (logits[i] > highest && !seen.Contains(i)) (best, highest) = (i, logits[i]);
        }
        return best;
    }

    private static TokenData Selected(TokenDataArray array) =>
        array.Selected >= 0 && (ulong)array.Selected < array.Size
            ? array.Data[array.Selected] : throw new WorkerException("no token selected");

    private void ClearMemory()
    {
        _cached.Clear();
        Native.llama_memory_clear(_memory, 0);
    }

    private static nint Require(nint handle, string failure) =>
        handle != 0 ? handle : throw new WorkerException(failure);

    private static FileStream Verify(string path, string sha256)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        if (Convert.ToHexString(SHA256.HashData(file)) == sha256) return file;
        file.Dispose();
        throw new WorkerException("unexpected model or runtime binary");
    }

    public void Dispose()
    {
        if (_batch != 0) Native.llama_batch_ext_free(_batch);
        if (_context != 0) Native.llama_free(_context);
        if (_model != 0) Native.llama_model_free(_model);
        if (_backend) Native.llama_backend_free();
        _batch = _context = _model = 0;
        _backend = false;
    }
}
