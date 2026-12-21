# 0.4.0 검증 기록

현재 버전의 단계별 이식 결과는 [1.0.0 검증 기록](verification-1.0.md), 생성 대화와 최신 빌드 측정값은 [생성 대화 검증](verification-speech.md)에 있다.

2026-12-20, Windows x64, .NET SDK 11.0.101에서 실행했다. 기준은 0.3.0의 `7f8c032`이다. 0.4.0은 로컬 빌드이며 원격 배포본은 없다. [설치와 계약](ports.md) · [장르 예제](../samples/Ports) · [검사 코드](../verification)

## 이식 결과

공통 기능을 개발한 뒤 그 시점의 DLL을 고정하고, 게임의 C# 파일만 다른 임시 프로젝트에 복사했다. [검증 스크립트](../verification/verify-genres.sh)는 `src/` 전체에서 빌드 산출물을 뺀 파일 목록과 내용을 비교한다. 각 게임의 실행 폴더에 있는 DLL과 배포 원본도 SHA-256으로 비교한다. 키트 자체를 개발한 변경과 장르를 추가하는 데 필요한 변경을 구분했다.

| 단계 | 확인한 항목 | 결과 |
| --- | --- | --- |
| 1. 기존판 | RPG와 카페, 기존 .NET 테스트, Godot 온실 | 기존 133건 통과. Windows의 바이너리 해시 표기 차이로 실패한 셸 검사를 수정하고 DLL 이식 재통과 |
| 2. 배포 | .NET Standard 2.1 한 파일, net10.0 모듈, Unity와 Godot | RPG·카페·생존을 두 경로에서 실행. 단일 DLL `1398ae3e…` |
| 3. 상황과 목표 | 같은 3개 장르의 시간대·대상·위험 | 137건, 6개 이식 조합 통과. DLL `849e6723…` |
| 4. 협력 | 같은 3개 장르의 선점 경쟁, 중단과 재시도 | 141건, 6개 조합 통과. DLL `d1018a06…` |
| 5. 경험 | 같은 3개 장르의 학습·감쇠와 복원 | 146건, 6개 조합 통과. DLL `f3000d7f…` |
| 6. 실제 게임 | 《마지막 여관》 Unity에 5단계 패키지 연결, 이전 3개 장르 재실행 | 같은 DLL, 공통 소스 변경 0건. 최초 로즈 검사 41건 통과 |
| 7. 장르 추가 | 전략과 생활을 추가하고 .NET 10·11에서 단일 DLL과 모듈 검증 | 20개 조합 통과. 5~7단계의 소스 목록 해시와 DLL 동일 |
| 8. 안정화 | 실행 중 목표 만료, 저장, 장기 부하, 성향 구분 및 기존 5개 장르 재검증 | 기한 오류 5건 재현 후 수정. 성향 포함 회귀 154건, 20개 조합 통과 |
| 9. 독립 실험과 재검증 | 선택형 모델 비교, 로컬 NuGet 설치, 스포츠 추가 | 최종 24개 .NET 조합과 Unity·Godot의 각 6개 장르 통과. 스포츠 추가 전후 공통 파일 26개 변경 0건 |

모든 단계의 게임 이식 중 공통 코드 수정은 0건이다. [원본 판단기 3개 파일](../verification/core-before.sha256)도 일치했다. 최종 파일 `Npc.Autonomy.dll`은 92,672바이트이며 참조 어셈블리는 `netstandard 2.1` 하나다.

```text
portable DLL SHA-256  dd535d86eab3c0ad1ac0feaee6c7bb485760d556851d2e713c11e98886e6f8ac
src manifest SHA-256 ff44f58e082d8bb1189ba1106c876ee9d2b3d3088411b87068f33490fe7ebb4c
```

