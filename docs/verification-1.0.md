# NPC Autonomy Kit 1.0.0 검증 기록

**최신 1.0.0 후보**의 빌드 해시, 생성 대화 8개 장르와 CPU 1·2스레드 측정은 [생성 대화 포함 최종 검사](verification-speech.md)에 있다. 아래는 05:05 UTC에 고정한 생성 대화 추가 전 후보의 기록이다. 단계별 실행 결과를 보존하기 위해 이전 해시와 검사 수를 유지했다. 특히 아래 700ms 수치는 짧은 표현 선택에만 해당한다.

2026-12-21, Windows x64, .NET SDK 11.0.101. [0.5.0 기준판](verification-0.5.md)의 커밋 `81cfdae`에서 출발했다. [개발 계획](roadmap-1.0.ko.md)과 비교한 로컬 빌드 결과다. Claude Code가 주요 기능을 구현하고 Codex가 코드와 실행 결과를 검토했다. Codex가 직접 수정한 부분 중 실행과 저장, 대화 처리 등은 Claude Code에도 검토를 맡겼다. [설치와 저장](ports.md) · [대화](dialogue.md) · [설계 근거](design.md)

## 각 단계에서 다른 게임에 넣어 본 결과

RPG, 카페, 생존, 전략, 생활, 스포츠를 각각 빈 프로젝트에서 실행했다. 게임별 후보와 입력은 [예제 폴더](../samples/Ports)에 있다. [공통 검사](../verification/PortScenarios.cs)는 각 게임이 제공하는 두 업무를 이용한다. 예를 들어 카페에서 컵을 씻다 인사하러 가는 동작이 리듬 게임에서는 박자를 맡다가 선율로 바꾸는 동작에 해당한다.

| 단계 | 그 단계에서 추가로 확인한 조건 | 이식 성공 | 단일판 회귀 검사 | 공통 소스 SHA-256 앞 12자리 |
| --- | --- | ---: | ---: | --- |
| 1 · 0.5.x | 저장 손상 거부, 대상 변경 차단, 정상 복원과 이전 콜백 차단 | 12/12 | 106 | `a23224ddc676` |
| 2 · 0.6 | 자발적 시작, 유지, 급한 일로 전환, 남은 시간부터 복귀, 대본 우선 | 6/6 | 111 | `d5cb2c36ab5a` |
| 3 · 0.7 | 동료별 부담과 성향의 차이, 경험 약화·회복, 판단 근거와 저장 | 6/6 | 116 | `d5cb2c36ab5a` |
| 4 · 0.8 | 셋이 한 일감을 다뤄도 효과 한 번, 이탈 후 인계, 거절 후 대안, 관찰 범위와 화해 | 6/6 | 125 | `c32d46a5f41b` |
| 5 · 0.9 | 사건 72건과 복원 뒤 회상, 상대가 바뀌거나 무효가 된 대사 폐기 | 6/6 | 131 | `c405dcf60030` |
| 6 · 1.0.0 | 신규 리듬 게임까지 위 조건 전부, .NET 10·11 × 단일판·모듈판 | 28/28 | 두 런타임에서 각각 131 | `0fa810f2c5a7` |

각 단계 안에서 게임을 바꾸는 동안 `src` 변경은 0건이다. 1단계는 .NET 10에서 두 배포 방식, 2~5단계는 .NET 10 단일판이다. 2단계와 3단계의 소스와 DLL은 같다. [경험을 업무 분담에 연결하는 규칙](../samples/Inn/SharedShift.cs)은 기존 학습 API만으로 구현했다. 단계 사이에는 공통 기능을 개발했고, 단계별 이식 시점에 같은 바이너리를 사용했다. 이 결과가 모든 장르의 규칙이나 엔진을 자동으로 생성한다는 뜻은 아니다.

## 배포 후보 고정과 독립 이식

배포본을 05:05:02 UTC에 고정하고 새 비전투 사례로 리듬 게임을 선정했다. 다음은 해당 시점의 SHA-256이다. 소스 해시는 [장르 검사](../verification/verify-genres.sh)의 `sources` 출력에 SHA-256을 다시 적용한 값이다. 실제 파일 바이트를 사용하므로 체크아웃의 줄바꿈도 영향을 준다.

