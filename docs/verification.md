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
