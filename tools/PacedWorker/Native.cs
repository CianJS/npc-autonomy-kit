using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

[assembly: DisableRuntimeMarshalling]
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Npc.PacedWorker;

// llama.h b13368, Windows x64. C bool은 1바이트이므로 byte로 둔다.
[StructLayout(LayoutKind.Sequential)]
internal struct ModelParams
{
    public nint Devices, TensorBuftOverrides;
    public int GpuLayers, SplitMode, LoadMode, LazyMode, MainGpu;
    public nint TensorSplit, ProgressCallback, ProgressCallbackUserData, KvOverrides;
    public byte VocabOnly, CheckTensors, UseExtraBufts, NoHost, NoAlloc, LoadMtp;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ContextParams
{
    public uint Ctx, Batch, Ubatch, SeqMax, RsSeq, OutputsMax, OutputsMaxPerSeq;
    public int Threads, ThreadsBatch;
    public int CtxType, RopeScalingType, PoolingType, AttentionType, FlashAttnType;
    public float RopeFreqBase, RopeFreqScale, YarnExtFactor, YarnAttnFactor, YarnBetaFast, YarnBetaSlow;
    public uint YarnOrigCtx;
    public nint CbEval, CbEvalUserData;
    public int TypeK, TypeV;
    public nuint MoeCacheSize;
    public float MoeCacheCpuShare;
    public nint AbortCallback, AbortCallbackData;
    public byte Embeddings, OffloadKqv, NoPerf, OpOffload, SwaFull, KvUnified;
    public nint Samplers;
    public nuint SamplerCount;
    public nint CtxOther;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SamplerChainParams
{
    public byte NoPerf;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TokenData
{
    public int Id;
    public float Logit, P;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct TokenDataArray
{
    public TokenData* Data;
    public nuint Size;
    public long Selected;
    public byte Sorted;
}

internal static unsafe partial class Native
{
    private const string Llama = "llama", Ggml = "ggml", GgmlBase = "ggml-base";
    private static readonly Dictionary<string, nint> Modules = new();
    private static volatile bool _readLog = true;

    /// <summary>모델을 올리는 동안 llama.cpp가 알린 GPU 계층 수.</summary>
    public static int Offloaded { get; private set; }
    public static int Layers { get; private set; }

    /// <summary>호출자가 해시를 확인하고 잠가 둔 runtime 파일만 절대 경로로 올린다. 폴더에서 다른 파일을 찾지 않는다.</summary>
    public static void Load(string runtime, bool gpu, IEnumerable<string> cpuBackends)
    {
        if (sizeof(ModelParams) != 80 || sizeof(ContextParams) != 176 || sizeof(TokenDataArray) != 32)
            throw new WorkerException("unexpected native struct layout");
        // 이후 네이티브 코드가 이름만으로 DLL을 찾아도 현재 폴더와 PATH는 보지 않는다.
        if (SetDefaultDllDirectories((uint)DllImportSearchPath.System32) == 0)
            throw new WorkerException("cannot restrict library search");
        // 의존하는 순서대로 올린다. 뒤의 DLL은 이미 올라온 모듈을 이름으로 찾아 쓴다.
        Open(Path.Combine(runtime, "libomp.dll"));
        foreach (var name in new[] { GgmlBase, Ggml, Llama })
            Modules[name] = Open(Path.Combine(runtime, name + ".dll"));
        NativeLibrary.SetDllImportResolver(typeof(Native).Assembly, (name, _, _) => Modules.GetValueOrDefault(name));
        llama_log_set((nint)(delegate* unmanaged[Cdecl]<int, byte*, nint, void>)&OnLog, 0);

        // ggml_backend_load_all은 GGML_BACKEND_PATH를 따르므로 쓰지 않고 직접 등록한다.
        if (gpu) Register(Path.Combine(runtime, "ggml-vulkan.dll"));
        string? cpu = null;
        int best = 0;
        foreach (var name in cpuBackends)
        {
            var path = Path.Combine(runtime, name);
            nint module = Open(path);
            int score = NativeLibrary.TryGetExport(module, "ggml_backend_score", out nint function)
                ? ((delegate* unmanaged[Cdecl]<int>)function)() : 0;
            if (score > best) (best, cpu) = (score, path);
            NativeLibrary.Free(module);
        }
        Register(cpu ?? throw new WorkerException("no supported CPU backend"));
        if (ggml_backend_reg_count() != (gpu ? 2u : 1u)) throw new WorkerException("unexpected backend set");
    }

    public static void StopReadingLog() => _readLog = false;

    // runtime 폴더를 검색에 넣으면 확인하지 않은 DLL이 System32보다 먼저 올라올 수 있다.
    private static nint Open(string path) =>
        NativeLibrary.Load(path, typeof(Native).Assembly, DllImportSearchPath.System32);

    private static void Register(string path)
    {
        nint backend = ((delegate* unmanaged[Cdecl]<nint>)NativeLibrary.GetExport(Open(path), "ggml_backend_init"))();
        if (backend == 0) throw new WorkerException("backend initialization failed");
        ggml_backend_register(backend);
    }

    // 로그 내용은 어디에도 쓰지 않고 GPU 계층 수만 읽는다.
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnLog(int level, byte* text, nint data)
    {
        if (!_readLog || text == null) return;
        var match = Regex.Match(Marshal.PtrToStringUTF8((nint)text) ?? "",
            "offloaded ([0-9]{1,4})/([0-9]{1,4}) layers to GPU");
        if (!match.Success) return;
        Offloaded = int.Parse(match.Groups[1].Value);
        Layers = int.Parse(match.Groups[2].Value);
    }

    [LibraryImport("kernel32.dll")] private static partial int SetDefaultDllDirectories(uint flags);
    [LibraryImport("winmm.dll")] public static partial uint timeBeginPeriod(uint period);
    [LibraryImport("winmm.dll")] public static partial uint timeEndPeriod(uint period);

    [LibraryImport(Ggml)] private static partial void ggml_backend_register(nint reg);
    [LibraryImport(Ggml)] private static partial nuint ggml_backend_reg_count();
    [LibraryImport(Ggml, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint ggml_backend_dev_by_name(string name);
    [LibraryImport(GgmlBase)] public static partial int ggml_backend_dev_type(nint device);

    [LibraryImport(Llama)] private static partial void llama_log_set(nint callback, nint userData);
    [LibraryImport(Llama)] public static partial void llama_backend_init();
    [LibraryImport(Llama)] public static partial void llama_backend_free();
    [LibraryImport(Llama)] public static partial ModelParams llama_model_default_params();
    [LibraryImport(Llama)] public static partial ContextParams llama_context_default_params();
    [LibraryImport(Llama)] public static partial SamplerChainParams llama_sampler_chain_default_params();
    [LibraryImport(Llama, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint llama_model_load_from_file(string path, ModelParams parameters);
    [LibraryImport(Llama)] public static partial void llama_model_free(nint model);
    [LibraryImport(Llama)] public static partial nint llama_init_from_model(nint model, ContextParams parameters);
    [LibraryImport(Llama)] public static partial void llama_free(nint context);
    [LibraryImport(Llama)] public static partial uint llama_n_ctx(nint context);
    [LibraryImport(Llama)] public static partial uint llama_n_batch(nint context);
    [LibraryImport(Llama)] public static partial uint llama_n_ubatch(nint context);
    [LibraryImport(Llama)] public static partial nint llama_get_memory(nint context);
    [LibraryImport(Llama)] public static partial void llama_memory_clear(nint memory, byte data);
    [LibraryImport(Llama)] public static partial byte llama_memory_seq_rm(nint memory, int sequence, int from, int to);

    [LibraryImport(Llama)] public static partial nint llama_model_get_vocab(nint model);
    [LibraryImport(Llama)] public static partial int llama_vocab_n_tokens(nint vocab);
    [LibraryImport(Llama)] public static partial byte llama_vocab_is_eog(nint vocab, int token);
    [LibraryImport(Llama)]
    public static partial int llama_tokenize(nint vocab, byte* text, int length, int* tokens, int capacity,
        byte addSpecial, byte parseSpecial);
    [LibraryImport(Llama)]
    public static partial int llama_token_to_piece(nint vocab, int token, byte* buffer, int length, int lstrip, byte special);

    [LibraryImport(Llama)] public static partial nint llama_batch_ext_init(nint context);
    [LibraryImport(Llama)] public static partial void llama_batch_ext_free(nint batch);
    [LibraryImport(Llama)] public static partial void llama_batch_ext_clear(nint batch);
    [LibraryImport(Llama)] public static partial int llama_batch_ext_add_token(nint batch, int sequence, int token);
    [LibraryImport(Llama)] public static partial byte llama_batch_ext_set_pos(nint batch, int index, int* position);
    [LibraryImport(Llama)] public static partial byte llama_batch_ext_set_output_logits(nint batch, int index, byte value);
    [LibraryImport(Llama)] public static partial int llama_process(nint context, int type, nint batch);
    [LibraryImport(Llama)] public static partial void llama_synchronize(nint context);
    [LibraryImport(Llama)] public static partial float* llama_get_logits_ith(nint context, int index);

    [LibraryImport(Llama)] public static partial nint llama_sampler_chain_init(SamplerChainParams parameters);
    [LibraryImport(Llama)] public static partial void llama_sampler_chain_add(nint chain, nint sampler);
    [LibraryImport(Llama)] public static partial nint llama_sampler_init_greedy();
    [LibraryImport(Llama)]
    public static partial nint llama_sampler_init_penalties(int vocabSize, int lastN, float repeat, float frequency, float present);
    [LibraryImport(Llama, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint llama_sampler_init_grammar(nint vocab, string grammar, string root);
    [LibraryImport(Llama)] public static partial void llama_sampler_accept(nint sampler, int token);
    [LibraryImport(Llama)] public static partial void llama_sampler_apply(nint sampler, TokenDataArray* candidates);
    [LibraryImport(Llama)] public static partial void llama_sampler_free(nint sampler);
}
