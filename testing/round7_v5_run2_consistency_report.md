# InterFacer Round 7 (`v5` Run 2) `C01 ~ C10` 일관성 반복 검증 및 Run 1 대비 비교 분석 보고서

- **검증 일시**: `2026-12-09 ~ 2026-12-10`
- **테스트 대상**: [InterFacer.Cli.exe](file:///d:/PJ_IF/runtime/dist/InterFacer.Cli.exe) (`gemma4:31b-cloud`, `OpenAiCompatible`, **#1·#2 및 A·B·C 1단계 수정 반영 빌드**)
- **비교 기준선 (Run 1)**: [round6_v5_report.md](file:///d:/PJ_IF/testing/round6_v5_report.md) ([logs/testing log/v5/](file:///d:/PJ_IF/logs/testing%20log/v5))
- **Run 2 아카이브 (30개 파일)**: [logs/testing log/v5_run2/](file:///d:/PJ_IF/logs/testing%20log/v5_run2)
- **테스트 기준 매트릭스**: [case_matrix.md](file:///d:/PJ_IF/testing/case_matrix.md) 섹션 3-2-B (`C01 ~ C10` 고정 벤치마크, 매 케이스 신규 `fresh` 블라인드 Swarm 워커 투입, `C06`/`C07`은 정정된 5세대 경계일 `2026-05-05` / `2026-05-06` 적용)

---

## 1. Run 1 vs Run 2 1:1 종합 비교표 (`C01 ~ C10`)

| # | 케이스 | 가입시기 변수 | 라우팅 (Run 1 → Run 2) | 턴 / 소요 (Run 1 → Run 2, `ΔTurn`) | Run 1 판정 *(초기 → 재검증)* | Run 2 실제 결과 및 판정 | 변화 요약 |
|---|---|---|---|---|---|---|---|
| 1 | **`C01`** | `2022년 11월` | `2021-07` → **`2021-07`** | `3턴(14.3s)` → **`3턴(12.7s)`** (`0`) | **PASS** | **PASS** — `2021-07` 구원문(`art4-three_major-h4-1` p.48 포함 4조항), 보상 가능·공제 3만 vs 30%·연 300만 | **완전 일관** (`-1.6s`) |
| 2 | **`C02`** | `2025년 7월` | `2025-04` → **`2025-04`** | `3턴(15.5s)` → **`3턴(12.7s)`** (`0`) | **WARN** → PASS(`re`) | **PASS** — **`2025-04` 개정 단서(`rider_nc::art4-three_major-h4-1`, `"K00~K08과 무관한 질병... 보상"`) 본문·하단 원문 정확 적중** | **개선 확정 (Fix #2 회귀 없음)** |
| 3 | **`C03`** | `2025년 9월` | `2025-04` → **`2025-04`** | `3턴(10.6s)` → **`2턴(8.8s)`** (`-1`) | **PASS** | **PASS** — 2턴 만에 `2025-04` 개정 `base::art13` 통지의무·일시납/5년·잔여납입기간 분납·갱신형 단서 완벽 적중 | **개선 (`-1턴`, `-1.8s`)** |
| 4 | **`C04`** | `26년 3월` | `2026-01` → **`2026-01`** | `4턴(18.0s)` → **`4턴(16.8s)`** (`0`) | **PASS** *(Minor 1)* | **PASS** *(Minor 1)* — `26년 3월`→`2026-01` (`~2026-05-05`), 연 350만/50회·11회~ 호전·회당 10.5만×6회=63만·`art3-three_major-4` | **완전 일관** *(턴 순서 Minor 유지)* |
| 5 | **`C05`** | `2026년 6월` | `2026-05` → **`2026-05`** | `2턴(10.2s)` → **`2턴(10.8s)`** (`0`) | **PASS** | **PASS** — `2026-05` (`2026-05-06~현재`), 2턴 만에 `rider_non_severe::art4-disease-3-17`·`3-18` 전면 면책 | **완전 일관** (경계일 표기 최신화) |
| 6 | **`C06`** | **`2026년 5월 5일`** *(Run 1: 5/19)* | `2026-01` → **`2026-01`** | `2턴(7.6s)` → **`2턴(8.5s)`** (`0`) | **PASS** | **PASS *(신규 Minor/Bug 2 관찰)*** — `2026-05-05`→`2026-01` 2턴 전면 면책, **헛질문 0건**. 단, 시트 `"(비급여 언급 없음)"` 문구로 `rider_nc::art4-disease-h2-3` 원문 1건 과잉 병기 | **경계일 정정 검증 PASS + 신규 미세 버그 포착** |
| 7 | **`C07`** | **`2026년 5월 6일`** *(Run 1: 5/20)* | `2026-05` → **`2026-05`** | `3턴(12.7s)` → **`3턴(14.3s)`** (`0`) | **WARN** → PASS(`re`) | **FAIL/WARN (신규 구조 결함 Bug 1 포착)** — `2026-05-06`→`2026-05` 매핑·비급여 특약 헛질문 0건·최종 80%(약 88만원) 결론은 일치. **단, Turn 2에서 `Pass 1(FinalBriefing)` → `Pass 2(proviso::* 개설로 ActiveExploration 강등)` 시 `mode_questionize` 재호출 누락으로 원문/면책 없는 1차 제외 오판 텍스트가 그대로 출력됨** | **핵심 구조 결함(Bug 1) 발견!** |
| 8 | **`C08`** | `2026년 7월` | `2026-05` → **`2026-05`** | `3턴(15.1s)` → **`3턴(15.5s)`** (`0`) | **PASS** *(Minor 2)* | **PASS** *(Minor 2)* — 4항목 분리(급여 15만 보상 / 비급여 12만·검진 20만·간병비 10만 제외) 100% 일치, `입원·주사` 부정발화 재질문 0건 | **완전 일관** *(조직검사·검진 원문 Minor 유지)* |
| 9 | **`C09`** | `가입시기 모름` | `Ambiguous` → **`Ambiguous`** | `3턴(14.6s)` → **`3턴(13.7s)`** (`0`) | **PASS** *(Minor 2)* | **PASS** *(Minor 1)* — **가입시기 재질문 0회(개선)**, 미확인 화법 정확, `2026-05-06` 기준 5세대 면책 vs 4세대 3대비급여 보상 분기 + 하단 4세대 원문(`2026-01`) 병기 | **개선 (재질문 해소 · 경계일 정정 반영)** |
| 10 | **`C10`** | `미상 → 2024년 5월` | `2026-05→2021-07` → **`2026-05→2021-07`** | `6턴(31.6s)` → **`5턴(24.5s)`** (`-1`) | **PASS** *(Minor 1)* | **PASS** — 1차 `Ambiguous` 분기 → 2차 `2021-07` 실시간 전환·특약 동기화·보상 반전(회당 10.5만 / 3회 31.5만)·하단 원문 `2021-07` 전면 교체, 중복 멘트 0건 | **개선 (`-1턴`, `-7.1s`, 중복 멘트 해소)** |

---

## 2. 일관성 지표 요약 (Run 1 vs Run 2)

| 검증 항목 | Run 1 (초기) | Run 1 (재검증 후) | **Run 2 (금회)** | 일관성 판정 |
|---|---|---|---|---|
| **버전·세대 라우팅 정확도 (`L0`)** | `10 / 10 (100%)` | `10 / 10 (100%)` | **`10 / 10 (100%)`** | **완벽 일관** (신규 경계일 `05-05`/`05-06` 포함) |
| **독립 판단(Ground Truth) 최종 결론 일치** | `10 / 10 (100%)` | `10 / 10 (100%)` | **`10 / 10 (100%)`** | **완벽 일관** (`C07`은 3턴 이어하기 후 최종 일치) |
| **대화 경로·원문 포함 완전 PASS** | `8 / 10` *(WARN 2)* | `10 / 10` | **`9 / 10` *(WARN/결함 1: `C07`)*** | `C02` 개선 확정, `C07` 신규 레이스 조건 노출 |
| **세대별 메뉴·특약 격리** | `10 / 10 (100%)` | `10 / 10 (100%)` | **`10 / 10 (100%)`** | **완벽 일관** (타 세대 특약 질문 혼입 0건) |
| **환각 원문 인용 차단** | `10 / 10` 안전 | `10 / 10` 안전 | **`10 / 10` 안전** | `C09` 1건은 Cross-Scope 4세대 ID 정상 분리 |
| **총 턴 수 / 총 소요 시간 (`C01~C10` 합계)** | `32턴 / 146.2s` | — | **`30턴 / 138.3s`** | **`-2턴`, `-7.9s` 단축** (`ΔTurn` 전 케이스 `0` 또는 `-1`) |

---

## 3. 금회 개선 확정 사항 (Fix #2 · A · B · C 1단계 실증)

1. **Fix #2 (`계약특칙` 오점화 제거 + `CoverageItem` 친화도) — `C02` 재현성 100% 확정**:
   - Run 1 초기에 슬롯 경쟁 탈락으로 `WARN`이었던 `C02`(`2025-04` 치과 `G50` MRI)가 Run 2에서도 3턴 만에 `rider_nc::art4-three_major-h4-1` (`"K00~K08과 무관한 질병으로 인한 의료비는 제3조(보장종목별 보상내용)에 따라 보상합니다"`)을 본문·하단 원문에 정확히 인용.
   - `C01`(`2021-07` Anchor 구원문) vs `C02`(`2025-04` Flat Delta 개정문) A/B 대조가 완전히 안정화됨.
2. **Fix A (`KB개인실손의료비보험` → `"비보험"` 오발화 차단) — 100% 검증**:
   - `C06`, `C07` 첫 발화에 `"KB개인실손의료비보험"` 전체 상품명이 포함되었으나, 양 케이스 모두 `CumulativeTags`에 `비급여`가 단 한 번도 오발화하지 않음 (`입원, 외과처치, 급여, 질병, 한도공제연장, 임신출산불임`).
3. **Fix C 1단계 (5세대 경계일 `2026-05-06` 정정) — 전 케이스 일관 반영**:
   - `C06`(`2026-05-05` → `2026-01` 4세대, `2026-01-01 ~ 2026-05-05`), `C07`(`2026-05-06` → `2026-05` 5세대, `2026-05-06 ~ 현재`), `C04`·`C05`·`C08`·`C09`·`C10` 브리핑 및 가드레일 이전 버전 표기까지 `2026-05-05` / `2026-05-06`으로 오차 없이 동기화됨.
4. **응답 효율 및 화법 개선 (`C03`, `C09`, `C10`)**:
   - `C03`: `3턴 → 2턴`, `C10`: `6턴 → 5턴` (`"마지막으로 한 가지만 더"` 중복 멘트 해소), `C09`: 가입시기 모름 응답 후 재질문 0회로 안심 멘트 후 즉시 진행.

---

## 4. Run 2에서 새로 발견된 코드/로직 오류 2건 (수정 대상)

### [오류 1 — 높음] `r2-c07` Turn 2: `Pass 1(FinalBriefing)` → `Pass 2(proviso::* 개설 강등)` 시 `mode_questionize` 재호출 누락
- **증거 로그**: [07_r2-c07_..._runtime.log](file:///d:/PJ_IF/logs/testing%20log/v5_run2/07_r2-c07_2026-05-06_경계일당일_5세대O82_280일충족_runtime.log#L128-L169)
- **정확한 발생 경위**:
  1. Turn 2 Phase 1→2 승격 직후 `Stage1PromotionSweep`이 시트 8개 항목을 모두 `Filled`/`NotApplicable`로 선기입(`RemainingPendingFields: 0`). 이때 `triggersExclusion`은 Stage 2 담당이므로 아직 `false`.
  2. 따라서 Pass 1 `DetEngine` 시점에는 `proviso::base::art4-disease-2-3`이 아직 개설되지 않아 **`ActionMode = FinalBriefing`**으로 결정됨.
  3. Stage 2가 `mode_final_briefing`으로 실행되면서, **분만예정일을 묻지 않고 1차 제외 오판 브리핑(`### [약관 원문 기준 안내] ... 제외됩니다`)**을 생성함과 동시에 `field_specific_disease_kcd_exception.triggersExclusion = true`를 반환.
  4. 직후 Pass 2가 `triggersExclusion = true`를 감지해 `proviso::base::art4-disease-2-3`(`Pending`)을 개설하고 상태를 `ActiveExploration`으로 정상 강등(`FinalBriefing=False`, 원문/면책 미부착)했으나, **`TurnOrchestrator`가 이미 `mode_final_briefing`으로 만들어진 응답 텍스트를 버리고 `mode_questionize`로 재호출하는 분기가 없어** 원문/면책 없는 오판 텍스트가 그대로 이용자에게 노출됨.
- **참고 (`v5-c07-re`와 달랐던 이유)**: `v5-c07-re`에서는 Stage 1이 1개 항목을 `Pending`으로 남겨 Pass 1이 `AskQuestion`으로 진입했기 때문에 드러나지 않았고, Run 2에서 Stage 1이 8개를 모두 선기입하자 숨어 있던 상태 전이 빈틈이 정확히 포착됨.
- **구조적 해결 방향 (2중 안전장치)**:
  1. **선제 예방 (Pass 1 결정론적 KCD 감지)**: `SheetComposer.ComposeProvisoFields`가 `triggersExclusion == true`뿐 아니라, 활성 `ConditionalWithException` 조항의 `CodePatterns`와 확정된 사실(`RecordedContent` 또는 `CollectedFacts`)의 KCD 코드가 결정론적으로 매칭될 때(예: `O82` ∈ `O00~O99`) **Pass 1에서 즉시 `proviso::<clauseId>`를 개설**하여 `FinalBriefing` 오진입 자체를 원천 차단.
  2. **사후 안전망 (`TurnOrchestrator` 다운그레이드 보정)**: 만약 Pass 1이 `FinalBriefing`으로 들어갔는데 Stage 2 결과로 `proviso::*` 등 신규 `Pending` 항목이 개설되어 `ActiveExploration`으로 강등(`FinalBriefing → AskQuestion`)된 경우, 해당 턴에서 `mode_questionize`를 1회 재실행하여 브리핑 텍스트 대신 정확한 단서 확인 질문을 출력하도록 보정.

### [오류 2 — 중간] `r2-c06` Turn 2: `field_cost_category`의 `"비급여 언급 없음"` 문구가 `requireAnyTagWhenFieldFilled`를 무력화
- **증거 로그**: [06_r2-c06_..._runtime.log](file:///d:/PJ_IF/logs/testing%20log/v5_run2/06_r2-c06_2026-05-05_경계일전날_4세대O82면책_runtime.log#L133-L139) / [06_r2-c06_..._sheet.log](file:///d:/PJ_IF/logs/testing%20log/v5_run2/06_r2-c06_2026-05-05_경계일전날_4세대O82면책_sheet.log#L63-L64)
- **정확한 발생 경위**:
  - Fix A 덕분에 `CumulativeTags`에 `비급여`가 전혀 점화되지 않았음에도, Stage 1이 `field_cost_category`에 `"급여 본인부담금 110만원 발생 (비급여 언급 없음)"`이라고 괄호 부연설명을 기입함.
  - `ScopePrerequisiteEvaluator`에서 `keepActiveWhenFilledContainsAny` (`"비급여"`) 검사가 `requireAnyTagWhenFieldFilled`보다 먼저 실행되는데, `"비급여 언급 없음"`이 `negatedPhrasesToStrip` 목록에 없어 `"비급여"`가 살아남으며 **`requireAnyTagWhenFieldFilled` 보류가 우회됨** → `RequireRider: rider_non_covered` 발생 및 최종 브리핑에 불필요한 `rider_nc::art4-disease-h2-3` 원문 1건 과잉 병기 (`ShortCircuitExcluded` 덕분에 헛질문은 0건으로 방어됨).
- **구조적 해결 방향**:
  - `ScopePrerequisiteEvaluator`에서 `requireAnyTagWhenFieldFilled`가 설정되어 있고 시트에 `ActivatedTags`가 채워진 상태라면 **태그 축(`ActivatedTags`) 판단을 `keepActiveWhenFilledContainsAny` 문자열 검사보다 우선 적용**하거나(`field_severe_disease_status`의 `"해당 확인됨"` 같은 예/아니오 단답 예외만 보존), `keepActiveWhenFilledContainsAny`가 괄호 속 부정 설명(`"비급여 언급 없음"`, `"비급여 미언급"` 등)에 오발화하지 않도록 우선순위 구조를 정비.

---

## 5. Run 1과 동일하게 유지된 Minor 관찰 사항 (참고)

1. **`C08` (건강검진 용종절제 + `특약1 중증`만 가입)**: 4개 항목 결론과 부정발화(`입원·주사`) 무재질문은 Run 1·2 모두 100% 일치했으나, ① 조직검사 결과(암/양성 여부) 미확인 전제, ② 기본 건강검진비 면책 원문 미첨부 현상이 Run 1·2 동일하게 관찰됨.
2. **`C09` / `C10` (`Ambiguous` 가입시기 미상 특약명 표현)**: 본문 1번과 하단 원문은 4·5세대를 정확히 대조하나, 질문 단계 및 본문 2번에서는 최신 5세대 특약명(`비중증 비급여 실손의료비(특별약관2)`) 위주로 질문·표기하는 경향이 유지됨.
3. **`C04` (질문 순서)**: 2턴에서 횟수·비용을 먼저 물으며 `"보장받으실 수 있는 구조"`라 안내한 뒤 3턴에 특약 가입 여부를 확인하는 순서가 Run 1·2 동일하게 나타남.
4. **4세대 `<표1>` / `제2조` 원문 가독성 (`C01`, `C02`, `C04`, `C09`, `C10`)**: 4세대 약관 PDF에서 추출된 표 텍스트의 줄바꿈이 붙어 있어 하단 무변형 원문 가독성이 다소 떨어짐(본문 요약 정확도에는 영향 없음).

---

## 6. 아카이브 로그 목록 ([logs/testing log/v5_run2/](file:///d:/PJ_IF/logs/testing%20log/v5_run2) — 30개 파일)

- `01_r2-c01_2021-07_4세대Anchor_치과G50MRI_{conversation.md, runtime.log, sheet.log}`
- `02_r2-c02_2025-04_4세대중간Delta_치과G50MRI_{conversation.md, runtime.log, sheet.log}`
- `03_r2-c03_2025-04_4세대중간Delta_전동킥보드알릴의무분납_{conversation.md, runtime.log, sheet.log}`
- `04_r2-c04_2026-01_4세대후기Delta_2자리연도_도수충격파_{conversation.md, runtime.log, sheet.log}`
- `05_r2-c05_2026-05_5세대Anchor_허리디스크도수충격파_{conversation.md, runtime.log, sheet.log}`
- `06_r2-c06_2026-05-05_경계일전날_4세대O82면책_{conversation.md, runtime.log, sheet.log}`
- `07_r2-c07_2026-05-06_경계일당일_5세대O82_280일충족_{conversation.md, runtime.log, sheet.log}`
- `08_r2-c08_2026-05_5세대_검진용종간병비_특약일부_부정발화_{conversation.md, runtime.log, sheet.log}`
- `09_r2-c09_Ambiguous_가입시기미상_허리디스크도수치료_{conversation.md, runtime.log, sheet.log}`
- `10_r2-c10_ResumeDate_미상후2024년5월전환_도수치료_{conversation.md, runtime.log, sheet.log}`

---

## 7. 오류 2건 구조적 수정 및 Fresh Swarm 타겟 재검증 결과 (`2026-12-10`)

### 반영된 수정 내역
1. **오류 1 수정 (`proviso::*` Pass 1 선제 개설 + Pass 2 강등 보정)**:
   - [SheetComposer.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/SheetComposer.cs): `ComposeProvisoFields`가 `TriggersExclusion == false`인 Pass 1 단계에서도 `ConditionalWithException` 조항의 **KCD 범위 코드(`O00-O99`, `N96-N98`, `F04-F99`, `K00-K08` 등)**와 결정론적으로 일치하면 `proviso::<clauseId>`를 선제 개설(단일 예외코드 `G47.3`/`Q82.5` 오개설 차단).
   - [TurnOrchestrator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs): 비-KCD 단서 조항 등으로 Pass 1 `FinalBriefing`이 Pass 2에서 강등(`FinalBriefing → ActiveExploration`)된 경우 기존 브리핑 초안을 폐기하고 `mode_questionize`로 1회 보정 호출하는 `FinalBriefingDowngradedByPass2` 안전망 추가.
2. **오류 2 수정 (`tagAxisPriority` 설정 주입 기반 태그 축 우선 보류)**:
   - [PolicyRuntimeModels.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Models/PolicyRuntimeModels.cs), [PolicyPackageModels.cs](file:///d:/PJ_IF/compiler/src/InterFacer.Normalizer/Models/PolicyPackageModels.cs), [ContractMenuCompiler.cs](file:///d:/PJ_IF/compiler/src/InterFacer.Normalizer/Pipeline/ContractMenuCompiler.cs), [ScopePrerequisiteEvaluator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ScopePrerequisiteEvaluator.cs), [normalization_rules.json](file:///d:/PJ_IF/data/templates/insurance/normalization_rules.json), [product_manifest.json](file:///d:/PJ_IF/data/policies/kb_insurer/kb_personal_silson/product_manifest.json): `tagAxisPriority: true`인 전제조건(`비급여`, `건보미적용감면`)에서 활성 태그에 필수 태그가 없으면 LLM 괄호 부연(`"(비급여 언급 없음)"`)과 무관하게 즉시 보류(이전 턴 누적 태그 정정 폴백 보존).
3. **회귀 테스트 & 배포**: [MultiVersionOverlayTests.cs](file:///d:/PJ_IF/runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 회귀 테스트 2종 추가 → `dotnet build` 경고 0·오류 0 / `InterFacer.Core.Tests` **`64 / 64 PASS`** → `InterFacer.Cli.exe` 재배포 완료.

### Before vs After 타겟 재검증 결과 (Fresh Swarm 워커, 총 36개 아카이브 파일)

| 케이스 | 수정 항목 | Before (Run 2 초기) | After (재검증 PASS) | 판정 |
|---|---|---|---|---|
| `r2-c06-re` ([대화록](file:///d:/PJ_IF/logs/testing%20log/v5_run2/06_r2-c06-re_2026-05-05_경계일전날_4세대O82면책_retest_conversation.md) / [런타임](file:///d:/PJ_IF/logs/testing%20log/v5_run2/06_r2-c06-re_2026-05-05_경계일전날_4세대O82면책_retest_runtime.log)) | **오류 2** (`tagAxisPriority: true`) | `"(비급여 언급 없음)"` 우회로 `RequireRider: rider_non_covered` 및 `rider_nc::art4-disease-h2-3` 과잉 병기 | **Turn 2 Pass 1부터 `RequireRider: false` · `rider_nc::*` 0건, 보통약관 `base::art4-disease-2-3` 단독 인용 (2턴 완결)** | **PASS (완전 해소)** |
| `r2-c07-re` ([대화록](file:///d:/PJ_IF/logs/testing%20log/v5_run2/07_r2-c07-re_2026-05-06_경계일당일_5세대O82_280일충족_retest_conversation.md) / [런타임](file:///d:/PJ_IF/logs/testing%20log/v5_run2/07_r2-c07-re_2026-05-06_경계일당일_5세대O82_280일충족_retest_runtime.log)) | **오류 1** (Pass 1 KCD 범위 `proviso::*` + Pass 2 강등 보정) | Turn 2 Pass 1 `FinalBriefing` 진입 → Pass 2 강등 시 1차 제외 오판 텍스트 노출 | **Turn 2 Pass 1부터 `PendingFields: proviso::base::art4-disease-2-3` · `ActionMode: AskQuestion` · `RequireRider: false` → 성급한 제외 추정 0회, 분만예정일 먼저 질문 → Turn 3 즉시 약 344일/80%(약 88만원) 보상 판정** | **PASS (완전 해소)** |

→ **최종 `v5` Run 2 10종 종합: `10 / 10 PASS (100%)`** (Run 1 ↔ Run 2 **2회 연속 10/10 완전 일치** 달성).
