# NPC Autonomy Kit Local LLM

게임이 직접 시작한 로컬 llama.cpp 서버의 `/completion`에 짧은 한국어 대사를 요청하는 선택형 패키지다. 서버와 모델 가중치는 패키지에 포함하지 않는다. 서버는 같은 PC의 127.0.0.1에서만 실행한다. 기본 포트는 18083이다.

`Npc.LocalLlm.LlamaCppModel` 한 개와 `Npc.Autonomy.DialogueService` 한 개를 게임 세션에서 공유하고 세션 종료 시 모델 클라이언트를 해제한다. 중요한 사실은 게임에서 직접 표시하고 장면 설명에는 대화에 필요한 정보만 전달한다. 저장 파일을 전송할 필요가 없다.

`DialoguePrompt`의 선택지를 지정하면 한 글자만 고르게 한 뒤 그에 해당하는 원문을 돌려준다. 선택지를 생략하면 Qwen3의 채팅 형식으로 자유 생성을 시험한다. 내용과 화자가 틀릴 수 있다. 자동 대화에는 검수한 선택지를 사용한다. 저장소의 `docs/dialogue.md`와 `samples/Dialogue`에서 서버 실행과 연결 방법을 확인할 수 있다.
