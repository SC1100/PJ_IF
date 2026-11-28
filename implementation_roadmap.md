# InterFacer — AI API & Chat Sequential Implementation Master Roadmap (Agent Reference)

> **문서 용도**: 에이전트 내부 진행 기준서 (단계별 순차 구현 중 설령 컨텍스트가 길어지거나 압축되더라도 합의된 모든 제약·엣지케이스·파일 경계·검증 기준을 누락 없이 일관되게 참조하기 위한 마스터 로드맵)
> **기준 문서**: `d:/PJ_IF/WhitePaper.md`, `d:/PJ_IF/docs/architecture.md`, `d:/PJ_IF/docs/policy_normalization.md`, `d:/PJ_IF/Orchestrate.md`

---

## 0. 전 단계 공통 절대 불변 규칙 (Global Invariants)

1. **기존 모듈 비간섭 (Zero Side-Effects)**
   - `compiler/src/InterFacer.Normalizer/` 하위 코드는 단 한 줄도 수정하지 않는다. 정규화기와 런타임은 `data/templates/<domain>/` 및 `data/policies/<insurer>/<product>/`의 JSON 스키마 계약을 매개로 느슨하게 결합한다.
   - 루트의 `Orchestrate.md`는 사용자의 세션 간 공유 게시판이므로 절대 수정·삭제하지 않는다.
2. **하드코딩 완전 배제 (Strict External Configuration)**
   - `src/InterFacer.Cli/appsettings.json`의 `Llm.Default.BaseUrl`, `Llm.Default.ApiKey`, `Llm.Default.ModelName`은 **반드시 빈 문자열(`""`)로 비워둔다** (모델명·URL·API 키 사전 기입 금지, 사용자가 직접 입력).
   - 실행 시 필수 설정(`BaseUrl`, `ModelName`)이 비어 있으면 예외 스택트레이스 대신 `appsettings.json`에서 채워야 할 항목 경로를 명확히 안내하고 정상 종료한다.
   - `ApiKey`는 빈 문자열(로컬 무인증 Ollama 등), 일반 문자열, `"ENV:환경변수명"` 형태를 모두 지원한다.
   - 프롬프트 문자열, 면책 문구, 점수 가중치, 임계값(`MaxActiveClauses`, `MaxJsonRetryCount`, `RecentHistoryWindowTurns` 등)은 코드 내 하드코딩을 금지하고 외부 파일(`appsettings.json`, `data/prompts/`, `data/templates/`)에서 주입받는다.
3. **LLM 호출 운용 원칙 (Single Resident Model & Pure JSON)**
   - 로컬/원격 Ollama 호환 환경(`gemma4:31b` / `26b` 등)에서 VRAM 스와핑과 맥락 유실을 막기 위해 **단일 모델 상주(`keep_alive`) + 순차 호출(`Stage 1 -> C# -> Stage 2`)**을 기본으로 한다 (병렬 동시 호출 금지).
   - `Stage1Override`(`temperature: 0.0`)와 `Stage2Override`(`temperature: 0.2~0.3`)를 통해 동일 모델 내에서도 역할별 샘플링 파라미터·프롬프트를 분리 주입할 수 있게 한다.
   - 응답 포맷은 Stage 0/1/2 모두 **순수 JSON(`json_object`)**으로 통일한다. 추론 태그(`<think>...</think>`) 및 마크다운 코드펜스(`` ```json ... ``` ``) 비파괴 제거 후 파싱하며, 스키마 불일치 시 파싱 오류 원인을 첨부해 `MaxJsonRetryCount`만큼 자동 보정 재호출(Repair Retry)한다.
4. **작업 디렉토리 독립 경로 해석 (`WorkspacePathResolver`)**
   - `dotnet run`이나 빌드 산출물 폴더(`bin/Debug/net8.0`) 어디서 실행하더라도 `InterFacer.sln` 또는 `data/` 루트를 탐색해 상대 경로(`data/...`, `logs/...`)가 항상 정확히 해석되도록 구현한다.
5. **문서화 및 작업 로그 지속 갱신**
   - 각 순차 단계가 완료될 때마다 `docs/worklog.md`에 작업 내용·이유·검증 결과를 기록하고, `docs/architecture.md`와 구현 상태를 항상 동기화한다.

---

