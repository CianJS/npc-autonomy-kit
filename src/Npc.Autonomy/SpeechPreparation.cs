using Npc.Memory;

namespace Npc.Autonomy;

/// <summary>선택 사항. 상대의 다음 말이 오기 전에 이미 정해진 앞부분을 미리 읽어 둘 수 있는 모델.</summary>
public interface IPreparableDialogueModel : IDialogueModel
{
    /// <summary>
    /// messages 뒤에는 아직 모르는 상대의 말이 이어진다. 앞부분만 읽고 대사는 만들지 않는다.
    /// 서버가 토큰을 꼭 뽑아야 한다면 하나만 뽑아 버리고, 그 내용을 돌려주거나 보여 주거나 답으로 쓰지 않는다.
    /// 취소되면 되도록 빨리 멈추되, 모델이 실제로 빌 때까지 끝나지 않아야 한다.
    /// </summary>
    Task PrepareAsync(IReadOnlyList<SpeechMessage> messages, CancellationToken cancellationToken);
}

public sealed partial class NpcAgent
{
    /// <summary>
    /// 선택 사항. 플레이어가 다가오거나 입력을 시작할 때 게임 스레드에서 부르면, 다음 말에 답할 때 쓸 프롬프트의 앞부분을 모델이 미리 읽는다.
    /// 플레이어의 말은 추측하지 않고 대사도 만들지 않는다. NPC와 대화는 바꾸지 않으며 기다리지도 않는다.
    /// 준비 중이거나 이미 준비했으면 true다. 지금 말할 수 없거나, 상대가 이미 말했거나, 모델이 바쁘거나 준비를 지원하지 않으면 false다.
    /// 같은 맥락의 준비가 실패했으면 맥락이 바뀌거나 대사를 요청할 때까지 다시 시도하지 않는다.
    /// </summary>
    public bool TryPrepareSpeech(Conversation conversation, SpeechScene scene, DialogueService service,
        Func<Experience, string?>? describe = null, int timeoutMilliseconds = 12000,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMilliseconds);
        if (_disposed || !scene.CanTalk || !CanSpeakDuring(scene) || HasPendingDialogue || cancellationToken.IsCancellationRequested ||
            scene.ReadRecord != null || !service.CanPrepare || conversation.Last?.Speaker == scene.Listener) return false;

        // 실제 요청과 같은 코드로 만들고, 아직 모르는 마지막 말만 뺀다. 기록이 가득 찼을 때 밀려날 말도 여기서 빠진다.
        var next = conversation.AwaitingWords(scene.Listener);
        if (!next.CanSpeak(Id, scene.Listener) || ContextFor(next, scene, describe) is not { } context) return false;
        ValidateSpeech(scene, context);
        var messages = MakeSpeechPrompt(next, scene, context).Messages!;
        return service.TryPrepare(messages.Take(messages.Count - 1).ToArray(), timeoutMilliseconds, cancellationToken);
    }
}
