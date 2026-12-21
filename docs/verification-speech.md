# NPC Autonomy Kit 1.0.0 생성 대화 검증

2026-12-21 Windows x64 로컬 빌드. [생성 대화 실행법](conversation.md) · [실행 코드](../samples/Conversation/Program.cs) · [기존 기능 개발 단계별 기록](verification-1.0.md)

## CPU에서 직접 만든 한국어 대사

Ryzen 9 5900X에서 GPU 레이어를 0으로 설정하고 llama.cpp b13368 CPU 서버의 추론·배치 스레드를 각각 1개 또는 2개로 제한했다. 서버 프로세스에 논리 CPU 마스크 1 또는 5를 적용했다. 게임 프로세스는 제한하지 않았다. 실물 저사양 PC에서의 성능 보증은 아니다.

[Kanana 1.5 2.1B Instruct 2505](https://huggingface.co/kakaocorp/kanana-1.5-2.1b-instruct-2505)의 [Q4_K_M 변환본](https://huggingface.co/horongbul/kanana-1.5-2.1b-instruct-2505-GGUF)을 사용했다. 파일 크기는 1,522,796,768바이트다. 메모리는 서버 프로세스가 보고한 최대 작업 집합이며 게임과 운영체제의 사용량은 포함하지 않는다. 응답 시간은 서버가 준비된 뒤 첫 요청을 포함해 `TryBeginSpeech`부터 `TryPresentSpeech`까지 잰 값이다. p95는 오름차순 23건 중 22번째다.

| CPU 추론 | 대사 표시 | 내용 검사 | 중앙값 | p95 | 최장 | 서버 시작 | 최대 메모리 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1스레드 | 23/23 | 23/23 | 6.174초 | 10.093초 | 10.405초 | 1.441초 | 1,841.4 MiB |
| 2스레드 | 23/23 | 23/23 | 2.951초 | 4.029초 | 4.637초 | 1.616초 | 1,841.7 MiB |

두 실행 모두 모델에서 직접 받은 문장만 표시했다. 답변 후보, 결과 캐시, 실패 후 재시도는 쓰지 않았다. 서버는 원문 입력의 공통 부분을 재사용할 수 있다. 수락·거절이 이미 결정된 요청에는 한국어 말머리를 제한한다. 나머지 문장은 자유롭게 생성한다. 이 검사에서 수락·거절을 결정한 주체는 게임이다.

질문 8건, 저장 복원 후 후속 질문 1건, 두 NPC의 대화 4건, 한 가지 조건씩 바꾼 4쌍의 대답, 산책 초대 수락과 거절 2건으로 구성했다. [내용 검사](../samples/Conversation/ConversationChecks.cs)는 표시 후 핵심어와 일부 모순 신호를 확인한다. 사람의 자연스러움 평가나 모든 사실의 검증을 대신할 수 없다.

## 실제 발화

2스레드에서 두 직원은 모델에 대사를 제공하지 않고 다음과 같이 이야기했다. 누리는 혼자 들 수 있는 양과 주문량을 비교했다. 다미가 실제로 일을 수락하고 두 사람이 네 그릇을 모두 전달한 뒤에만 감사와 퇴근 인사로 넘어갔다.

> 누리　네, 다미님께서 남은 국밥 두 그릇을 서빙해주시면 감사하겠습니다.
>
> 다미　네, 그렇게 하겠습니다.
>
> 누리　감사합니다.
>
> 다미　네, 오늘 하루 수고 많으셨습니다.

| 같은 입력 | 첫 조건에서 나온 답 | 한 조건을 바꾼 뒤 나온 답 |
| --- | --- | --- |
| 지난 장날에 내가 뭘 줬는지 기억나? | 네, 사장님께서 파란 목도리를 선물해 주셨던 걸 기억합니다. 감사합니다. | 네, 사장님께서 지난 장날에 빨간 모자를 선물해 주셨습니다. |
| 지금 기분이 어때? | 오늘은 강한 기쁨이 가득합니다. 장사를 마치고 산책을 준비하니 마음이 편안하고 행복해요. | 오늘은 많이 서운하네요. |
| 지금 뭐 하고 있어? | 저녁 산책을 준비하고 있습니다. | 주방에서 밀린 주문을 처리하고 있습니다. |
| 처음 보는 손님한테 먼저 말 거는 거 좋아해? | 저는 처음 보는 손님에게도 먼저 다가가는 것을 좋아합니다. 친절하게 인사하며 장사를 하고 싶어요. | 저는 낯을 많이 가리는 편이라, 처음에는 조심스럽게 다가가는 편입니다. 하지만 사장님처럼 신뢰가 가는 분이 먼저 다가와 주시면, 더 친근하게 대할 수 있을 것 같습니다. |

별도 입력 검사에서는 게임의 기억 데이터에 없던 사실을 플레이어가 처음 말했다. 이어지는 대화에서 이 정보는 최근 발화로만 전달됐다. 대화만으로 영구 사실이나 실제 약속이 생기지는 않는다.

> 민호　아라야, 내일 같이 심을 나무는 살구나무야.
>
> 아라　좋아, 살구나무 좋지! 내일 같이 심자.
>
> 민호　우리가 내일 무슨 나무 심기로 했지?
>
> 아라　내일은 살구나무 심기로 했어!
>
> 민호　열매가 열리면 뭘 만들어 먹을까?
>
> 아라　살구로 잼 만들거나, 샐러드에 넣어 먹으면 좋을 것 같아!

## 이식·저장·기존 대화

- .NET SDK 11.0.101에서 잠금 복원, Release 빌드, 경고를 오류로 처리한 테스트 빌드를 사용했다. 행동·저장 277개와 로컬 모델 어댑터 13개가 통과했다. 단일 DLL 대상 회귀 검사는 .NET 10·11에서 각각 160개가 통과했다.
- 카페·생활·리듬·스포츠·전략·RPG·생존을 각각 빈 프로젝트로 복사했다. 단일판과 모듈판을 .NET 10·11에 연결한 [28개 조합](../verification/verify-genres.sh) 모두 같은 공통 소스를 사용했다. 이 단계에서는 교체 가능한 시험 모델로 플레이어 입력, NPC 간 화자 교대, 불러오기, 오래된 응답 폐기를 검증했다. 실제 생성 품질 측정에는 여관도 포함했다.
- [독립 실행 검사](../verification/verify-dialogue.ps1)는 두 배포 방식과 두 .NET 버전에서 총 네 번 실제 모델에 연결했다. 플레이어가 준 살구나무·자두나무·보라색·초록색을 후속 질문에서 구분했다. 모델 없는 검사에서는 대사 0줄, 배달 4그릇이었다.
- Unity 6000.7.0f1 편집기·Windows 플레이어와 Godot 4.8 .NET에서 일곱 장르의 행동과 저장을 창 없이 실행했다. 두 플레이어에서 실제 모델이 선물로 받은 들꽃을 회상하고 메인 스레드에서 표시 처리를 완료했다. Unity에서 Newtonsoft.Json과 System.Text.Json은 각각 정상 저장본 2건을 읽고 손상본 16건을 거부했다. 화면이나 애니메이션은 검사하지 않았다.
- 이전 버전에서 준비한 여관 저장본을 별도 실행기로 읽었다. 0.4와 0.5 모두 저장본 2개와 검사 47개가 통과했고 입력 파일 해시는 유지됐다. 단일 DLL과 로컬 어댑터의 공개 형식·멤버 서명 830개 중 사라진 항목은 없었다. 현재 집계는 1,045개다. [두 생성자 인수의 리플렉션 주의사항](ports.md#4-저장불러오기와-버전-변경)이 적용된다.
- 기존 Qwen3 선택형 표현 24건은 1·2스레드에서 각각 24건이 700ms 안에 끝났다. 최대값은 각각 569.246ms와 259.251ms였다. 강제 시간 초과 중 즉시 혼잡을 반환하고 이후 새 모델 요청에 성공하는 경로도 확인했다. 이 수치는 새 문장 생성 속도와 구분한다.

## 128명이 일하는 동안 한 명이 대화할 때

[시뮬레이션](../verification/Soak/Program.cs)에서 128명의 작업을 98,304틱 처리했다. 모델 사용 시에는 별도 대화 요청 한 건의 완료 여부만 매 틱 확인했다. 128명이 동시에 추론한 실험은 아니다. 앞서 32,768틱으로 실행했을 때 1스레드에서 대사가 한 번만 완료돼, 최소 두 번의 대사를 확인하는 조건을 유지하고 실행 길이를 늘렸다.

| 조건 | 작업 틱 p95 | 전체 실행 | 실제 생성·표시 | 응답 대기 중 진행한 틱 |
| --- | ---: | ---: | ---: | ---: |
| 모델 끔 | 0.487ms | 33.166초 | 0건 | 해당 없음 |
| 추론 1스레드 | 0.675ms | 40.881초 | 4건 | 98,300 |
| 추론 2스레드 | 0.537ms | 34.586초 | 9건 | 98,295 |

세 실행 모두 NPC 갱신 12,582,912회, 작업 완료 7,212,908건, 작업 전환 161,036회, 인물 복원 98,304회였다. 위 값은 각각 한 번 측정한 결과다. 게임 렌더링이나 GPU 부하를 포함하지 않는다. 장기 실행에서 비교한 값은 작업 통계다. 별도 8명 × 512틱 검사에서는 중간 저장 유무에 관계없이 매 틱의 직렬화된 상태가 일치했다.

## 생성 대화 측정에 사용한 빌드

06:58:24 UTC에 공통 소스와 배포 파일 16개를 고정했다. 이식과 엔진 검사 후에도 동일했다. NuGet 패키지는 각각 빈 캐시에 설치했고, 설치된 DLL 해시를 대조했다. 아래 서명은 로컬 빌드 기준이며 GitHub 릴리스를 의미하지 않는다.

| 파일 | SHA-256 |
| --- | --- |
| 공통 소스 목록 | `6b6d07210b3d47ad17f88cb17db33ca7661fe32c7502d3832d57ccb56b710d09` |
| Npc.Autonomy.dll 단일판 | `1CDE187B81C161C72FD52401C10EB9917C4E8A40A036E428441D29CF2968DCE6` |
| Npc.LocalLlm.dll | `4DFD3D1226B474120BEA1065B424EC25BCF50DA18BA5B4A4662353A01BB21F02` |
| CianJS.Npc.Autonomy.1.0.0.nupkg | `1F7B09DCD22A9B3CDE222CE7FAE4C6F93F1EC8D4CA07337748DE1976BA5B5DA2` |
| CianJS.Npc.LocalLlm.1.0.0.nupkg | `2503A9A498A2B2742D81BB906C0E2FB9C19D5F861DE5A79914F379C47716E21C` |

## 공개 전 패키지 확인

위 측정 이후 MIT 라이선스, 저장소 링크, Unity 패키지 메타데이터를 배포 설정에 추가했다. 실행 코드와 테스트 코드는 그대로다. 위 해시는 당시 측정본에만 해당한다. Git 체크아웃에서 빌드하면 SDK가 DLL 제품 버전에 커밋 ID를 포함할 수 있다.

2026-12-21에 공개할 파일만 빈 폴더로 내보내 확인했다. 테스트 290개와 .NET 11 단일 DLL 검사 160개, 일곱 장르가 통과했다. [장르 검사](../verification/verify-genres.sh)에서 출력한 `src` 파일 목록의 SHA-256은 `40c3e5c7b652d7d5e08629569dbb0c804d918510b7b19b8cc2c79e34b8a6042f`였다. NuGet 패키지 두 개를 각각 빈 캐시에 설치해 실행했고, 두 NuGet 패키지와 두 Unity 폴더에 [MIT 원문](../LICENSE.md)이 포함된 것을 확인했다.

## 재현

저장소 루트에서 PowerShell 7을 사용한다. 아래 `bash`는 Git Bash다. 엔진 두 개의 실행 파일 경로는 각 PC에 설치한 버전에 맞춘다. 모델 파일은 선택 설치하며 실행 중 인터넷을 사용하지 않는다.

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror
dotnet test -c Release --no-build
dotnet pack src/Npc.Autonomy -c Release --no-build
dotnet pack src/Npc.LocalLlm -c Release --no-build
./verification/verify-package.ps1
foreach ($fw in 'net10.0','net11.0') {
    bash verification/verify-genres.sh portable $fw
    bash verification/verify-genres.sh modular $fw
    bash verification/verify-port.sh $fw
}
./tools/Install-LocalModel.ps1 -Conversation
./tools/Demo-Conversation.ps1 -Threads 2 -Verify
./tools/Demo-Conversation.ps1 -Threads 1 -Verify
./verification/verify-unity.ps1 -Unity $unityExe
./tools/Start-LocalModel.ps1 -Conversation -Threads 2 -Port 0 -Run {
    param($apiPort)
    foreach ($fw in 'net10.0','net11.0') {
        ./verification/verify-dialogue.ps1 -Conversation -Port $apiPort -Framework $fw
    }
    ./verification/verify-godot.ps1 -Godot $godotExe -Port $apiPort -Conversation
    ./verification/verify-unity-player.ps1 -Unity $unityExe -Port $apiPort -Conversation
}
```

부하 검사는 다음과 같이 실행했다. 마스크 1, 5는 이 PC에서 사용한 값이다.

```powershell
dotnet build verification/Soak -c Release -f net11.0 -p:WithDialogue=true -warnaserror
dotnet run --project verification/Soak -c Release -f net11.0 -- 128 98304
foreach ($t in 1,2) {
    ./tools/Start-LocalModel.ps1 -Conversation -Threads $t -Port 0 -Run {
        param($apiPort,$worker)
        $worker.ProcessorAffinity = [IntPtr]$(if ($t -eq 1) { 1 } else { 5 })
        dotnet verification/Soak/bin/Release/dialogue/net11.0/Soak.dll 128 98304 $apiPort --conversation
    }
}
```

저사양 지원은 위 CPU 조건과 짧은 한국어 대화까지 검증했다. 긴 대화에서 일부 사실을 잊거나 잘못된 주체·시간을 말할 수 있다. 후보 모델 비교 중 실제로 들꽃을 민들레라고 하거나, 동료의 부탁을 되풀이하거나, 주문이 밀렸는데도 산책을 허락하는 사례가 있었다. 현재도 임의 입력에 대한 사실성은 보장하지 않는다. [선택형 대사](dialogue.md)와 표시 직전 검사를 상황에 맞게 사용한다.