## 1. 확정된 핵심 아키텍처 보완 디테일 (Must-Implement Specs)

### 1.1 초반 보험 확인(`ContextGathering`) & 누적 발화 합산 매칭 (`Orchestrate` 디테일 ①)
- 세션 시작(`Opening -> ContextGathering`) 시 특정 보험 선택을 강제하지 않고 상황·목적부터 편하게 묻는다.
- 아직 계약(`contractGroupId`)이 특정되기 전에는 켤 약관 패키지가 없으므로 무거운 `2-Stage`를 돌리지 않고 경량 단일 호출(`stage0_context_gathering.md`)과 `IContractCatalogMatcher`로 상황 요약 수용 + 가입 보험 확인 질문을 수행한다.
- **[핵심]** 1턴에 상황(*"대장내시경 중 혹 제거"*)만 말하고 2턴에 보험명(*"KB실손이요"*)만 짧게 답해 **처음으로 계약이 매칭되어 첫 `2-Stage`에 진입하는 턴**에는, 직전 `"KB실손이요"` 한 마디만 분석하면 1턴의 의료 단서가 유실된다. 따라서 **최초 계약 매칭 턴에는 앞선 `ContextGathering` 구간의 모든 유저 발화를 합산한 컨텍스트**로 `KeywordTagMatcher` 선매칭과 `Stage 1` 분석을 수행한다.

### 1.2 `IContractCatalogMatcher` 모듈 분리 및 향후 상품 태그 확장성
- 상품 매칭 로직을 `TurnOrchestrator` 내부에 묻지 않고 독립된 `IContractCatalogMatcher` 컴포넌트로 분리한다.
- 현재 `product_manifest.json`의 `displayName`, `aliases` 매칭을 즉시 지원하면서, 향후 사용자가 각 보험 상품에 추가할 **상품 레벨 키워드·태그(`productTags`, `categoryKeywords` 등 Optional 속성)**까지 무수정 수용할 수 있도록 매니페스트 런타임 모델과 매칭 로직을 설계한다.

### 1.3 `PromptBlockComposer` — 1 공통 + 3 행동 모드 동적 블록 조립 (`Orchestrate` 디테일 ②·③)
- 파일을 과도하게 쪼개지 않고 `data/prompts/stage2/` 아래 **공통 1개 + 모드 3개**로 유지한다:
  1. `00_common_rules.md`: 번역기·시트 서기 정체성, 원문 유일 기준 원칙, 신규 조립 시트 항목(`Pending`)에 대한 `Filled` / `NotApplicable` / `Unknown` 기입 규칙, `ReadyForBriefing` 전환 조건, 출력 JSON 스키마.
  2. `mode_questionize.md`: 일반 빈칸 `Questionize`(판단을 맡기지 않고 근거 사실만 1~2개 질문, 경계 사례 되묻기 금지) + `RequireVersionResolution`(Diff 경계일 기준 가입시기 질문) / `RequireRiderResolution`(선택특약 가입 여부 질문) 우선순위 규칙 통합.
  3. `mode_conflict.md`: 기존 `Filled` 내용과 정면 충돌한 `Conflict` 항목에 대해서만 사실 관계를 정중히 확인하는 규칙.
  4. `mode_final_briefing.md`: 원문 주어(`"약관 제O조상 보상 대상/제외 사유로 명시되어 있습니다"`) 기반 3축 브리핑 작성 규칙 — ① 명확 해당·제외 브리핑, ② `Decisive Unknown` 분기 안내(해당 시), ③ `detectedIssues` 객관적 서류 점검 가이던스(해당 시). *(질문 생성 지시 완전 배제)*
- **정적 프리픽스 고정 (KV/Prompt Cache 최적화)**: 변하지 않는 시스템 지시문·메뉴판(`active_menu.json`)을 메시지 상단에 고정하고, 매 턴 변하는 시트 스냅샷·최근 대화창은 하단에 배치한다.

