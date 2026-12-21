# NPC Autonomy Kit 0.5.0 검증 기록

2026-12-21, Windows x64, Ryzen 9 5900X, .NET SDK 11.0.101에서 로컬 작업본을 검증했다. [새 게임에 연결하기](ports.md) · [모델 설치와 게임 루프](dialogue.md)

배포 ZIP의 `artifacts/verification-0.5.0/`에 단계별 DLL과 소스의 SHA-256, 장르별 판정, 모델 응답과 소요 시간, 엔진과 장기 실행 결과를 담았다. `SHA256SUMS.txt`에는 ZIP 내부 파일별 해시가 있다.

## 여섯 단계에서 확인한 이식성

RPG, 카페 경영, 생존, 전략, 생활, 스포츠에 같은 코드를 연결했다. 각 단계의 라이브러리를 먼저 만든 뒤 [독립 실행 검사](../verification/verify-genres.sh)가 빈 프로젝트에 해당 게임의 C# 예제, 저장 도우미와 DLL만 복사한다. 게임을 실행할 때마다 빌드 출력과 배포 DLL을 대조하고 `src/`의 파일 목록과 내용이 그대로인지 확인했다. 빌드 중 만들어지는 `bin/`과 `obj/`는 제외했다.

| 단계 | 확인한 내용 | 기본 테스트 / 연결 테스트 | 단일 DLL 테스트 | 장르 이식 | 이식 중 공통 소스 변경 | 단일 DLL SHA-256 앞 8자리 |
| --- | --- | ---: | ---: | ---: | ---: | --- |
| 1 | 리뷰 결함 수정과 저장·예약 회귀 | 169 / — | 71 | 12/12 | 0 | `bb817446` |
| 2 | 장기 기억, 중복 사건, 0.4.0 저장 읽기 | 175 / — | 77 | 12/12 | 0 | `4140e93d` |
| 3 | 선택형 로컬 클라이언트 | 175 / 7 | 77 | 12/12 | 0 | `7075252f` |
| 4 | 모델 공유, 비동기 요청, 캐시, 시간 제한 | 186 / 7 | 88 | 12/12 | 0 | `7eda814d` |
| 5 | 관계·감정·성향에 따른 자발적 대화 | 194 / 7 | 96 | 12/12 | 0 | `e9368d77` |
| 6 | CPU용 짧은 선택, 엔진과 성능 검증 | 194 / 10 | 96 | 24/24 | 0 | `e9368d77` |

1~5단계는 .NET 10에서 여섯 장르를 단일 DLL과 개별 모듈로 각각 실행했다. 6단계는 .NET 11까지 포함한다. 각 행의 테스트는 해당 시점의 전체 통과 건수이며 이전 단계와 중복된다. 단계 사이에 공통 라이브러리를 개발한 변경은 있다. 장르를 바꿀 때는 게임의 사건과 규칙, 대사를 바꾸며 DLL은 동일하다. 최초 [판단 모듈 세 파일](../verification/core-before.sha256)의 해시도 유지했다.

[실제 로컬 대화 검사](../verification/verify-dialogue.ps1)는 별도로 3~5단계 각각 12개 조합, 최종 단계 24개 조합에서 응답을 확인했다. 4단계부터는 모델을 끈 상태와 두 번째 요청의 캐시 사용도 검사했다. 6단계는 .NET 10에 CPU 1스레드, .NET 11에 2스레드를 사용했다. 이 연결 검사는 실제 모델 호출을 강제 확인하기 위해 5초를 허용한다. 아래 700ms 성능 측정은 별도다.

```text
단일 Npc.Autonomy.dll   e9368d77ae9c7e9e43fa83b11e60cf958fe8f1f50bf7d61becb2abcd94f4526d
모듈 Npc.Autonomy.dll   7a1d719dcd5ca06dc31563a1dd7ca58535c8247efaa218b719849929c6d9e8c6
선택 Npc.LocalLlm.dll   5a6067aec925074099233d119806e73eaa27eaba68e797c734f3f8e0385ce0bf
src 파일 목록과 해시    cd5f040812bc9c5a382475db3b21fb25459eed3018d556de2bad16e821537ad4
```