- 소스 참조 154건과 별도 모듈 DLL 참조 154건(.NET 10·11 각각)이 모두 통과했다. 단일 DLL에는 [판단](../tests/Npc.Decision.Tests/DeciderTests.cs), [기억](../tests/Npc.Decision.Tests/MemoryTests.cs), [관계·감정](../tests/Npc.Decision.Tests/StateTests.cs), [실행과 예약](../tests/Npc.Decision.Tests/AgentTests.cs), [경험](../tests/Npc.Decision.Tests/ExperienceTests.cs) 검사를 적용해 두 런타임에서 각각 56건 통과했다. 실패와 건너뜀은 0건이다.
- 스포츠를 별도 소비 프로젝트에서 로컬 NuGet 원본과 빈 패키지 캐시로 설치했다. 설치된 .NET 11 SDK에서 복원·빌드·실행에 첫 실행 2.94초, 재검증 3.50초가 걸렸다. .NET 10은 런타임만 있어 최초 오프라인 복원이 실패했고, Microsoft의 10.0.16 참조·호스트 팩 네 개를 원본에 추가해 같은 DLL로 통과했다. 실험용 게임의 기본 연결은 당일 완료했다. 게임별 데이터 제작과 UI 작업까지 포함한 일반적인 2일 보장은 할 수 없다.
- Unity 6000.7.0f1 편집기와 Godot 4.8 .NET 헤드리스가 같은 여섯 장르의 C# 파일을 실행했다. 저장 테스트는 Unity에서 Newtonsoft.Json, 일반 .NET과 Godot에서 System.Text.Json을 사용했다. Godot 온실은 기존 모듈 2개와 단일 DLL 양쪽에서 각각 11건 통과했다.
- 별도 게임 《마지막 여관》에서 Unity 소스 복제본을 교체한 뒤 Core 1,631건, EditMode 27건, Windows 테스트 플레이어 2건을 통과했다. 별도의 Windows 일반 빌드도 동일한 DLL을 포함했다. 테스트 플레이어에서 길 찾기를 포함한 로즈 한 명의 1,024회 갱신 중 64건을 처리했고 한 번의 갱신 시간은 p95 0.573ms였다. 본편에 없는 합류·이탈 조건과 손님 요청은 임시 상태로 주입했다. 기존 대본, 미승인 외형, WPF판, 사용자 저장 파일은 변경하지 않았다.

## 부하와 복원

[Soak](../verification/Soak/Program.cs)은 한 게임 스레드에서 각 인물이 세 후보를 평가하고 두 명이 한 대상을 두고 경쟁하도록 구성했다. 128틱마다 전원을 JSON에 저장하고 새 보드에 복원했다. 중복 완료, 실패·대상 소멸, 일시정지, 대본 중단, 오래된 토큰과 이전 보드의 예약 누수를 검사했다. 별도 8명 × 512틱에서는 중간 저장이 있는 실행과 없는 실행의 직렬화된 논리 상태가 매 틱 바이트 단위로 일치했다.

| 런타임 | NPC × 틱 | 갱신 | 완료 | NPC 복원 | 전체 시간 | 한 틱 p50 / p95 / p99 (ms) | 할당 B/갱신 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| .NET 10.0.14 | 128 × 8,192 | 1,048,576 | 590,523 | 8,192 | 3.652초 | 0.319 / 1.254 / 2.046 | 5,482 |
| .NET 10.0.14 | 1,024 × 4,096 | 4,194,304 | 2,360,673 | 32,768 | 11.769초 | 1.787 / 5.077 / 10.342 | 5,460 |
| .NET 11.0.1 | 32 × 172,800 | 5,529,600 | 3,114,677 | 43,200 | 11.626초 | 0.051 / 0.095 / 0.387 | 5,492 |

틱 시간은 전원 갱신 시간이며 저장·복원은 전체 시간에만 포함했다. 128명 조건에서 최적화 전에는 갱신당 7,500바이트를 할당했다. 만료 전 기록 재사용과 비어 있는 상태의 처리 개선 후 완료 건수를 유지하며 약 27% 줄였다. 위 표는 가속한 게임 시간이며 실제 며칠 동안 연속 가동한 결과는 아니다.

[엔진 검사](../verification/EngineProbe.cs)는 64명이 짝을 이뤄 1,024틱 동안 한쪽이 일하고 다른 쪽이 쉬도록 교대했다. 양쪽 엔진에서 각각 32,768건을 맡았다.

| 실행 환경 | 한 틱 p50 / p95 / p99 (ms) |
| --- | ---: |
| Unity 6000.7.0f1 편집기 배치 모드 | 0.679 / 2.476 / 3.504 |
| Godot 4.8 .NET 헤드리스 | 0.486 / 0.749 / 0.811 |