### 1.4 단번에 조건 충족/결격 발생 시 `ReadyForBriefing` 단일 턴 즉시 전환 (`Orchestrate` 디테일 ②)
- 유저가 첫 발화에서 모든 필요 사실이나 절대 면책 사유(예: *"KB실손이고 암 입원 중 간병인 비용 청구 되나요?"*)를 한 번에 말한 경우:
  1. C# `SheetComposer`가 시트 항목을 처음 조립한 시점에는 항목 상태가 `Pending`이므로 1차로 `mode_questionize` 블록으로 Stage 2를 호출한다.
  2. Stage 2가 발화와 원문을 대조해 신규 항목을 모두 채운 결과 **남은 `Pending`이 0개가 되거나 명백한 결격(`shortCircuitConfirmed`)이 확정**되면, 억지 질문을 지어내지 않고 JSON의 `nextAction: "ReadyForBriefing"`(응답문 비움)을 반환한다.
  3. C# `TurnOrchestrator`는 `ReadyForBriefing`(또는 시트 반영 후 잔여 `Pending == 0` / 결격 확정)을 감지하면 유저에게 중간 질문을 출력하지 않고, 갱신된 시트로 **즉시 같은 턴 내에 `mode_final_briefing` Stage 2 호출을 수행**해 완결된 3축 브리핑을 반환한다. (무한 루프 방지를 위해 턴당 전환은 최대 1회로 제한)

### 1.5 로어북식 조항 활성화 보강 (`Sticky Pin` + `논리 순서 정렬`)
- **배타 강제 소거 배제**: 긍·부정 발화 구분 없이 매칭된 책갈피 조항들을 함께 켜두며, 문맥상 해당하지 않는 조항의 시트 항목은 AI가 질문 없이 `NotApplicable`로 닫는다 (단, 이용자가 `NotSubscribed`로 확정한 선택특약 `scopeId`만 제외).
- **Sticky Pin**: 이미 상담 시트에 조립되어 아직 `Pending` 또는 `Conflict` 상태인 항목의 원인 조항(`sourceClauseIds`)은 다음 턴 유저의 짧은 응답(`"네"`, `"모르겠어요"`)에서도 `MaxActiveClauses` 컷오프에 밀려 꺼지지 않도록 고정 유지한다.
- **논리 순서 정렬**: Stage 2 프롬프트에 조항 원문을 주입할 때 점수순이 아니라 **`Definition(용어정의) -> Coverage(보장) -> Limit(한도) -> Exclusion(면책·단서)`** 순으로 정렬해 약관 해석 정확도를 높인다.

---

## 2. 단계별 순차 구현 로드맵 (4 Stages)

> **진행 상태 트래킹**:
> - [ ] **1단계 (Stage 1 / Phase 1)**: 솔루션 뼈대 + 설정(공란 기본값) + API 호출 클라이언트(`ConfigurableLlmClient`) + 기본 멀티턴 채팅 콘솔(`InterFacer.Cli`) + `architecture.md` 동기화
> - [ ] **2단계 (Stage 2 / Phase 2)**: 계약 패키지·템플릿 JSON 로더 + C# 결정론적 엔진 전체 구축 및 무호출 순수 C# 단위 테스트 검증
> - [ ] **3단계 (Stage 3 / Phase 3)**: 초반 보험 매칭(`ContextGathering`) + 본 `2-Stage` 파이프라인(`TurnOrchestrator` · `PromptBlockComposer` · `ResponseGuardrail` · 세션 저장/이어하기) 연결 및 시나리오 검증
> - [ ] **4단계 (Stage 4 / Phase 4)**: 별도 실시간 관측 창(`InterFacer.Inspector` + `JsonlDiagnosticSink`) 연동 및 전체 E2E 마감

---

### 🔹 [1단계] API 호출 인프라 & 기본 멀티턴 채팅 콘솔 구축 (최우선 착수 대상)

#### 목표
사용자가 `src/InterFacer.Cli/appsettings.json`에 `BaseUrl`, `ApiKey`, `ModelName`을 직접 입력한 뒤 실행하면 즉시 AI와 자연스러운 멀티턴 대화가 오가고, 향후 2-Stage에서 그대로 사용할 JSON 구조화 호출·복구 파이프라인까지 검증 가능한 기반을 완성한다.

#### 생성·수정 대상 파일
1. **`InterFacer.sln`**
   - `src/InterFacer.Core/InterFacer.Core.csproj` (`net8.0`, 외부 패키지 의존 최소화)
   - `src/InterFacer.Infrastructure/InterFacer.Infrastructure.csproj` (`net8.0`, `Core` 참조)
   - `src/InterFacer.Cli/InterFacer.Cli.csproj` (`net8.0` Exe, `Core`·`Infrastructure` 참조, `Microsoft.Extensions.Configuration.Json` / `Binder` 또는 표준 `System.Text.Json` 설정 바인딩)
   - `tests/InterFacer.Core.Tests/InterFacer.Core.Tests.csproj` (`net8.0` xUnit 테스트 프로젝트 — 파서·설정·클라이언트 단위 검증용)