## 리뷰에서 발견한 문제와 회귀 검사

수정 전 준비한 회귀 13개 가운데 모듈판 9개, 단일판 12개가 실패했다. [무결성 검사](../tests/Npc.Decision.Tests/IntegrityTests.cs), [장기 기억 검사](../tests/Npc.Decision.Tests/RecollectionTests.cs)와 [대화 검사](../tests/Npc.Decision.Tests/ConversationTests.cs)를 두 배포 방식에서 통과했다.

| 문제 | 확인한 결과 |
| --- | --- |
| 누락되거나 null인 저장 필드가 빈 기록으로 바뀜 | 복원 전에 거절한다. Unity 플레이어에서 직렬화기 2개 × 필드 6개 × 누락·null로 24개를 거부했고 잘못된 예약이 생기지 않았다. |
| 지시와 다른 대상이 예약됨 | 수락한 명령은 실행·중단 슬롯 모두 대상이 일치해야 한다. 거절 후 다른 대안은 여전히 가능하다. |
| 실행 버전 한계에서 예약 해제 실패 | 한계 입력을 예약 전에 거부하고, 동작 중 한계에 이르러도 해제한다. |
| 최종 점수가 유효해도 중간 합에서 넘침 | 넓은 정수로 더하고 최종 범위를 검사한다. |
| 빌드 사용자의 경로가 DLL에 남음 | 배포용 두 DLL과 모듈판 6개의 CodeView 경로가 모두 `/_/` 아래에 있다. |
| 반복 학습이 일반 회상 8개를 가림 | 학습 기록을 제외한 다음 일반 기억의 순위를 매긴다. 학습 보정은 유지한다. |
| 재시도 대상이 계속 점유됨 | 준비가 된 재시도를 게임이 `cancelIfReserved: true`로 포기하면 다른 행동을 선택할 수 있다. 기본값은 대기다. |
| Unity 편집기와 플레이어의 예제 직렬화기가 다름 | 같은 조건으로 Newtonsoft.Json을 사용한다. 플레이어에서 System.Text.Json도 별도로 검사했다. |

0.4.0 단일 DLL(`dd535d86…`)이 생성한 [실제 저장 예제](../tests/Npc.Decision.Tests/agent-v1.json)를 읽어 신뢰·감정·기억·예약을 확인하고 새 스키마로 썼다. 일곱 번 거절한 사건과 들꽃 선물 뒤에 다른 사건 72건이 쌓여도 횟수와 선물이 남았다. 고유한 순번을 재전송해도 다시 계산하지 않았다. 대화가 준비된 뒤 상대가 바뀌거나 복원·취소·행동 시작·감정 변화로 조건이 달라지면 대사를 폐기했다.

## 로컬 모델과 CPU

