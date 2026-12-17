# InterFacer 1페이지 핵심 구조 지도 (Quick Map)

> **목적**: 며칠 쉬었다 돌아와도 **3분 안에 전체 흐름을 복구**할 수 있도록 핵심 파이프라인·파일·설정·트러블슈팅만 압축한 개인 참조 지도입니다.  
> *(상세 스키마·구현 명세는 [architecture.md](architecture.md), 컴파일러 상세는 [policy_normalization.md](policy_normalization.md) 참고)*

---

## 0. 한 줄 철학

**"C# 결정론적 엔진이 조항·시트·원문 무결성을 통제하고, LLM은 언어 이해(Stage 1)와 자연어 안내(Stage 2)만 맡는다."**

---

## 1. 한 턴이 돌아가는 5단계 흐름

```mermaid
flowchart TD
    U["사용자 발화 입력"] --> S0{"계약·가입시기 확정?"}
    S0 -- "미확정" --> ST0["Stage 0: 상품·가입시기 파악\n(범위 밖이면 OutOfCatalogRange 대기)"]
    S0 -- "확정" --> H1["1차 어휘 힌트 추출\n(KeywordTagMatcher · C# 0토큰)"]
    H1 --> S1["Stage 1 / Phase 1 (LLM)\n맥락 검증으로 태그 확정 + 상담 시트 기입"]
    S1 --> CE["C# 결정론적 엔진\n3-버킷 슬롯 선별(ClauseActivationEngine)\n+ 시트 동적 조립(SheetComposer)\n+ 개정차이·특약·단락 판정"]
    CE --> PRJ{"이번 턴 행동 모드?"}
    PRJ -- "질문·충돌 확인\n(AskQuestion / Conflict)" --> V_OUT["ClauseContextProjector\n탐색용 경량 목차 (약관명 + 100자 미리보기)"]
    PRJ -- "최종 안내\n(FinalBriefing)" --> V_FULL["ClauseContextProjector\n3분할 원문 ([1-A]보장 / [1-B]면책 / [1-C]절차)"]
    V_OUT --> S2["PromptBlockComposer -> Stage 2 (LLM)\n규칙 블록 조립 및 답변 생성"]
    V_FULL --> S2
    S2 --> GRD["ResponseGuardrail (C#)\n인용 ID 검증 + DB 원문 직접 결합\n+ 세대별 차이 주의 + 면책 고지"]
    GRD --> OUT["최종 응답 출력 + Inspector/Sheet 로그 기록"]
```

---

## 2. 이것만 알면 되는 핵심 7개 파일 (`runtime/src/InterFacer.Core/Engine/`)

| 순서 | 파일 | 한 줄 역할 (SRP) |
| :-: | :--- | :--- |
| 1 | [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs) | 한 턴의 지휘자. Stage 0 → Phase 1/Stage 1 → C# 엔진 → Stage 2 → 가드레일 전체 순서 제어 |
| 2 | [KeywordTagMatcher.cs](../runtime/src/InterFacer.Core/Engine/KeywordTagMatcher.cs) | 1차 어휘 후보 힌트 추출기. 발화에서 순화어·KCD·명사 후보만 골라 Stage 1 LLM에게 전달(직접 태그 ON 안 함) |
| 3 | [ClauseActivationEngine.cs](../runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs) | 조항 점수화 & **3-버킷 최저 보장 슬롯** 선별 (`CoverageAndLimit` / `Exclusion` / `ProcedureAndSpecial`, 글자수 예산 내 선별) |
| 4 | [ClauseContextProjector.cs](../runtime/src/InterFacer.Core/Engine/ClauseContextProjector.cs) | 모드별 조항 뷰 변환기. 탐색 턴엔 경량 목차(토큰 절감), `FinalBriefing` 턴엔 3분할 원문 전체 투입 |
| 5 | [SheetComposer.cs](../runtime/src/InterFacer.Core/Engine/SheetComposer.cs) | ON된 조항의 `requiredFieldIds` 합집합으로 최소 상담 시트를 C#으로 즉시 조립 (LLM 호출 0회) |
| 6 | [PromptBlockComposer.cs](../runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs) | 정적 프리픽스 고정 + 행동 모드별(`mode_questionize` / `mode_conflict` / `mode_final_briefing`) 프롬프트 조립 |
| 7 | [ResponseGuardrail.cs](../runtime/src/InterFacer.Core/Engine/ResponseGuardrail.cs) | LLM 출력 JSON 검증, 실존 `ClauseId` 대조, DB 무변형 원문·면책 고지·버전 차이 경고 비파괴 결합 |