2. **`src/InterFacer.Core/`**
   - `Options/AppSettingsOptions.cs`:
     - `InterFacerSettings` 루트 (`Llm`, `Engine`, `Storage`, `Diagnostics`)
     - `LlmSettings`: `Default` (`LlmEndpointProfile`: `ProviderType`, `BaseUrl`, `ModelName`, `ApiKey`, `TimeoutSeconds`, `SystemPromptPath`, `AdditionalParameters`), `Stage1Override`, `Stage2Override` (`LlmStageOverrideProfile`)
     - 설정 유효성 검사 메서드 (`ValidateLlmConnectionConfig()`)
   - `Models/ChatModels.cs`:
     - `LlmStageRole` (`DefaultChat`, `Stage0Context`, `Stage1Analyzer`, `Stage2Reasoner`)
     - `LlmChatMessage` (`Role`: `system` | `user` | `assistant`, `Content`)
     - `LlmCompletionRequest` (`StageRole`, `Messages`, `RequireJsonObject`, `MaxRepairRetries`)
     - `LlmCompletionResult` (`RawContent`, `CleanedContent`, `ExtractedThinking`, `ElapsedMs`, `PromptTokens`, `CompletionTokens`)
     - `ChatTurnResponse` (`AssistantMessage`, `SessionId`, `StateLabel`, `ElapsedMs`)
   - `Abstractions/ILlmClient.cs`:
     - `Task<LlmCompletionResult> CompleteAsync(LlmCompletionRequest request, CancellationToken ct = default)`
     - `Task<(T Parsed, LlmCompletionResult Raw)> CompleteStructuredAsync<T>(LlmCompletionRequest request, Func<T, string?>? customValidator = null, CancellationToken ct = default)`
   - `Abstractions/IPromptProvider.cs`:
     - `string LoadPrompt(string relativeOrAbsolutePath)`
   - `Abstractions/IChatSessionService.cs`:
     - **핵심 교체 경계**: 1단계에서는 `BasicChatSessionService`가 구현하여 즉시 멀티턴 대화를 수행하고, 3단계에서는 `Cli` 수정 없이 `TurnOrchestrator` 기반 `ConsultationSessionService`로 구현체만 교체한다.
   - `Engine/LlmOutputSanitizer.cs`:
     - `<think>...</think>` 블록 분리 추출, `` ```json ... ``` `` 코드펜스 제거, 외부 중괄호 JSON 슬라이싱 유틸리티.
   - `Engine/BasicChatSessionService.cs`:
     - 외부 시스템 프롬프트(`Llm.Default.SystemPromptPath`) + 최근 대화 히스토리 유지 멀티턴 채팅 처리기 (`/clear`, `/json-test` 점검 지원).
   - `Utilities/WorkspacePathResolver.cs`:
     - 실행 위치 무관 루트 경로 및 상대 경로 해석기.
3. **`src/InterFacer.Infrastructure/`**
   - `Llm/ConfigurableLlmClient.cs`:
     - `HttpClient` 기반 `/chat/completions` 호출 (`BaseUrl` 끝 `/` 및 `/chat/completions` 중복 방지 정규화).
     - `StageRole`에 따른 `Default` + `Stage1Override`/`Stage2Override` 병합 (`ModelName`, `AdditionalParameters` 키별 병합 — `temperature`, `top_p`, `num_ctx`, `keep_alive` 등 하드코딩 없이 JSON 페이로드 최상위 또는 프로바이더 규격에 병합).
     - `ApiKey` 해석 (`""`이면 Authorization 헤더 생략, `"ENV:..."`이면 환경변수 조회, 일반 값이면 `Bearer <key>` 설정).
     - `CompleteStructuredAsync<T>`: `response_format: { type: "json_object" }` 부착 → `LlmOutputSanitizer` 정제 → `JsonSerializer` 역직렬화 및 `customValidator` 검증 → 실패 시 오류 사유를 대화 뒤에 붙여 `MaxRepairRetries`만큼 자동 보정 재요청.
   - `Prompts/FilePromptProvider.cs`: 외부 프롬프트 마크다운 파일 로드 및 캐싱/리로드.
