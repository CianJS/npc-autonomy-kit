# NPC 자율행동 보일러플레이트 · SDK 11 전환 검증

**2026-12-16 · Linux x64 · .NET SDK 11.0.101 · Npc.Decision 0.1.0 · net10.0**

전체 xUnit 테스트 48건이 .NET 10.0.16과 11.0.1에서 각각 모두 통과했다. 실패와 건너뜀은 각각 0건이다. 원본 20건은 이 48건에 포함된다. Release 빌드 경고와 오류도 각각 0건이다.

## 1. 변경 사항

- global.json이 11.0.100 이상인 11.0 계열 정식 SDK를 선택한다. 개발 환경에서 SDK 10을 제외하고 확인했다.
- 공통 라이브러리의 대상은 net10.0이다. 공통 프로젝트 파일과 C# 소스는 이전 ZIP과 바이트 단위로 동일하다. 공통 DLL은 SDK 11로 재빌드해 교체했다.
- 예제와 테스트는 net10.0을 유지한다. 최초 확인에서 SDK 11만 설치한 환경은 런타임 10을 찾지 못해 실행이 중단됐다. 예제와 테스트 프로젝트 3개에만 RollForward=Major를 지정한 뒤 런타임 10이 없어도 실행되는 것을 확인했다. 게임 프로젝트에 이 정책이 전파되지 않는다.
- 판단 규칙, 테스트 코드, 패키지 잠금 파일과 원본 사례의 기대값은 변경하지 않았다. 20건의 전체 후보별 평가 기록도 이전 검증 결과와 일치했다.

## 2. 실행 조합

모든 조합에서 동일한 48건을 재실행했다. DLL 연결 검증용 임시 폴더에는 공통 소스를 넣지 않았다. net11.0 조합의 경우 임시 예제와 테스트 프로젝트의 대상만 바꿨다.

| 공통 모듈 | 예제와 테스트의 대상 | 실제 테스트 런타임 | 결과 | 검증 기록 |
| --- | --- | --- | --- | --- |
| 프로젝트 참조 | net10.0 | 11.0.1 | 48/48 | results.trx |
| 프로젝트 참조 | net10.0 | 10.0.16 | 48/48 | results-runtime10.trx |
| 동봉 DLL | net10.0 | 11.0.1 | 48/48 | binary-tests.log |
| 동봉 DLL | net10.0 | 10.0.16 | 48/48 | binary-tests-runtime10.log |
| 동봉 DLL | net11.0 | 11.0.1 | 48/48 | binary-tests-net11.log |

**Godot 4.8 .NET**에서도 같은 DLL을 사용했다. 온실 장면에서 자율 물 주기, 상태 반영, 중복 방지, 거부, 명령 수락, 대상 소멸 후 취소, 실행 불가 판정까지 7개 검사가 모두 통과했다. 물 주기는 정확히 한 번만 적용됐다.

## 3. 원본 20건의 실제 결과

각 사례에서 정방향과 역방향 등록을 비교했다. NPC ID, 상태 버전, 행동, 명령 결과와 사유, 근거 사건, 모든 후보의 평가 순서와 점수가 일치했다.

| ID | 상황 | 명령 | 선택 | 사유 | 사건 |
| --- | --- | --- | --- | --- | --- |
| R01 | 명령 없이 따라가기 | None | follow | follow | — |
| R02 | 피로에 따른 자율 휴식 | None | rest | rest | — |
| R03 | 기억이 없으면 먼저 건너기 | Accepted | cross | cross | — |
| R04 | 기억만 추가하면 거부 후 동행 제안 | Refused | suggest | left_behind | E1 |
| R05 | 다른 사람이 떠난 사건은 관계없음 | Accepted | cross | cross | — |
| R06 | 길이 막혔으면 거부보다 경로 실패 우선 | Unavailable | follow | blocked_path | — |
| R07 | 신뢰 경계값 40에서는 수락 | Accepted | cross | cross | — |
| R08 | 최근 관련 사건만 근거로 사용 | Refused | suggest | left_behind | E3 |
| R09 | 등록되지 않은 요청은 자율 행동으로 복귀 | Unavailable | follow | unknown_request | — |
| R10 | 수락된 요청은 휴식 점수보다 우선 | Accepted | cross | cross | — |
| R11 | 필수 정보 누락으로 전부 차단 | None | 없음 | no_action | — |
| C01 | 책임감 20인 직원은 휴식 | None | rest | rest | — |
| C02 | 책임감만 80으로 바꾸면 응대 | None | serve | serve | — |
| C03 | 동점이면 rest 우선 | None | rest | rest | — |
| C04 | 응대 명령은 수락 | Accepted | serve | serve | — |
| C05 | 피로 경계값에서 거부 후 교대 요청 | Refused | handoff | exhausted | — |
| C06 | 손님이 없으면 응대 불가 | Unavailable | rest | no_customer | — |
| C07 | 한가한 시간 자율 정리 | None | tidy | tidy | — |
| C08 | 명령 없이 지친 경우 자율 휴식 | None | rest | rest | — |
| C09 | 누락된 사실은 기본 수치로 대체하지 않음 | Unavailable | 없음 | missing_fact | — |

나머지 28건은 공통 판단 14건, RPG 추가 5건, 카페 추가 6건, 데이터와 상태 격리 2건, RPG 전용 행동 확장 1건이다. 두 NPC를 100회 교대로 평가하는 검사도 포함한다.

## 4. 재현과 범위

- ZIP의 README에서 복원·빌드·테스트와 두 가지 DLL 이식 검사를 실행하는 방법을 확인할 수 있다. 표의 실행 기록과 SHA-256 파일은 verification 폴더에 있다. 로컬 경로와 장치 이름은 정리했다.
- 새 공통 DLL SHA-256  `ad43ed7069d4782075307d69183a58e3ce210a0701bdb6e2c36d8ac7a2d7bd49`
- 검증 JSON SHA-256  `64ffcf00a1afc9d6136de50478c69f52ffee60b9691743e42929976ae6a0d0e7`
- 이식 전후 DLL 비교는 SDK 11로 만든 같은 배포 파일을 기준으로 했다. 컴파일러 변경으로 이전 SDK 10 빌드와는 DLL 해시가 다르다.
- Linux x64에서 검증했다. Windows 네이티브 실행, 본편 규모의 성능 및 타사 게임 연동은 검증 범위에 포함하지 않았다.