> 보조 엔진: [SheetRuleEvaluator.cs](../runtime/src/InterFacer.Core/Engine/SheetRuleEvaluator.cs) (결격 단락·Conflict·Unknown 평가) / [VersionAndRiderScanner.cs](../runtime/src/InterFacer.Core/Engine/VersionAndRiderScanner.cs) (버전 Diff·특약 지연 스캔)

---

## 3. 데이터 & 설정 스위치 치트시트

### A. 주요 런타임 스위치 ([appsettings.json](../runtime/src/InterFacer.Cli/appsettings.json) → `Engine`)
| 키 | 기본값 | 역할 |
| :--- | :--- | :--- |
| `EnableFactFirstPhase` | `true` | 초반 1~2턴 기초 사실 우선 수집(Phase 1) 활성화 |
| `MaxActiveClauses` / `MaxActiveClausesCharBudget` | `24` / `16000` | 동시 활성 조항 수 및 총 글자수 예산 |
| `EnableBucketedSlotSelection` | `true` | 3-버킷 최저 보장 슬롯 활성화 (`Coverage 6500` / `Exclusion 5500` / `Procedure 2000`) |
| `EnableExplorationOutlineMode` | `true` | 탐색 턴 경량 목차 모드 (`ExplorationOutlinePreviewChars: 100`) |
| `MaxVersionQuestionTurns` | `1` | 가입시기 미확정 시 재질문 상한(초과 시 `Ambiguous`로 자동 진행) |
| `OutOfCatalogRangePath` | `data/prompts/out_of_catalog_range.txt` | 공시 판매기간 밖 가입일 입력 시 안내 문구 + 세션 대기 |

### B. 도메인 공통 템플릿 8종 (`data/templates/insurance/`)
| 파일 | 건드리는 시점 |
| :--- | :--- |
| `master_tag_template.json` | 3-Layer 표준 태그 추가/수정 |
| `master_lexicon_template.json` | 약관 신호어·일상어·순화어·KCD 코드 보강 |
| `sheet_field_template.json` | 상담 시트 질문 항목, `excludeFromStickyPin`, `requireActivatedFieldTag`, `suppressProvisoQuestion` |
| `master_issue_template.json` | 실무 심사 쟁점 안내 문구 및 서류 체크포인트 |
| `master_statute_template.json` | 약관 내 인용 법령·시행령·고시·별표 표준 매핑 |
| `normalization_rules.json` | 컴파일 선별 정책(`articleInclusionPolicy`), 런타임 점수·감점·가산(`scoring`), 스코프 선행 추론 |
| `fact_collection_schema.json` | Phase 1 필수 사실 및 즉시 종료(Fast-Track) 규칙 |
| `tag_routing_examples.json` | Stage 1 맥락 기반 2차 태그 확정용 few-shot 예시 (오탐 방지) |

### C. 프롬프트 (`data/prompts/`)
- `stage0_context_gathering.md` (초반 계약/시기 확인)
- `stage1_fact_collection.md` (Phase 1 사실 수집) / `stage1_analyzer.md` (본 탐색 태그·시트 분석)
- `stage2/00_common_rules.md` + `mode_questionize.md` / `mode_conflict.md` / `mode_final_briefing.md`
- `disclaimer.txt` (하단 면책 고지) / `out_of_catalog_range.txt` (공시 범위 밖 가입일 안내)