4. **`src/InterFacer.Cli/` & `data/prompts/`**
   - `src/InterFacer.Cli/appsettings.json`:
     - `BaseUrl: ""`, `ModelName: ""`, `ApiKey: ""` 공란 유지!
     - `SystemPromptPath: "data/prompts/chat_default.md"`, `Stage1Override`, `Stage2Override`, `Engine`, `Storage`, `Diagnostics` 전체 스키마 완비.
   - `data/prompts/chat_default.md`: 1단계 기본 멀티턴 채팅 테스트용 시스템 프롬프트 파일.
   - `src/InterFacer.Cli/Program.cs`:
     - UTF-8 콘솔 입출력 인코딩 설정 (한글 깨짐 방지).
     - 시작 시 설정 검증(공란이면 입력 가이드 출력 후 종료).
     - 콘솔 진행 인디케이터(`응답 대기 중...` 스피너/상태 표시) 및 멀티턴 대화 루프 (`/help`, `/clear`, `/json-test`, `/exit`).
5. **문서 동기화**
   - `docs/architecture.md`: 합의된 `ContextGathering` 누적 발화 합산, `IContractCatalogMatcher`, `PromptBlockComposer`(1 공통 + 3 모드), `ReadyForBriefing` 단일 턴 전환, `Sticky Pin` 및 조항 논리 정렬, `appsettings.json` 공란 기본값 원칙 동기화.
   - `docs/worklog.md`: 1단계 구현 및 아키텍처 동기화 이력 기록.

#### 1단계 검증 기준
- `dotnet build InterFacer.sln` 경고·오류 0건(`Normalizer` 포함).
- `dotnet test`로 `LlmOutputSanitizer`(`<think>`·코드펜스 정제), `ConfigurableLlmClient`(Mock `HttpMessageHandler` 기반 요청 페이로드 병합·Repair 재시도·ENV 키 해석), 빈 설정 방어 로직 자동 검증 통과.
- 공란 `appsettings.json` 상태에서 `InterFacer.Cli` 실행 시 친절한 설정 안내 메시지 출력 확인 → 이후 사용자가 직접 URL·API·모델명을 채워 대화 테스트 수행.

---

### 🔹 [2단계] 계약 패키지 로더 & C# 결정론적 규칙/시트 엔진 구축 (1단계 사용자 확인 후 진행)

#### 목표
LLM API를 한 번도 호출하지 않고도, 실제 `data/templates/insurance/`와 `data/policies/kb_insurer/kb_personal_silson/` 데이터를 로드하여 **계약 매칭 → 태그 선매칭·화이트리스트·함의 확장 → 조항 ON(Sticky·논리정렬) → 최소 상담 시트 조립(`SheetComposer`) → 가입시기/특약 지연 스캔 → 무질문 쟁점 포착(`detectedIssues`) → 단서 보호형 결격 단락 평가(`Short-Circuit`)**가 100% 결정론적으로 동작함을 단위 테스트로 증명한다.

#### 생성·수정 대상 파일
1. **`src/InterFacer.Core/Models/`**:
   - `PolicyRuntimeModels.cs` (`ProductManifest`, `ContractActiveMenu`, `NormalizedClause`, `ClauseBookmarkGuide`, `MasterTemplates` 등 런타임 모델 — 상품 매니페스트에 향후 확장용 `ProductTags` / `CategoryKeywords` 포함)
   - `ConsultationSheetModels.cs` (`ConsultationSheet`, `SessionPhase`, `ContractContext`, `SheetField`, `SheetFieldStatus` 5단계, `DetectedIssue`, `TurnMessage`)
   - `EngineModels.cs` (`TurnDirective`, `TurnActionMode` [`AskQuestion` | `ResolveConflict` | `FinalBriefing`], `ActiveClauseContext`)
2. **`src/InterFacer.Core/Abstractions/`**:
   - `IPolicyRepository.cs`, `ISessionRepository.cs`, `IContractCatalogMatcher.cs`, `IDiagnosticSink.cs`
