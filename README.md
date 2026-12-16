# NPC Autonomy Kit

게임이 전달한 사실과 기억에 따라 NPC가 스스로 행동을 고르고, 명령을 수락하거나 거절하며 근거를 반환하는 C# 라이브러리다. 게임 엔진이나 모델 설치 없이 실행할 수 있다.

## 실행

개발 환경은 .NET 11 SDK이고 모든 프로젝트의 대상은 net10.0이다. .NET 10 런타임이 없으면 예제와 테스트가 런타임 11로 실행된다.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore -warnaserror
dotnet test -c Release --no-build
dotnet run --project samples/Rpg -c Release --no-build -- --scout
dotnet run --project samples/Cafe -c Release --no-build
```

기존 SDK 11 배포본의 [설계](docs/v0.1/NPC-자율행동-보일러플레이트-설계서.md)와 [검증 결과](docs/v0.1/NPC-자율행동-검증보고서.md)는 당시 배포본에 대한 기록이다. Git에서는 빌드된 DLL과 실행 로그를 제외했다. 선택 사항인 Godot 4.8 .NET 온실 예제는 위 Release 빌드에서 생성된 DLL을 참조한다.