| 대상 | SHA-256 |
| --- | --- |
| 공통 소스 | `0fa810f2c5a73b5c401346c493fb01e3873a95bfe95f9c17058cbc5f9bb620e2` |
| Npc.Autonomy.dll 단일판 | `1D96E99524FA3705A5924811A8E6F0DDD15DFC2AEA471E81DCD845F7E436B487` |
| Npc.LocalLlm.dll | `E9F9F57D3F2AC953F1F74E4BBF7027B17D95688B508B7343718DD06AAD2A6017` |
| CianJS.Npc.Autonomy.1.0.0.nupkg | `CB7C388ABE76CB33DA7D65BC162F1B88689CBBF7A71359D1C39B165607631D24` |
| CianJS.Npc.LocalLlm.1.0.0.nupkg | `6CA4328EC9063393D5E9D93292D15F800CF3AF9A627D226E47AA17326E9D3CBB` |

시간, 노트 소비, 입력 오차 판정, 마디 경계 저장이 준비된 [두 마디 게임](../samples/Ports/Rhythm/Program.cs)을 썼다. 별도 Claude Code 세션에는 게임 한 파일, 패키지, 공개 API 목록, 사용 문서와 직렬화 도우미만 제공했다. 공통 소스와 기존 장르 예제는 읽지 않도록 했다. 05:07:05 UTC부터 첫 패키지 실행 성공 05:11:50까지 약 4분 45초였다. 소규모 준비 예제에 대한 AI 보조 이식 시간이다. 실제 상용 게임의 개발 기간으로 일반화할 수 없다.

새 캐시에서 로컬 원본만 지정했을 때 SDK 11이 .NET 10 참조 팩을 찾지 못해 독립 소비자는 .NET 11로 빌드했다. .NET 10 경로는 별도 전체 조합에서 검증했다. 최초 구현은 null 가능 경고 두 건으로 빌드가 중단됐다. 게임 쪽에서 시작 계획과 실행 상태를 확인하고 동작 ID를 직접 사용하도록 고쳤다. 두 사람은 실제 보드 예약으로 서로 다른 노트를 연주한다. 90ms 늦은 연주자는 다음 마디에 선율에서 박자로 전환했다. 학습 보정은 −29, 총점은 4였다. 20ms 대조군에서는 보정 +9, 선율 유지, 총점 6이었다. 저장 후에도 결과가 같았다. 최종 이식 후 공통 소스와 배포·모듈 파일 16개의 해시가 일치했다.

## 게임에서 확인한 행동

**여관 콘솔 예제**에서 주인이 음식을 나르면 직원이 손님을 맞고, 주인이 응대하면 직원이 빈 그릇을 치웠다. 첫 부탁을 거절한 뒤 두 번째에 수락하면 거절은 한 번만 남았다. 두 번 거절하면 계산대 분담을 제안하고 실제로 함께 서빙한 뒤 관계가 회복됐다. 선물을 받은 사람만 준 사람에게 한 번 회상했다. 게임의 상태와 언급 기록을 비교할 때 모델을 끈 기준과 모델 응답, 캐시, 강제 시간 초과, 연결 종료가 일치했다. 비교 대상은 두 번 거절하는 경로의 대사 여섯 건이다.

독립 세션이 디버그 표시 없는 대본만 읽고 역할 분담, 거절에 따른 제안 변화와 선물의 주고받은 관계를 설명했다. 첫 검토에서 주인이 응대할 때의 화자 혼동을 고쳤고, 독해 검토에서 나온 서빙 지문 반복, 감정 설명의 중복, 회상 계기 부족을 반영했다. 사람 대상의 자연스러움 평가는 진행하지 않았다.

**실제 비전투 게임**은 원본을 보존한 별도 사본에서 비교했다. 기존 0.5 패키지와 1.0 패키지를 바꿔 넣은 양쪽에서 게임의 Core 검사 12,094개가 각각 통과했다. 0.4와 0.5에서 실제로 쓰던 이전 저장도 버전별 두 건씩 복원해 각 47개 조건을 확인했다.