3. **`src/InterFacer.Core/Engine/`**:
   - `ContractCatalogMatcher.cs` (`displayName`, `aliases`, 향후 `productTags`/`categoryKeywords` 매칭)
   - `KeywordTagMatcher.cs` & `ActiveMenuWhitelistGuard.cs` (1글자 조사 경계, `'비'/'미'` 부정 접두사 보호, KCD 범위 매칭, `implies` BFS 확장, AI용 경량 메뉴 JSON 렌더링)
   - `PolicyIndexBuilder.cs` (전 버전 `diffFromPrevious` 메모리 인덱싱 -> `VersionDiffIndex`)
   - `ClauseActivationEngine.cs` (3-Layer 가중치 점수화, `capLayer1WhenLayer3Unmatched`, `linkedClauseIds` 연쇄 ON, `NotSubscribed` 특약 제외, **`Pending`/`Conflict` 시트 항목 `sourceClauseIds` Sticky 유지**, **`Definition -> Coverage -> Limit -> Exclusion` 정렬**)
   - `SheetComposer.cs` (ON 조항 `requiredFieldIds` 단일 매핑 합집합으로 `sheet_field_template.json`에서 미존재 항목만 동적 추가 조립)
   - `VersionAndRiderScanner.cs` (`VersionDiffIndex` 충돌 시 `RequireVersionResolution` + `boundaryDate`, `Unasked` 선택특약 ON 시 `RequireRiderResolution`)
   - `SheetRuleEvaluator.cs` (`Conflict` 보존, `Unknown` 즉시 패스, 활성 조항 `issuePatternIds` -> `master_issue_template.json` 기반 `detectedIssues` 무질문 자동 등록, `ConditionalWithException` 단서 보호형 `Short-Circuit` 판정 및 `TurnDirective` 산출)
4. **`src/InterFacer.Infrastructure/Storage/Json/`**:
   - `JsonPolicyRepository.cs` (`data/templates/` 및 `data/policies/` 전체 스캔·로드·캐싱)
   - `JsonSessionRepository.cs` (`data/sessions/<sessionId>.json` 저장·복원)
5. **`tests/InterFacer.Core.Tests/`**:
   - 실제 `kb_personal_silson` 패키지 기반 결정론적 엔진 전 항목 단위 테스트.

---

### 🔹 [3단계] 초반 매칭 + 본 `2-Stage` 상담 파이프라인 & 프롬프트 블록 통합

#### 목표
1단계의 `ILlmClient`/`Cli`와 2단계의 결정론적 엔진을 결합하여, 실제 상담 시트 작성·`Questionize` 탐색·3축 원문 귀속 브리핑·가드레일·이어하기가 완결 동작하도록 연결한다.

#### 생성·수정 대상 파일
1. **외부 프롬프트 파일 (`data/prompts/`)**:
   - `stage0_context_gathering.md`: 계약 미특정 구간에서 이용자 상황·목적을 요약하고 자연스럽게 가입 보험을 확인하는 JSON 프롬프트.
   - `stage1_analyzer.md`: 기존 파일과 런타임 Stage 1 DTO(`detectedGoalSummary`, `situationSummary`, `selectedTagIds`, `detectedContractClues`, `fieldUpdates`) 100% 스키마 정합성 검증·보완.
   - `stage2/00_common_rules.md`: Stage 2 공통 정체성, **이번 턴에 새로 조립된 시트 항목만 기입하는 범위 잠금(기존 Stage 1 판정 임의 덮어쓰기 방지)**, `nextAction` (`AskQuestion` | `ReadyForBriefing` | `FinalBriefing`) 및 JSON 출력 스키마.
   - `stage2/mode_questionize.md`: `Questionize` 근거 사실 질문 생성 규칙 + 가입시기/특약 지연 확인 플래그 우선 질문 규칙 + 잔여 `Pending` 부재/결격 확정 시 억지 질문 대신 `ReadyForBriefing` 반환 규칙.
   - `stage2/mode_conflict.md`: `Conflict` 모순 확인 전용 규칙.
   - `stage2/mode_final_briefing.md`: 원문 주어 명확 브리핑(축1) + `Decisive Unknown` 결과 분기(축2) + `detectedIssues` 객관적 서류 가이던스(축3) 작성 규칙 (주관적 단정 어투 금지, 보조 맥락의 신규 요건 둔갑 금지).
   - `disclaimer.txt`: 최종 브리핑 하단에 결합할 면책 고지 문구.
