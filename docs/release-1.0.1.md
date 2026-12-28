# 1.0.1 소스 후보

[저장·불러오기](ports.md#4-저장불러오기와-버전-변경) · [설치](install.md) · [1.0 통합 기록](integration-1.0.md)

**[PR #6](https://github.com/CianJS/npc-autonomy-kit/pull/6)의 1.0 개선판**의 패키지 버전은 `1.0.1`이다. 소스에서 직접 빌드해야 하며 배포 승인을 받지 않았다. 내려받을 수 있는 공개판은 [`v1.0.0`](https://github.com/CianJS/npc-autonomy-kit/releases/tag/v1.0.0)이다.

`7fbcfc7`에서 추가한 사물과 행동의 조합, 거절 기록, 첫 요청 준비는 [모델 사용 전후 비교](llm-comparison.md)와 [전략 실행기](../verification/StrategyTrial/README.md)에서 확인할 수 있다. 아래의 이전 빌드 해시와 엔진 측정값은 각 검사 시점에만 해당한다.

## 어느 빌드인지 구분하기

| 빌드 | 소스 | 패키지 버전 | 확인할 값 |
| --- | --- | --- | --- |
| 공개판 | 태그 `v1.0.0`, 커밋 `2b31beb` | 1.0.0 | ZIP `34260af1…035f`, 단일 DLL `AA640185…B222`, 모듈판 `Npc.Autonomy.dll` `6714AEBF…0495` |
| PR의 기준 소스 | 커밋 `a2bf6e5` | 1.0.0 | 같은 버전 번호를 쓰는 별도 빌드이며 패키지로 발행하지 않았다. |
| 이 후보 | `main`에서 직접 빌드한 소스 | 1.0.1 | `Pack-Release.ps1`이 만드는 `BUILD.json`과 `SOURCE.sha256` |

`BUILD.json`에는 기준 커밋, 로컬 변경 여부, 소스 목록의 SHA-256, 두 DLL의 SHA-256이 들어간다. `SHA256SUMS`는 ZIP, NuGet 패키지 두 개와 이 두 파일을 모두 포함한다. 로컬 변경이 있으면 커밋 번호만으로는 같은 소스인지 알 수 없으므로 소스 목록의 해시를 비교한다.

버전을 올린 것은 `CianJS.Npc.Autonomy`, `CianJS.Npc.LocalLlm`과 Unity 패키지 두 개다. 개별 모듈(`Npc.Decision` 등)의 번호는 그대로다. 두 패키지의 1.0.0과 1.0.1을 한 폴더에 섞지 않는다.

## 1.0.0에서 옮길 때

- **DLL 교체.** 확인한 범위는 `SaveCompat`의 .NET 소비자뿐이다. 공개판으로 빌드한 이 프로그램은 다시 컴파일하지 않고 1.0.1 DLL로 동작했다. 비교한 공개 API 항목(단일판 1,115개, 모듈판 1,118개)도 모두 남아 있었다. 모든 게임이나 리플렉션, 엔진 직렬화기에서의 동작까지 보장하지 않으므로, 게임은 다시 빌드해 시험한다.
- **선택형 어댑터.** 1.0.0 `Npc.LocalLlm.dll`과 1.0.1 기본 DLL의 조합은 모델 서버 없이 API를 불러 대사 없이 끝나는 것까지만 확인했다. 이 조합으로 실제 대사를 만들지는 않았다. 1.0.1 어댑터에는 1.0.1 기본 DLL이 필요하다.
- **기존 저장.** 스키마마다 다르다.

| 스키마 | 쓰는 빌드 | 1.0.1 | 공개판 1.0.0 |
| --- | --- | --- | --- |
| 1 | 0.4.0 | 읽는다. 장기 기록은 빈 상태로 시작하고, 다시 저장하면 2나 3이 된다. 이번 교환 시험에 0.4.0이 쓴 파일은 넣지 않았다. | 이번에 시험하지 않았다. |
| 2 | 0.5.0, 1.0.0, 새 값이 없는 1.0.1 | 읽는다. 1.0.1 전의 소스 빌드가 `Serves`만 더해 쓴 저장도 예외로 읽는다. | 새 값이 없으면 읽는다. `Serves`가 있으면 기본 판독에서 조용히 버린다. |
| 3 | 새 값이 있는 1.0.1과 이전 소스 빌드 | 읽는다. 새 값이 하나도 없으면 거부한다. | 거부한다. |

번호가 맞아도 게임 ID, NPC ID, 시각, 사건 근거가 어긋난 저장은 거부한다.

- **고친 것.** 욕구가 없는 NPC의 진행 중이거나 중단한 일에 `ActionPolicy.Serves`만 있으면 스키마 2로 저장돼, 공개판이 오류 없이 열고 그 값을 버렸다. 이제 스키마 3으로 저장하므로 공개판이 거부한다. 이전 소스 빌드가 스키마 2로 쓴 저장도 읽으며, 일이 남아 있을 때 다시 저장하면 3이 된다. 코드로 보면 `a2bf6e5`도 그 새 저장을 거부한다. 실행해 확인하지는 않았다.

## 공개판으로 돌아갈 수 있게 해 두기

1. 1.0.1로 처음 저장하기 전에 게임을 닫고 1.0.0의 슬롯 전체를 복사해 둔다. 원본과 복사본의 SHA-256이 같은지 확인하고 그 값을 따로 적는다. 이 복사본은 고치지 않는다.
2. 1.0.1은 별도 슬롯에 저장한다. 임시 파일에 쓰고, 다시 읽어 새 `WorkBoard`에 모든 NPC가 복원되는지 확인한 뒤 슬롯을 교체한다. 직전 슬롯도 하나 남긴다. [함께 저장할 것](ports.md#한-슬롯에-함께-저장할-것)은 한 묶음으로 다룬다.
3. 하나라도 거부되면 일부만 살리지 않는다. 기존 파일과 실행 중인 세계를 그대로 두고 직전 슬롯이나 복사본을 쓴다.
4. 돌아갈 때는 공개판의 ZIP이나 패키지를 릴리스의 체크섬으로 확인해 다시 설치한다. 복사본의 SHA-256이 적어 둔 값과 같은지 보고, 그 복사본을 다시 복사해 연다. 그 뒤에 1.0.1에서 한 일은 없다.

임시 파일, 교체, 해시 확인은 게임이 구현한다. 키트의 검증은 어긋난 저장을 거부할 뿐이며 손상된 파일을 고치거나 모든 손상을 찾아내지 못한다.

**1.0.1의 저장을 공개판으로 옮기는 변환은 제공하지 않는다.** 시험에서는 새 값이 하나도 없는 저장만 온전히 열렸다. 다음과 같이 확인하며, 스키마 번호를 2로 고치지 않는다.

```csharp
var saved = npc.Capture("my-game");
var lost = saved.FindV100Losses(); // 예: Needs, Execution.Current.Policy.Serves
if (lost.Count == 0)
{
    // 단일 DLL의 저장은 null을 빼야 모르는 필드를 거부하는 판독 설정에서도 열린다.
    var compact = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    baseline[npc.Id] = JsonSerializer.Serialize(saved, compact);
}
else Report(npc.Id, lost); // 공개판용 저장을 만들지 않고 무엇 때문인지 알린다.
```

`FindV100Losses`는 NPC 하나의 저장만 본다. 슬롯의 모든 NPC에서 비어 있고, 공개판에 없는 `SharedAgenda`, `PromiseBook`, `WakeSchedule`, `Persona`에 게임이 기대지 않을 때만 그 슬롯을 공개판에 넘긴다.

## 확인한 것

Windows x64, 공개 ZIP에서 꺼낸 실제 DLL과 이 후보의 DLL을 각각 참조해 빌드한 두 프로그램을 별도 프로세스로 실행했다. 단일판과 모듈판을 따로 확인했다.

| 저장 | 공개판, 기본 판독 | 공개판, 모르는 필드 거부 |
| --- | --- | --- |
| 새 값 없음, 짧은 모양 | 열림 | 열림 |
| 새 값 없음, 기본 모양 | 열림 | 단일판은 거부, 모듈판은 열림 |
| `Serves`만 있는 일, `Teaches`, 배운 것, 욕구, 이력, 개입 | 거부 | 거부 |
| 이전 소스 빌드의 모양: 스키마 2에 `Serves` | **열리고 `Serves`가 사라짐** | 거부 |

- 빈 상태, 기억, 미처리 요청, 쿨다운, 진행, 중단, 진행과 중단이 함께, 재시도 대기, 동의 대기를 양방향으로 옮겼다. 다시 저장해 되돌려 보낸 뒤에도 완료 효과의 횟수와 시각, 이후 선택이 원래 이어 갔을 때와 같았다.
- 마지막 줄의 저장은 `a2bf6e5`로 만든 파일이 아니라 번호만 2로 바꿔 재현한 것이다.
- 열린 횟수와 거부된 횟수는 단일판 351/77, 모듈판 378/50이다. 거부는 모두 예상한 것이며, 옛 저장에서 값이 조용히 사라지는 경우도 일부러 넣어 확인했다. 따라서 모든 저장을 공개판으로 되돌릴 수 있다는 뜻이 아니다.

```powershell
dotnet build src/Npc.LocalLlm -c Release
dotnet build verification/SaveCompat -c Release -p:Side=released -p:ReleasedZip=C:/downloads/NPC-Autonomy-Kit-1.0.0.zip
dotnet build verification/SaveCompat -c Release -p:Side=candidate
dotnet artifacts/save-compat/candidate-portable/bin/SaveCompat.dll check artifacts/save-compat/released-portable/bin/SaveCompat.dll artifacts/save-compat/candidate-portable/bin/SaveCompat.dll artifacts/save-compat/run-1
```

공개 ZIP은 직접 내려받아 절대 경로로 준다. 해시가 다르면 빌드가 멈춘다. 마지막 인자는 아직 없는 폴더여야 한다. 모듈판은 두 빌드 명령에 `-p:Flavor=modular`를 더하고 경로의 `portable`을 `modular`로 바꾼다. 외부 파일이 필요하므로 CI에는 넣지 않았다.

### 엔진과 실제 모델

검토자가 Windows x64에서 단일 DLL `C300F2610C160B966DAC0E9E0463EF17071928F586CEBC828E53E9A5B74E241F`로 따로 확인한 결과다. 모델은 해시를 고정한 Kanana이며 로컬 Vulkan으로 33개 레이어를 모두 GPU에 올렸다.

| 환경 | 결과 |
| --- | --- |
| Godot 4.8, headless | 7개 장르 `DIALOGUE_ENGINE_PASS genres=7 offline=7 model=7 cache=7 main_thread=true generated=1 work_while_pending=True` |
| Unity 6000.7.0f1, 창을 숨긴 WindowsPlayer | 위와 같음 |
| Unity의 저장 직렬화기 | Newtonsoft.Json과 System.Text.Json 각각 `normal=2 rejected=16` |
| `samples/Conversation`의 `--partner --verify` | 실제 모델이 근거에 맞는 대사 두 개를 만들었다. 무관한 상대에게는 말하지 않았고, 실제로 도운 뒤 신뢰가 70이 됐다. |

직렬화기 결과는 이 후보 안에서 저장하고 읽은 것이다. 보관된 `v1.0.0` 파일과 엔진 사이에서 저장을 주고받은 시험이 아니다. 이 결과는 적힌 환경에서 확인한 것이며 다른 게임, PC, 엔진 버전의 연결까지 증명하지 않는다.

### 로컬 후보 인수 검사

구현자가 Windows x64 PC에서 실행하고 검토자가 결과를 따로 살펴본 로컬 검사다. **배포 승인이 아니다.** .NET SDK는 11.0.101이다.

| 검사 | 결과 |
| --- | --- |
| 잠금 복원, 경고를 오류로 처리하는 Release 빌드 | 통과 |
| 솔루션 시험 | `Npc.Decision.Tests` 1080개, `Npc.LocalLlm.Tests` 199개 통과 |
| `verify-port.sh`, net10.0 | 1080개 통과 |
| 여관 예제, 오프라인 대화, NPC 128명 `--social` 부하 86,400틱 | 통과 |
| `verify-genres.sh`, 단일판·모듈판 × .NET 10·11 | 네 조합 모두 통과. 조합마다 전투 없는 게임을 포함한 7개 게임을 격리해 실행했고 `source_delta=0`이다. 단일판에서는 시험 864개씩도 통과했다. |
| 위 검사의 `SAVE_VERSION_PASS` | 7개 게임 모두 업무 둘, 상태 넷, `legacy_read=8 refused=40 effects=40` |
| `Pack-Release.ps1`, `verify-package.ps1` | 통과. ZIP 항목은 29개다. 빈 캐시에 두 NuGet 패키지를 설치해 실행 중에 불러온 DLL을 확인했고, 새로 푼 ZIP에서 `PacedWorker`를 빌드했다. |

`verify-genres.sh`는 처음에 실패했다. `PRIORITY_PASS`를 세는 줄에서 인자 사이의 공백이 빠져 올바른 실행도 거부했기 때문이다. 공백만 되살렸고 통과 기준은 바꾸지 않았다.

검사한 소스는 `a2bf6e5`에 커밋하지 않은 로컬 변경을 더한 것이다. 아래 SHA-256은 **이 빌드에만** 해당한다. 다시 빌드한 후보는 그때 나온 `BUILD.json`과 `SHA256SUMS`로 확인한다.

| 대상 | SHA-256 |
| --- | --- |
| ZIP | `8A7E3BCC8DDCD969FDC53886534E8BCBFF8B66B757B51A3DBB8819153FBC6124` |
| `SOURCE.sha256` 파일(소스 81개) | `484C1FC5F5B2BCC251D2B72A29ACE81E7FE27EB7AE6EF7C293836244C87E9617` |
| 단일 `Npc.Autonomy.dll`, 엔진 시험과 같음 | `C300F2610C160B966DAC0E9E0463EF17071928F586CEBC828E53E9A5B74E241F` |
| `Npc.LocalLlm.dll`, 엔진 시험과 같음 | `B335E7F7528667355C3C6251E16B492ED46E5A88AF606A71A24B46F37BA215F3` |
| 장르 검사의 `source_manifest`, 네 조합 같음 | `47a3e23c4800bee1f7683c6eaa2fb1336965d9032a48ff098393415206f74183` |

### 렌더링 중 대화

Unity 6000.7.0f1의 숨긴 창에서 3840x2160, 4x MSAA, 렌더링 9회인 고정 장면을 기본 클록으로 7,200프레임씩 쟀다. PC는 Ryzen 9 5900X와 RTX 3070 Ti 8GB다. 이 빌드에서는 **방식마다 한 번만** 실행했다.

| 방식 | 평균 fps | p99 | 최대 | 20ms 초과 |
| --- | --- | --- | --- | --- |
| 대화 끔 | 59.988 | 16.761ms | 17.402ms | 0 |
| ReliefOnly: Vulkan 8/33 레이어, CPU 스레드 6개 | 59.991 | 16.775ms | 17.364ms | 0 |

두 실행의 NPC 행동 202개는 같았다. 대사는 8개 장면에서 6개씩 48개 모두 필요한 단서를 담았고, 응답 시간은 중앙값 1.267초, 최대 1.651초였다. 60fps를 보장하는 결과가 아니다. 모든 레이어를 GPU에 올린 방식과 CPU 준비 방식이 앞선 엄격한 비교에서 실패한 기록을 대신하지도 않는다.

## 남은 실패와 확인하지 않은 것

- [통합 기록의 남은 실패](integration-1.0.md#남은-실패)는 그대로다. 앞선 렌더링 비교의 실패와 카페 `supplier_teaches`의 고정 기록 불일치가 포함된다.
- 후속 [엔진 연결 검사](engine-adapters.md)에서 Linux IL2CPP 플레이어와 Godot .NET을 실행했다. macOS 앱 빌드와 iOS Xcode 프로젝트 생성은 확인했으며 해당 기기 실행과 Android 빌드는 미검증이다.
- Linux에서 실제 모델로 실행한 [대화 검사](engine-adapters.md#로컬-대화)는 세 설정에서 각각 23개 응답을 표시하고 내용 검사 22개를 통과했다. 실제 저사양 PC는 미검증이다. GitHub Actions의 장르 이식 검사는 모델 없이 동작한다.
- 공개판과 저장을 주고받을 때의 Unity 직렬화기, 플레이어, IL2CPP, Godot. 공개판과의 교환 결과는 .NET의 System.Text.Json으로 얻었다.
