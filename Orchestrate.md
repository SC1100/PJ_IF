# [웹서비스화 전담 세션 전달] InterFacer 웹 백엔드 · 프론트엔드 아키텍처 및 구현 설계서

> **작성 기준일**: 2026-12-15  
> **수신**: 웹서비스화(Backend API + Frontend UI) 전담 세션  
> **기준 체크포인트**:
> - 코어 런타임·컴파일러: `InterFacer.sln` **경고 0 / 오류 0**, `InterFacer.Core.Tests` **`79 / 79 PASS`**
> - 블라인드 품질 기준선: Round 10 (`v12_benchmark_40`) 40건 검증 + 발굴 결함 9/9 타겟·대조군 재검증 완료 (`testing/round10_v12_40case_report.md`)
> - 탑재 약관 데이터: `kb_insurer::kb_personal_silson` 4개 버전 통합 (`2021-07`, `2025-04`, `2026-01` 4세대 / `2026-05` 5세대)
> - 참고 기준 문서: `docs/quick_map.md` (1페이지 전체 지도), `docs/architecture.md` (엔진 상세 명세), `docs/worklog.md` (작업 로그)

---

## 0. 작업 경계 및 절대 원칙 (Zero Engine Regression)

1. **사전 보고 및 확인 원칙**: 모든 코드 생성·수정 착수 전, 사용자에게 ① 요구사항 이해, ② 확인/결정 사항(하단 6절 3가지 포함), ③ 구체적 구현 계획을 브리핑하고 승인받은 뒤 실행한다.
2. **코어 엔진·데이터 불변 경계**:
   - `runtime/src/InterFacer.Core/`의 상담 알고리즘(태깅·슬롯·시트·가드레일), `data/prompts/`, `data/templates/`, `data/policies/`, `compiler/`는 **별도 합의 전까지 수정하지 않는다.**
   - 웹 응답 구조화를 위해 `InterFacer.Core`에 읽기 전용 보조 속성이나 DTO 확장이 불가피할 경우에도 **기존 `InterFacer.Cli`와 79개 단위 테스트 100% 하위 호환**을 반드시 유지한다.
3. **데이터/설정 분리 (하드코딩 배제)**:
   - API URL, CORS Origin, LLM 연결값(`BaseUrl`, `ModelName`, `ApiKey`), 타임아웃, 페이지 크기 등은 모두 외부 설정(`appsettings.json` / `appsettings.Local.json` / 환경변수 `.env`)으로 주입하며 기본 배포 파일의 키·URL은 공란(`""`) 원칙을 유지한다.
4. **유보 작업과의 분리**:
   - 법령·시행령 사전 확충 및 전 버전(2·3세대 등) 약관 추가는 데이터 계층 작업이므로, **웹 계층이 특정 보험사·특정 버전·특정 세대명을 하드코딩하지 않도록** `IPolicyRepository` 메타데이터(`product_manifest.json`)를 동적으로 조회해 렌더링한다.

---

## 1. 전체 웹 아키텍처 개요