1.0 단일 DLL의 해시를 확인한 Unity Windows 빌드에서 게임 내장 QA가 새 게임부터 사용 키 144회와 화면 좌표 클릭 292회를 입력했다. 정상 합류 후 첫 근무의 인사·정리와 다음 날 물잔 운반·정리가 저장에 남았다. 여섯 장, 게임 내 18일, 거래 12건, 잔액 7, 크레딧과 타이틀 복귀를 확인했다. 플레이어가 쓴 이동·운반 도중 저장 7개를 게임 Core에서 업무 중과 완료 후 각각 불러왔다. 14회 복원에서 대상별 완료 한 번, 추가 매출과 중복 완료는 0건이었다. 숨김 창에서는 화면이 그려지지 않아 외형·애니메이션과 렌더링 프레임 성능은 평가하지 않았다. 게임의 기존 호출 경로와 저장 호환성을 검증했다. 새 자율 API는 키트의 여관 예제와 장르별 검사에서 따로 검증했다.

## 모델과 CPU 측정

Ryzen 9 5900X에서 [로컬 설치본](dialogue.md)의 Qwen3 0.6B Q8_0과 [llama.cpp b13368](https://github.com/ggml-org/llama.cpp/blob/b13368/tools/server/README.md)을 사용했다. GPU 적재 0, 문맥 512, 한 슬롯, 추론·배치 스레드 각각 1 또는 2다. 서버 프로세스에만 CPU 마스크 1 또는 5를 적용했다. PC 전체를 저사양 기기로 바꾼 결과가 아니다.

| 추론 스레드 | 기존 6장면 × 4회, 700ms 내 모델 응답 | 평균 / p95 / 최댓값 | 리듬 단독 | 첫 요청 | 서버 최대 작업 집합 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 | 24/24 | 454 / 538 / 589ms | 538ms | 705ms | 766.8MiB |
| 2 | 24/24 | 241 / 263 / 264ms | 287ms | 407ms | 767.2MiB |

두 후보 중 하나를 고르는 짧은 요청으로 측정했다. 대사 캐시를 끄고 24회 모두 실제 모델이 응답했다. 제한 5초인 첫 연결과 신규 장르, 자유 생성은 이 집계에서 제외했다. 서버 준비에 각각 1,334ms와 797ms가 걸렸다. 1스레드의 첫 요청은 기본 제한 700ms를 넘겼다. 이 경우 게임은 준비한 표현을 쓸 수 있어야 한다.

[연쇄 지연 검사](../verification/DialogueBench/TimeoutChain.cs)는 기존 재현 입력을 두 배포 방식과 두 스레드 설정에 각각 3회씩 사용했다. 처음 긴 요청 12건은 의도대로 시간 초과했다. 17ms 뒤 다른 NPC의 요청은 모두 `Busy`로 0.0024~0.0365ms 만에 기본 표현을 돌려줬다. 추가 시간 초과는 0/12였고, 12건 모두 모델이 다시 응답했다. 복귀 확인까지 1.23~3.19초가 걸렸다. 이 시간 동안에는 추론을 추가로 쌓지 않는다.

## 패키지와 장기 실행

- 잠금 복원과 경고를 오류로 처리한 Release 빌드가 통과했다. 모듈 테스트 248개와 로컬 모델 연결 테스트 12개가 모두 통과했다. .NET 10·11에서 기존 RPG·카페 모듈 소비자도 실행했다.
- 안내서의 C# 예제 6개를 컴파일했다. 별도 폴더에 기존 `bin`, `obj`, `artifacts`를 제외한 저장소 파일만 복사하고 잠금 복원부터 두 패키지 생성까지 확인했다. 새로 빌드한 DLL로 리듬 게임과 여관, 일곱 장르의 오프라인 대화를 실행했다. 위 해시는 최초 고정한 배포본의 식별값이며 다른 폴더에서 다시 빌드한 DLL의 해시는 달랐다.
- 기본 패키지 단독과 대화 패키지 의존성 설치를 각각 빈 캐시에서 확인했다. 대화 패키지 누락은 실패했다. 공백이 있는 절대·상대 경로에서 같은 서버를 실행했다. 0.5의 공개 형식·멤버 서명 830개가 유지되고 1.0은 883개였다. 생성자 선택 인수 두 곳의 [메타데이터 변경](ports.md#4-저장불러오기와-버전-변경)은 별도 주의가 필요하다.
- Unity 6000.7.0f1 편집기·Windows 플레이어와 Godot 4.8 .NET에서 일곱 장르를 실행했다. 두 플레이어에서 기본 표현·모델·캐시 각 7건과 메인 스레드 복귀를 확인했다. Unity의 Newtonsoft.Json과 System.Text.Json은 각각 정상본 2건을 읽고 손상본 16건을 거부했다.
- [장기 실행 검사](../verification/Soak/Program.cs)에서 8명 × 512틱의 연속 상태와 128틱마다 저장·복원한 상태가 매 틱 일치했다. 128명 × 8,192틱에서는 세 실행 모두 1,048,576회 갱신, 601,379건 완료, 13,573회 전환, 8,192회 인물 복원, 예약 누수와 이전 토큰 성공 0건이었다.
- 시뮬레이션 1틱의 p95는 모델 끔 1.332ms, 1스레드 1.402ms, 2스레드 1.449ms였다. 게임 전체 프레임 시간과 모델 응답 시간은 이 수치에서 알 수 없다. 모델이 응답을 준비하는 동안에도 각각 8,185틱, 8,175틱이 진행됐다.

## 재현 방법

저장소 루트에서 [빌드와 패키지 생성](development.md#저장소에서-빌드하고-예제-실행하기)을 마친 뒤 PowerShell 7에서 실행한다. 아래의 `bash`는 Windows에서는 Git Bash를 가리킨다. 엔진 실행 파일은 해당 PC의 경로로 지정한다. 외부 게임과 과거 저장 원본은 키트에 포함되지 않는다.

```powershell
./verification/verify-package.ps1
foreach ($fw in 'net10.0','net11.0') {
    bash verification/verify-genres.sh portable $fw
    bash verification/verify-genres.sh modular $fw
    bash verification/verify-port.sh $fw
}
dotnet run --project verification/LanguageTrial -c Release
dotnet run --project verification/Soak -c Release -f net11.0 -- 128 8192
./verification/verify-unity.ps1 -Unity $unityExe
```

[모델 설치](dialogue.md) 후에는 다음과 같이 측정한다. CPU 고정 옵션은 이 PC의 논리 CPU 배치를 전제로 한다. 실제 서버와의 연결 검사는 5초를 허용하므로 700ms 검사는 `-Mode gate` 출력으로 판정한다.

```powershell
dotnet build verification/Soak -c Release -f net11.0 -p:WithDialogue=true -warnaserror
dotnet build samples/Inn -c Release -p:WithDialogue=true -warnaserror
foreach ($n in 1,2) {
    ./verification/measure-dialogue.ps1 -Threads $n -Mode gate -PinServer
    foreach ($f in 'portable','modular') {
        ./verification/measure-dialogue.ps1 -Threads $n -Mode chain -Flavor $f
    }
    ./tools/Start-LocalModel.ps1 -Port 0 -Threads $n -GpuLayers 0 -Run {
        param($apiPort)
        $fw = if ($n -eq 1) { 'net10.0' } else { 'net11.0' }
        ./verification/verify-dialogue.ps1 -Port $apiPort -Framework $fw
        dotnet verification/Soak/bin/Release/dialogue/net11.0/Soak.dll 128 8192 $apiPort
        if ($n -eq 2) {
            dotnet samples/Inn/bin/Release/dialogue/net11.0/Inn.dll --model $apiPort --verify
            ./verification/verify-unity-player.ps1 -Unity $unityExe -Port $apiPort
            ./verification/verify-godot.ps1 -Godot $godotExe -Port $apiPort
        }
    }
}
```