### D. 계약 패키지 구조 (`data/policies/kb_insurer/kb_personal_silson/`) — Star Flat Anchor + Delta
```text
product_manifest.json        # 전 버전 판매기간(effectiveFrom~To), 세대별 특약(scopeIds) 목록
active_menu.json             # 이 상품에 실제 등장하는 태그·어휘 전용 메뉴판
versions/
  ├── 2021-07/ (4세대 Anchor)   clauses.json (전문) + metadata.json + external_refs.json
  ├── 2025-04/ (4세대 Delta)    delta_clauses.json (2021-07 대비 변경분만!) + metadata.json
  ├── 2026-01/ (4세대 Delta)    delta_clauses.json (2021-07 대비 변경분만!) + metadata.json
  └── 2026-05/ (5세대 Anchor)   clauses.json (세대 교체로 스코프 변경 → 독립 Anchor) + metadata.json
```

---

## 4. 증상별 트러블슈팅 지도 ("이게 이상할 땐 어디를 보나?")

| 증상 | 먼저 열어볼 파일 (1~2개) |
| :--- | :--- |
| 엉뚱한 태그가 켜짐 (부정어·오인 단어) | `data/templates/insurance/tag_routing_examples.json`, `data/prompts/stage1_analyzer.md` |
| 꼭 필요한 면책/절차 조항이 슬롯에서 밀림 | `ClauseActivationEngine.cs`, `appsettings.json` (`SlotBucketBudgets`), `normalization_rules.json` (`scoring`) |
| 엉뚱한 질문을 하거나 이미 답한 걸 또 물음 | `data/prompts/stage2/mode_questionize.md`, `data/templates/insurance/sheet_field_template.json` |
| 가입시기를 계속 되묻거나 잘못된 세대로 판정 | `TurnOrchestrator.cs` (버전 판정/상한), `data/policies/.../product_manifest.json` |
| 최종 브리핑 말투·구성·근거 조항 누락 | `data/prompts/stage2/mode_final_briefing.md`, `ClauseContextProjector.cs`, `ResponseGuardrail.cs` |
| 탐색 턴 토큰이 너무 많음 | `ClauseContextProjector.cs`, `appsettings.json` (`EnableExplorationOutlineMode`, `ExplorationOutlinePreviewChars`) |
| LLM이 JSON을 깨먹거나 `<think>`가 섞여 나옴 | `LlmOutputSanitizer.cs`, `ConfigurableLlmClient.cs`, `appsettings.json` (`MaxJsonRetryCount`) |
| 새 PDF 약관 컴파일 시 `[태그 누락]` / `ExitCode: 2` | `compiler/COMPILE_PROMPT.md` (Step 4), `data/templates/insurance/master_lexicon_template.json` |

---

## 5. 자주 쓰는 복붙 명령어 (PowerShell · `d:\PJ_IF`)

```powershell
# 1. 전체 솔루션(런타임 + API + 컴파일러) 빌드 및 단위·통합 테스트 실행 (Core 79 + Api 6)
dotnet build d:\PJ_IF\InterFacer.sln -m:1 --disable-build-servers; if ($LASTEXITCODE -eq 0) { dotnet test d:\PJ_IF\InterFacer.sln --no-build }

# 2. 웹 백엔드 + 프론트엔드 원클릭 실행 (더블클릭: d:\PJ_IF\start_web.bat)
.\start_web.ps1

# 3. 개별 실행 — 백엔드 API (http://localhost:5080) / 프론트엔드 (http://localhost:5173)
dotnet run --project d:\PJ_IF\runtime\src\InterFacer.Api\InterFacer.Api.csproj
Set-Location d:\PJ_IF\web; npm run dev

# 4. 단일 실행파일(InterFacer.Cli.exe) 배포 갱신 (runtime/dist/)
dotnet publish d:\PJ_IF\runtime\src\InterFacer.Cli\InterFacer.Cli.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o d:\PJ_IF\runtime\dist

# 5. 신규 약관/버전 컴파일 (사전 브리핑·발췌는 compiler/COMPILE_PROMPT.md 루틴 참조)
dotnet run --project d:\PJ_IF\compiler\src\InterFacer.Normalizer\InterFacer.Normalizer.csproj -- <대상_appsettings_경로>
```