기존 `InterFacer.Core`(순수 C# 엔진)와 `InterFacer.Infrastructure`(LLM·프롬프트·JSON/SQLite 저장소)는 이미 콘솔(`InterFacer.Cli`)과 분리되어 있으므로, **엔진 재작성 없이 ASP.NET Core Web API 호스트(`InterFacer.Api`)와 SPA 프론트엔드(`web/`)를 얹는 구조**를 채택한다.

```mermaid
flowchart LR
    subgraph FE["Frontend SPA (web/ · React + Vite + TS)"]
        UI_SIDE["좌측 사이드바\n세션 목록 · 이어하기 · 지원상품"]
        UI_CHAT["중앙 상담 채팅\nSSE 진행표시 · 3축 브리핑\n접이식 원문/버전차이 카드"]
        UI_SHEET["우측 토글 패널\n라이브 상담 시트 · 특약 · 쟁점"]
    end

    subgraph BE["Backend API (runtime/src/InterFacer.Api · ASP.NET Core .NET 8)"]
        EP["Minimal API / Controllers\nREST + SSE (/turns/stream)"]
        LOCK["SessionExecutionLock\n세션별 SemaphoreSlim 직렬화"]
        SVC["WebConsultationService\n로드 -> TurnOrchestrator -> DTO 투영"]
    end

    subgraph CORE["기존 재사용 계층 (무수정)"]
        ENG["InterFacer.Core\nTurnOrchestrator · CrossVersionClauseComparer"]
        INF["InterFacer.Infrastructure\nConfigurableLlmClient · JsonPolicyRepository\nJsonSessionRepository"]
        DATA["data/\npolicies/ · templates/ · prompts/ · sessions/"]
    end

    UI_SIDE <-- "REST (JSON)" --> EP
    UI_CHAT <-- "POST SSE (progress / result)" --> EP
    UI_SHEET <-- "sheetSnapshot JSON" --> EP
    EP --> LOCK --> SVC
    SVC --> ENG
    ENG --> INF
    INF --> DATA
```

### 목표 폴더 배치
```text
d:\PJ_IF\
├── InterFacer.sln                      # InterFacer.Api 및 Api.Tests 프로젝트 편입
├── runtime/
│   ├── src/
│   │   ├── InterFacer.Core/            # [재사용] 순수 C# 엔진
│   │   ├── InterFacer.Infrastructure/  # [재사용] LLM · 파일/DB 스토리지 · 진단
│   │   ├── InterFacer.Cli/             # [유지] 기존 콘솔 CLI (영향 없음)
│   │   ├── InterFacer.Inspector/       # [유지] 기존 콘솔 뷰어
│   │   └── InterFacer.Api/             # ★ [신설] ASP.NET Core .NET 8 Web API 호스트
│   │       ├── Program.cs              # DI 구성, CORS, Swagger(Dev), 예외 미들웨어, 정적파일(선택)
│   │       ├── Endpoints/              # Health, Contracts, Sessions, Turns(REST + SSE)
│   │       ├── Services/               # WebConsultationService, SessionExecutionLock, TurnDtoMapper
│   │       ├── Contracts/              # Request/Response DTO (API 전용 계약 모델)
│   │       ├── Options/                # WebApiOptions (AllowedOrigins, MaxTurnTimeout 등)
│   │       └── appsettings.json        # 공란 기본값 원칙 + appsettings.Local.json 자동 병합
│   └── tests/
│       ├── InterFacer.Core.Tests/      # [유지] 기존 79건 회귀 보호
│       └── InterFacer.Api.Tests/       # ★ [신설] WebApplicationFactory API/SSE/동시성 테스트
└── web/                                # ★ [신설] Frontend SPA (React + Vite + TypeScript)
    ├── package.json
    ├── vite.config.ts                  # 개발 시 /api -> InterFacer.Api 프록시
    ├── .env.example                    # VITE_API_BASE_URL 등 외부 설정
    └── src/
        ├── api/                        # REST + SSE(fetch ReadableStream) 클라이언트
        ├── types/                      # 백엔드 DTO 1:1 TypeScript 타입
        ├── hooks/                      # useSession, useTurnStream, useContracts
        ├── components/
        │   ├── layout/                 # AppShell, Sidebar, TopBar(디버그 패널 토글)
        │   ├── chat/                   # MessageList, ChatComposer, ProgressBanner, OutOfRangeBanner
        │   ├── briefing/               # BriefingMarkdown, CitedClausesAccordion, VersionDiffCompareCard, DisclaimerFooter
        │   └── sheet/                  # LiveSheetPanel, RiderStatusBadges, SheetFieldCard, OperationalIssuesBox
        └── pages/                      # ConsultationPage
```

---

## 2. 백엔드 상세 설계 (`runtime/src/InterFacer.Api`)

### 2.1 DI 수명주기 및 다중 요청 동시성 전략 (핵심!)
현재 `TurnOrchestrator`는 인스턴스 내부에 `_sheet`, `_turnCounter`, `_lastTurnDiff` 상태를 보유한다. 따라서 웹 서버에서는 **절대 `TurnOrchestrator`를 Singleton으로 등록하지 않는다.**

| 컴포넌트 | DI 수명주기 | 이유 |
| :--- | :---: | :--- |
| `InterFacerSettings`, `WorkspacePathResolver` | **Singleton** | 시작 시 `appsettings.json` + `appsettings.Local.json` 병합 로드 |
| `IPolicyRepository` (`JsonPolicyRepository`) | **Singleton** | 전 상품·버전(Flat Anchor+Delta 합성) 메모리 캐시 1회 로드 |
| `IPromptProvider` (`FilePromptProvider`) | **Singleton** | 외부 프롬프트 로더 |
| `ILlmClient` (`ConfigurableLlmClient`) | **Singleton** | `HttpClient` 연결 풀 재사용 |
| `ISessionRepository` (`JsonSessionRepository`) | **Singleton** | 추후 `SqliteSessionRepository`로 1줄 교체 가능 |
| `IContractCatalogMatcher`, `PromptBlockComposer`, `ResponseGuardrail` | **Singleton** | 무상태(Stateless) 결정론 컴포넌트 |
| `SessionExecutionLock` (`ConcurrentDictionary<string, SemaphoreSlim>`) | **Singleton** | 동일 `sessionId` 동시 턴 요청(더블클릭 등) 직렬화 및 시트 파일 경합 방지 |
| `TurnOrchestrator` | **Per-Turn 생성** (`WebConsultationService` 내부) | 턴 진입 시 `await orchestrator.ResumeSessionAsync(sessionId, ct)`로 최신 시트 로드 → `ProcessTurnAsync(msg, progress, ct)` 실행(내부 자동 저장) → DTO 투영 후 폐기 |

> **진단 싱크(`IDiagnosticSink`) 처리**: CLI의 `LaunchInspectorWindow` 같은 윈도우 실행 로직은 API 호스트에서 호출하지 않는다. API에서는 `JsonlDiagnosticSink`(파일 전용) 또는 설정 스위치 기반 `NullDiagnosticSink`를 주입한다.

### 2.2 API 엔드포인트 명세 (초슬림 7개)

| Method | Path | 역할 | 비고 |
| :---: | :--- | :--- | :--- |
| `GET` | `/api/health` | 서버·LLM 설정 유효성·로드된 계약/버전 수 반환 | 설정 미입력 시 안내 메시지 포함 |
| `GET` | `/api/contracts` | 등록된 상품 목록 + 각 상품의 지원 판매기간·세대·특약 메타 반환 | `IPolicyRepository.GetAllContracts()` 동적 조회 |
| `POST` | `/api/sessions` | 새 상담 세션 생성 + Opening 메시지 + 초기 시트 스냅샷 반환 | 즉시 `ISessionRepository.SaveAsync()`로 저장 |
| `GET` | `/api/sessions` | 최근 세션 요약 목록 (`?limit=20`) | `ISessionRepository.ListRecentAsync()` |
| `GET` | `/api/sessions/{sessionId}` | 세션 상세(대화 이력 + 각 턴별 인용 원문 해결 + 최신 시트 스냅샷) | 새로고침·이어하기(`U-Resume`) 복원용 |
| `DELETE` | `/api/sessions/{sessionId}` | 세션 삭제 | `ISessionRepository.DeleteAsync()` |
| `POST` | `/api/sessions/{sessionId}/turns` | 동기 턴 처리 (`{ "message": "..." }` → `TurnResultDto`) | 테스트·Swagger·단순 클라이언트용 |
| `POST` | `/api/sessions/{sessionId}/turns/stream` | **SSE 스트리밍 턴 처리** (`text/event-stream`) | `TurnOrchestrator`의 `IProgress<string>`을 실시간 전달 |

#### SSE 이벤트 프로토콜 (`/api/sessions/{sessionId}/turns/stream`)
- `event: progress` — `data: {"stage":"1/2 상담 내용 분석 중","elapsedMs":420}` (Phase 1 / Stage 1 / 약관 대조 / 최종 브리핑 단계마다 즉시 flush)
- `event: result` — `data: <TurnResultDto JSON>` (최종 구조화 응답 전체)
- `event: error` — `data: {"code":"LLM_TIMEOUT","message":"..."}` (오류 시 안전한 사용자 메시지 반환, 내부 스택트레이스 미노출)

### 2.3 핵심 응답 DTO 계약 (CLI 텍스트 파싱 금지 → 구조화 JSON)
프론트엔드가 CLI 문자열을 정규식으로 찢어 쓰지 않도록, `TurnDtoMapper`가 `orchestrator.CurrentSheet`와 `IPolicyRepository`에서 **구조화된 필드**를 직접 조립한다.

```json
{
  "sessionId": "sess_20261215_120000_ab12cd",
  "turnNumber": 2,
  "stateLabel": "FinalBriefing",
  "responseKind": "FinalBriefing",
  "bodyMarkdown": "### [약관 원문 기준 안내]\n...",
  "citedClauses": [
    {
      "clauseId": "base::art3-disease-1",
      "scopeId": "base",
      "clauseRole": "Coverage",
      "articleTitle": "제3조(보장종목별 보상내용) (2)질병급여 제1항",
      "breadcrumb": "KB개인실손의료비보험 보통약관 > 제2관 > 제3조 > 제1항",
      "parentLeadText": "...",
      "text": "DB 무변형 원문 전체",
      "sourcePage": 13,
      "versionId": "2026-05"
    }
  ],
  "versionDiffCaveat": {
    "boundaryDates": ["2025-04-01", "2026-01-01", "2026-05-06"],
    "comparisons": [
      {
        "currentClauseId": "rider_non_severe::art4-disease-3-17",
        "otherVersionId": "2026-01",
        "otherGeneration": "4세대",
        "otherEffectiveRange": "2026-01-01 ~ 2026-05-05",
        "matchKind": "CrossScopeTagMatch",
        "otherArticleTitle": "비급여 실손의료비 특별약관 제3조 (3)3대비급여 제1항",
        "otherClauseId": "rider_nc::art3-three_major-1",
        "otherText": "DB 무변형 이전 버전 원문",
        "otherSourcePage": 42
      }
    ]
  },
  "disclaimer": "본 안내는 입력해 주신 사실관계와...",
  "sheetSnapshot": {
    "userGoal": "...",
    "situationSummary": "...",
    "shortCircuitExcluded": false,
    "contractContext": {
      "contractGroupId": "kb_insurer::kb_personal_silson",
      "displayName": "KB개인실손의료비보험",
      "activeBaseVersionId": "2026-05",
      "generationLabel": "5세대",
      "effectiveRange": "2026-05-06 ~ 현재",
      "versionResolutionState": "Resolved",
      "confirmedSubscriptionDate": "2026-05-06",
      "unregisteredSubscriptionDateText": null,
      "riders": [
        { "scopeId": "rider_severe_non_covered", "displayName": "특별약관1(중증 비급여)", "state": "Subscribed" }
      ]
    },
    "activatedTags": ["임신출산불임", "입원", "급여", "질병"],
    "fields": [
      {
        "fieldId": "field_cost_category",
        "title": "진료비 급여/비급여 및 건강보험 적용·감면 구분",
        "status": "Filled",
        "recordedContent": "건강보험 급여 본인부담금 110만원",
        "triggersExclusion": false,
        "documentCheckHint": "진료비 계산서·영수증"
      }
    ],
    "detectedIssues": [
      {
        "issueId": "issue_voluntary_admission",
        "title": "실질적 입원 치료 필요성 및 자의적 입원 경계",
        "summary": "...",
        "documentCheckPoints": ["입퇴원확인서", "입원 경과기록지"]
      }
    ]
  },
  "metrics": {
    "elapsedMs": 6120,
    "promptTokens": 24741,
    "completionTokens": 859
  }
}
```

> **구현 팁**:
> - `bodyMarkdown`: `CurrentSheet.History`의 최신 Assistant `Content`에는 이미 원문 부록과 면책 고지가 제외된 순수 본문(`StoredMessage`)이 저장되어 있다. `OutOfCatalogRange`나 `AskQuestion`의 경우에는 `ChatTurnResponse.AssistantMessage`를 그대로 사용한다.
> - `responseKind`: `"Question"` | `"Conflict"` | `"OutOfCatalogRange"` | `"FinalBriefing"` | `"ContextGathering"` 중 하나로 명시해 프론트엔드에서 배너/카드 스타일을 깔끔하게 분기한다.
> - `versionDiffCaveat`: `VersionResolutionState == Ambiguous`이고 `CitedClauseIds`가 존재할 때, 기존 `CrossVersionClauseComparer`를 그대로 호출해 타 버전 비교 조항을 결정론적으로 채운다.

---

## 3. 프론트엔드 상세 설계 (`web/` — React + Vite + TypeScript)

### 3.1 화면 레이아웃 (3영역 반응형)
- **상단 바 (`TopBar`)**: 서비스 타이틀 + 현재 매칭된 상품·세대·판매기간 뱃지(예: `KB개인실손 · 5세대 · 2026-05-06~현재`) + **우측 `[상담 시트 보기]` 토글 스위치** (일반 사용자 모드 ↔ 검증/진단 모드 전환).
- **좌측 사이드바 (`Sidebar`)**:
  - `[+ 새 상담]` 버튼
  - 지원 약관 안내 카드(`GET /api/contracts` 동적 표시: 현재 지원 상품과 공시 판매기간 범위)
  - 최근 상담 목록(목적 한 줄 요약 + 상태 뱃지 + 삭제 버튼, 클릭 시 `GET /api/sessions/{id}`로 복원해 즉시 이어하기).
- **중앙 상담 채팅 (`ChatArea`)**:
  - **초기 빈 화면(Opening)**: 지원 상품 안내 + 빠른 시작 예시 칩(예: "4세대 도수치료 청구", "5세대 제왕절개 280일", "가입시기를 모를 때").
  - **진행 상태 인디케이터 (`ProgressBanner`)**: SSE `event: progress` 수신 시 단계별 스텝 애니메이션 표시(6~7초 체감 대기시간 대폭 단축).
  - **응답 메시지 렌더링**:
    - `OutOfCatalogRange` 응답: 공시 판매기간 범위 밖 안내 전용 주의 배너 + "가입일 정정 입력" 안내.
    - `FinalBriefing` 응답:
      1. 3축 브리핑 마크다운 본문 (`react-markdown` + `remark-gfm` — GFM 표·목록·강조 깔끔 렌더링)
      2. **`[근거 약관 원문 (N건)]` 접이식 아코디언 카드**: 조항 제목·`p.XX`·경로 뱃지 표시, 펼치면 DB 무변형 원문 표시(원문 훼손·변형 0%).
      3. **`[가입시기(판매기간)별 약관 원문 차이 주의]` 비교 카드** (`versionDiffCaveat` 존재 시에만 노출): 개정 경계일 뱃지와 함께 현재 기준 버전 원문 vs 이전 세대/기간 원문을 탭/분할 뷰로 직관적 비교.
      4. **면책 고지 푸터**: 본문과 시각적으로 분리된 차분한 안내 박스.
      5. **이어하기 안내 힌트**: *"서류 내용이나 가입일을 추가로 입력하면 즉시 다시 판단합니다"*.
- **우측 토글형 라이브 상담 시트 패널 (`LiveSheetPanel`)**:
  - 기존 `InterFacer.Inspector` 콘솔 뷰어의 웹 버전.
  - 표시 항목: ① 계약·버전·해결상태(`Resolved`/`Ambiguous`/`OutOfCatalogRange`), ② 선택특약 상태 뱃지(`Subscribed`/`NotSubscribed`/`Unasked`/`Unknown`), ③ 활성 태그 칩, ④ 상담 시트 항목 카드(`Filled`/`Pending`/`Unknown`/`NotApplicable`/`Conflict` 색상 구분 + `[면책감지]` 뱃지 + `proviso::*` 단서 뱃지), ⑤ 포착된 실무 심사 쟁점 및 서류 체크리스트, ⑥ 턴별 응답시간·토큰 메트릭(접힘).

### 3.2 핵심 프론트엔드 구현 주의사항
- `POST` 기반 SSE이므로 브라우저 기본 `EventSource`(GET 전용) 대신 `fetch()` + `ReadableStream` SSE 파서(또는 `@microsoft/fetch-event-source`)를 사용하고, 컴포넌트 언마운트/취소 시 `AbortController`로 안전 정리한다.
- 전송 중 중복 제출 방지(버튼 비활성화 + 백엔드 `SessionExecutionLock` 이중 방어).
- 다중 턴 이어하기(`U-Resume`) 시 과거 턴의 인용 원문 카드도 그대로 펼쳐볼 수 있도록 `GET /api/sessions/{id}`에서 턴별 `citedClauses`를 함께 복원한다.

---

## 4. 단계별 구현 로드맵 (Phase W1 ~ W4)

| 단계 | 목표 | 주요 산출물 | 완료 검증 기준 |
| :---: | :--- | :--- | :--- |
| **Phase W1** | 백엔드 API 호스트 완성 | `InterFacer.Api` 프로젝트, `InterFacer.sln` 편입, 7개 REST+SSE 엔드포인트, `SessionExecutionLock`, `TurnDtoMapper`, `InterFacer.Api.Tests` | `dotnet build` 경고 0·오류 0 / `InterFacer.Core.Tests` **`79/79` 유지** + `InterFacer.Api.Tests` (생성·목록·턴·SSE·동시성·삭제) 전원 PASS |
| **Phase W2** | 프론트엔드 핵심 채팅 MVP | `web/` Vite+React+TS 셋업, 채팅·SSE 진행표시·3축 마크다운·접이식 근거 원문 카드·버전차이 비교 카드·세션 목록/이어하기 | `npm run build` / `tsc --noEmit` 오류 0 / 로컬 연동 실대화 턴 정상 동작 |
| **Phase W3** | 라이브 상담 시트 & UX 완성 | 우측 토글형 `LiveSheetPanel`, `OutOfCatalogRange` 배너, 지원 상품 모달, 오류/타임아웃 복구 UI, 반응형 드로어 | 일반 모드 / 시트 모드 전환 및 모바일 뷰포트 레이아웃 깨짐 0건 |
| **Phase W4** | 실전 브라우저 E2E 검증 & 문서화 | 대표 5대 시나리오 브라우저 검증(`O82` 280일, 4·5세대 도수, `Ambiguous` 비교 카드, `OutOfCatalogRange` 정정, `U-Resume` 이어하기), `docs/architecture.md`·`docs/quick_map.md`·`docs/worklog.md` 갱신 | 5대 시나리오 UI 렌더링·원문 무변형·이어하기 정상 확인 |

---

## 5. 2차 확장 슬롯 (1차 웹 MVP 이후 단계)

1차 웹 MVP는 현재 안정적으로 검증된 **JSON 세션 저장소 + 단일 사용자 로컬 실행(무인증)**으로 빠르게 완성하되, 다음 확장 지점을 인터페이스로 열어둔다:
1. **스토리지 전환**: `Storage.Provider = "Sqlite"` 활성화 (`SqliteSessionRepository` 구현, 기존 `ISessionRepository` 인터페이스 무변경).
2. **사용자 인증 및 세션 격리**: `UserId` 소유권 필터 추가(JWT/OAuth) + 세션 접근 권한 검증.
3. **개인정보 보호·운영 관측**: 진단 로그 내 민감 의료 텍스트 비식별화 마스킹, 세션 TTL 자동 만료, 레이트 리밋.
4. **배포 패키징**: `web/dist`를 `InterFacer.Api` 정적 파일(`wwwroot/`)로 통합 서빙하거나 Docker Compose(Nginx + .NET API)로 분리 배포.

---

## 6. [웹 세션 착수 시 사용자 확인 사항]

웹서비스화 전담 세션은 작업을 시작하기 전, 사전 브리핑 단계에서 아래 3가지를 사용자에게 최종 확인하고 Phase W1에 착수한다:
1. **프론트엔드 스택 확정**: 본 설계안의 **React + Vite + TypeScript**로 갈지, 다른 스택(Next.js / Blazor 등)을 원하는지 확인.
2. **기본 화면 모드**: 초기 진입 시 우측 `LiveSheetPanel`을 **접힘(일반 이용자 중심, 토글로 열기)**으로 둘지, **펼침(검증·데모 중심)**으로 둘지 확인.
3. **1차 저장소·인증 범위**: 1차 MVP를 **기존 JSON 저장소 · 무인증 로컬 실행**으로 먼저 완성한 뒤 2차에서 SQLite/인증을 붙일지 확인.
