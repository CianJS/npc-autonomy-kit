# 0.2.0 검증 기록

2026-12-16에 Linux x64, .NET SDK 11.0.101에서 [기능 커밋](https://github.com/CianJS/npc-autonomy-kit/commit/986c8f48b45a86af77617e63859d809ccf0063ce)의 소스와 프로젝트 파일로 검증했다. 테스트 코드는 [tests/Npc.Decision.Tests](../tests/Npc.Decision.Tests)에 있다.

## 결과

| 참조 방식 | 공통 프로젝트 | 소비 프로젝트 | 실행 런타임 | 통과 | 실패 | 건너뜀 |
| --- | --- | --- | --- | ---: | ---: | ---: |
| 소스 | net10.0 | net10.0 | .NET 10.0.16 | 82 | 0 | 0 |
| 소스 | net10.0 | net10.0 | .NET 11.0.1 | 82 | 0 | 0 |
| DLL | net10.0 | net10.0 | .NET 10.0.16 | 82 | 0 | 0 |
| DLL | net10.0 | net11.0 | .NET 11.0.1 | 82 | 0 | 0 |

서로 다른 82건을 네 환경 조합으로 실행했다. Release 빌드는 경고 0건, 오류 0건이었다. 소스 참조 테스트는 빌드 산출물이 없는 작업 폴더에서 시작했다. .NET 11 단독 설치 환경에서도 테스트를 실행했다.

| 구분 | 건수 | 확인 사항 |
| --- | ---: | --- |
| 기존 판단기·게임 규칙 | 48 | 원본 RPG 11건과 카페 9건, 명령과 대안, 순서 독립성, 상태 격리, 오래된 결과 및 중복 실행 거부 |
| [기억](../tests/Npc.Decision.Tests/MemoryTests.cs) | 13 | 대상·종류 필터, 강도와 수명, 동점 처리, 보호와 해결, 만료 후 재처리 방지, 잘못된 입력 |
| [관계·감정](../tests/Npc.Decision.Tests/StateTests.cs) | 8 | 단방향 관계, 대상 분리, 강도 제한, 시간 분할과 큰 시간 이동, 감정 제거 |
| [게임 통합](../tests/Npc.Decision.Tests/StoryTests.cs) | 13 | 목격 범위, 화해, 재발, 100개 사건과 용량 제한, 재전송, 실패 시 원본 유지, JSON 저장·복원, 교대 보답 |

원본 20건은 양쪽 런타임의 xUnit 출력과 기존 SDK 11 배포본의 실행 기록을 비교했다. 후보의 순서·상태·점수·사유·사건 ID와 최종 판단이 모두 일치했다. [기준 커밋과의 코드 차이](https://github.com/CianJS/npc-autonomy-kit/compare/ba2e2cdd36a48ebc4963b2a10c68cb95dbfefb5b...986c8f48b45a86af77617e63859d809ccf0063ce)에서 `src/Npc.Decision`의 변경은 0건이다.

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

스크립트는 최초 배포본의 판단기 소스 SHA-256을 확인한다. 각 게임을 별도 임시 폴더에 복사하고 `src` 없이 공통 DLL 네 개와 예제 연결 코드만으로 빌드한다. 기존 장면과 연속 장면을 실행하고 별도 임시 프로젝트에서 모든 테스트를 재실행한다. 게임과 테스트 출력 폴더의 DLL이 해당 실행에서 생성한 원본과 바이트 단위로 일치하고 공통 소스도 그대로이면 `PORT_CHECK_PASS`가 출력된다.

최초 DLL 검사에서 간접 프로젝트 참조에 의존하던 샘플이 CS0012로 실패했다. 새 모듈의 공개 형식을 사용하는 두 게임에 직접 참조를 추가한 뒤 위 두 조합의 재검사를 통과했다.

### Godot 4.8 .NET

Godot 검증은 판단기 하나만 사용하는 독립 장면이다. 먼저 루트에서 Release 빌드 후 Godot 4.8 .NET 실행 파일을 사용한다.

```bash
dotnet build verification/GodotGreenhouse/Greenhouse.csproj -c Debug -warnaserror
godot --headless --path verification/GodotGreenhouse
```

온실에서 자율 물 주기, 상태 반영, 중복 실행 방지, 거부, 수락, 대상 소멸, 실행 불가를 확인했다. 7건 모두 통과했고 `GODOT_PORT_PASS  water_count=1`로 종료됐다.

## 검증 범위

이번 결과는 콘솔 샘플 두 개, .NET 런타임 두 버전, Godot 최소 장면에 한정한다. Windows 네이티브 실행, 본편의 영구 저장 파일, 대규모 NPC 성능과 상용 게임 프로젝트 이식은 이번 검증에 포함하지 않았다.