[측정 코드](../verification/DialogueBench/Program.cs)는 [여섯 한국어 장면](../samples/Dialogue/DialogueExamples.cs)을 조건마다 네 번씩 순서대로 실행한다. [llama.cpp b13368](https://github.com/ggml-org/llama.cpp/releases/tag/b13368) CPU x64에서 [Qwen3 0.6B Q8_0](https://huggingface.co/Qwen/Qwen3-0.6B-GGUF/tree/main)을 한 번 로드했다. 실행 옵션은 GPU 레이어 0, 생성 및 입력 처리 각각 1 또는 2스레드, 슬롯 1개, 문맥 512토큰이다. 서버 프롬프트 캐시를 사용한다. PC의 전체 CPU 코어 수를 바꾼 결과는 아니다.

모델이 처음 준비된 뒤의 첫 요청은 따로 쟀다. 이후에는 키트의 대사 캐시를 끄고 게임이 응답을 받기까지 잰 값이다. 선택형은 NPC 생성과 기억 기록부터 표시 가능 여부를 재확인하는 과정까지 포함한다. 자유 생성은 같은 상황과 말투로 연결 모듈에 한 문장을 직접 요청한다. 각 행의 95백분위는 정렬한 24개 중 23번째 값이다.

| 방식 | 1스레드 평균 / p95 | 1스레드 700ms 내 모델 응답 | 2스레드 평균 / p95 | 2스레드 700ms 내 모델 응답 |
| --- | ---: | ---: | ---: | ---: |
| 두 후보 선택, 측정용 제한 5초 | 438 / 515ms | 24/24 | 214 / 235ms | 24/24 |
| 두 후보 선택, 게임 기본 제한 700ms | 457 / 514ms | 24/24 | 225 / 245ms | 24/24 |
| 자유 생성, 측정용 제한 5초 | 795 / 1,063ms | 9/24 | 435 / 698ms | 23/24 |

서버 시작부터 준비까지 1스레드 889ms, 2스레드 783ms가 걸렸다. 다운로드와 해시 확인은 제외했다. 첫 요청은 각각 663ms, 322ms였다. 모델 서버 최대 작업 집합은 767.9 / 768.5MiB였다. 키트의 캐시를 채운 뒤에는 양쪽에서 각각 24건을 모두 재사용했고 평균은 0.08 / 0.09ms였다. 이미 한 요청을 처리 중일 때 추가로 들어온 128개는 모두 대기 없이 기본 표현으로 끝났다.

두 후보 선택에서 모델은 허용된 알파벳 중 하나를 내고 키트가 원문을 돌려준다. 후보 전체를 생성했던 이전 시험에서는 CPU 2스레드 평균 556ms, p95 771ms였다. 모델 출력과 입력을 모두 줄인 최종 예제와는 작업량에 차이가 있다. 700ms는 [참고 영상 개발자 댓글](https://www.youtube.com/watch?v=o2kBd_mWFJk&lc=UgzXC16XwqJ9Wy37_Al4AaABAg)을 보고 정한 비교 목표다. 여기서 측정한 짧은 선택 응답을 임의의 문장 생성 속도로 해석할 수 없다.

자유 생성 2스레드 시험에서 1건은 응답 형식이나 종료 조건 검사에서 기본 대사로 대체됐다. 유효한 형식의 결과에도 상대의 문장을 그대로 되풀이하거나 화자를 바꾸는 경우가 있었다. 700ms 안에 도착한 수치는 문장의 의미나 한국어 품질을 보장하지 않는다. 자동 대화는 검수한 후보만 허용한다.

별도 시험에서는 모델 서버 프로세스까지 Windows의 논리 프로세서 1개 또는 2개로 제한했다. 서버 준비 후 `ProcessorAffinity`를 각각 1, 5로 설정했으며 게임 프로세스와 운영체제 설정에는 손대지 않았다. 700ms 제한의 두 후보 선택은 각각 24/24건이 모델에서 돌아왔고 평균 419 / 224ms, p95 479 / 239ms였다. 같은 조건의 자유 생성은 각각 8/24건, 24/24건이 700ms 이내였다.

## 게임 갱신과 엔진

[동시 실행 검사](../verification/Soak/DialogueLoad.cs)는 NPC 128명의 행동을 갱신하는 같은 게임 루프에서 별도 방문객이 여섯 장면을 순환하며 말하도록 한다. 방문객의 대사 캐시를 끄고 대기 중에도 다음 틱을 실행한다. GPU 추론은 사용하지 않았다.

| .NET 11 조건 | 대사 표시 건수, 실행별 | 128명 한 틱 p95, 실행별 |
| --- | --- | --- |
| 기본 키트 | — | 0.956 / 1.214 / 1.198ms |
| CPU 1스레드 | 7 / 7 / 7 | 1.403 / 1.453 / 1.320ms |
| CPU 2스레드 | 19 / 16 / 16 | 1.437 / 1.359 / 1.613ms |

아홉 실행 모두 8,192틱, 1,048,576회 갱신, 820,527회 결정, 행동 완료 590,523건, NPC 복원 8,192건이 같았다. 표시된 대사 72개는 모두 모델을 사용했다. [부하 검사](../verification/Soak/Program.cs)는 128틱마다 전원을 새 보드로 복원하며 이전 토큰과 중복 실행, 예약 누수를 검사한다. 별도 8명 × 512틱에서는 저장·복원을 거친 논리 상태와 연속 실행의 논리 상태가 매 틱 바이트 단위로 같았다.

| 추가 부하, 모델 끔 | 총 갱신 | 완료 | NPC 복원 | 한 틱 p95 |
| --- | ---: | ---: | ---: | ---: |
| .NET 10.0.14, 128명 × 8,192틱 | 1,048,576 | 590,523 | 8,192 | 1.348ms |
| .NET 10.0.14, 1,024명 × 4,096틱 | 4,194,304 | 2,360,673 | 32,768 | 6.262ms |
| .NET 11.0.1, 32명 × 172,800틱 | 5,529,600 | 3,114,677 | 43,200 | 0.106ms |

Unity 6000.7.0f1 편집기, 실제 Windows x64 플레이어와 [Godot 4.8 .NET](https://godotengine.org/download/archive/4.8-stable/) 헤드리스에서 기본 키트로 여섯 장르를 실행했다. 64명 × 1,024틱의 경쟁에서 각각 정확히 32,768건을 맡았다. 플레이어와 Godot는 추가로 여섯 장르에서 모델 미사용, 모델 사용, 캐시 재사용과 게임 스레드 복귀를 확인했다. 플레이어의 두 배포 DLL은 원본과 해시가 일치했다. 별도의 사용자 게임은 변경하지 않았다.

위 틱 값에는 저장·복원, 렌더링, 길 찾기 비용이 포함되지 않는다. 실제 저전력 PC의 전력·발열, GTX 1660, 모바일, 콘솔, Unity IL2CPP와 그래픽 출력 중의 프레임 속도는 검증 범위 밖이다.

## 재현

저장소 루트에서 .NET 11 SDK를 사용한다. 최초 패키지 복원 및 NuGet 감사에는 인터넷 연결이 필요할 수 있다. 검사 중 네트워크 제한으로 `NU1900`이 발생해 연결 가능한 환경에서 잠금 파일을 유지하고 캐시를 새로 받아 통과했다. 빌드 경고나 감사를 끄지 않았다.

```powershell
dotnet restore --locked-mode --force --no-http-cache -warnaserror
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
dotnet run --project verification/LanguageTrial -c Release
dotnet run --project verification/Soak -c Release -f net11.0 -- 128 8192
```

Windows의 Bash 명령은 Git Bash로 실행했다. [모델 설치](dialogue.md) 후 PowerShell 7에서 다음을 실행한다. `measure-dialogue.ps1`은 새 서버를 열고 `artifacts/measure-*.jsonl`에 입력 장르, 응답 출처, 전체 시간과 결과를 저장한다. 동시 부하 검사는 모델 사용 시 별도 출력 경로에 빌드한다.

```powershell
foreach ($n in 1,2) {
    ./verification/measure-dialogue.ps1 -Threads $n
    ./tools/Start-LocalModel.ps1 -Port 0 -Threads $n -Run {
        param($apiPort)
        $fw = if ($n -eq 1) { 'net10.0' } else { 'net11.0' }
        ./verification/verify-dialogue.ps1 -Port $apiPort -Framework $fw
        dotnet build verification/Soak -c Release -f net11.0 -p:WithDialogue=true
        dotnet verification/Soak/bin/Release/dialogue/net11.0/Soak.dll 128 8192 $apiPort
    }
}
```

엔진 경로는 해당 PC의 Unity 편집기와 Godot .NET 콘솔 실행 파일로 지정한다. 이 스크립트는 새 프로젝트를 만들어 검사한다.

```powershell
./verification/verify-unity.ps1 -Unity $unityExe
./tools/Start-LocalModel.ps1 -Port 0 -Run {
    param($apiPort)
    ./verification/verify-unity-player.ps1 -Unity $unityExe -Port $apiPort
    ./verification/verify-godot.ps1 -Godot $godotExe -Port $apiPort
}
```
