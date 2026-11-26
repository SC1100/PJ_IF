**3단계(초반 매칭 + 본 `2-Stage` 상담 파이프라인 & 프롬프트 블록 통합)** 착수에 앞서 규정에 따라 **사전 보고(Pre-Execution Briefing)**를 드립니다.

이번 단계는 1단계(`ConfigurableLlmClient` + `Cli`/`Inspector`)와 2단계(`JsonPolicyRepository` + C# 결정론적 엔진 8종)를 하나로 결합하여, **실제 보험 상담 대화(`ContextGathering` → `Stage 1` → C# 결정론적 엔진 → `Stage 2` → `ResponseGuardrail` → 3축 원문 브리핑 & 이어하기)**를 완결하는 단계입니다.

---

### 1. 요구사항 인지 및 이해 요약
- **외부 프롬프트 7종 구성 (`data/prompts/`)**: `stage0_context_gathering.md`, `stage1_analyzer.md`(DTO 정합성 보완), `stage2/`(공통 `00_common_rules.md` + 3모드 `mode_questionize.md` · `mode_conflict.md` · `mode_final_briefing.md`), `disclaimer.txt`.
- **핵심 오케스트레이션 엔진 (`runtime/src/InterFacer.Core/Engine/`)**:
  - **`PromptBlockComposer`**: KV/Prompt Cache 친화 정적 프리픽스 상단 고정 + Stage 2 `00_common_rules.md` + 단일 `mode_*.md` 동적 결합 + 원문(`[SOURCE_CLAUSES]`)과 실무 쟁점(`[OPERATIONAL_CONTEXT_ISSUES]`) 슬롯 물리 분리 + 신규 조립 항목(`newlyComposedFieldIds`) 범위 잠금.
  - **`ResponseGuardrail`**: `citedClauseIds`의 ON 조항 실존 검증(미존재 ID 제거·경고), `FinalBriefing` 시 LLM 인용 대신 **DB `clauses.json` 무변형 원문 + 이어하기 안내 + `disclaimer.txt`** 비파괴 결합(세션 파일에는 ID만 저장해 이어하기 토큰 비대화 차단).
  - **`SessionStateMachine` & `TurnOrchestrator`**: `Opening → ContextGathering → ActiveExploration → FinalBriefing → (추가 입력 시 ActiveExploration 복귀)` 전이, **디테일 ①(계약 최초 매칭 턴 누적 발화 합산)**, **디테일 ②(`ReadyForBriefing` 당일 턴 즉시 `mode_final_briefing` 전환, 턴당 최대 1회 및 C# 3대 단락 가드 재검증)**, 매 턴 `ISessionRepository` 자동 저장, 전 단계 `IDiagnosticSink` 실시간 이벤트 발행.
- **CLI 연결 & E2E 검증**: `InterFacer.Cli`를 `TurnOrchestrator`에 연결(`/sheet`, `/sessions`, `/resume <id>`, `/new`, 단계별 스피너)하고 Mock `ILlmClient` 기반 **5대 핵심 E2E 시나리오** 자동 테스트로 검증.

---

### 2. 확인 및 질문 사항
1~2단계와 [Orchestrate.md](file:///d:/PJ_IF/Orchestrate.md)에서 핵심 규격이 모두 확정되어 큰 모호함은 없습니다. 착수 전 아래 2가지만 확인 부탁드립니다.

1. **[stage1_analyzer.md](file:///d:/PJ_IF/data/prompts/stage1_analyzer.md) 스키마 소폭 보완**:
   - 가입시기·특약 답변을 C# `ContractContext`에 결정론적으로 반영하기 위해, 기존 `stage1_analyzer.md`의 `detectedContractClues`에 구조화된 `riderUpdates`(`[{ "scopeId", "state" }]`) 및 `versionClue`(`subscriptionDate`, `isDateUnknown`) 필드를 보완해도 될까요? (`InterFacer.Normalizer` 실행에는 영향 0입니다.)
2. **`InterFacer.Cli` 전환 및 `runtime/dist/` 재배포**:
   - 3단계 구현·테스트 완료 후 `InterFacer.Cli`를 `TurnOrchestrator`로 전환하고 `runtime/publish.ps1`로 [InterFacer.Cli.exe](file:///d:/PJ_IF/runtime/dist/InterFacer.Cli.exe)까지 바로 재배포할까요? *(기존에 입력해 두신 `appsettings.json`의 `Llm` 설정은 절대 건드리지 않습니다.)*
   - *(혹시 3단계 세부 사항 중 설계 세션과 `Orchestrate.md`로 한 번 더 확인하고 싶은 항목이 있으면 말씀해 주세요.)*

---

### 3. 구체적 구현 계획 (3단계 Plan)

1. **외부 프롬프트 파일 작성/정비 (`data/prompts/`)**
   - 생성: `stage0_context_gathering.md`, `stage2/00_common_rules.md`, `stage2/mode_questionize.md`, `stage2/mode_conflict.md`, `stage2/mode_final_briefing.md`, `disclaimer.txt`
   - 보완: [stage1_analyzer.md](file:///d:/PJ_IF/data/prompts/stage1_analyzer.md)
2. **파이프라인 DTO 및 코어 오케스트레이션 구현 (`runtime/src/InterFacer.Core/`)**
   - 생성: `Models/PipelineDtoModels.cs` (Stage 0/1/2 JSON 입출력 DTO), `Engine/PromptBlockComposer.cs`, `Engine/ResponseGuardrail.cs`, `Engine/SessionStateMachine.cs`, `Engine/TurnOrchestrator.cs` (`IChatSessionService` 정식 구현 + 세션 조회·이어하기·시트 요약 지원)
   - 수정: `Models/ConsultationSheetModels.cs` (`TurnMessage`에 Optional `CitedClauseIds` 추가)
3. **CLI 통합 및 Inspector 진단 이벤트 확장 (`runtime/src/InterFacer.Cli/`)**
   - 수정: [Program.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Cli/Program.cs) — `TurnOrchestrator`·`JsonPolicyRepository`·`JsonSessionRepository` DI 연결, `/sheet`·`/sessions`·`/resume <id>`·`/new` 명령 추가, `1/2 상담 내용 분석 중...` → `2/2 약관 원문 대조 중...` 단계 스피너 표시
4. **5대 E2E 시나리오 단위 테스트 및 검증 (`runtime/tests/InterFacer.Core.Tests/`)**
   - 생성: `TurnOrchestratorE2ETests.cs` (Mock `ILlmClient` + 실제 `kb_personal_silson` 패키지 기반)
     1. 2턴째 보험 매칭 시 1턴 발화 합산(`ContextGathering` 누적 매칭)
     2. 단번에 전 사실/절대면책 입력 시 `ReadyForBriefing` 단일 턴 즉시 3축 브리핑 전환 + DB 원문/면책 고지 결합 검증
     3. 부정 표현 발화 시 조항 강제 소거 없이 `NotApplicable` 마감
     4. `"모르겠어요"` 즉시 `Unknown` 패스 및 `ConditionalWithException` 단서 보호(조기 단락 차단)
     5. `FinalBriefing` 이후 미확인 정보 추가 입력 이어하기(`FinalBriefing → ActiveExploration` 복귀 및 재계산) + 세션 파일 저장/복원
   - 검증: `dotnet build InterFacer.sln` (경고·오류 0), `dotnet test InterFacer.sln` 전수 통과, `runtime/publish.ps1` 재배포 및 [worklog.md](file:///d:/PJ_IF/docs/worklog.md) 기록

위 2가지 확인 사항에 이견 없으시면 바로 **3단계 구현**을 시작하겠습니다!