한 PC에서 한 실행의 관찰값이다. 렌더링·게임별 경로 탐색과 파일 입출력을 제외했다. 엔진의 빌드 설정이 달라 엔진 간 속도 순위에는 사용하지 않는다. 실시간 게임에서는 매 프레임 전원이 새 판단을 시작하기보다 게임의 상태 변화와 시간 단위에 맞춰 갱신한다. IL2CPP, 모바일과 콘솔은 검증하지 않았다.

## 로컬 언어 모델 실험

[실험 도구](../verification/LanguageTrial/Program.cs)는 배포 DLL 바깥에 있다. [Qwen3-0.6B Q8_0](https://huggingface.co/Qwen/Qwen3-0.6B-GGUF)과 [llama.cpp b13368](https://github.com/ggml-org/llama.cpp/releases/tag/b13368)을 공식 배포 해시와 대조한 후 CPU 4스레드, 오프라인, 온도 0, 시드 17, 출력 한 글자로 시험했다. 실제 게임의 대본이나 사용자 데이터는 넣지 않았다.

RPG·카페·생존·전략·생활에서 각각 정확한 명령 2개, 바꿔 말하기, 부정이 포함된 대체 요청, 범위 밖 요청을 준비했다. A, B, 해당 없음(N) 중 하나를 고르게 했다. 기준은 두 명령의 문구를 정확히 일치시킨 뒤 나머지에는 N을 반환하는 비교용 규칙이다. 이 규칙은 15/25였다. 혼합 방식은 정확히 일치할 때 규칙을 쓰고 나머지에 모델을 썼다.

| 지시문 | 모델만 | 혼합 | 범위 밖 오실행 후보 | 추론 p50 / p95 (ms) | 프로세스 포함 p50 (ms) |
| --- | ---: | ---: | ---: | ---: | ---: |
| 영어 | 10/25 | 15/25 | 5/5 | 324 / 477 | 955 |
| 한국어 예시 포함 | 14/25 | 15/25 | 5/5 | 500 / 572 | 1,026 |
| 한국어 예시, A와 B 반전 | 12/25 | 12/25 | 5/5 | 485 / 529 | 971 |

순서를 뒤집으면 25개 중 12개의 의미상 선택이 바뀌었다. 매 명령마다 실행 파일을 새로 시작했고, 관찰한 최대 작업 집합은 약 751 MiB였다. 상주 서버 지연이나 다른 언어 모델의 성능을 보여 주는 자료는 아니다. 잘못된 형식·만료·거절을 막아도 의미가 틀린 유효한 명령은 통과할 수 있다. 이 구성의 자동 실행은 채택하지 않았다. 키트와 예제 실행에는 모델이 필요 없다.

## 0.4.0 재현

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror
dotnet test -c Release --no-build
dotnet pack src/Npc.Autonomy -c Release --no-build
for tfm in net10.0 net11.0; do
    bash verification/verify-port.sh "$tfm" || exit 1
    bash verification/verify-genres.sh portable "$tfm" || exit 1
    bash verification/verify-genres.sh modular "$tfm" || exit 1
done
dotnet run --project verification/Soak -c Release -f net10.0 -- 128 8192
dotnet run --project verification/Soak -c Release -f net10.0 -- 1024 4096
dotnet run --project verification/Soak -c Release -f net11.0 -- 32 172800
dotnet run --project verification/LanguageTrial -c Release
```

마지막 명령은 언어 모델 없이 제안 검증만 실행한다. 모델 비교를 재현할 때만 뒤에 `-- <llama-completion 경로> <GGUF 경로> ko`를 추가한다. 세 지시문은 `en`, `ko`, `ko-flip`이다.

```powershell
./verification/verify-package.ps1
./verification/verify-unity.ps1 -Unity 'C:/path/to/Editor/Unity.exe'
./verification/verify-godot.ps1 -Godot 'C:/path/to/Godot_mono_console.exe'
```

Unity 검사 프로젝트는 JSON 저장을 위해 게임과 같은 Newtonsoft.Json 패키지 3.2.1을 사용한다. Godot .NET SDK 4.8.0을 복원할 수 있어야 한다. 두 검사는 매번 고유한 `artifacts/` 하위 폴더에 프로젝트를 만든다.

---

# 0.3.0 검증 기록

2026-12-16에 Linux x64, .NET SDK 11.0.101에서 [기능 커밋](https://github.com/CianJS/npc-autonomy-kit/commit/370b6bcfff50cbbe61fb362ae1a426efbb3d63be)의 소스와 프로젝트 파일로 검증했다. 테스트 코드는 [tests/Npc.Decision.Tests](../tests/Npc.Decision.Tests)에 있다.

## 결과

| 참조 방식 | 공통 프로젝트 | 소비 프로젝트 | 실행 런타임 | 통과 | 실패 | 건너뜀 |
| --- | --- | --- | --- | ---: | ---: | ---: |
| 소스 | net10.0 | net10.0 | .NET 10.0.16 | 133 | 0 | 0 |
| 소스 | net10.0 | net10.0 | .NET 11.0.1 | 133 | 0 | 0 |
| DLL | net10.0 | net10.0 | .NET 10.0.16 | 133 | 0 | 0 |
| DLL | net10.0 | net11.0 | .NET 11.0.1 | 133 | 0 | 0 |

기존 82건과 신규 51건을 합친 133건을 네 환경 조합으로 실행했다. 각 조합에서 실패와 건너뜀은 0건이다. Release 빌드는 경고 0건, 오류 0건이었다. 소스 참조 테스트는 빌드 산출물이 없는 작업 폴더에서 시작했다. .NET 11 단독 설치 환경에서도 테스트를 실행했다.

| 구분 | 건수 | 확인 사항 |
| --- | ---: | --- |
| 기존 판단기·게임 규칙 | 48 | 원본 RPG 11건과 카페 9건, 명령과 대안, 순서 독립성, 상태 격리, 오래된 결과 및 중복 실행 거부 |
| [기억](../tests/Npc.Decision.Tests/MemoryTests.cs) | 13 | 대상·종류 필터, 강도와 수명, 동점 처리, 보호와 해결, 만료 후 재처리 방지, 잘못된 입력 |
| [관계·감정](../tests/Npc.Decision.Tests/StateTests.cs) | 8 | 단방향 관계, 대상 분리, 강도 제한, 시간 분할과 큰 시간 이동, 감정 제거 |
| [게임 통합](../tests/Npc.Decision.Tests/StoryTests.cs) | 13 | 목격 범위, 화해, 재발, 100개 사건과 용량 제한, 재전송, 실패 시 원본 유지, JSON 저장·복원, 교대 보답 |
| [수정 전 결함 재현](../tests/Npc.Decision.Tests/RegressionTests.cs) | 4 | 같은 ID로 재생성한 동료·직원에게 도착한 이전 명령, 원인을 모르는 화해 목격자, 무관한 사건으로 위조된 해결 링크 |
| [관점별 기억](../tests/Npc.Decision.Tests/PerceptionTests.cs) | 11 | 직접 경험·목격·전언, 기록 소유자·장소·출처, 늦은 소식, 대상이 다른 해결 시도, 감정의 근거 |
| [행동 실행](../tests/Npc.Decision.Tests/ExecutionTests.cs) | 15 | 재생성·승인·취소, 남은 시간, 중단 중 다른 일 수행, 재개, 실패와 재시도 한도, 쿨다운, 손님 교체, 대체 행동의 실제 대상 |
| [저장·복원](../tests/Npc.Decision.Tests/CheckpointTests.cs) | 21 | 명령·승인·실행 상태 보존, 토큰 재발급, 버전·시점·정책·증거 불일치, 필드 누락과 중복, 0.2에서의 변환 |

### 수정 전후 비교

[이전 버전](https://github.com/CianJS/npc-autonomy-kit/commit/130333b34c19c7386fc31a3364110abc2307f719)에서 결함 재현 테스트 4건이 모두 실패했다. 같은 테스트를 수정한 코드에 적용해 모두 통과했다.

| 상황 | 0.3.0에서 확인한 결과 |
| --- | --- |
| 같은 NPC ID로 장면 재생성 | 이전 장면의 명령과 완료 신호가 거부된다. 복원된 미처리 명령은 새로 평가할 수 있다. |
| 동료를 두고 떠난 사건 | 당사자·목격자·전해 들은 사람의 신뢰가 각각 30·45·50이다. 당사자만 E1을 근거로 먼저 건너기를 거절한다. |
| 직접 겪지 않은 사건의 화해 | 소식만 기록한다. 잘못된 저장 링크가 원래 거부 근거를 지우지 못한다. |
| 감정에 따른 대화 거부 | `angry`와 함께 해당 감정의 원인이 된 사건 ID가 남는다. |
| 동행 제안 저장 후 재개 | 승인 대기가 유지된다. 이전 승인 토큰은 무효이며 중단한 10틱은 진행 시간에 포함되지 않는다. |
| 반복되는 보답 | B를 도운 직후 10회 재판단에서 B를 돕는 행동은 0회다. 조건을 만족한 C에 대한 도움은 선택할 수 있다. |
| 같은 자리에 다른 손님이 도착 | 주문 ID를 대조해 이전 손님에게 제공하던 서비스의 완료를 거부한다. |

원본 RPG 11건과 카페 9건의 [0.1 실행 기록](../tests/Npc.Decision.Tests/cases.v01.json)을 [시나리오 테스트](../tests/Npc.Decision.Tests/ScenarioTests.cs)가 자동으로 대조한다. 두 런타임의 테스트 출력도 별도로 대조했다. 후보의 순서·상태·점수·사유·사건 ID와 최종 판단이 모두 일치했다. [이전 버전과의 차이](https://github.com/CianJS/npc-autonomy-kit/compare/130333b34c19c7386fc31a3364110abc2307f719...370b6bcfff50cbbe61fb362ae1a426efbb3d63be)에서 `src/Npc.Decision`의 변경은 0건이다.

기본 Debug 설정에서도 `dotnet restore`, `dotnet build`, `dotnet test`를 차례로 실행해 133건을 모두 통과했다. RPG의 `--scout` 포함 5개 장면과 카페 기본 4개 장면에서도 기존 선택 결과가 유지됐다.

## 재현

저장소 루트에서 다음 명령을 실행한다. GitHub Actions는 사용하지 않는다.

```bash
dotnet --version
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror
dotnet test -c Release --no-build --logger "console;verbosity=normal"
dotnet test -c Release --no-build --filter "FullyQualifiedName~ScenarioTests.Rpg|FullyQualifiedName~ScenarioTests.Cafe"
```

### 공통 소스 없이 이식

Linux 또는 Windows Git Bash에서 [이식 검사 스크립트](../verification/verify-port.sh)를 실행한다. `net11.0` 인자는 임시 소비 프로젝트의 대상만 바꾼다.

```bash
bash verification/verify-port.sh
bash verification/verify-port.sh net11.0
```

스크립트는 최초 배포본의 판단기 소스 SHA-256을 확인한다. 각 게임을 별도 임시 폴더에 복사하고 `src` 없이 공통 DLL 여섯 개와 예제 연결 코드만으로 빌드한다. 기존 장면과 `--story`, `--lifecycle`을 실행하고 별도 임시 프로젝트에서 모든 테스트를 재실행한다. 게임과 테스트 출력 폴더의 DLL이 해당 실행에서 생성한 원본과 바이트 단위로 일치하고 공통 소스도 그대로이면 `PORT_CHECK_PASS`가 출력된다.

두 게임과 테스트 프로젝트 모두 해당 실행의 공통 DLL 6개에 대해 SHA-256이 일치했다. 이식 전후 공통 소스의 해시 차이도 없었다.

### Godot 4.8 .NET

Godot 온실은 `Npc.Decision`과 `Npc.Execution` 두 DLL을 참조하는 독립 장면이다. 먼저 루트에서 Release 빌드 후 Godot 4.8 .NET 실행 파일을 사용한다.

```bash
dotnet build verification/GodotGreenhouse/Greenhouse.csproj -c Debug -warnaserror
godot --headless --path verification/GodotGreenhouse
```

온실에서 복원 전 판단 차단, 자율 물 주기, 상태 반영, 중복 실행 방지, 거부, 수락, 작업 시작, 남은 시간, 이전 완료 토큰 차단, 대상 소멸, 실행 불가를 확인했다. 11건 모두 통과했고 `GODOT_PORT_PASS  water_count=1`로 종료됐다. Godot 출력의 두 DLL도 Release 원본과 바이트 단위로 일치했다.

## 검증 범위

이번 결과는 콘솔 샘플 두 개, .NET 런타임 두 버전, Godot 최소 장면에 한정한다. Windows 네이티브 실행, 본편의 영구 저장 파일, 대규모 NPC 성능과 상용 게임 프로젝트 이식은 이번 검증에 포함하지 않았다.
