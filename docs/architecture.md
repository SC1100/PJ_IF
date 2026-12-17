# InterFacer — System Architecture & Pipeline Design

> **문서 성격**: 프로젝트 `InterFacer` (`PJ_IF`)의 백엔드 아키텍처, 데이터 스키마, 핵심 턴(Turn) 파이프라인 및 예외 처리 로직을 정의하는 **구현 기준 설계서**
> **상위 기준 문서**: [WhitePaper.md](../WhitePaper.md)
> **대상 범위**: 1차 백엔드 검증 프로토타입(Local Standalone PoC, C# / .NET) 및 추후 SQLite·다중 도메인 확장을 고려한 모듈 경계 설계
> **최종 개정일**: 2026-12-07 (3-Phase Fact-First + Fast-Track + SlotFocusRules 반영)

---

## 1. 설계 원칙 및 백서 철학 매핑

본 설계서는 [WhitePaper.md](../WhitePaper.md)에 정의된 철학과 경계를 구체적인 소프트웨어 구조와 결정론적 규칙으로 번역한다.

| 백서 핵심 개념 | 본 설계서의 아키텍처 구현 매핑 |
| :--- | :--- |
| **Questionize** (판단이 아닌 근거 사실만 질문, 4.1~4.2절) | 2-Stage 파이프라인의 Stage 2가 활성화된 약관 원문과 비어 있는 시트 항목(`Pending`)을 바탕으로 일상 경험 질문을 생성하고, 답변 내용은 AI가 상담 시트에 서술 기입 |
| **경계 사례 무질문 처리** (쟁점 포착 & 가이던스, 4.3절) | 앞뒤 답변이 명백히 모순되는 경우(`Conflict`) 외에는 되묻기 질문을 던지지 않음. 실무상 다툼이 잦은 경계 조항은 시트의 `detectedIssues`에 **조용히 마킹(Silent Flagging)**한 뒤 최종 안내에서 서류 확인 가이던스로 풀어냄 |
| **원문 귀속형 명확성과 선별적 유보** (3.4, 5.5, 7.1절) | 주관적 판정("지급됩니다")이나 일괄적 회피를 모두 배제. 명확한 사안은 **계약 원문을 주어로 선명히 해당·제외를 브리핑**하고, 해석·심사 다툼이 있는 경계 영역에만 선별적으로 유보 가이던스를 부착 |
| **실무 맥락(Operational Context)의 분리 활용** (3.4, 7.3절) | 요건 판단의 유일한 기준인 `clauses.json`(순수 원문)과, 시트 항목·실무 쟁점·서류 포인트를 담은 템플릿(`data/templates/`) 및 경량 포인터(`metadata.json`)를 데이터 레벨에서 엄격히 분리 |
| **진입 장벽 최소화 & 지연 확인** (5.1, 5.4절) | AI가 "목적·상황"부터 편하게 질문하며 시작(`ContextGathering`, 계약 최초 매칭 시 초반 누적 발화 합산 분석) + **가입시기(Diff) 및 특약(`Rider`) 가입 여부를 실제 결과에 영향을 줄 때만 질문(Lazy Resolution)** |
| **최소 상담 시트 조립 & 결격 단락 평가** (5.3, 5.5절) | 켜진 조항의 `requiredFieldIds` 단일 매핑으로 **C#이 목적별 최소 시트 양식을 동적 조립**하고 **AI가 실제 내용을 기입**(단번에 조건 충족·결격 확정 시 `ReadyForBriefing`으로 단일 턴 즉시 브리핑 전환). "모름" 응답은 즉시 `Unknown`으로 패스하며, 확정된 결격 사유 발생 시 불필요한 서류 확인 헛수고를 차단(**Short-Circuit**) |
| **범용 인터페이스 & 원문 공급 확장성** (5.4, 6.2, 7.4절) | `InterFacer.Core`는 도메인 중립 계약·조항·시트 모델로 설계. 독립된 `IContractCatalogMatcher`(상품 별칭 및 향후 상품 태그·키워드 매칭 확장)와 표준 약관 DB 매칭을 기본으로 하되, 향후 개별 사적 계약(근로·임대차 등) 원문 입력 방식을 결합할 수 있도록 원문 공급 인터페이스를 추상화 |
| **모듈 분리 & 하드코딩 배제** | 단일 책임 원칙(SRP) 기반 프로젝트 분리, Stage 2 역할별 프롬프트 블록 동적 조립(`PromptBlockComposer`), API URL·모델명·API키 공란(`""`) 기본값 원칙(`appsettings.Local.json` 선택 병합) 및 모든 파라미터·임계값 외부 파일 분리 |

---

## 2. 전체 시스템 아키텍처 및 C# 모듈 구성

### 2.1 실행 구조 및 관심사 분리

1차 검증 목표는 **실행 파일과 로컬 데이터만으로 백엔드 엔진의 의도된 동작을 검증**하는 것이다. 이를 위해 **이용자 인터페이스(채팅 콘솔)**, **실시간 관측 도구(디버그 로그 창)**, **핵심 엔진**, **인프라(LLM·저장소)**를 완전히 분리한다.

```mermaid
flowchart TB
    subgraph UI["실행 프로세스 (UI / 관측 분리)"]
        CLI["InterFacer.Cli (이용자용 자연어 콘솔 채팅 창)"]
        INSP["InterFacer.Inspector (별도 실시간 로그·시트 관측 창, 옵션)"]
    end

    subgraph CORE["InterFacer.Core (순수 도메인 & 엔진, 외부 의존성 없음)"]
        ORCH["TurnOrchestrator (2-Stage 턴 파이프라인 조정자)"]
        FSM["SessionStateMachine (세션 상태 전이 및 재계산 관리)"]
        DET["DeterministicRuleEngine (태그 활성화 / 최소 시트 조립 / Diff·특약 스캔 / 무질문 쟁점 포착 / 단락 평가)"]
        GUARD["ResponseGuardrail (원문 ID 검증 / JSON 복구 / 면책 고지)"]
        IFACES["추상 인터페이스 (ILlmClient / IContractSourceProvider / IPolicyRepository / ISessionRepository / IDiagnosticSink)"]
    end

    subgraph INFRA["InterFacer.Infrastructure (구현체 교체 가능 계층)"]
        LLM["ConfigurableLlmClient (Ollama / OpenAI 호환 HTTP 클라이언트)"]
        PROMPT["FilePromptProvider (외부 프롬프트 파일 로더)"]
        JREPO["JsonPolicyRepository & JsonSessionRepository (1차 JSON 저장소)"]
        SREPO["SqliteRepository (2차 확장 예정, 설정 전환 교체)"]
        ADHOC["AdHocDocumentSource (향후 확장: 개별 사적 계약서 원문 주입)"]
        DIAG["JsonlDiagnosticSink (실시간 진단 이벤트 스트림 기록)"]
    end

    subgraph DATA["외부 설정 및 로컬 데이터 (업로드된 공통 템플릿 + 계약 정규화 패키지)"]
        CFG["appsettings.json (URL, 모델, API키, 파라미터, 엔진 임계값)"]
        PROMPTS["data/prompts/*.md (Stage 1/2 시스템 프롬프트, 면책 문구)"]
        TPL["data/templates/ (도메인 공통 템플릿: 시트 항목 사전 · 실무 쟁점 · 점수 규칙)"]
        POL["data/policies/ (계약별 정규화 패키지: manifest + active_menu + 원문 + 가이드 + 법령색인)"]
        SESS["data/sessions/ (상담 시트 세이브·이어하기 데이터)"]
        LOG["logs/inspector_*.jsonl (실시간 관측 스트림)"]
    end

    CLI --> ORCH
    ORCH --> FSM
    ORCH --> DET
    ORCH --> GUARD
    ORCH --> IFACES

    IFACES -.구현.-> LLM
    IFACES -.구현.-> PROMPT
    IFACES -.구현.-> JREPO
    IFACES -.추후 교체.-> SREPO
    IFACES -.향후 도메인 확장.-> ADHOC
    IFACES -.구현.-> DIAG

    LLM --> CFG
    PROMPT --> PROMPTS
    JREPO --> TPL
    JREPO --> POL
    JREPO --> SESS
    DIAG --> LOG
    LOG -.실시간 Tail 구독.-> INSP
```

### 2.2 C#(.NET) 솔루션 및 폴더 구조

```text
InterFacer.sln
├── runtime/
│   ├── src/
│   │   ├── InterFacer.Core/                  # 순수 C# Class Library (외부 NuGet 의존성 제로 지향)
│   │   │   ├── Models/                       # 계약/약관, 메타데이터, 상담 시트(필드), 쟁점, 브리핑, LLM 요청/응답 모델
│   │   │   ├── Abstractions/                 # ILlmClient, IPromptProvider, IChatSessionService, IContractCatalogMatcher, IContractSourceProvider, IPolicyRepository, ISessionRepository, IDiagnosticSink
│   │   │   ├── Engine/
│   │   │   │   ├── BasicChatSessionService.cs# 1단계 API·멀티턴 대화 검증용 기본 세션 처리기 (추후 TurnOrchestrator로 DI 교체)
│   │   │   │   ├── TurnOrchestrator.cs       # 본 상담 전체 실행(Stage 0 -> Phase 1/Stage 1 -> C# 엔진 -> ClauseContextProjector -> PromptBlockComposer -> Stage 2 -> 가드레일)
│   │   │   │   ├── SessionStateMachine.cs    # 세션 라이프사이클 및 이어하기(Resume) 전이
│   │   │   │   ├── ContractCatalogMatcher.cs # 상품명·별칭 및 향후 상품별 키워드·태그 기반 계약 매칭기
│   │   │   │   ├── KeywordTagMatcher.cs      # 계약 메뉴판 기반 1차 후보 힌트 추출기 (순화어·KCD코드·단일명사 → Stage 1 LLM 2차 맥락 검증)
│   │   │   │   ├── ClauseActivationEngine.cs # 3-Layer 책갈피 점수화 + 3-버킷 최저 보장 슬롯(Coverage/Exclusion/Procedure) + 글자수 예산
│   │   │   │   ├── ClauseContextProjector.cs # 모드별 조항 투영기 (탐색 턴 경량 목차 vs FinalBriefing 3분할 원문)
│   │   │   │   ├── SheetComposer.cs          # ON된 조항의 requiredFieldIds 단일 매핑 기반 최소 상담 시트 동적 조립 (AI 호출 0회)
│   │   │   │   ├── VersionAndRiderScanner.cs # 개정 이력(Diff) 및 특약(Rider) 지연 확인 스캔
│   │   │   │   ├── SheetRuleEvaluator.cs     # 말 번복(Conflict), 무질문 쟁점 마킹, Unknown 패스, 단서 보호형 결격 단락 평가
│   │   │   │   ├── PromptBlockComposer.cs    # 정적 프리픽스 고정 + Stage 2 행동 모드별(1공통+3모드) 규칙 블록 및 조항 뷰 동적 조립기
│   │   │   │   ├── LlmOutputSanitizer.cs     # <think> 추론 블록 및 마크다운 코드펜스 비파괴 제거·JSON 추출기
│   │   │   │   └── ResponseGuardrail.cs      # JSON 파싱 검증, 원문 ClauseId 실존 확인, DB 원문 및 면책/버전차이 문구 비파괴 결합
│   │   │   ├── Options/                      # 강타입 설정 바인딩 모델 (AppSettingsOptions 등)
│   │   │   └── Utilities/                    # WorkspacePathResolver 등 실행 경로 해석 유틸리티
│   │   │
│   │   ├── InterFacer.Infrastructure/        # 외부 통신·파일·DB 구현 계층
│   │   │   ├── Llm/                          # ConfigurableLlmClient (OpenAI/Ollama 호환 /chat/completions, JSON 복구 재시도)
│   │   │   ├── Prompts/                      # FilePromptProvider (외부 마크다운 프롬프트 로딩)
│   │   │   ├── Storage/
│   │   │   │   ├── Json/                     # 1차 구현: JsonPolicyRepository (templates + Flat Anchor/Delta policies 로드), JsonSessionRepository
│   │   │   │   └── Sqlite/                   # 2차 확장 슬롯: SqlitePolicyRepository, SqliteSessionRepository
│   │   │   └── Diagnostics/                  # JsonlDiagnosticSink (별도 Inspector·Sheet 창용 스트림 출력)
│   │   │
│   │   ├── InterFacer.Cli/                   # 이용자용 콘솔 채팅 앱 (실행 진입점)
│   │   │   ├── Program.cs                    # 설정 로더(appsettings.Local.json 자동 병합), 채팅 루프, Inspector 자동 실행 옵션
│   │   │   └── appsettings.json              # 외부 설정 집중 관리 (배포 시 BaseUrl·ModelName·ApiKey 공란 기본값 원칙)
│   │   │
│   │   ├── InterFacer.Inspector/             # 별도 창으로 실행되는 실시간 관측(디버그·시트) 콘솔 뷰어
│   │   │   └── Program.cs                    # 세션 로그 스트림을 실시간 Tail하여 시트·ON조항·파이프라인 출력
│   │   │
│   │   └── InterFacer.Api/                   # ASP.NET Core Web API 호스트 (net11.0, 코어 무수정 재사용)
│   │       ├── Bootstrap/                    # DI 수명주기(Singleton 인프라 + Per-Turn Orchestrator), CORS, 정적파일(선택)
│   │       ├── Endpoints/                    # REST 7종 + SSE(/api/sessions/{id}/turns/stream)
│   │       ├── Services/                     # WebConsultationService, SessionExecutionLock, TurnDtoMapper
│   │       ├── Contracts/                    # API 전용 구조화 DTO (CLI 문자열 파싱 금지)
│   │       ├── Options/                      # WebApiOptions (AllowedOrigins, 타임아웃, 메시지 상한 등)
│   │       └── appsettings.json              # 공란 기본값 원칙 + appsettings.Local.json 딥 머지
│   │
│   └── tests/
│       ├── InterFacer.Core.Tests/            # xUnit 기반 파서·클라이언트·결정론적 엔진·시나리오 단위 테스트 (79건)
│       └── InterFacer.Api.Tests/             # Kestrel 인프로세스 REST/SSE·동시성 락·DTO 매퍼 통합 테스트
│
├── web/                                      # Frontend SPA (React + Vite + TypeScript + Tailwind CSS, 디자인-로직 분리)
│   ├── src/styles/tokens.css                 # 색상·타이포·간격·반경·레이아웃 중앙 디자인 토큰
│   ├── src/types/                            # 백엔드 DTO 1:1 TypeScript 타입
│   ├── src/api/                              # HttpConsultationApi(REST+SSE) & MockConsultationApi(디자인 프리뷰)
│   ├── src/hooks/                            # useContracts, useSessions, useConsultation (디자인 독립 상태 계층)
│   └── src/components/                       # layout / chat / briefing / sheet 모듈형 프레젠테이션 컴포넌트
│
├── compiler/
│   ├── COMPILE_PROMPT.md                     # 신규 계약서·신규 세대·동세대 Delta 컴파일 시동 프롬프트
│   ├── examples/                             # 작성 가이드(AUTHORING_GUIDE), 패턴 규격서, _skeletons(8종 템플릿 뼈대)
│   └── src/
│       └── InterFacer.Normalizer/            # [정규화 컴파일러 도구] Flat Anchor+Delta 패키지·메뉴판·법령색인 생성 및 검증 CLI
│           ├── Abstractions/                 # IDocumentSourceExtractor, IClauseDecomposer, IRuleMarkerExtractor 등
│           ├── Pipeline/                     # 6-Stage 정규화 파이프라인, Flat Delta 산출 및 외부 법령 인용 추출기
│           ├── Validation/                   # 원문 불변성·참조 무결성·단서 안전성·Round-Trip 검증기 및 리콜 시뮬레이터
│           └── appsettings.json              # 정규화기 전용 외부 설정 주입 파일
│
├── data/                                     # 로컬 데이터 루트 (실행 파일과 함께 업로드/배포)
│   ├── prompts/                              # 외부 프롬프트 (chat_default.md, stage0_context_gathering.md, stage1_fact_collection.md, stage1_analyzer.md, stage2/*.md, disclaimer.txt, out_of_catalog_range.txt)
│   ├── templates/                            # 도메인 공통 템플릿 8종 (정규화 기준이자 런타임에 함께 참조하는 시트 항목·쟁점·규칙·태그 라우팅 사전)
│   ├── policies/                             # 계약 원문을 정규화한 상품별 패키지 (manifest + active_menu + 세대별 Anchor clauses.json / 동세대 Flat delta_clauses.json)
│   └── sessions/                             # 저장된 상담 시트 및 대화 이력 (이어하기용)
└── docs/
    ├── quick_map.md                          # ★ 1페이지 핵심 구조 지도 (흐름도·핵심 7파일·설정 스위치·트러블슈팅 지도)
    ├── architecture.md                       # 본 문서 (런타임 엔진 및 전체 아키텍처 상세 명세)
    ├── policy_normalization.md               # 약관 분석·정규화 및 태그·마커·법령색인 전용 설계서
    ├── reminder.md                           # 작업자 개인 리마인더 문서
    └── worklog.md                            # 작업 이력 로그
```

> **실행 모드 분리 원칙**: `appsettings.json`의 `Diagnostics.LaunchInspectorWindow`를 `true`로 두면 `InterFacer.Cli` 실행 시 별도 윈도우로 `InterFacer.Inspector`가 함께 떠서 내부 동작을 실시간 검증할 수 있다. 이를 `false`로 바꾸면 이용자에게 채팅 창만 노출되는 **순수 사용자 모드**로 즉시 동작한다.

---

## 3. 핵심 데이터 스키마 설계 (Modular Templates & Normalized Package)

수십~수백 개의 약관으로 확장하더라도 시트 항목 양식이나 실무 안내 문구가 약관마다 중복 저장되지 않도록 **도메인 공통 템플릿(`data/templates/`)과 계약별 정규화 패키지(`data/policies/`)를 조합하는 모듈형 구조**를 채택한다. 모든 스키마는 추후 **관계형 테이블(SQLite 제3정규형)로 1:1 매핑이 가능하도록 명확한 식별자(ID)와 외래 참조 포인터 구조**를 갖춘다.

> **상세 정규화 설계 참조**: 원문 분해 원칙, 키워드·태그·마커 생성 파이프라인 및 무결성 검증 규격은 전용 설계서인 [policy_normalization.md](policy_normalization.md)와 동기화하여 관리한다.

### 3.1 공통 템플릿 및 계약 패키지 디렉토리 구조

1. **도메인 공통 템플릿 (`data/templates/<domain_id>/`)**: 계약 폴더의 원문을 정규화할 때 기준 틀을 제공하며, **실제 상담 실행(런타임) 시에도 업로드된 상태로 함께 참조**된다. 여기에는 정규화된 개별 상담 시트 항목 사전(`sheet_field_template.json`), 실무 쟁점 안내 템플릿(`master_issue_template.json`), 점수·정규화 규칙(`normalization_rules.json`) 등이 위치한다.
2. **계약 단위 패키지 및 전용 메뉴판 (`product_manifest.json` & `active_menu.json`)**: 정규화 프로세스가 계약 원문에 실제 등장하는 태그·키워드만 추려 계약 하위에 `active_menu.json`을 생성한다. Stage 1 AI 호출 시 불필요한 타 상품 태그를 제외하고 이 메뉴판만 선택지로 주입해 토큰을 절약한다.
3. **약관 버전 패키지 (`versions/<version_id>/`)**: 순수 원문(`clauses.json`), 경량 책갈피·시트항목 포인터(`metadata.json`), 외부 인용 법령 색인(`external_refs.json`)으로 구성된다.

```text
data/
├── templates/
│   └── insurance/                       # 정규화 기준 틀 + 실제 상담 런타임 시 함께 참조되는 공통 템플릿 8종
│       ├── master_tag_template.json     # 3-Layer 표준 태그 풀
│       ├── master_lexicon_template.json # 원문 신호어 + 단일명사 일상어 + KCD 코드 풀
│       ├── sheet_field_template.json    # ★ 정규화된 개별 상담 시트 항목(필드) 템플릿 풀
│       ├── master_issue_template.json   # 실무 심사 쟁점 본문·서류 체크포인트 템플릿
│       ├── master_statute_template.json # 외부 법령·시행령·고시·별표 표준 매핑 테이블
│       ├── normalization_rules.json     # 정규화·법령추출·자동링크·런타임 점수 및 감점/가산 규칙
│       ├── fact_collection_schema.json  # Phase 1 기초 사실 수집 및 Fast-Track 선행 제외 규칙
│       └── tag_routing_examples.json    # Stage 1 맥락 기반 2차 태그 확정용 few-shot 라우팅 예시
│
└── policies/
    └── <insurer_id>/                    # 예: kb_insurer
        └── <product_id>/                # 예: kb_personal_silson
            ├── product_manifest.json    # 계약 정보, 세대별 특약(Rider) 구성, 판매기간 목록(effectiveFrom~To, baseVersionId)
            ├── active_menu.json         # 계약 선택 직후 작동하는 전용 태그 메뉴판 (AI 선택지 + C# 1차 후보 힌트 사전)
            └── versions/
                ├── 2021-07/             # [4세대 Anchor] baseVersionId: null → 전체 원문 보유
                │   ├── clauses.json     # 100% 무변형 원문 스트링 목록
                │   ├── metadata.json    # 3-Layer 태그, requiredFieldIds(시트 항목 단일 매핑), 단서 마커, 연관조항·쟁점 포인터
                │   ├── external_refs.json
                │   └── validation_report.json
                ├── 2025-04/             # [4세대 Flat Delta] baseVersionId: "2021-07" → Anchor 대비 변경분만 저장
                │   ├── delta_clauses.json
                │   ├── metadata.json
                │   ├── external_refs.json
                │   └── validation_report.json
                └── 2026-05/             # [5세대 신규 Anchor] 세대 교체로 스코프 구조 변경 → 독립 clauses.json
                    ├── clauses.json
                    ├── metadata.json
                    ├── external_refs.json
                    └── validation_report.json
```

### 3.2 상품 매니페스트 (`product_manifest.json`) 및 개별 시트 항목 템플릿 (`sheet_field_template.json`)

상품 매니페스트는 `domainId` 외래 참조와 담보·특약(`scopes`) 구성을 정의한다. 런타임 계약 매칭은 독립된 `IContractCatalogMatcher` 컴포넌트가 담당하여 현재는 `displayName`과 `aliases`를 기준으로 매칭하며, 추후 상품 매니페스트에 보험군 키워드·태그(`productTags`, `categoryKeywords` 등 선택 속성)가 추가될 때 엔진 수정 없이 바로 매칭을 고도화할 수 있도록 확장 슬롯을 열어둔다.

```json
{
  "contractGroupId": "kb_insurer::kb_personal_silson",
  "domainId": "insurance",
  "displayName": "KB개인실손의료비보험",
  "aliases": ["KB실손", "KB개인실손", "실손의료비보험"],
  "scopes": [
    {
      "scopeId": "base",
      "scopeType": "BaseContract",
      "displayName": "보통약관 (급여 실손의료비)",
      "isMandatory": true
    },
    {
      "scopeId": "rider_severe_non_covered",
      "scopeType": "Rider",
      "displayName": "실손의료보험 특별약관1 (중증 비급여 실손의료비)",
      "isMandatory": false
    },
    {
      "scopeId": "rider_non_severe_non_covered",
      "scopeType": "Rider",
      "displayName": "실손의료보험 특별약관2 (비중증 비급여 실손의료비)",
      "isMandatory": false
    }
  ],
  "versions": [
    {
      "versionId": "2026-05",
      "effectiveFrom": "2026-05-20",
      "effectiveTo": null,
      "previousVersionId": null
    }
  ],
  "customTagExtensions": []
}
```

상담 시트의 일관성을 유지하기 위해, `data/templates/<domain_id>/sheet_field_template.json`에는 레고 조각처럼 **필요한 것만 골라 시트를 조립할 수 있는 정규화된 개별 항목 정의**를 관리한다.

```json
{
  "domainId": "insurance",
  "fields": [
    {
      "fieldId": "field_cost_category",
      "title": "진료비 급여/비급여 구분 내역",
      "writingGuide": "이용자가 지불한 의료비가 국민건강보험 급여(일부본인부담/전액본인부담)인지 비급여 항목인지 파악된 내용을 구체적으로 기입",
      "questionHint": "병원 영수증에 해당 처치 비용이 '급여(본인부담금)' 칸에 적혀 있는지, '비급여' 칸에 적혀 있는지 경험·서류 사실 확인",
      "defaultDocHint": "진료비 계산서·영수증의 급여 및 비급여 항목란"
    },
    {
      "fieldId": "field_medication_usage",
      "title": "약제·주사 투여 경위 및 약제 종류",
      "writingGuide": "투여받은 약제·주사의 종류(영양제/비타민/항암제/항생제 등) 및 질병 치료를 위한 의사 처방·허가사항 사용 경위를 서술 기입",
      "questionHint": "어떤 증상·진단으로 어떤 종류의 주사나 약을 처방받았는지 경험 사실 확인",
      "defaultDocHint": "진료비 세부산정내역서, 의사 처방전 또는 소견서"
    }
  ]
}
```

### 3.3 약관 원문 (`versions/<version_id>/clauses.json`)

보장·면책 요건 판단의 **유일한 기준(Source-Grounded Criteria)**이 되는 무변형 원문 텍스트만 보관한다. 하위 항·호 분해 시에도 원문(`text`) 변형 없이 문맥을 온전히 유지하기 위해 상위 계층 경로(`breadcrumb`)와 상위 리드 문구(`parentLeadText`)를 분리 기록한다.

```json
{
  "versionId": "2026-05",
  "clauses": [
    {
      "clauseId": "rider_severe::3-disease-1",
      "scopeId": "rider_severe_non_covered",
      "coverageItem": "질병비급여",
      "clauseRole": "Coverage",
      "articleTitle": "특별약관1 제3조(보장종목별 보상내용) (2)질병비급여 ①항",
      "breadcrumb": "실손의료보험 특별약관1(중증 비급여) > 제3조(보장종목별 보상내용) > (2) 질병비급여 > ①항",
      "parentLeadText": "회사가 이 계약의 보험기간 중 보상하거나 공제하는 내용은 보장종목별로 다음과 같습니다.",
      "text": "① 회사는 피보험자가 질병으로 의료기관에 입원 또는 통원(외래 및 처방조제)하여 산정특례 대상 질환에 대한 치료를 받은 경우에는 비급여의료비(3대비급여는 제외합니다)를 제5조(보험가입금액 한도 등)에서 정한 연간 보험가입금액의 한도 내에서 다음과 같이 보상합니다. ...(원문 전체 보존)...",
      "sourcePage": 43
    }
  ]
}
```

### 3.4 경량 책갈피 가이드 및 조항 단일 매핑 (`metadata.json` & `external_refs.json`)

개별 약관의 `metadata.json`은 중복 설명문 없이 **업로드된 공통 템플릿(`data/templates/`)을 가리키는 포인터와 제어 마커**만 보관한다.

1. **`tagLayers` (`layer1` / `layer2` / `layer3` 느슨한 책갈피)**: 3-Layer 표준 태그 ID 참조. 태그는 확정 판정기가 아닌 **원문 탐색용 책갈피**이므로, 긍정·부정 발화를 인위적으로 나누거나 특정 태그가 매칭됐다고 반대 속성 조항을 강제로 꺼버리지 않고 일치 점수로 넉넉히 ON 하여 AI가 원문과 문맥으로 판별하게 한다.
2. **`requiredFieldIds` (상담 시트 항목 조항 단일 매핑)**: 이 조항의 해당 여부를 판별하기 위해 상담 시트에 반드시 포함되어야 할 최소 표준 항목 ID(`sheet_field_template.json` 참조) 배열이다. 확장성과 일관성을 위해 **오직 ON 된 조항들의 `requiredFieldIds` 단일 매핑 합집합**만으로 C#이 목적별 최소 상담 시트를 조립한다.
3. **`exclusionMode` & `exclusionScope`**: 예외 재보상 단서(`"다만, ~는 보상"`) 유무를 구분하는 `exclusionMode`(`None` | `ConditionalWithException` | `StrictShortCircuit`)와, 면책 적용 범위가 방문·질환 전체인지 특정 세부 비용 항목 한정인지를 구분하는 `exclusionScope`(`None` | `EncounterWide` | `ItemSpecific`)를 함께 기록한다. 이를 통해 단서가 없는 세부 항목 면책(예: 비응급 응급의료관리료, 간병비 등 `ItemSpecific`)이 전체 진료 건을 조기 단락 평가(`Short-Circuit`)해 버리는 오판을 원천 차단한다.
4. **`issuePatternIds`**: `master_issue_template.json`의 실무 심사 쟁점·서류 가이드 포인터 (무질문 쟁점 포착 트리거).
5. **`statuteRefIds` & `external_refs.json`**: 약관 조문 내 인용된 외부 법률·시행령·규칙·고시 조문 색인 및 포인터.
6. **`diffFromPrevious`**: 직전 판매기간 대비 실질 보장·면책 변경점 (가입시기 지연 확인 트리거용).

```json
{
  "versionId": "2026-05",
  "clauseBookmarks": [
    {
      "clauseId": "rider_severe::4-disease-3-2",
      "tagLayers": {
        "layer1": ["약제투여"],
        "layer2": ["비급여", "질병", "치료목적경계"],
        "layer3": ["영양비타민호르몬"]
      },
      "requiredFieldIds": [
        "field_cost_category",
        "field_medication_usage"
      ],
      "exclusionMode": "ConditionalWithException",
      "exclusionScope": "ItemSpecific",
      "isAlwaysOn": false,
      "linkedClauseIds": ["rider_severe::3-disease-1", "rider_severe::2-def-injection"],
      "issuePatternIds": ["issue_nutrient_offlabel_purpose"],
      "statuteRefIds": [],
      "clauseSpecificNote": null
    }
  ],
  "diffFromPrevious": []
}
```

> **로딩 시 메모리 통합 인덱싱 (`PolicyIndexBuilder`)**:
> 사람이 편집하거나 정규화할 때는 각 버전의 `metadata.json`에 직전 버전과의 차이만 간결하게 적는다. 프로그램 시작 시 C# `PolicyIndexBuilder`가 전 버전의 `diffFromPrevious`를 읽어 상품 단위의 **통합 개정 이력 인덱스(`VersionDiffIndex`)**를 메모리에 자동 구축한다.

### 3.5 동적 조립 · AI 내용 작성형 최소 상담 시트 (`ConsultationSheet` — `data/sessions/<session_id>.json`)

상담 시트는 미리 모든 항목을 깔아둔 고정 거대 양식도 아니고, 단순 O/X 체크박스도 아니다.
1. **최초 단서 기반 최소 시트 조립 (`C# SheetComposer`)**: 기본 머리글(`userGoal`, `situationSummary`, `contractContext`)만 있는 상태에서 출발해, 대화 단서로 조항들이 ON 되면 **해당 조항들의 `requiredFieldIds` 합집합만으로 이번 목적 달성에 필요한 최소한의 정규화 항목(`fields`) 시트를 C#이 즉시 조립**한다.
2. **AI의 상담 시트 내용 작성 (`AI Sheet Writer`)**: API로 호출된 AI는 조립된 정규화 항목 칸(`recordedContent`)에 **대화에서 파악된 실제 사실 내용을 상담사처럼 직접 서술해 기입·갱신**한다.

```json
{
  "sessionId": "sess_20261126_001",
  "state": "ActiveExploration",
  "createdAt": "2026-11-26T06:00:00+09:00",
  "updatedAt": "2026-11-26T06:03:00+09:00",
  "userGoal": "어제 정형외과에서 받은 수액 주사 및 약 처방의 실손 청구 가능 여부 확인",
  "situationSummary": "몸살 및 근육통으로 외래 방문하여 비타민 수액 주사를 맞고 먹는 약을 처방받음",
  "contractContext": {
    "sourceType": "StandardPolicyDb",
    "contractGroupId": "kb_insurer::kb_personal_silson",
    "versionResolutionState": "Unresolved",
    "activeBaseVersionId": "2026-05",
    "candidateVersionIds": ["2021-07", "2025-04", "2026-01", "2026-05"],
    "confirmedSubscriptionDate": null,
    "unregisteredSubscriptionDateText": null,
    "versionQuestionAskedCount": 0,
    "riderStates": {
      "rider_non_severe_non_covered": "Unasked"
    }
  },
  "activatedTags": ["통원", "약제투여", "영양비타민호르몬", "비급여"],
  "confirmedMatchedTerms": ["비타민 수액", "처방"],
  "requestedClauseIds": [],
  "activatedClauseIds": ["base::3-disease-1", "rider_non_severe::4-disease-3-2"],
  "shortCircuitExcluded": false,
  "fields": [
    {
      "fieldId": "field_medication_usage",
      "title": "약제·주사 투여 경위 및 약제 종류",
      "sourceClauseIds": ["rider_non_severe::4-disease-3-2"],
      "status": "Filled",
      "recordedContent": "몸살·근육통 증상으로 내원하여 비타민 영양 수액 주사를 맞았고, 내복약 처방전도 함께 발급받아 조제함",
      "conflictingContent": null,
      "triggersExclusion": false,
      "documentCheckHint": "진료비 세부산정내역서, 의사 처방전 또는 소견서"
    },
    {
      "fieldId": "field_cost_category",
      "title": "진료비 급여/비급여 구분 내역",
      "sourceClauseIds": ["base::3-disease-1", "rider_non_severe::4-disease-3-2"],
      "status": "Pending",
      "recordedContent": null,
      "conflictingContent": null,
      "triggersExclusion": false,
      "documentCheckHint": "진료비 계산서·영수증의 급여 및 비급여 항목란"
    }
  ],
  "detectedIssues": [
    {
      "issueId": "issue_nutrient_offlabel_purpose",
      "sourceClauseId": "rider_non_severe::4-disease-3-2",
      "summary": "영양제·비타민제 관련 비용은 원칙적 보상 제외 대상이나 약사법령 허가사항 및 비급여 승인 기준에 따른 질병 치료 목적 사용 여부, 그리고 세대·특약별 비급여 주사료 면책 여부가 핵심 심사 기준이 됨",
      "documentCheckPoints": ["진료비 세부산정내역서", "진료기록부 또는 의사 소견서(치료 목적 및 약제 허가사항 사용 기재)"]
    }
  ],
  "messages": [
    { "turn": 1, "role": "assistant", "content": "어떤 점이 궁금하시고, 현재 어떤 상황이신지 편하게 말씀해 주세요." },
    { "turn": 1, "role": "user", "content": "어제 몸살이랑 근육통 때문에 병원 가서 비타민 수액 맞고 약 타왔는데 실손 청구 되나요?" }
  ]
}
```

#### `SheetField.Status` 상태 정의 (5단계)

| 상태값 | 의미 | 시스템 및 AI 동작 |
| :--- | :--- | :--- |
| `Pending` (`미작성`) | 켜진 조항 판별을 위해 시트에 조립되었으나 아직 내용이 비어 있는 항목 | Stage 2가 답하기 쉬운 순서로 일상 질문(`Questionize`) 생성 |
| `Filled` (`작성완료`) | 이용자 대화로부터 파악한 구체적 사실 내용이 `recordedContent`에 서술 기입됨 | 재확인 질문 없이 확정 데이터로 활용 (경계 조항이면 `detectedIssues`에 자동 마킹) |
| `NotApplicable` (`해당없음`) | 느슨한 책갈피로 함께 켜진 조항의 항목이나, 이미 파악된 대화 문맥상 이용자에게 해당하지 않는 항목 | 예: *"주사는 안 맞고 약만 탔어요"* 발화 시 주사 세부 항목을 질문 없이 `"주사 처치 없음"`으로 기입 후 닫음 |
| `Conflict` (`모순확인필요`) | 기존 `Filled` 내용과 정면으로 모순되는 새 발화가 감지됨 | 기존 `recordedContent`를 보존하고 `conflictingContent`를 병기한 뒤, **유일하게 사실 확인 질문** 생성 |
| `Unknown` (`미확인`) | 이용자가 "모른다 / 기억 안 난다"고 답한 항목 | **대화 중 재차 묻지 않고 즉시 패스**(`recordedContent`에 미확인 사유 메모) → 결격 단락 평가에 걸리지 않고 실제 결과를 가르는(`Decisive Unknown`) 경우에만 최종 브리핑에서 분기 안내 |

---

## 4. 핵심 턴(Turn) 실행 파이프라인 및 상태 머신

### 4.1 세션 라이프사이클 상태 머신 (Session FSM)

상담은 일회성 종료로 닫히지 않으며, 계약 매칭 직후 곧바로 수십 개 조항을 열지 않고 **Phase 1 기초 사실 수집(`FactCollection`, 원문 조항 0개)**을 거쳐 큰 뼈대가 잡힌 뒤 **Phase 2 약관 원문 대조(`ActiveExploration`)**로 진입한다(`Engine.EnableFactFirstPhase == true` 기준). 이용자가 한 번에 핵심 사실을 모두 말했거나 여지없는 절대 면책(`fastTrackExclusions`)에 해당하면 **동일 턴 내에 즉시 Phase 2로 승격**된다. 조립된 최소 시트 작성이 끝나거나 단락 결격이 확정되면 **3축 최종 브리핑(`FinalBriefing`)**을 출력하며, 이후 추가 사실 입력 시 **`ActiveExploration`으로 복귀해 결론을 즉시 재계산**한다.

```mermaid
stateDiagram-v2
    [*] --> Opening : 새 세션 시작 (기본 시트 헤더 초기화)
    Opening --> ContextGathering : AI 선질문(알고 싶은 것 + 상황)
    ContextGathering --> FactCollection : 상품 매칭 (Phase 1, 약관 원문 0개 · 기초 3대 사실 수집)
    FactCollection --> FactCollection : 단답형·기초 사실 부족 시 일상어 경량 질문 (원문 미로딩)
    FactCollection --> ActiveExploration : 3대 기초 사실 충족 또는 절대 면책 Fast-Track 감지 (동일 턴 승격)

    state ActiveExploration {
        [*] --> TurnLoop
        TurnLoop --> TurnLoop : SlotFocusRules 기반 약관 ON / 최소 시트 기입 / Questionize / Diff·특약 지연 확인 / Conflict 해소
    }

    ActiveExploration --> FinalBriefing : 1) 전 항목 마감, 2) 단락 결격 확정, 또는 3) Fast-Track 절대 면책 즉시 안내
    FinalBriefing --> ActiveExploration : 이용자 추가 사실·서류 확인 결과 입력 (이어하기 / 시트 증분 갱신)
    FinalBriefing --> [*] : 세션 저장 및 종료
```

### 4.2 2-Stage 턴 파이프라인 상세 흐름

단일 호출 시 발생하는 **"약관을 ON 하고 시트 양식을 조립하기 전에 원문을 읽고 질문해야 하는 모순"**을 해결하고 토큰 소모를 최소화하기 위해 **2-Stage + 중간 C# 결정론적 엔진(토큰 0원)** 구조를 사용한다.

```mermaid
sequenceDiagram
    actor User as 이용자 (CLI)
    participant Orch as TurnOrchestrator (C#)
    participant S1 as Stage 1: Analyzer LLM
    participant Det as DeterministicRuleEngine (C#, 토큰 0)
    participant Repo as IPolicyRepository (Templates + Policies)
    participant S2 as Stage 2: Sheet Writer & Reasoner LLM
    participant Guard as ResponseGuardrail (C#)
    participant Insp as Inspector (실시간 로그 창)

    User->>Orch: 자연어 입력
    Orch->>Insp: [Event] 턴 시작 및 유저 발화 기록

    Note over Orch,S1: Stage 1: 경량 분석 및 기존 시트 1차 기입 (약관 원문 미포함 -> 저토큰)
    Orch->>S1: 발화 + 현재 상담 시트 + 계약 전용 메뉴판(active_menu.json)
    S1-->>Orch: JSON {목적·상황 요약, 매칭 태그, 기존 시트 항목 기입 내용(Filled/Unknown/NotApplicable/Conflict), 계약 단서}
    Orch->>Insp: [Event] Stage 1 태그 선택 및 시트 1차 반영 결과 로그

    Note over Orch,Repo: 중간 단계: 순수 C# 결정론적 처리 (토큰 소모 0)
    Orch->>Det: Stage 1 결과 + 현재 ConsultationSheet 전달
    Det->>Repo: 매칭 태그로 조항 조회 + 업로드된 공통 템플릿(시트 항목·쟁점·점수 규칙) 조회
    Repo-->>Det: 후보 조항 + 메타데이터 + 시트 항목 템플릿 + 쟁점 템플릿 + Diff 목록
    Det->>Det: 1) 3-Layer 책갈피 점수화 및 조항 ON (반대 속성 강제 소거 없음)
    Det->>Det: 2) SheetComposer: ON된 조항의 requiredFieldIds 합집합으로 최소 시트 항목 동적 조립
    Det->>Det: 3) Diff·특약(Rider) 지연 확인 필요 여부 스캔 (충돌 시에만 확인 항목 추가)
    Det->>Det: 4) issuePatternIds 감지 -> 질문 없이 detectedIssues에 쟁점 템플릿 등록
    Det->>Det: 5) 모순(Conflict) 점검 및 단서 보호형 결격 단락 평가(Short-Circuit) 판정
    Det-->>Orch: AssembledSheet + ActiveClauses(원문) + EngineDirectives
    Orch->>Insp: [Event] ON된 조항, 동적 조립된 상담 시트 스냅샷, 엔진 플래그 로그

    Note over Orch,S2: Stage 2: 신규 조립 시트 기입·판단 및 질문/3축 브리핑 생성 (ON된 원문만 투입)
    Orch->>S2: 조립된 상담 시트 + ON된 약관 원문(판정 기준) + EngineDirectives
    S2-->>Orch: JSON {새로 조립된 항목 내용 기입(이미 발화에 답이 있는 경우 Filled/NotApplicable 처리), 결격 확정 여부, 다음 액션(Question/FinalBriefing), 인용 ClauseId, 응답 텍스트}

    Note over Orch,Guard: 후검증 가드레일 (C#)
    Orch->>Guard: JSON 스키마 검증 + 인용 ClauseId 실존 확인 + DB 원문 및 면책 고지 결합
    Guard-->>Orch: 검증 완료 응답
    Orch->>Repo: 완성·갱신된 ConsultationSheet 저장 (세이브/이어하기)
    Orch->>Insp: [Event] 최종 기입된 상담 시트 및 Stage 2 결과 로그
    Orch-->>User: 자연어 질문 또는 3축 최종 브리핑 출력
```

### 4.3 각 단계별 책임 상세

#### 0) 초반 계약 특정 전 단계 — 경량 상황 수용 및 누적 발화 합산 (`ContextGathering` + `IContractCatalogMatcher`)
- **목적**: 시작부터 보험 상품 선택을 강제하지 않고 이용자가 겪은 상황과 궁금한 점부터 편하게 말할 수 있게 한다(백서 5.1절).
- **처리 규칙**:
  - 계약(`contractGroupId`)이 아직 특정되지 않은 `ContextGathering` 구간에서는 켤 약관 패키지가 없으므로 무거운 `2-Stage`를 호출하지 않고, `IContractCatalogMatcher` 스캔 및 경량 단일 프롬프트(`stage0_context_gathering.md`)로 상황 요약을 받아 적으면서 가입 보험을 자연스럽게 질문한다.
  - **초반 누적 발화 합산 매칭**: 예컨대 1턴에 이용자가 상황(*"내시경 중 혹 제거"*)만 말하고 2턴에 보험명(*"KB실손이요"*)만 짧게 답해 처음으로 계약이 매칭될 때, 2턴 발화만 분석하면 1턴의 핵심 의료 단서가 누락된다. 따라서 **계약이 최초 특정되어 본 `2-Stage`가 첫 가동되는 턴에는 앞선 `ContextGathering` 구간의 모든 이용자 발화를 합산한 컨텍스트**로 `KeywordTagMatcher` 선매칭과 `Stage 1` 분석을 수행한다.

#### 0-B) Phase 1 기초 사실 선(先)수집 및 절대 면책 Fast-Track (`FactCollection`, `fact_collection_schema.json`)
- **목적**: 단답형 초반 발화(*"병원 다녀왔어" → "kb실손이야"*)에서 증상 파악 전 대량의 약관 조항과 체크리스트가 한꺼번에 열려 대화 품질이 떨어지는 현상을 방지하고, 큰 뼈대 사실(`CollectedFactSheet`)이 모인 뒤 정밀 약관 조회를 수행한다.
- **처리 규칙**:
  - `data/templates/<domainId>/fact_collection_schema.json`에 정의된 필수 기초 사실 3축(`causeAndCondition` + `causeAxis`, `visitType`, `treatmentsAndCost`)을 `stage1_fact_collection.md`로 **약관 원문 0개 상태**에서 가볍게 수집한다.
  - 3축이 모두 파악되면 추가 턴 없이 **동일 턴에 `ActiveExploration`으로 승격**한다. 승격 직후 정제된 `CollectedFacts` + `PositiveFactTags`(및 원 발화 KCD 코드)로 약관 조항 활성화(`Activate`) 및 정밀 시트 조립(`SheetComposer`)을 수행한 뒤, **조립된 정밀 시트와 특약 목록을 대상으로 `Stage 1 Analyzer` 1회 사전 스윕(Pre-fill)**을 실행해 Phase 1 누적 대화에서 이미 언급된 사실·특약·가입시기를 먼저 반영하고 C# 엔진을 재평가하여 중복 재질문을 원천 차단한다.
  - **여지없는 절대 면책 Fast-Track (`fastTrackExclusions`)**: `overseas_hospital_only`(외국 소재 의료기관 단독 청구) · `pure_cosmetic_only`(단순 외모개선 미용 단독) 등 예외 여지 없는 절대 면책이 감지되면 잔여 기초 질문과 사전 스윕을 모두 생략하고 즉시 Phase 2 원문 조회 → `ShortCircuitExcluded = true` → **질문 모드 없이 동일 턴 즉시 `FinalBriefing`으로 면책 근거를 안내**한다.

#### 1) Stage 1 — 2단 복합 태깅(1차 후보 힌트 → 2차 LLM 문맥 검수) 및 기존 시트 기입기 (`Analyzer` + `KeywordTagMatcher` + `ActiveMenuWhitelistGuard`)
- **목적**: 일상 자연어를 계약 메뉴판(`active_menu.json`) 내 표준 태그로 역매핑하고, **이미 상담 시트에 열려 있던 항목**에 대한 이용자의 답변 내용을 서술해 채운다.
- **처리 규칙**:
  - **1차 C# `KeywordTagMatcher.MatchUtteranceHints` (토큰 0원, 후보 힌트 제안)**: 계약 상품명 마스킹(`StripProductNames`) 후 `active_menu.json`의 어휘·순화어·KCD 질병코드를 매칭해 `LexicalTagHint(TagId, MatchedTerm, IsKcdCode)` 목록을 추출한다. 오탐률 0% KCD 코드는 결정론 확정하고, 일반 한국어 어휘는 시트에 바로 켜지 않고 하단 동적 User 메시지의 `[LEXICAL_CANDIDATE_HINTS]`로만 전달한다.
  - **2차 Stage 1 LLM 문맥 검수 & `tag_routing_examples.json`**: 정적 시스템 프롬프트에 `active_menu.json` 경량 메뉴와 도메인 공통 Few-shot 탐색 예시(`tag_routing_examples.json`)를 고정(KV 캐시 보존)하고, LLM이 1차 후보 힌트의 `matchedTerm`과 원문 문맥을 대조해 실제 해당하는 태그만 채택·동음이의어(`이상해서→상해`)·부정 발화(`주사 안 맞음`)는 기각하며, 힌트에 없는 일상 비유는 메뉴판에서 추가 선택한다.
  - **C# 화이트리스트 + 0-토큰 유일 별칭 구제 & `implies` 자동 확장**: `ActiveMenuWhitelistGuard`가 공식 `tagId` 및 `matcherTerms` 유일 별칭을 통과시키고 `implies` 상위 함의를 자동 합산하며, LLM이 채택한 세부 `matchedTerm`(상위 범용 `tagId` 제외)은 `sheet.ConfirmedMatchedTerms`에 누적 보존해 원문 직접 매칭 가점에 활용한다.

#### 2) 중간 단계 — C# 결정론적 엔진 (`DeterministicRuleEngine`, AI 호출 0회)
1. **3-Layer 책갈피 활성화 · 역할별 3버킷 문자 예산 슬롯 · 잡음 감점/세부 일치어 가점 · 복구형 특약 전제조건 · 깔때기형 Sticky 유지 (`ClauseActivationEngine` + `ScopePrerequisiteEvaluator`)**:
   - 업로드된 `normalization_rules.json`의 점수 가중치(`Layer 1·2·3` + LLM 검증 힌트 `LexicalMatchBoost` + 세부 `ConfirmedMatchedTerms` 원문 직접 매칭 `DirectTermInClauseBoost` - 미점화 `Layer 3` 면책 감점 `UnmatchedLayer3ExclusionPenalty` - `NotApplicable` 마감 전용 조항 감점 `NotApplicableFieldPenalty`)로 전 조항을 점수화한다.
   - **역할별 3버킷 최소 보장 예산 + 잔여 공유 (`SelectBucketedByCharBudget`)**: `MaxActiveClausesCharBudget`(기본 `16,000자`) 활성화 시 단순 조항 개수 컷 대신 **보장·정의·한도(`CoverageAndLimitMinChars`), 면책·예외 단서(`ExclusionMinChars`), 계약 특칙·절차(`ProcedureAndSpecialMinChars`)** 3개 역할 버킷의 최소 보장 예산을 독립 선배정하여 짧은 면책 호들이 슬롯을 과점하거나 예외·특칙 영역이 침범받는 문제를 차단하고, 미사용·잔여 예산은 공유 풀(`Shared Overflow`)로 합산해 고득점 순으로 유연 배분한다. (탐색 턴에서 Stage 2가 목차로부터 명시 요청한 `sheet.RequestedClauseIds`는 `StickyPin`과 동일하게 최우선 보호한다.)
   - **`SlotFocusRules` (외부 설정 기반 슬롯 과부하 방지)**: `normalization_rules.json`의 `slotFocusRules`가 활성화되면, ① 상호배타 축 그룹(`["상해", "질병"]`) 중 **단일 축만 확정된 경우** 반대 축 전용 조항(`Layer 1/2`)을 후보에서 배제(복합 상해+질병 시 양쪽 모두 유지)하고, ② 특화 담보 면책 게이트(`자기공명영상진단`→`MRI영상`, `3대비급여`→3대비급여 태그군) 미충족 시 해당 특화 면책 조항의 불필요한 진입을 차단한다.
   - **동점 구간 `ScopeId` 라운드로빈 공정 분배 (`OrderWithScopeFairTieBreak`)**: `(Score, HasNoUnmatchedLayer3)` 동점 구간에서 `ClauseId` 알파벳순 편중(`base`·`rider_non_severe` 우선, `rider_severe` 탈락)을 방지하기 위해 `ScopeId`별 라운드로빈 교차 선정을 수행한다.
   - **미질문 `OptionalRider` `Unknown` 방어 및 미확인(`Unknown`) 특약 `base::art4bis` 보호**: 이용자가 특약을 언급하지 않았고 직전 턴 질문 대상에도 없다면 선제적 `Unknown` 오염을 차단하며, 특약이 `NotSubscribed` 또는 `Unknown`으로 확정되어 비급여 담당 특약이 부재할 때는 필수 계약 라우팅 면책 조항(`base::art4bis`)을 자동 고정(Pin)해 Stage 2가 `[특약 가입 시]` vs `[특약 미가입 시]` 양쪽 분기를 원문 근거와 함께 안내할 수 있게 한다.
   - **배타 속성 강제 소거 배제 & 비파괴 특약 전제조건 동적 평가(`ScopePrerequisiteEvaluator`)**: 복합 청구(예: 급여+비급여 혼재, 입원+전후 통원 동시 발생)를 손실 없이 보존하기 위해 `입원↔통원`, `급여↔비급여` 등의 반대 축 강제 해제는 수행하지 않는다. 대신 `product_manifest.json`의 각 선택특약(`scopes[].prerequisites`)에 컴파일된 전제조건이 시트 확정 사실로 명백히 배제된 경우(예: `급여 단독` 확정 시 비급여 특약, `일반 질환` 확정으로 `field_severe_disease_status = NotApplicable` 시 중증 비급여 특약1)에는 시트의 `RiderStates` 원본(`Unasked` 등)을 절대 덮어쓰지 않고 해당 턴에만 일시 보류(Suppressed)하며, 추후 이용자가 번복(`Conflict`)하거나 비급여·중증 사실을 추가 언급하면 보류가 즉시 해제되어 조항과 가입 확인 질문이 자동 복구된다.
   - **깔때기형 Sticky 유지 (`excludeFromStickyPin` 범용 공유 칸 제외)**: 실제 면책이 감지된 `triggeredExclusionClauseIds`와 개별 구체 쟁점 항목(`excludeFromStickyPin == false`)의 원인 조항은 다음 턴에도 꺼지지 않도록 고정(Pin)하되, 거의 모든 조항이 매달리는 범용 공유 항목(`field_treatment_context`, `field_cost_category`, `field_contract_scope_or_special_exclusion`)으로 인한 무차별 전 조항 고정은 배제하여 초반 큰 분기 질문 이후 무관 조항들이 자연 교체되도록 한다.
   - **약관 논리 순서 정렬 주입**: 프롬프트에 주입할 활성 조항 목록은 단순 점수순이 아니라 **`Definition(용어정의) → Coverage(보장) → Limit(한도) → Exclusion(면책·단서)`** 순으로 정렬해 LLM의 약관 독해 일관성을 확보한다.
2. **핵심 토픽 조항 기반 최소 상담 시트 조립 (`SheetComposer`)**:
   - 변두리(공통 `Layer 2` 태그만으로 슬롯 끝에 걸린 조항) 때문에 이용자가 언급한 적 없는 시트 빈칸(수술·보조기 등)이 폭발하는 현상을 막기 위해, `Layer 1` 또는 `Layer 3` 토픽 태그가 실제 매칭된 핵심 조항(및 `isAlwaysOn`·순수 정의 조항)들의 `requiredFieldIds` 합집합만으로 `sheet_field_template.json`에서 최소 상담 시트를 동적 조립한다.
3. **가입시기(Diff) 및 특약(`Rider`) 지연 확인 스캔 (`VersionAndRiderScanner`)**:
   - **가입시기 지연 확인**: `versionResolutionState == Unresolved`일 때 활성 태그/조항이 `VersionDiffIndex`와 겹치면 `RequireVersionResolution` 플래그와 정확한 `boundaryDate`를 올린다(상대 시점 발화 `"작년"`, `"올해"` 등도 연도 구간 포함 여부를 안전하게 판별).
   - **특약 지연 확인**: 전제조건이 유효한 선택특약(`Rider`)의 실질 판별 조항(`Coverage`/`Exclusion`/`Limit`)이 ON 되었고 상태가 `Unasked`일 때만 `RequireRiderResolution` 플래그를 올린다.
4. **무질문 경계 쟁점 동적 동기화 (`Silent Issue Sync` — `governingFieldId` 연동)**:
   - 활성화된 조항에 `issuePatternIds`가 있으면 되묻는 질문 없이 `master_issue_template.json`에서 쟁점 본문과 서류 체크포인트를 읽어 `detectedIssues`에 등록하되, 해당 쟁점의 지배 시트 항목(`governingFieldId`, 예: 입원 적정성 쟁점의 `field_admission_stay_details`)이 `NotApplicable`로 닫히거나 원인 조항이 전제조건 배제로 비활성화되면 무관 쟁점을 즉시 정리한다(재오픈 시 자동 복구).
5. **모순 점검(`Conflict`), `Unknown` 즉시 패스 및 단서 보호형 결격 단락 평가 (`SheetRuleEvaluator`)**:
   - 기존 `Filled` 내용과 상충하는 발화는 덮어쓰지 않고 `Conflict`로 전환한다.
   - `"모름"` 응답은 중간 재요청 없이 즉시 `Unknown`으로 확정 기록한다.
   - 이미 `Filled`된 사실만으로 적용 대상 약관 전체에서 명백한 보상 제외 요건이 성립하면 `shortCircuitExcluded = true`로 즉시 `FinalBriefing`에 진입한다. 단, `exclusionMode == "ConditionalWithException"`(`"다만, ~는 보상"` 단서 포함) 조항은 예외 요건 항목까지 판별되기 전에는 조기 단락 평가를 발동하지 않는다.

#### 3) Stage 2 — 원문 ↔ 내부 탐색 뷰 분리(`ClauseContextProjector` + `PromptBlockComposer`) · 법령 사전 좌표 주입 및 무응답 방지 가드
- **원문 계층과 탐색·질문 턴 내부 참조 계층의 물리적 분리 (`ClauseContextProjector`)**:
  - **탐색·질문 턴 (`AskQuestion` / `ResolveConflict`, `EnableExplorationOutlineMode=true`)**: 모든 조항의 장문 DB 원문을 덤프하지 않고, ① 현재 `Pending`/`Conflict`/`proviso::*`·`Layer 3` 점화 면책·명시 요청 조항만 선별 전문(**`[EXPLORATION_FOCUS_CLAUSES]`**)으로 제공하고, ② 나머지 활성 조항은 내부 탐색 전용 경량 목차(**`[EXPLORATION_CLAUSE_INDEX]`**: `clauseId`·조항명·경로·역할·앞 100자 프리뷰)로 압축 전달하여 탐색 턴 입력 토큰을 대폭 절감한다. Stage 2가 목차에서 최종 판단에 필요한 조항을 발견하면 `requestedClauseIds`로 요청해 최종 브리핑 시 전문 로딩을 보장한다.
  - **최종 브리핑 턴 (`FinalBriefing`)**: 경량 목차 없이 DB 무변형 원문 전문만 투입하되, 단일 평면 배열 대신 **`[1-A. 보장·정의·한도 원문]` / `[1-B. 보상 제외(면책) 및 예외 단서 원문]` / `[1-C. 계약 특칙·절차 원문]`** 3개 물리 섹션으로 분리해 특칙 우선 적용 및 알릴의무·다수보험 인용 누락을 방지한다.
- **규칙 블록 동적 조립 및 외부 법령 사전 좌표 주입 (`PromptBlockComposer`, 1 공통 + 3 행동 모드 + `[REFERENCED_STATUTES]`)**:
  - 외부 `data/prompts/stage2/`의 **`00_common_rules.md`(공통 베이스)** 뒤에 이번 턴 C# 엔진이 확정한 단일 행동 모드 파일(`mode_questionize.md` / `mode_conflict.md` / `mode_final_briefing.md`) 1개만 동적으로 결합해 호출한다.
  - 판정 기준인 원문 블록(`clauses.json`), 인용 법령·시행령 해설 블록인 **`[REFERENCED_STATUTES]`**(탐색 턴에는 `FocusClauses` 기준 경량 주입, 최종 브리핑에는 전체 활성 조항 기준 주입), 그리고 보조 실무 맥락인 `[OPERATIONAL_CONTEXT_ISSUES]`(`detectedIssues`)를 물리적으로 분리해 주입한다.
- **시트 작성 및 면책 마킹 범위(`editableFieldIds`)**: Stage 2는 현재 `Pending` 항목과 신규 조립 항목뿐 아니라 **이번 턴에 Stage 1이 방금 갱신한 항목(`Conflict` 제외)** 에 대해서도 `[SOURCE_CLAUSES]` 원문과 대조하여 `triggersExclusion = true` 및 `triggeredExclusionClauseIds`를 마킹할 수 있다. 이를 통해 2턴 이후 답변으로 밝혀진 면책 사안에서도 단락 평가와 시트 `[면책감지]` 표기가 누락 없이 작동한다.
- **조기 브리핑 차단 시 무응답 데드락 원천 방지**: Stage 2가 성급히 `ReadyForBriefing`(`""`)을 반환했으나 C# 가드가 미해결 항목·특약 때문에 차단해 보정 재호출(`retryGuidance`)할 때는 `ReadyForBriefing` 및 빈 `responseMessage` 반환을 검증기에서 원천 거부하며, 최후 폴백 질문 생성기까지 이중 배치해 빈 문자열 출력 현상을 100% 차단한다.
- **단번에 조건 충족·결격 확정 시 단일 턴 즉시 브리핑 전환 (`ReadyForBriefing`)**:
  - 이용자가 첫 발화에서 모든 필요 사실이나 절대 면책 사유(예: *"KB실손이고 암 입원 중 간병인 비용 청구 되나요?"*)를 한 번에 말한 경우, `mode_questionize`로 진입한 Stage 2가 신규 조립 항목들을 채우고 나면 더 물어볼 `Pending`이 0개가 되거나 명백한 결격이 확정될 수 있다.
  - 이때 Stage 2는 억지 질문을 지어내지 않고 `nextAction: "ReadyForBriefing"`을 반환하며, C# `TurnOrchestrator`가 이를 감지한 즉시 **같은 턴 안에서 `mode_final_briefing` 블록으로 전환 호출하여 원문 주어 3축 `FinalBriefing`을 곧바로 출력**한다.
- **우선순위 행동 규칙 (`EngineDirectives` 순서 준수)**:
  1. `Conflict` 해소 질문 (`mode_conflict.md` — 앞뒤 답변이 명백히 모순될 때만 확인 질문 수행)
  2. **결격 단락 평가 또는 전 항목 종료**: 확정 사실만으로 명백한 보상 제외 사유에 해당하거나 모든 시트 항목이 종료 상태(`Filled` / `Unknown` / `NotApplicable`)에 도달하면 `mode_final_briefing.md`로 **백서 5.5절 기반 3축 `FinalBriefing` 생성**
  3. 지연 확인 및 빈칸 탐색 (`mode_questionize.md`): `RequireVersionResolution`(Diff 경계일 가입시기) → `RequireRiderResolution`(영향 특약 가입 여부) → 여전히 `Pending`인 최소 시트 항목 중 **이용자가 가장 답하기 쉬운 사실부터** 1~2개 `Questionize` 질문 생성

---

## 5. 예외 처리, 신뢰성 가드레일 및 최종 브리핑 구조

### 5.1 핵심 예외 시나리오 처리 규칙

| 예외 상황 | 처리 방식 |
| :--- | :--- |
| **부정·오인 표현 발화** (예: "비급여는 아니에요", "다친 게 아니라 이상해서", "주사는 안 맞고 약만 탔어요") | **2단계 하이브리드 태깅**: 1차로 C# `KeywordTagMatcher`가 발화에서 어휘 후보 힌트(`CandidateTagHints`)만 추출해 Stage 1 프롬프트에 제공하고, 2차로 Stage 1 LLM이 대화 전체 문맥과 `tag_routing_examples.json` 예시를 대조해 부정·비유·무관 표현 후보를 기각하고 실제 해당 태그만 확정. 이미 열린 조항의 비해당 시트 항목은 `NotApplicable`로 즉시 닫고 해당 태그에 감점(`notApplicableFieldPenalty`)을 적용. |
| **핵심 항목에 "모르겠어요" 응답** | 대화 도중 재차 확인을 요구하지 않고 **즉시 `Unknown`으로 시트에 기록 후 다음 질문으로 진행**.<br/>① 다른 확인 사실에서 결격(보상 제외)이 확정되면 `Unknown` 항목 확인 요청 자체를 생략(헛수고 방지).<br/>② 결격 사유가 없고 해당 `Unknown` 항목에서 보장 여부가 갈릴 때만(`Decisive Unknown`) 최종 브리핑에서 사실 여부에 따른 결과 차이를 서술하며 확인 안내. |
| **경계 사례(Edge Case) 감지** (예: 치료 목적성 경계, 실질 입원 인정 등) | 이용자에게 *"의사가 권유했나요, 본인이 요청했나요?"*처럼 되묻지 않음(백서 4.3절). 내부 시트 `detectedIssues`에 포착해 두었다가 최종 브리핑의 3번째 축에서 의무기록·서류 중심 가이던스로 안내. |
| **이용자가 앞서 한 말을 뒤집음 (`Conflict`)** | 앞뒤 답변이 명백히 모순되는 예외 상황이므로 기존 `recordedContent`를 덮어쓰지 않고 어느 쪽이 실제 사실인지 확인 후 반영. |
| **가입 시기 또는 특약 가입 여부를 모름** | 다중 판매기간 상품에서는 Stage 0 / Phase 1에서 가입시기를 최대 `Engine.MaxVersionQuestionTurns`(기본 1회)까지만 자연스럽게 확인한다. 이용자가 모른다고 답하거나 상한 도달 시 `Ambiguous`로 확정해 재추궁 없이 진행하되, 활성 조항이 `VersionDiffIndex` 개정 경계에 걸릴 경우 ① `PromptBlockComposer`가 면책 모드 변화 우선순위로 `[CROSS_VERSION_DIFF_WARNING]`을 최하단(Recency 위치)에 주입하고 ② `ResponseGuardrail`이 인용 조항의 이전 판매기간·세대 원문을 **`[가입시기(판매기간)별 약관 원문 차이 주의]`** 블록으로 100% 결정론적 비파괴 병기한다. 전 기간 공통 조항이면 불필요한 경계 유보 없이 즉시 안내한다. |
| **공시 계약서 범위 밖 가입시기 (`OutOfCatalogRange`)** | 이용자가 입력한 가입일이 해당 상품의 등록 판매기간 범위 밖이면(예: 2010년 가입, 판매 개시 이전), C# 엔진이 `versionResolutionState = OutOfCatalogRange`로 판정하고 `data/prompts/out_of_catalog_range.txt` 안내 문구를 출력한 뒤 **세션 대기 상태**로 유지한다(임의 타 세대 조항으로 오판·진행 금지). 이후 이용자가 올바른 가입시기를 정정 입력하면 해당 버전으로 즉시 복귀해 상담을 이어간다. |
| **브리핑 출력 후 미확인 정보 확보 (이어하기)** | 저장된 `sessionId`를 불러오거나 같은 창에서 추가 사실을 입력하면 `FinalBriefing` → `ActiveExploration`으로 복귀해 **해당 시트 항목·버전·특약만 증분 기입**하고 결론을 즉시 재계산. |
| **상품 자체가 DB에 없거나 미특정** | 원문 없는 임의 추측을 배제(백서 7.3절)하고, 현재 DB 지원 상품 목록 안내 또는 상품명 확인 요청. |

### 5.2 AI 출력 신뢰성 가드레일 (`ResponseGuardrail`)

1. **원문 근거(`ClauseId`) 실존 검증 및 원문 직접 출력**:
   - Stage 2가 인용한 `citedClauseIds`가 실제 이번 세션에서 ON 된 DB 조항 ID인지 C# 코드가 검증한다.
   - 최종 브리핑의 원문 인용 섹션은 LLM 생성 텍스트가 아니라, **지정된 `citedClauseIds`의 DB 원문 스트링을 C# 코드가 직접 결합해 출력**함으로써 원문 변형을 원천 차단한다. (세션 파일에는 ID만 저장해 이어하기 시 토큰 비대화를 막는다.)
2. **원문 귀속 어투 및 실무 맥락 경계 강제**:
   - Stage 2 시스템 프롬프트에 *"서비스가 심사관처럼 '지급됩니다/거절됩니다'라고 주관적 판정을 내리지 말고, 반드시 계약 원문을 주어로 '약관 제O조상 청구(보상) 대상으로 명시되어 있습니다 / 보상 제외 사유로 명시되어 있습니다' 형태로 서술할 것"* 및 *"보조 템플릿 내용을 원문에 없는 신규 제한 요건처럼 둔갑시키지 말 것"*을 강제한다.
3. **JSON 파싱 실패 자동 복구 (Ollama/경량 모델 대응)**:
   - 추론 블록(`<think>...</think>`) 및 코드펜스를 제거한 뒤 스키마를 검증하며, 실패 시 오류 사유를 첨부해 `Engine.MaxJsonRetryCount`만큼 자동 보정 재요청(Repair Retry)한다.
4. **면책 고지 (Disclaimer) 자동 결합**:
   - `FinalBriefing` 출력 시 `data/prompts/disclaimer.txt` 문구를 C# 코드 레벨에서 항상 결합한다.

### 5.3 최종 산출물(`FinalBriefing`) 구조 — 백서 5.5절 3축 반영

`FinalBriefing` 단계에서는 완성된 상담 시트를 바탕으로 아래 구조를 출력한다.

1. **[축 1] 원문 기준의 명확한 해당·제외 브리핑**
   - 상담 시트에 기입된 사실(`Filled`)과 원문 요건이 명확히 맞물리는 부분에 대해 **계약 원문을 주어로 선명하고 자신 있게 결론 제시** (*"말씀하신 상황은 약관 제O조상 보상 대상(또는 보상 제외 사유)으로 명시되어 있습니다"*).
   - 결격 단락 평가(`shortCircuitExcluded`)로 종료된 경우, 어떤 확정 사실이 제외 사유에 해당하는지 명확히 짚어주어 다른 미확인 서류를 떼는 헛수고를 막아준다.
2. **[축 2] 결정적 미확인·추가 확인 필요 사항 (`Decisive Unknown` — 해당 시에만 출력)**
   - 확정된 결격 사유가 없고, 이용자가 모른다고 답한 `Unknown` 항목(또는 가입시기·특약 미확인)에 따라 보장 여부가 실제로 갈리는 경우에만 출력한다.
   - ***"미확인된 [항목명]이 A인 경우 원문상 보상 대상에 해당하며, B인 경우 보상 제외 사유에 해당하므로 [확인 수단/서류]를 통해 확인이 필요합니다"*** 형태로 결과 분기와 확인 포인트를 구체적으로 서술한다.
3. **[축 3] 선별적 핵심 쟁점 및 행동 가이던스 (`detectedIssues` 포착 시에만 출력)**
   - 치료 목적성 경계나 실질 입원 인정 기준처럼 실무 심사상 다툼 소지가 포착된 항목에 **한해서만 선별적으로** 유보 안내를 덧붙이고, 청구 전 점검해야 할 객관적 기록(진료기록부·소견서·영수증 기재 사항)과 다음 행동을 안내한다.
4. **근거 약관 원문 인용** (DB 원문 텍스트 직접 출력 + 약관 계층/조항 번호/판매기간 명시)
5. **이어하기 안내 및 면책 고지** (*"추가로 확인하신 내용을 이어서 입력하시면 즉시 다시 판단해 드립니다"* + 외부 파일 면책 문구)

---

## 6. 외부 설정, 실시간 로그 창, 확장 경계 및 데이터 보호 고려사항

### 6.1 `appsettings.json` 구조 (하드코딩 완전 배제 및 공란 기본값 원칙)

URL, 모델 호출명, API 키는 코드나 기본 배포 설정에 특정 값을 미리 적어두지 않고 **빈 문자열(`""`)을 기본값으로 유지**하여 사용자가 직접 기입하거나 동일 경로의 `appsettings.Local.json`(존재 시 키 단위 자동 딥 머지) 또는 `"ENV:환경변수명"`으로 주입하도록 한다. 필수 연결값(`BaseUrl`, `ModelName`)이 비어 있으면 실행 시 채워야 할 설정 키 경로를 안내하고 정상 종료한다.

단일 모델 상주(`keep_alive`) 순차 호출을 기본으로 하되, `Stage0Override` / `Stage1Override` / `Stage2Override`를 통해 단계별 프롬프트 경로·샘플링 파라미터(및 필요 시 모델명)를 개별 덮어쓸 수 있다. `AdditionalParameters`는 특정 키 이름을 코드에 하드코딩하지 않고 설정에 기술된 임의의 평면·중첩 JSON 속성을 `/chat/completions` 요청 본문에 그대로 병합한다.

```json
{
  "Llm": {
    "Default": {
      "ProviderType": "OpenAiCompatible",
      "BaseUrl": "",
      "ModelName": "",
      "ApiKey": "",
      "TimeoutSeconds": 60,
      "SystemPromptPath": "data/prompts/chat_default.md",
      "AdditionalParameters": {
        "temperature": 0.2,
        "top_p": 0.9,
        "keep_alive": "30m"
      }
    },
    "Stage0Override": {
      "ModelName": null,
      "SystemPromptPath": "data/prompts/stage0_context_gathering.md",
      "AdditionalParameters": {
        "temperature": 0.2
      }
    },
    "Stage1Override": {
      "ModelName": null,
      "SystemPromptPath": "data/prompts/stage1_analyzer.md",
      "AdditionalParameters": {
        "temperature": 0.0
      }
    },
    "Stage2Override": {
      "ModelName": null,
      "SystemPromptPath": "data/prompts/stage2/00_common_rules.md",
      "AdditionalParameters": {
        "temperature": 0.3
      }
    }
  },
  "Engine": {
    "Stage2PromptsDirectory": "data/prompts/stage2",
    "EnableFactFirstPhase": true,
    "FactCollectionPromptPath": "data/prompts/stage1_fact_collection.md",
    "MaxActiveClauses": 24,
    "MaxActiveClausesCharBudget": 16000,
    "EnableBucketedSlotSelection": true,
    "SlotBucketBudgets": {
      "CoverageAndLimitMinChars": 6500,
      "ExclusionMinChars": 5500,
      "ProcedureAndSpecialMinChars": 2000
    },
    "EnableExplorationOutlineMode": true,
    "ExplorationOutlinePreviewChars": 100,
    "MaxActivatedClausesHardCap": 48,
    "MaxJsonRetryCount": 2,
    "RecentHistoryWindowTurns": 6,
    "EnableLazyVersionResolution": true,
    "EnableLazyRiderResolution": true,
    "EnableShortCircuitExclusion": true,
    "DefaultBaseVersionStrategy": "Latest",
    "DisclaimerPath": "data/prompts/disclaimer.txt",
    "OutOfCatalogRangePath": "data/prompts/out_of_catalog_range.txt",
    "MaxVersionQuestionTurns": 1
  },
  "Storage": {
    "Provider": "Json",
    "TemplatesRootPath": "data/templates",
    "PoliciesRootPath": "data/policies",
    "SessionsRootPath": "data/sessions",
    "SqliteConnectionString": "Data Source=data/interfacer.db"
  },
  "Diagnostics": {
    "Enabled": true,
    "LaunchInspectorWindow": true,
    "LaunchSheetWindow": true,
    "LogDirectory": "logs",
    "JsonlSubDirectory": "jsonl",
    "SheetLogSubDirectory": "sheet",
    "MaxRetainedLogFiles": 100,
    "LogFullLlmPayloads": true,
    "TurnSummaryMaxChars": 0
  }
}
```

> **보안 및 민감정보 고려**: `ApiKey`는 `"ENV:환경변수명"` 또는 비커밋 `appsettings.Local.json` 분리를 권장한다. 1차 로컬 검증 단계에서는 디버깅을 위해 `LogFullLlmPayloads: true` 및 로컬 세션 JSON 저장을 사용하되, 추후 실서비스 전환 시 비식별화·암호화·보존기간 만료 삭제 정책을 `ISessionRepository` 및 `IDiagnosticSink` 구현체 계층에서 적용할 수 있도록 경계를 분리해 둔다.

### 6.2 콘솔 채팅 창 & 별도 실시간 로그 창(`Inspector`) 연동 방식

- `InterFacer.Core`는 내부 이벤트 발생 시 `IDiagnosticSink.Emit(DiagnosticEvent)`만 호출한다.
- `JsonlDiagnosticSink`는 현재 세션의 이벤트(유저 발화, Stage 1 JSON, ON된 조항·점수, C#이 동적 조립한 시트 항목 변화, AI가 기입한 상담 시트 내용 전체, Diff/특약 지연 감지, 포착된 `detectedIssues`, 단락 평가 여부, Stage 2 JSON)를 `logs/inspector_<sessionId>.jsonl`에 실시간 Append 및 Flush 한다.
- `Diagnostics.LaunchInspectorWindow == true`이면 `InterFacer.Cli`가 시작 시 별도 콘솔 창으로 `InterFacer.Inspector.exe`를 실행해 실시간 상태를 출력하며, `false`로 설정하면 코드 변경 없이 즉시 순수 이용자용 채팅 프로그램으로 동작한다.

### 6.3 JSON → SQLite 무중단 전환 및 원문 공급 확장 전략

1. **JSON → SQLite 무중단 전환 (Repository 패턴)**:
   - 1차 개발·튜닝기에는 `Storage.Provider = "Json"`으로 `JsonPolicyRepository`, `JsonSessionRepository`를 사용하여 공통 템플릿(`data/templates/`)과 정규화된 계약 패키지(`data/policies/`)를 즉시 수정·검증한다.
   - 스키마가 확정된 2차 단계에서는 `SqlitePolicyRepository`, `SqliteSessionRepository` 및 JSON-to-SQLite 마이그레이션 명령만 추가하고 설정값을 `"Sqlite"`로 전환하여 **Core 엔진 수정 0줄**로 이관한다.
2. **향후 개별 사적 계약 도메인 확장 경계 (`IContractSourceProvider`)**:
   - 표준 약관 DB 매칭(`StandardPolicyDb`) 외에, 향후 근로·임대차 계약서처럼 사전 DB화가 불가능한 도메인으로 확장할 때는 문서 파싱 결과를 동일한 `clauses` + `metadata`(`requiredFieldIds` 포함) 인메모리 모델로 정규화해 공급하는 `AdHocDocumentSource` 구현체를 결합할 수 있도록 인터페이스를 열어둔다(백서 5.4절).

---

## 7. 1차 백엔드 검증(PoC) 구현 로드맵 및 미확정 경계

### 7.1 권장 단계별 구현 순서 (순차 검증 로드맵)

1. **Phase 1 — API 호출 인프라 & 기본 멀티턴 채팅 콘솔 구축**
   - C# 런타임 프로젝트(`Core`, `Infrastructure`, `Cli`, `Tests`) 구성 및 `IChatSessionService` 교체 경계 설정
   - 공란 기본값 `appsettings.json`(`appsettings.Local.json` 자동 병합 포함) 바인딩, `ConfigurableLlmClient`(`/chat/completions` 통신 · `<think>` 정제 · JSON 복구 재시도) 및 기본 멀티턴 콘솔 채팅 검증
2. **Phase 2 — 템플릿·계약 패키지 로더 & C# 결정론적 엔진 검증**
   - `JsonPolicyRepository`(`data/templates/` + `data/policies/` 로드), `ContractCatalogMatcher`, `ClauseActivationEngine`(배타 소거 배제 · Sticky 유지 · 논리 순서 정렬), `SheetComposer`(`requiredFieldIds` 단일 매핑 최소 시트 조립), `VersionAndRiderScanner`, `SheetRuleEvaluator` 단위 테스트 검증 (AI 호출 없이 순수 C# 검증)
3. **Phase 3 — 초반 매칭(`ContextGathering`) + 본 `2-Stage` 파이프라인 & `PromptBlockComposer` 통합**
   - 외부 프롬프트(`stage0_context_gathering.md`, `stage1_analyzer.md`, `stage2/` 1공통+3모드 블록, `disclaimer.txt`) 작성
   - `TurnOrchestrator`(초반 누적 발화 합산, `ReadyForBriefing` 단일 턴 브리핑 전환, 이어하기 재계산), `SessionStateMachine`, `ResponseGuardrail`, `JsonSessionRepository` 연결 및 시나리오 검증
4. **Phase 4 — 별도 실시간 관측 창(`InterFacer.Inspector`) 연동 및 E2E 시나리오 검증**
   - `JsonlDiagnosticSink` 및 `InterFacer.Inspector` 실시간 Tail 뷰어 연동 (`LaunchInspectorWindow` 옵션 제어)
   - 핵심 E2E 시나리오(일반 탐색, 부정 발화 `NotApplicable`, 지연 확인, 무질문 쟁점 가이던스, `Unknown` 패스 및 단서 보호형 단락 평가, 이어하기) 통합 점검
5. **Phase 5 — 구조 안정화 후 SQLite 전환 (후속 단계)**
   - 템플릿 및 메타데이터 스키마 확정 후 `SqliteRepository` 및 JSON-to-SQLite 임포터 추가

### 7.2 본 문서 범위 밖 미확정 및 심화 예정 항목 (TBD)

- **[동기화 완료] 약관 정규화 컴파일러 연동**: [policy_normalization.md](policy_normalization.md), `data/templates/insurance/sheet_field_template.json` 및 `InterFacer.Normalizer` 전체 파이프라인에 ① 런타임 `data/templates/` 공동 참조 명시, ② 배타 속성 강제 소거 완전 제거, ③ 조항별 `requiredFieldIds` 단일 매핑 자동 생성 및 검증 규칙 동기화 완료.
- **[TBD] 외부 인용 법령·시행령·고시 원문 참조 파이프라인**: `external_refs.json`에 기록된 법조문(예: 국민건강보험법, 의료급여법, 산정특례 고시 등)이 실제 상담 판별에 필요할 때 법령 원문을 조회·연동하는 후속 파이프라인은 추후 확장 단계에서 정의한다.
- **[TBD] 개인·민감정보 보호 및 데이터 처리 원칙**: 건강·병력·재무·계약 사실 등 민감정보의 최소 수집 범위, 비식별화 처리, 상담 시트 및 대화·진단 로그의 보존·암호화·폐기 기준은 실서비스 전환 전 별도 확정한다(백서 8장).
- **[TBD] 서비스용 UI, 사적 계약 문서 인식 및 도메인 규제 대응**: 웹/모바일 프론트엔드, 비표준 개별 계약서 입력 파이프라인, 보험업법·변호사법 등 관련 법규 및 면책 문구 법률 검토는 백엔드 검증 이후 단계에서 확정한다.
