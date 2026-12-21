# NPC Autonomy Kit Local LLM

게임이 직접 시작한 로컬 llama.cpp 서버의 `/completion`에 짧은 한국어 대사를 요청하는 선택형 패키지다. 서버와 모델 가중치는 패키지에 포함하지 않는다. 서버는 같은 PC의 127.0.0.1에서만 실행한다. 기본 포트는 18083이다.

`Npc.LocalLlm.LlamaCppModel` 한 개와 `Npc.Autonomy.DialogueService` 한 개를 게임 세션에서 공유하고 세션 종료 시 모델 클라이언트를 해제한다. 중요한 사실은 게임에서 직접 표시하고 장면 설명에는 대화에 필요한 정보만 전달한다. 저장 파일을 전송할 필요가 없다.

대화 생성을 쓰려면 Windows x64의 저장소 루트에서 PowerShell 7로 `./tools/Install-LocalModel.ps1 -Conversation`을 한 번 실행한다. 이후 `./tools/Start-LocalModel.ps1 -Conversation -Threads 2`로 Kanana 1.5 2.1B Instruct 2505의 Q4_K_M 모델을 시작한다. 이 경로는 Llama 3 채팅 형식을 사용한다. `NpcAgent.TryBeginSpeech`가 대화 문맥을 보내고 `TryPresentSpeech`가 표시 가능한 한두 문장을 돌려준다. 기본 제한은 12초이며 비활성·혼잡·지연·오류 시 대사와 대체 문장을 남기지 않는다. 선택지를 작성할 필요가 없다. 자세한 예제는 `docs/conversation.md`와 `samples/Conversation`에 있다.

검수한 표현을 쓰는 `DialogueService.ReplyAsync`는 기본 700ms에 표현을 선택하지 못하면 기본 대사를 사용한다. 두 방식 모두 서버 슬롯은 하나다. `IDialogueModel`을 통해 보낸 이전 응답이 정리되기 전까지 다른 요청은 캐시·기본 표현을 사용하거나 표시를 건너뛴다. `LlamaCppModel` 구체 형식으로 직접 호출하면 취소가 HTTP 요청을 즉시 중단하므로 서버의 이전 작업이 끝났다는 보장은 없다.

`DialoguePrompt`를 직접 만들 때 선택지를 지정하면 한 글자만 고르게 한 뒤 그에 해당하는 원문을 돌려준다. 이 생성자에서 선택지를 생략하면 기존 Qwen3 단문 실험 형식을 사용한다. `docs/dialogue.md`와 `samples/Dialogue`에서 연결 방법을 확인할 수 있다. 생성문은 틀릴 수 있으므로 게임 명령이나 실제 보상의 근거로 사용하지 않는다.
