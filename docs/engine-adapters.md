# 엔진에서 NPC 설정하기

**이 문서는 1.0.1 소스 빌드용이다.** 공개판 v1.0.0에는 아래 컴포넌트가 없다. 먼저 행동 두 가지로 시작해 보자. 커피 머신이 비어 있으면 직원이 커피를 내린다. 고장 신호가 오면 기존 작업 예약을 풀고 컵을 닦는다. 게임이 고장 사실과 행동 가능 여부를 알려 주며, 실제로 컵을 닦은 뒤 결과를 확정한다.

## 설치 파일 만들기

저장소 루트에서 .NET 11 SDK, PowerShell 7, GNU tar 또는 bsdtar로 다음 명령을 실행한다. 출력 폴더는 새 폴더나 빈 폴더를 사용한다.

```powershell
pwsh -File tools/Pack-EngineAdapters.ps1 -OutputDirectory artifacts/engines
```

엔진 하나만 필요하면 `-Engine Unity`, `-Engine Godot` 또는 `-Engine Unreal`을 붙인다. `SHA256SUMS`로 압축 파일을 확인할 수 있다. 세 패키지는 같은 `Npc.Autonomy.dll`과 `Npc.Engine.dll`을 사용한다. 기존 DLL이나 같은 이름의 UPM 패키지를 한 프로젝트에 중복 설치하면 안 된다. [C#에서 직접 코어를 쓰는 방법](ports.md)도 있다.

Unity에서 로컬 모델을 쓸 때는 위 명령에 `-IncludeUnityModel`을 붙인다. 별도 설치할 `com.cianjs.npc-local-llm-1.0.1.tgz`가 함께 만들어진다. Godot .NET 패키지에는 이 클라이언트가 들어 있다. 두 경우 모두 모델 가중치와 서버는 [따로 준비한다](conversation.md#로컬-실행). 모델 없이도 NPC의 판단, 행동과 게임이 제공한 대사 표시가 동작한다.

같은 환경에서 패키지를 비교하려면 동일한 커밋과 도구 버전으로 빌드한다. 파일 시각은 커밋의 UTC 시각으로 고정하며 ZIP은 2초 단위로 저장한다. Git 정보가 없는 소스에서는 1980년 1월 1일을 쓴다. 운영체제나 압축 도구가 다르면 압축 파일의 해시가 달라질 수 있다.

| 확인한 대상 | 결과 | 경계 |
| --- | --- | --- |
| Unity 6000.7.0f1 Windows x64 | 빈 프로젝트에 UPM 설치, Inspector 값 저장, Mono 플레이어 실행 | Windows IL2CPP 미검증 |
| Unity Linux x64 | Windows에서 IL2CPP 빌드, Linux 컨테이너에서 플레이어 실행 | 화면과 오디오를 평가하지 않음 |
| Unity macOS | 앱 실행 파일과 런타임의 ARM64 확인 | 실제 Mac에서 실행·서명 미검증 |
| Unity iOS | Xcode 프로젝트와 코어·컴포넌트의 IL2CPP 소스 생성 | Xcode 컴파일·서명·기기 실행 미검증 |
| Unity Android | ARM64 IL2CPP 빌드 절차와 공통 코드 검사 | SDK·NDK 설치, APK 빌드, 기기 실행 미실시 |
| Godot 4.8 .NET | Windows·Linux x64에서 클래스 등록과 GDScript 실행 | 일반판 에디터와 모바일 내보내기 미검증 |
| Unreal Engine 5 | Linux x64에서 별도 C++ 프로그램으로 플러그인용 네이티브 라이브러리 호출 | 실험 단계. UnrealHeaderTool, Editor, Blueprint, 패키징 미검증 |

## 캐릭터와 대화창 연결

게임이 이미 쓰는 캐릭터에 키트를 붙인다. 이름이 같은 두 점원도 고정 ID가 다르면 기억과 신뢰를 따로 관리한다. 한 인물이 행동하고 말할 때는 같은 인스턴스를 사용한다. 스프라이트, 캐릭터 모델, 초상화, 이동 방식과 대화창은 게임이 정한다.

| 원하는 모습 | Unity 6 | Godot .NET |
| --- | --- | --- |
| 안내 데스크에서 말만 하는 직원 | Enable Actions 해제 후 NPC Dialogue 추가 | `enable_actions = false` 후 NpcDialogue 추가 |
| 머리 위 말풍선 | View를 비우고 Default Bubble을 켠 뒤 Anchor에 머리 위치 지정 | text_label을 비우고 default_bubble을 켠 뒤 anchor에 2D 또는 3D 노드 지정 |
| 여러 화자가 쓰는 하단 대화창 | 같은 NPC Dialogue Panel을 각 화자의 View에 지정 | 같은 Label을 각 화자의 text_label에 지정 |
| 자체 연출과 대화 기록창 | `INpcDialogueView.Render`와 `Clear` 구현 | `dialogue_changed`와 `dialogue_cleared` 신호 연결 |
| 대사 없는 RTS 부대 | NPC Dialogue를 생략하고 명령 처리기 지정 | NpcDialogue를 생략하고 action_executor 지정 |

### Unity에서 첫 대사 띄우기

1. **NPC Autonomy → Autonomous NPC**를 캐릭터에 붙인다. Profile에 Id, Display Name, Personality, Voice를 기입한다. 행동이 필요 없으면 **Enable Actions**를 끈다. 설정을 공유하려면 **Create → NPC Autonomy → Character Profile**로 만든 에셋을 Template으로 지정한다. 각 인스턴스의 Id는 따로 지정한다. Display Name을 비우면 템플릿 이름을 쓴다.
2. **Add NPC Dialogue**를 누른다. 기본 말풍선은 메인 카메라가 필요하다. 색, 폰트, 카메라를 직접 설정하려면 **NPC Bubble**을 붙인 오브젝트나 프리팹을 View에 넣는다. 한글을 표시할 수 있는 폰트를 사용한다.
3. 기존 화면을 쓰려면 대화창에 **NPC Dialogue Panel**을 붙인다. Text Changed와 Speaker Changed를 각 레이블의 문자열 입력에 연결한다. Status Changed는 AI 표시, Portrait Changed는 초상화, Visibility Changed는 창 열기와 닫기에 연결할 수 있다. **이 패널을 각 캐릭터의 View로 지정**한다. 하나의 패널은 한 번에 한 화자의 대사만 표시한다. 레이블의 서식 해석은 끈다.
4. Play 모드에서 **Preview UI without a model**을 누르면 동작을 확인할 수 있다. 게임에서는 버튼이나 이벤트에서 `ShowLine(string)`을 호출한다. Visible Seconds를 0으로 설정하면 `Hide()`로 닫을 때까지 유지한다. `EndConversation()`은 현재 대화 기록도 비운다.

기존 UI를 코드로 연결할 때는 [화면 인터페이스](../integrations/Unity/Runtime/NpcDialogue.cs)를 구현한 MonoBehaviour를 View에 넣는다. `Render`에는 화자, 평문과 표시 상태가 들어온다. `Clear`에서는 요청한 화자가 현재 창의 주인인지 확인한다. [공용 대화창 구현](../integrations/Unity/Runtime/NpcDialoguePanel.cs)과 [플레이어 검사](../verification/UnityComponent/ComponentProbe.cs)를 참고한다.

### Godot에서 첫 대사 띄우기

1. 아래 [설치 절차](#godot-48-net)를 마친 뒤 캐릭터 아래에 `AutonomousNpc`를 둔다. `actor_id`, `display_name`, `personality`, `voice`를 지정한다. 설정은 캐릭터 씬과 리소스로 재사용할 수 있다.
2. 그 아래에 `NpcDialogue`를 추가하거나 별도 위치의 `NpcDialogue.character`에 캐릭터의 `AutonomousNpc`를 지정한다. `show_line("어서 오세요.")`를 호출한다. 화면 고정형 대화창에는 `text_label`, `speaker_label`, `status_label`을 연결한다. `portrait`는 이미지이고 `portrait_view`는 이를 그릴 TextureRect다.
3. 직접 그리는 경우 `default_bubble`을 끈다. `dialogue_changed(actor, speaker, text, indicator, elapsed_ms)`에서 0은 표시 없음, 1은 생성 중, 2는 생성 완료다. 시간이 숨겨져 있으면 -1이다. `hide_line()`은 창을 닫고 `end_conversation()`은 대화 기록도 비운다.

### 같은 NPC가 기억하고 말하게 하기

Unity에서는 기본 패키지 이후 선택형 클라이언트를 설치한다. 한 게임 세션에서 로컬 대화 서버를 한 번만 시작한다. Unity의 **NPC Local Model**이나 Godot의 **NpcLocalModel** 하나에 서버 포트를 설정하고 각 대화 컴포넌트의 Local Model에 지정한다. 기본 포트는 18083이다. Enable Model을 켜고 상대의 ID, 이름과 현재 상황을 설정한다. 게임에서 이미 대화 서비스를 관리한다면 Unity에서는 `SetService`로 연결할 수 있다.

예를 들어 정원사가 씨앗을 선물받았다면, **실제 선물 이벤트가 발생했을 때 한 번만** 아래처럼 기록한다. 예제에서는 사건 번호가 1부터 시작한다. 다른 사건이 있다면 `LastEventId`보다 큰 고유 번호를 사용한다. 같은 사건을 재전송할 때는 원래 번호를 재사용한다.

```csharp
// npc는 정원사의 AutonomousNpc, panel은 같은 인물의 NpcDialogue다.
npc.ObserveInteraction(1, "player", "seed", 15, "기쁨", 90, memoryKey: "seed-player");
panel.ListenerId = "player";
panel.ListenerName = "민";
panel.Situation = "정원에서 민과 꽃을 심으려고 한다";
panel.Ask("우리 무슨 꽃을 심을까요?");
```

Unity의 Public Memories에 Kind `seed`, Description `민에게 해바라기 씨앗을 받았다`를 등록한다. Godot에서는 [실제 모델 검사 예제](../verification/GodotComponent/live_dialogue.gd)처럼 설정한다.

```gdscript
# npc는 initialize()를 마친 AutonomousNpc, panel은 연결된 NpcDialogue다.
npc.observe_interaction(1, "player", "seed", 15, "기쁨", 90, 1, "seed-player")
panel.public_memories["seed"] = "민에게 해바라기 씨앗을 받았다"
panel.listener_id = "player"
panel.listener_name = "민"
panel.situation = "정원에서 민과 꽃을 심으려고 한다"
panel.ask("우리 무슨 꽃을 심을까요?")
```

- **공개 범위** · 기본값에서는 기억의 설명을 보내지 않는다. 등록한 종류 중 대화 상대가 직접 관련된 기억만 골라 쓴다. 같은 종류의 사건마다 대상이나 내용이 다르면 공통된 사실만 설명하거나 Unity의 `DescribeMemory`로 개별 공개 여부를 정한다. 공개 범위, 상대나 상황이 달라지면 대화도 갱신한다.
- **행동에 미치는 영향** · 정원사에게 `Kind = 기쁨`, `Is Emotion = true`, `Points = 50`인 Influence를 추가하면 기쁨의 강도에 따라 해당 상대와 관련된 행동에 가산점이 붙는다. 행동에는 일치하는 Partner를 설정한다. 성격 설명만으로 이동이나 새 게임 명령이 생기지는 않는다.
- **개별 설정** · 프로필은 초기화나 불러오기 전에 지정한다. Record Interactions는 새 상호작용 입력, Record Emotions는 그 사건의 감정 반영, Learn From Results는 행동 완료 시 새 평가 학습을 제어한다. 이미 저장된 기록을 지우지 않는다. 기본 말풍선, 모델 사용, 생성 표시, 응답 시간은 대화 컴포넌트마다 따로 정한다.
- **대화와 행동** · `Ask`는 입력에 답하고 `Speak`는 주어진 상황에서 먼저 말을 건다. Godot에서는 `ask`와 `speak`를 쓴다. 일하면서 말해도 되는 인물은 While Working을 켠다. 답변 대기 중 행동이 취소되거나 상대가 바뀌면 예전 답을 표시하지 않는다. Show Model Indicator와 Show Response Time은 표시만 바꾼다. 서비스가 없거나 답변이 거절되면 생성 대사는 나오지 않는다.
- **저장** · 행동, 신뢰, 기억과 감정은 기존 캐릭터 저장 API를 사용한다. 화면과 간단한 대화 내역은 일시적이다. 대화를 이어서 저장해야 하면 같은 `npc.Speech`에 게임 소유의 `Conversation`을 전달하는 `TryBegin`과 `TryPresent`를 사용하고 `Conversation.Capture()`를 따로 저장한다.

## Unity 6

1. Package Manager에서 **Install package from tarball**로 `com.cianjs.npc-autonomy-1.0.1.tgz`를 선택한다. 기본 패키지는 Unity의 Newtonsoft JSON 3.2.1과 IMGUI 모듈을 사용한다.
2. 게임 오브젝트에 **NPC Autonomy → Autonomous NPC**를 추가한다. `Profile.Game`은 저장 공간, `Profile.Id`는 인물마다 다른 고정 ID다.
3. `Actions`에 `brew`와 `wash_cups`를 넣고 Priority를 각각 35, 12로 둔다. `brew`의 Target은 `kettle`이다. 같은 주전자를 쓰는 다른 직원에게도 같은 **NPC Board** 컴포넌트를 지정한다.
4. `Action Started`를 행동 실행 함수에 연결한다. `Consent Requested`는 동의 UI, `Action Cancelled`는 이동·애니메이션 중단에 연결한다. 콜백은 문자열 ID와 64비트 티켓을 받는다.

행동별로 편집기에서 연결하려면 **NPC Action Relay**를 Action Executor에 넣고 Id마다 Started와 Cancelled 이벤트를 지정한다. Animator 트리거나 게임의 이동 함수에 연결할 수 있다. 코드로 구현하려면 [INpcActionExecutor](../integrations/Unity/Runtime/NpcActionRelay.cs)를 사용한다. Action Started와 Executor 양쪽에서 같은 이동을 시작하지 않는다. `Finish`에는 처음 받은 티켓을 그대로 돌려준다.

`Seconds Per Tick`의 기본값은 1초다. 게임이 직접 시간을 관리하면 0으로 두고 절대 시각을 넘긴다. 아래는 이미 설정한 컴포넌트에서 호출할 순서다.

```csharp
npc.Step(0);                              // brew
long oldTicket = npc.Ticket;
npc.SetAvailable("brew", false);         // 고장으로 중단
bool stale = npc.Finish(oldTicket, true); // false
npc.Step(1);                              // wash_cups
long liveTicket = npc.Ticket;
```

게임이 성공을 확인한 시점에 `npc.Finish(liveTicket, true, 60)`을 한 번 호출한다. 컴포넌트를 끄면 현재 작업을 취소한다. [Unity 설치 안내](https://docs.unity3d.com/6000.0/Documentation/Manual/upm-ui-tarball.html)와 [실행 가능한 플레이어 예제](../verification/UnityComponent/ComponentProbe.cs)를 참고한다.

## Godot 4.8 .NET

**게임 로직은 GDScript로 작성할 수 있다.** 공통 DLL을 불러오려면 .NET 에디터 전체와 C# 프로젝트가 필요하다. [Godot의 언어 간 호출 방식](https://docs.godotengine.org/en/stable/tutorials/scripting/cross_language_scripting.html)을 사용한다.

1. `NpcAutonomy-Godot-1.0.1.zip`을 `project.godot`이 있는 폴더에 푼다. `res://addons/npc_autonomy/`가 생긴다.
2. 프로젝트에 `.csproj`가 없으면 .NET 에디터에서 C# 솔루션을 생성한다. [최소 프로젝트](../verification/GodotComponent/Component.csproj)처럼 `<Project>` 안에 다음 줄을 추가하고 한 번 빌드한다.

```xml
<Import Project="addons/npc_autonomy/NpcAutonomy.props" />
```

3. 노드 추가에서 `AutonomousNpc`를 선택한다. Inspector의 Actions에 `NpcAction` 리소스를 추가하고 Memories에는 `NpcMemory`를 넣는다. `class_name`으로 등록되므로 별도 에디터 플러그인을 켤 필요가 없다.
4. 아래처럼 신호를 먼저 연결한다. `npc`는 장면에 추가한 노드다. `initialize()` 이후에는 `set_available`, `set_priority`, `observe`로 상태를 전달한다.

```gdscript
@onready var npc = $AutonomousNpc

func _ready() -> void:
    npc.seconds_per_tick = 0.0
    npc.action_started.connect(on_action)
    if npc.initialize():
        npc.step(0)

func on_action(id: String, ticket: int) -> void:
    print(id, " ", ticket)
    # 게임에서 작업이 끝났을 때 이 ticket으로 npc.finish(ticket, true)를 호출한다.
```

[장면과 실행 코드](../verification/GodotComponent/main.gd)는 동의, 거절, 중단, 두 NPC 사이의 예약과 저장 복원까지 보여 준다. 노드가 트리를 떠나면 이전 작업을 취소한다.

`animator`에 AnimationPlayer를 연결하고 각 NpcAction의 `animation`에 클립 이름을 넣으면 승인 후 재생된다. 같은 작업이 취소되면 해당 클립이 멈춘다. `action_executor`에는 `start_npc_action(npc, id, token)`과 `cancel_npc_action(npc, id, token)`을 구현한 노드를 지정한다. 실제 작업이 끝나면 게임에서 `npc.finish(token, true)`를 호출한다.

## Unreal Engine 5

[소스 플러그인](../integrations/Unreal/NpcAutonomy/README.md)은 C++ 게임 프로젝트용이다. 먼저 별도의 시험 프로젝트에서 확인한다.

이 실험용 연결부는 캐릭터 설정과 `Observe Interaction`을 지원한다. 게임에서 제공한 문장을 `Show Line`으로 보내면 `Dialogue Changed`에 화자 ID, 이름과 FText가 전달된다. 직접 만든 위젯에서 현재 화자가 보낸 빈 문장만 닫기 요청으로 처리한다. 기본 말풍선이나 로컬 생성 클라이언트는 포함하지 않는다. 에디터와 Blueprint에서의 동작은 미검증이다.

1. `NpcAutonomy-Unreal-1.0.1.zip`을 게임의 `Plugins` 폴더에 푼다. `Plugins/NpcAutonomy/NpcAutonomy.uplugin` 파일을 확인한다.
2. 대상 OS에 맞는 [.NET 11 Native AOT 도구](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)를 갖추고 `pwsh -File Plugins/NpcAutonomy/Build-Native.ps1`을 실행한다. Windows·Linux는 x64, Mac은 ARM64용이다. 게임 실행 시 별도 .NET 런타임을 설치할 필요가 없다.
3. 에디터를 닫고 프로젝트 파일과 Editor 타깃을 다시 빌드한다. 플러그인을 켠 뒤 Actor에 **NPC Autonomy Component**를 추가한다. 공용 대상이 있으면 같은 레벨 Actor를 Shared Board로 지정한다.
4. Blueprint에서 `BeginPlay` 때 이벤트를 연결하고 `Initialize Npc`를 호출한다. 새 게임은 빈 문자열을 넣는다. 직접 `Step`을 호출하려면 `Seconds Per Tick`을 0으로 설정한다.
5. `Consent Requested`의 티켓으로 `Consent`를 호출한다. `Action Started`에서 받은 새 티켓을 작업과 함께 보관하고, 실제로 끝나면 `Finish`에 전달한다. 게임이 여러 사용자에게 상태를 전송한다면 권한이 있는 게임 인스턴스에서만 효과를 확정한다.

[네이티브 라이브러리](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/libraries)는 프로세스가 끝날 때까지 적재해 둔다. 바이너리를 바꿀 때 에디터를 재시작한다. 배포 전 [Unreal 외부 라이브러리 패키징](https://dev.epicgames.com/documentation/en-us/unreal-engine/integrating-third-party-libraries-into-unreal-engine), 플랫폼 서명, 런타임 고지, 실제 Blueprint 이벤트를 확인한다.

Unreal에서 목표를 쓰는 경우 플러그인과 함께 제공한 소스로 네이티브 라이브러리를 다시 빌드한다. 이전 ABI v1 라이브러리는 새 조건을 무시하므로 컴포넌트가 목표가 있는 프로필의 초기화를 거부한다. C++에서 직접 연결하면 `nak_open`이 반환한 상태의 `SupportsGoals()`를 확인한 뒤 첫 `Step`을 보낸다.

## 세 엔진의 동작 규칙

- **성격과 기억** · Personality에 성격을 기술한다. 행동별 Affinity가 선택 점수에 직접 영향을 준다. 자유 서술만으로 우선순위가 자동 생성되지는 않는다. Memories의 Partner와 TrustDelta로 초기 관계를 부여한다. 이후 관찰은 증가하는 사건 번호를 사용한다. 같은 번호를 두 번 보내도 신뢰가 두 번 바뀌지 않는다.
- **욕구와 행동** · 컴포넌트에는 욕구 하나를 설정할 수 있다. 초기값은 0~100, 틱당 변화는 −100~100이다. 50에 이르면 Relief가 있는 행동을 더 중요하게 평가한다. Priority·Affinity·결과 평점은 −100~100이다. Cooldown은 성공 후 다시 고를 수 있을 때까지의 틱 수다.
- **동의와 취소** · 동의가 필요한 행동은 승인 전까지 실행하지 않는다. 거절한 행동은 다시 허용한다는 입력이 있어야 `AllowRetry`로 열 수 있다. 목표가 사라지면 `SetAvailable(id, false)`로 예약까지 해제한다. 취소는 학습하지 않는다. 실패에는 양의 평점을 줄 수 없다.
- **완료와 중복** · 게임이 승인한 행동만 등록한다. 완료 신호에는 작업을 시작할 때 받은 티켓을 사용한다. 늦게 도착한 콜백에서 현재 티켓을 새로 읽으면 다른 작업을 완료할 수 있다. `Finish`가 참일 때 효과를 한 번만 확정한다. 게임 월드의 저장·복제와 중복 적용 방지는 게임이 맡는다.
- **저장과 복원** · `CaptureJson` 또는 `capture_json`의 결과를 월드와 함께 저장한다. 새 인스턴스에서 Unity `LoadJson`, Godot `initialize(save)`, Unreal `Initialize Npc`를 호출한다. 저장된 가용성과 우선순위가 복원되므로 변경된 월드 상태를 먼저 반영한다. 그 뒤 첫 `Step`에서 진행 중인 작업을 새 티켓으로 받는다. 이전 티켓은 저장하지 않는다. 인물·대상·상대·동의 조건이 달라진 저장은 거부한다.
- **복원 실패** · 새 컴포넌트에서 Unity의 `LoadJson`이 예외를 던지거나 Godot·Unreal의 초기화가 실패하면 자동 판단과 수동 틱이 멈춘다. 올바른 저장을 확인해 초기화 함수를 다시 호출한다. Godot에서는 노드가 장면을 떠날 때 취소 신호를 받아도 트리에 다시 들어오기 전까지 작업을 시작할 수 없다.
- **성능** · 매 프레임 모델을 호출하지 않는다. 수동 틱을 쓸 때는 활성 NPC만 갱신하고 대기 중인 인물은 다음 사건이나 필요한 시각에 깨운다. 타이머 모드는 프레임이 밀려도 한 프레임에 판단을 몰아서 처리하지 않는다. 시뮬레이션 시간이 정확해야 하면 게임의 절대 틱을 사용한다.

## 컴포넌트에 목표와 준비 행동 연결하기

목표가 없는 기존 행동은 그대로 쓴다. 계획이 필요한 행동에는 같은 `Goal`을 지정한다. 값은 완료를 나타내는 사실 이름이다. `Requires`는 있어야 하는 사실, `Provides`는 생길 사실, `Consumes`는 필요하고 소모될 사실이다. 한 행동이 같은 사실을 만들고 소비할 수는 없다. 가능한 경로 중 `Cost` 합계가 작은 경로를 먼저 찾고 평소의 우선순위·성격과 동의·대상 예약 규칙으로 실제 행동을 결정한다.

| 카페의 행동 | Goal | Requires | Provides | Consumes | Cost |
|---|---|---|---|---|---|
| wash | served | water | clean | | 1 |
| brew | served | | served | clean | 1 |
| deliver | served | | served | | 4 |

Unity의 Profile, Godot의 `NpcAction` 리소스, Unreal의 Actions에서 설정한다. Godot 필드는 `goal`, `requires`, `provides`, `consumes`, `cost`다. 계획할 행동은 한 개 이상의 `Provides`가 필요하다. 기본 한도는 목표별 16단계, 판단별 64상태다. `MaxSteps`와 `MaxStates`를 각각 1~512로 설정할 수 있다. 새 설정은 목표와 연결된 행동부터 살피는 `FocusSearch`를 켠다. 이전 탐색과 비교할 때는 끈다. Godot에서는 `max_steps`, `max_states`, `focus_search`다. 범위와 수량이 필요한 게임은 [C# 계획 API](ports.md#여러-단계를-스스로-이어-가기)를 사용한다.

`Step`이 참이면 해당 시각의 처리를 받아들였다는 뜻이다. 새 행동은 티켓과 이벤트로 확인한다. 행동이 없으면 `LastPlanBlock`(Godot은 `last_plan_block()`)을 읽는다. `BudgetExhausted`면 목표를 나누거나 단계·상태 한도를 조정하고, `NoRoute`면 빠진 조건이나 가능한 행동을 확인한다. `None`은 보고할 계획 실패가 없는 상태다. 한도에 걸리면 검증하지 못한 부분 경로를 실행하지 않는다. Unreal은 새 플러그인과 함께 네이티브 라이브러리도 갱신해야 계획 한도를 적용할 수 있다.

1. 사실은 처음에 모두 거짓이다. 초기화 후 `SetFact("water", true)`를 호출하면 `wash`부터 시작한다. 물이 없으면 `deliver`를 택한다. Godot은 `set_fact`, Blueprint는 Set Fact를 사용한다.
2. 게임이 컵을 씻고 `Finish(ticket, true)`가 성공하면 실제 세계의 결과를 한 번 반영하고 `SetFact("clean", true)`를 호출한다. 예측 효과만으로 준비가 끝나지 않는다.
3. 다음 판단에서 `brew`가 선택된다. 동의 대기나 실행 중 컵을 잃으면 `SetFact("clean", false)`로 알려 준다. 취소 이벤트가 발생하고 이전 티켓은 더 이상 쓸 수 없다.
4. 성공했다면 게임에서 `served`와 `clean`을 갱신한다. `served`가 참인 동안 같은 목표를 반복하지 않는다. 다음 주문에서 다시 거짓으로 바꾼다.

기존 프로필은 저장 버전 1을 유지한다. 목표가 있는 프로필은 버전 2로 저장한다. 사실, 단계별 조건·효과와 비용을 함께 검증하며, 둘 사이의 자동 변환은 하지 않는다. 실제 월드와 함께 저장하고 복원 직후 달라진 사실을 첫 판단 전에 알려 준다. 이전 버전 세이브를 새 계획으로 바꿀 때는 게임에서 명시적으로 이전한다. 네이티브 라이브러리는 같은 패키지의 소스로 다시 빌드한다.

## 공통 코드 변경 없이 확인한 장면

[공통 입력](../verification/EngineAdapters/Games.txt)에 행동 순서와 우선순위, 상대, 필요 조건이 들어 있다. 게임마다 다른 사건을 주고 첫 선택과 다음 선택을 비교한다. 게임별 코드는 검증 프로젝트에만 있다.

| 게임 | 사건 | 첫 행동 → 다음 행동 |
| --- | --- | --- |
| 카페 | 사용 중인 커피 머신 고장 | 커피 내리기 → 컵 닦기 |
| 생활 | 씨앗을 나누려던 상대의 신뢰 하락 | 씨앗 나누기 → 꽃에 물 주기 |
| 리듬 | 합주 시작 신호로 연주 우선순위 상승 | 박자 세기 → 합주 참가 |
| RPG | 여행자가 치료를 거절 | 치료 제안 → 보급품 가져오기 |
| 스포츠 | 드리블 실패와 부정적 피드백 | 드리블 → 패스 |
| 전략 | 배를 채운 뒤 재사용 대기 | 선박 적재 → 수레 보내기 |
| 생존 | 갈증이 40에서 45, 50으로 상승 | 거처 짓기 → 물 정수 |

이 검사는 NPC가 선택을 바꾸는지 확인한다. 캐릭터 이동, 애니메이션 클립, 경로 탐색과 실제 효과는 게임이 제공한다. 여러 행동을 조합하는 [계획기](ports.md#여러-단계를-스스로-이어-가기)와 [대화](conversation.md)는 개별적으로 사용할 수 있다.

## 로컬 대화

행동 컴포넌트는 모델을 자동으로 호출하지 않는다. [엔진의 대화 컴포넌트](#캐릭터와-대화창-연결) 또는 [C# 대화 API](conversation.md#게임에-연결하기)로 요청한다. 아래 결과는 별도의 `samples/Conversation`에서 얻었다. 엔진 UI 성능 수치와 구분한다.

Windows는 [기존 설치·실행 절차](conversation.md#로컬-실행)를 사용한다. Linux x64와 macOS ARM64에서는 PowerShell 7.4 이상과 `tar`가 필요하다. [모델 사양](../tools/LocalModel.ps1)의 대화용 GGUF와 [llama.cpp b13368 공식 배포 파일](https://github.com/ggml-org/llama.cpp/releases/tag/b13368)을 각 라이선스에 따라 준비한다. 실행기는 파일을 내려받지 않는다. GGUF 파일은 예시의 `models`에, 압축 파일은 압축을 풀지 않은 상태로 `runtimes`에 둔다.

| 옵션 | 필요한 파일 |
| --- | --- |
| Linux `-Backend CPU` | `llama-b13368-bin-ubuntu-x64.tar.gz` |
| Linux `-Backend CUDA` | `llama-b13368-bin-ubuntu-cuda-12.8-x64.tar.gz`와 `cudart-llama-b13368-bin-ubuntu-cuda-12.8-x64.tar.gz` |
| Apple Silicon `-Backend Metal` 또는 `-Backend CPU` | `llama-b13368-bin-macos-arm64.tar.gz`, 실행 미검증 |

```powershell
dotnet build src/Npc.LocalLlm -c Release
dotnet build samples/Conversation -c Release
./tools/Start-UnixModel.ps1 -ArchiveDirectory ./runtimes -Directory ./models -Conversation -Backend CPU -Threads 2 -Port 0 -Run {
    param($apiPort, $worker)
    dotnet run --project samples/Conversation -c Release --no-build -- $apiPort --partner --verify
    if ($LASTEXITCODE) { throw "Conversation check failed." }
}
```

서버는 한 세션에서 한 번 시작하고 모든 NPC가 공유한다. 실행기는 모델과 압축 파일의 SHA-256을 확인하고 임시 폴더에서 서버를 구동한다. `127.0.0.1`만 사용하고 추론 슬롯은 하나다. CUDA 또는 Metal 사용 시 실제 적재한 레이어 수와 준비 요청을 확인한다. 요청한 장치로 시작할 수 없으면 실패를 알린다. `-Run` 블록 종료 시 생성한 서버를 정리한다. 모델을 쓰지 않는 게임에서는 이 과정이 필요 없다.

### Linux 실측

Ryzen 9 5900X, RTX 3070 Ti가 있는 Windows PC의 Linux x64 컨테이너에서 외부 네트워크를 끄고 측정했다. Kanana 1.5 2.1B Instruct Q4_K_M, 문맥 2,048토큰, 동시 요청 1개, 기본 대화 문법·캐시·시간 제한과 같은 입력 순서를 사용했다. `--verify` 전체 장면은 설정별 한 번씩 실행했다. 각 행의 측정값은 모델이 준비된 뒤 요청부터 게임의 응답 확인까지다. 첫 글자 표시 시간이나 렌더링 성능은 측정하지 않았다.

| 설정 | 생성·표시 | 내용 검사 | 첫 요청 | 중앙값 | p95 |
| --- | --- | --- | --- | --- | --- |
| CPU 1스레드 | 23/23 | 22/23 | 9,289 ms | 6,824 ms | 9,289 ms |
| CPU 2스레드 | 23/23 | 22/23 | 5,277 ms | 4,070 ms | 5,770 ms |
| CUDA 33/33 레이어, CPU 2스레드 | 23/23 | 22/23 | 324 ms | 163 ms | 324 ms |

**세 설정 모두 전체 내용 검사에서 실패했다.** CPU는 저장 복원 뒤 선물을 어디에 달지 묻는 질문에 나눠 주겠다고 답했다. 같은 직전 답변을 넣어 재현했을 때 저장 전후 모델 입력 메시지 4개는 일치했다. CUDA는 NPC끼리 퇴근 인사를 나눠야 할 때 감사에 대한 답만 했다. 1~2스레드 제한은 저사양 실기기의 성능 보장이 아니다. CPU에서 게임 스레드를 대기시키지 말고 [미리 생성과 대화 일정 관리](conversation.md#여러-대사의-순서와-미리-생성)를 사용한다.

## 직접 검증하기

```powershell
# 엔진 설치 없이 세 엔진과 선택형 Unity 클라이언트의 버전·내용 및 7개 장르를 확인
pwsh -File verification/verify-engine-adapters.ps1

# 128명의 행동과 저장 결과, 프레임별 관리 힙 할당량과 소요 시간 확인
dotnet run --project verification/EngineAdapters -c Release -- --crowd

# Native AOT와 C++ 도구가 있는 호스트에서 추가 검사
pwsh -File verification/verify-engine-adapters.ps1 -Native

# 아래 변수에는 실제 에디터 실행 파일의 절대 경로를 넣는다.
$upm = "artifacts/engines/com.cianjs.npc-autonomy-1.0.1.tgz"
$addon = "artifacts/engines/NpcAutonomy-Godot-1.0.1.zip"
./verification/verify-unity-component.ps1 -Unity $unity -Package $upm -Target Win64
./verification/verify-unity-component.ps1 -Unity $unity -Package $upm -Target Linux64 -IL2CPP
./verification/verify-unity-component.ps1 -Unity $unity -Package $upm -Target OSXUniversal
./verification/verify-unity-component.ps1 -Unity $unity -Package $upm -Target iOS
./verification/verify-unity-component.ps1 -Unity $unity -Package $upm -Target Android
./verification/verify-godot-component.ps1 -Godot $godot -Package $addon
```

기본 검사는 모델을 실행하지 않는다. `ACTOR_SPEECH_PASS`는 같은 인물의 기억과 행동, 취소와 복원을, `UNITY_BINDING_PASS`와 `GODOT_BINDING_PASS`는 엔진 안에서 UI 연결과 작업 취소를 검사한다. Unity의 기본 검사는 응답 지연을 재현하기 위해 테스트용 모델도 사용한다.

**선택 검사** · 실제 대화 서버를 18083 포트에서 시작한 뒤 아래 명령을 실행한다. `$unity`와 `$godot`은 위와 같은 실행 파일 경로다. Unity는 `-IncludeUnityModel`로 만든 클라이언트가 필요하다. Godot은 검사할 때마다 비어 있는 새 작업 경로를 지정한다.

```powershell
$client = "artifacts/engines/com.cianjs.npc-local-llm-1.0.1.tgz"
./verification/verify-unity-component.ps1 -Unity $unity -Package $upm -LocalModelPackage $client -DialoguePort 18083
$work = Join-Path ([IO.Path]::GetTempPath()) ("npc-dialogue-" + [guid]::NewGuid())
./verification/verify-godot-component.ps1 -Godot $godot -Package $addon -Work $work
& $godot --headless --path "$work/project" --max-fps 60 --script res://live_dialogue.gd --quit-after 1500 -- 18083
```

종료 코드 0과 `UNITY_LIVE_PASS` 또는 `GODOT_LIVE_PASS`가 모두 있어야 실제 생성 문장이 UI에 도달한 것이다. 이 검사는 표시 상태와 문자열을 확인한다. 실제 게임의 폰트, 레이아웃과 가독성은 게임 화면에서 따로 확인한다.

Windows에서 네이티브 검사 시 Visual Studio 개발자 PowerShell을 쓴다. Unity 테스트에는 해당 플랫폼 빌드 모듈이 필요하다. Android는 SDK·NDK·OpenJDK가 준비된 머신에서 ARM64 IL2CPP APK를 생성하는 절차다. iOS 프로젝트는 별도로 Mac의 Xcode에서 빌드해야 한다. Unity 에디터 경로에 버전이 없으면 `-EditorVersion`을 지정한다. 다른 OS에서 빌드한 플레이어는 `NPC_BUILD_ONLY`로 표시하고 해당 OS에서 따로 실행한다.

```sh
# Linux에서 Build 디렉터리 전체를 옮긴 뒤 실행
chmod +x Component.x86_64
./Component.x86_64 -batchmode -nographics -logFile player.log
grep -E '^TRANSITION_PASS |^NPC_COMPONENT_PASS ' player.log
```

`TRANSITION_PASS` 일곱 줄과 엔진별 완료 표시를 함께 확인한다. [Kit CI](../.github/workflows/ci.yml)는 PR마다 Windows·Linux에서 패키지와 C++ 연결을 검사한다. Linux 단일 DLL·.NET 11 작업은 같은 빌드의 애드온을 Godot 4.8 .NET에서 불러와 `GDSCRIPT_COMPONENT_PASS`까지 확인한다. Unity 플레이어, Unreal Editor, 실제 모델 생성과 기기 검증은 별도다.

보호된 `main`에 병합한 뒤에는 Windows에서 최종 커밋으로 테스트와 패키지 검사를 수행한다. 출시 전에는 **Actions → [Apple Silicon pre-release](../.github/workflows/apple-silicon.yml) → Run workflow**에서 후보 브랜치를 선택한다. 결과의 커밋이 후보와 일치하는지, `NATIVE_COMPONENT_PASS`와 `ENGINE_PACKAGES_PASS`가 모두 있는지 확인한다. 실행기가 배정되지 않은 경우 Mac 검증은 미완료다. 이 검사는 릴리스를 발행하지 않는다.