2. **`src/InterFacer.Core/Engine/`**:
   - `PromptBlockComposer.cs`: Stage 0 / Stage 1(정적 메뉴판 상단 고정) / Stage 2(`00_common_rules.md` + 확정된 단일 `mode_*.md` 동적 결합 + 논리 정렬된 원문 슬롯 vs `detectedIssues` 보조 슬롯 물리 분리) 조립기.
   - `ResponseGuardrail.cs`: Stage 2 응답의 `citedClauseIds`가 실제 ON 조항 내에 존재하는지 검증하고, 최종 브리핑 출력 시 LLM 타이핑 원문이 아닌 **DB `clauses.json` 무변형 원문 스트링과 `disclaimer.txt`를 C#이 직접 결합(Display 비파괴 렌더링)**.
   - `SessionStateMachine.cs` & `TurnOrchestrator.cs` (`IChatSessionService` 정식 구현체):
     - `Opening -> ContextGathering -> ActiveExploration -> FinalBriefing -> (추가 입력 시 ActiveExploration 복귀)` 전이 관리.
     - **[디테일 ①]** 계약 최초 매칭 시 `ContextGathering` 누적 유저 발화 전체 합산 매칭·분석 실행.
     - **[디테일 ②]** `mode_questionize` 호출 결과 `ReadyForBriefing`(또는 시트 반영 후 잔여 `Pending == 0` / 결격 단락 확정)이면 즉시 같은 턴에 `mode_final_briefing`을 이어 호출하여 3축 브리핑 출력.
     - 매 턴 완료 시 `ISessionRepository`에 `ConsultationSheet` 자동 저장.
3. **`src/InterFacer.Cli/Program.cs`**:
   - DI 바인딩을 `TurnOrchestrator`로 연결하고 `/sheet`(현재 상담 시트 요약 보기), `/sessions`·`/resume <id>`(저장 세션 이어하기), `/new`(새 상담 시작) 명령 활성화 및 단계별 진행 상태 표시(`1/2 상담 내용 분석 중...` -> `2/2 약관 원문 대조 중...`).
4. **`tests/InterFacer.Core.Tests/`**:
   - Mock `ILlmClient` 기반 5대 핵심 E2E 시나리오 자동 검증 (① 2턴째 보험 매칭 시 1턴 발화 합산, ② 단번에 모든 사실/절대면책 입력 시 `ReadyForBriefing` 당일 턴 즉시 브리핑 전환, ③ 부정 표현 `NotApplicable`, ④ `"모르겠어요"` 패스 및 `ConditionalWithException` 단서 보호, ⑤ 브리핑 후 미확인 정보 추가 입력 이어하기 재계산).

---

### 🔹 [4단계] 실시간 관측 창 (`InterFacer.Inspector`) 연동 및 통합 마무리

#### 목표
`appsettings.json`의 `Diagnostics.LaunchInspectorWindow` 스위치 하나로 별도 디버그 콘솔 창을 띄워 매 턴 내부 상태(매칭 태그, ON 조항·점수, 동적 조립 시트 항목 변화, 포착된 `detectedIssues`, 단락 평가 여부, LLM 소요시간)를 실시간 관측할 수 있게 완성한다.

#### 생성·수정 대상 파일
1. **`src/InterFacer.Infrastructure/Diagnostics/JsonlDiagnosticSink.cs`**:
   - `logs/inspector_<sessionId>.jsonl` 실시간 Append + Flush (`LogFullLlmPayloads` 옵션 준수).
2. **`src/InterFacer.Inspector/`**:
   - `InterFacer.Inspector.csproj` & `Program.cs`: 대상 `.jsonl` 파일을 `FileShare.ReadWrite`로 실시간 Tail 구독하여 단계별 이벤트·시트 테이블·활성 조항을 가독성 있게 컬러 렌더링.
3. **`src/InterFacer.Cli/Program.cs`**:
   - `Diagnostics.Enabled && Diagnostics.LaunchInspectorWindow`일 때 `ProcessStartInfo`(`UseShellExecute = true`)로 별도 콘솔 창에 `InterFacer.Inspector` 자동 실행 연동 (`false`이면 순수 사용자 모드로만 동작).
4. **최종 문서 및 작업로그 마감**:
   - `docs/architecture.md` 및 `docs/worklog.md` 최종 점검.
