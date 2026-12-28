# 기여하기 · Contributing

한국어와 영어로 이슈와 PR을 받습니다. 코드를 고치지 않아도 참여할 수 있습니다. 설치 중 막힌 단계, 저장 후 달라진 선택, 실제 게임에 연결할 때 부족한 정보도 좋은 출발점입니다.

## 어떤 문제인가요?

먼저 [기존 이슈](https://github.com/CianJS/npc-autonomy-kit/issues?q=is%3Aissue)를 찾아보세요. 같은 문제라면 재현 조건이 어떻게 다른지 댓글로 보태 주세요.

- **[버그 신고](https://github.com/CianJS/npc-autonomy-kit/issues/new?template=bug_report.yml)**에는 가장 짧은 재현 순서와 기대 결과, 실제 결과를 적어 주세요. 예를 들어 “리듬 예제에서 첫 음을 90ms 늦게 연주한 직후 저장했습니다. 다음 마디의 파트가 이어서 플레이할 때와 불러올 때 서로 다릅니다”처럼 비교할 수 있게 적으면 좋습니다. 이 문장은 신고 방법을 보여 주기 위한 가상 사례입니다.
- **[개선 제안](https://github.com/CianJS/npc-autonomy-kit/issues/new?template=feature_request.yml)**에는 게임 장면과 개선 여부를 확인할 수 있는 결과를 남겨 주세요. 새 장르라면 게임이 알고 있는 정보와 키트에 맡기고 싶은 판단을 구분해 주세요.
- **대화 문제**라면 실제 인물 정보를 가명으로 바꾸고, 필요한 직전 한두 턴과 잘못된 사실만 공유해 주세요. 로컬 모델을 썼다면 모델명과 CPU 스레드 수, 지연 문제라면 걸린 시간도 알려 주세요.

이슈와 PR은 공개됩니다. 다른 사람의 대화, 접근 토큰, 개인 경로, 원본 세이브, 미공개 소스나 에셋은 빼고 예시 데이터만 올려 주세요.

## PR 보내기

1. [저장소를 포크](https://github.com/CianJS/npc-autonomy-kit/fork)하고 포크에서 작업 브랜치를 만듭니다.
2. 한 가지 문제에 집중합니다. 재현 가능한 버그에는 회귀 테스트를 추가하고 동작이 바뀌면 예제나 문서도 갱신해 주세요. 게임 고유의 규칙은 해당 예제에 둡니다.
3. 아래에서 변경한 부분에 맞는 검사를 실행합니다. 오탈자 수정은 링크나 미리보기 확인만으로 충분합니다.
4. 원본 저장소의 `main`을 대상으로 PR을 엽니다. 관련 이슈가 있으면 연결하고, 재현 순서·수정 전후 결과·검증 범위를 적어 주세요.

## PR을 열면 자동으로 확인하는 내용

[Kit CI](.github/workflows/ci.yml)는 PR 생성·새 커밋·재개 시 실행됩니다. 같은 PR에 새 커밋을 올리면 이전 실행은 취소됩니다. 문서 변경도 검사합니다. 외부 포크의 첫 기여는 GitHub가 [관리자의 실행 승인](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/approve-runs-from-forks)을 요청할 수 있습니다.

- Windows에서 잠금 파일로 복원하고 빌드·테스트합니다. 여관의 선택과 복원, 두 NuGet 패키지의 빈 캐시 설치, 배포 ZIP의 파일을 검사합니다.
- Windows와 Linux에서 [엔진 패키지 검사](docs/engine-adapters.md#직접-검증하기)를 실행합니다. 세 패키지가 같은 DLL을 담는지, C++에서 네이티브 라이브러리를 불러와 7개 장르의 사건을 처리하는지 확인합니다.
- Linux 단일 DLL·.NET 11 작업에서는 Godot 4.8 .NET의 SHA-256을 확인한 뒤 같은 작업에서 만든 애드온을 빈 프로젝트에 설치합니다. 에디터의 클래스 등록과 GDScript의 7개 장르 실행, 복원 실패와 퇴장 중 재예약 방지를 확인합니다.
- Linux에서는 .NET 10·11과 단일 DLL·모듈 방식 네 조합으로 [장르 검사](verification/verify-genres.sh)를 실행합니다. 카페·생활·리듬·스포츠·전략·RPG·생존을 각각 임시 프로젝트로 옮겨 같은 바이너리를 참조합니다. 장르가 빠지거나, 실행 버전이 다르거나, 이식 중 공통 소스나 DLL 해시가 달라지면 실패합니다.

PR의 **Checks**에서 실패한 조합과 장르를 확인하세요. 각 게임의 `PORT_PASS`에 표시되는 `source_delta=0`은 해당 빌드를 게임별로 수정하지 않았다는 뜻입니다. 실제 모델을 내려받지 않습니다. 생성 품질과 Unity·Unreal 실행은 [별도 검증](docs/engine-adapters.md)입니다.

보호된 `main`에 병합되면 Windows에서 최종 커밋 기준 테스트와 패키지 검사를 실행합니다. 전체 조합을 다시 확인하려면 **Actions → Kit CI → Run workflow**에서 해당 브랜치를 선택하세요. 출시 전에는 [Apple Silicon pre-release](.github/workflows/apple-silicon.yml)를 같은 후보에서 별도로 실행합니다.

## 로컬 확인 · Local checks

[.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)를 설치한 뒤 저장소 루트에서 실행합니다. 기본 테스트에 엔진이나 모델은 필요 없습니다.

```sh
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror
dotnet test -c Release --no-build
```

| 변경 부분 / Change | 추가 확인 / Focused check |
| --- | --- |
| 여관의 선택·저장 / Decisions and saves | `dotnet run --project samples/Inn -c Release -- --verify` |
| 장르 공통 동작 / Portability | `bash verification/verify-genres.sh portable net11.0` (Windows에서는 Git Bash) |
| 모델을 끈 대화 / Offline conversation | `dotnet run --project samples/Conversation -c Release -- --offline` |
| 로컬 생성 대화 / Live generation | [모델을 설치한 PC에서만 실행](docs/conversation.md) · `./tools/Demo-Conversation.ps1 -Threads 2 -Verify` |

빌드 결과와 모델 파일은 커밋에서 제외하세요. 더 자세한 확인 방법은 [개발 문서](docs/development.md)와 [검증 기록](docs/verification-speech.md)에 있습니다.

## In English

[Search existing issues](https://github.com/CianJS/npc-autonomy-kit/issues?q=is%3Aissue) first. [Report a bug](https://github.com/CianJS/npc-autonomy-kit/issues/new?template=bug_report.yml) with a small scene, exact steps, expected behavior, and what happened. For [a feature request](https://github.com/CianJS/npc-autonomy-kit/issues/new?template=feature_request.yml), describe what a player should be able to do and how to tell it works. Reports are useful even if you cannot submit a patch.

Fork the repository, work on a branch, and open a focused PR against `main`. Include a regression test when practical. Keep game-specific rules in the sample. Use the .NET 11 commands above for code changes and select relevant checks from the table. For a docs fix, check the links and preview. Describe the before/after result and any untested conditions.

Check the **Checks** tab on your PR. Windows tests the kit and packages. Linux batches seven independent projects outside the checkout, then runs each one and checks its runtime and binaries. The [adapter suite](verification/verify-engine-adapters.ps1) checks packages and a C++ consumer on Windows and Linux. One Linux job also runs the packaged add-on in Godot .NET. After merging, Windows verifies the final build. Run **Apple Silicon pre-release** on the release candidate before publishing. Model quality, Unity and Unreal require separate tests. First-time contributors may need a maintainer to approve the run.

Everything posted is public. Use fictional data. Leave out credentials, private paths, personal conversations, saves, unpublished assets, build output, and model weights. The [MIT License](LICENSE.md) covers the kit and samples.
