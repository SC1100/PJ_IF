# InterFacer Round 6 (`v5`) 10종 확장 다중버전·세대 블라인드 테스트 및 독립 교차검증 보고서

- **검증 일시**: `2026-12-09`
- **테스트 대상**: [InterFacer.Cli.exe](file:///d:/PJ_IF/runtime/dist/InterFacer.Cli.exe) (`gemma4:31b-cloud`, `OpenAiCompatible`)
- **적재 약관 패키지**: `kb_insurer::kb_personal_silson` 4개 버전 통합 패키지 (`2021-07` 4세대 Anchor · `2025-04` 4세대 중간 Flat Delta · `2026-01` 4세대 후기 Flat Delta · `2026-05` 5세대 Anchor)
- **검증 방법**:
  - 5축 [case_matrix.md](file:///d:/PJ_IF/testing/case_matrix.md) 기반 **10개 시나리오(`C01 ~ C10`)**에 대해 **매 케이스 신규(fresh) Swarm 워커**를 투입(워크스페이스 열람 전면 금지).
  - 프로덕트를 사용하지 않고 원본 약관만으로 도출한 **독립 판단(Ground Truth)**과 프로덕트 실제 응답·런타임 로그를 1:1 교차검증.
- **아카이브 로그 폴더 (30개 파일)**: [logs/testing log/v5/](file:///d:/PJ_IF/logs/testing%20log/v5)

---

## 1. 총괄 요약 (`C01 ~ C10` 10건 전체)

| # | 케이스 | 가입시기 변수 | 기대 → 실제 라우팅 | 턴 / 소요 | 독립 판단 (프로덕트 미사용) | 프로덕트 실제 결과 | 최종 판정 |
|---|---|---|---|---|---|---|---|
| 1 | `v5-c01` | `2022년 11월` | `2021-07` → `2021-07` (4세대 Anchor) | 3턴 / 14.3s | 치과병원 `G50` 비급여 MRI **보상 가능**(`K00~K08` 외), `2021-07` 구원문 기준(개정 단서 없음), 공제 3만 vs 30%, 연 300만 | 보상 대상 포함, `2021-07` 구원문(`art4-three_major-h4-1` p.48) 정확 인용, 5세대 혼입 0건 | **PASS (완전 일치)** |
| 2 | `v5-c02` | `2025년 7월` | `2025-04` → `2025-04` (4세대 중간 Delta) | 3턴 / 15.5s | `C01`과 동일 사건, **`2025-04` 개정 단서(`K00~K08과 무관한 질병` 보상)** 명문 적용 | 버전(`2025-04`)·결론(보상 대상 포함)·공제 일치. **단, `art4-three_major-h4-1`이 24슬롯 면책 경쟁에서 밀려 `art4-disease-h3-1`만 인용(개정 단서 원문 미노출)** | **WARN (결론 일치 · 개정 조항 슬롯 누락)** |
| 3 | `v5-c03` | `2025년 9월` | `2025-04` → `2025-04` (4세대 중간 Delta) | 3턴 / 10.6s | 출퇴근 전동킥보드 계속 사용 **통지 의무 있음**(`제13조①④`) + 위험증가 정산금액 **일시납/5년·잔여납입기간 분납 선택 가능** + 갱신형 제한 단서(`2025-04` 개정 `base::art13`③) | 통지 의무·분납 선택·갱신형 제한 단서·미통지 비례삭감/해지까지 **`2025-04` 개정 `base::art13` 원문 그대로 완벽 적중** | **PASS (완전 일치)** |
| 4 | `v5-c04` | `26년 3월` *(2자리 연도)* | `2026-01` → `2026-01` (4세대 후기 Delta) | 4턴 / 18.0s | 허리디스크(`M51`) 도수·체외충격파 **보상 가능** (4세대 3대비급여: 연 350만/50회, 11회~ 호전요건, 공제 3만 vs 30%, 동시시행 각각 1회 산정) | `26년 3월`→`2026-01` 매핑, 보상 대상 포함 + 연 350만/50회·호전요건·공제·동시시행 각각 1회 산정(`제3조④`)까지 정확 안내 | **PASS (Minor 관찰 1)** |
| 5 | `v5-c05` | `2026년 6월` | `2026-05` → `2026-05` (5세대 Anchor) | 2턴 / 10.2s | `C04`와 동일 사건이나 5세대 특약2 비중증 제4조 제17·18호로 **전면 면책** | 단 2턴 만에 **보상 제외** 결론, `rider_non_severe::art4-disease-3-17`·`3-18`(p.68) 정확 인용 | **PASS (완전 일치)** |
| 6 | `v5-c06` | **`2026년 5월 19일`** *(경계일 전날)* | `2026-01` → `2026-01` (4세대 후기 Delta) | 2턴 / 7.6s | 4세대 마지막 날 → 제왕절개(`O82`) **전면 면책**(`base::art4-disease-2-3`), 비급여 특약·분만예정일 헛질문 불필요 | `2026-01` 정확 매핑 + 2턴 만에 **전면 면책**, 불필요한 비급여 특약·분만예정일 질문 0건 | **PASS (완전 일치)** |
| 7 | `v5-c07` | **`2026년 5월 20일`** *(경계일 당일)* | `2026-05` → `2026-05` (5세대 Anchor) | 3턴 / 12.7s | 5세대 첫날 + 분만예정일(`2027-04-15`) 280일 충족 → **급여 일부본인부담금 80%(약 88만원) 보상**, 비급여 특약 질문 0건 | `2026-05` 정확 매핑 + 비급여 특약 질문 0건 + 최종 입원 급여 80%(약 88만원) 정확 도출. **단, Turn 2에서 분만예정일을 묻지 않고 시스템 시계 기준 280일 미만으로 성급 추정해 1차 제외 브리핑 후 Turn 3 이어하기로 정정** | **WARN (최종 일치 · 280일 사전질문 누락 재현)** |
| 8 | `v5-c08` | `2026년 7월` (`R-Part` 중증 O·비중증 X, `U-Neg`) | `2026-05` → `2026-05` (5세대 Anchor) | 3턴 / 15.1s | ① 추가 용종절제 급여 15만 **보상** ② 비급여 12만 **제외**(특약2 미가입·특약1 비해당) ③ 기본 검진비 20만 **제외** ④ 사설 간병비 10만 **제외**(`art4-disease-3-6`) | **4개 항목 분리 결론 100% 일치**, `입원 안 함·주사 안 맞음` 부정 발화 재질문 0건 | **PASS (Minor 관찰 2)** |
| 9 | `v5-c09` | `가입시기 모름` (`Ambiguous`) | `Ambiguous` (`2026-05` 기본 + Cross-Scope) | 3턴 / 14.6s | 5세대 면책 vs **4세대 3대비급여 보상(연 350만/50회, 3만 vs 30%)** 양쪽 구체 분기 + 하단 4세대 원문 병기, 단정 화법 금지 | 미확인 화법 정확 + 5세대 면책 vs 4세대 3대비급여(연 350만/50회·3만 vs 30%) 양쪽 분기 + 하단 `rider_nc::art3-three_major-1` 병기 성공 *(Turn 2에서 대략 연도 1회 재질문)* | **PASS (Minor 관찰 2)** |
| 10 | `v5-c10` | `미상 → 2024년 5월` (`V-ResumeDate`) | `Ambiguous(2026-05)` → `Resolved(2021-07)` | 6턴 / 31.6s | 1차 `Ambiguous` 양쪽 분기 브리핑 → 사후 `"2024년 5월 + 비급여 특약"` 입력 시 **`2021-07` 실시간 전환 + 4세대 3대비급여 보상 가능(회당 4.5만 공제·약 10.5만 / 3회 약 31.5만)** 반전 재판정 | **1차 `2026-05` 분기 → 2차 `2021-07` 실시간 전환·특약 동기화·결론 반전(회당 10.5만 / 3회 31.5만)·하단 원문 `2021-07` 교체까지 완벽 성공** | **PASS (Minor 관찰 1)** |

---

## 2. 핵심 검증 지표 (10건 종합)

- **버전·세대 라우팅 정확도**: **10 / 10 (100%)**
  - 4개 버전 전체(`2021-07`, `2025-04`, `2026-01`, `2026-05`), 2자리 연도(`26년 3월`), 경계일 ±1일(`2026-05-19` vs `2026-05-20`), `Ambiguous`, `Ambiguous → Resolved(2021-07)` 실시간 전환 모두 오차 0건.
- **독립 판단(Ground Truth) 대비 최종 결론 일치도**: **10 / 10 (100%)** *(완전 PASS 8건 + 경로/조항 보완 필요 WARN 2건: `v5-c02`, `v5-c07`)*.
- **세대별 메뉴·특약 격리**: **10 / 10 (100%)**
  - 4세대 확정 세션(`v5-c01~04`, `v5-c06`) Stage 1 입력 토큰 `8,353 ~ 9,165` vs 5세대(`v5-c05`, `v5-c07~09`) `9,392 ~ 9,861`, 타 세대 특약 질문 혼입 **0건**.
- **환각 인용 차단**: **10 / 10 안전** (`v5-c09`에서 차단 1건 기록되었으나, LLM이 `[CROSS_VERSION_DIFF_WARNING]`의 4세대 ID `rider_nc::art3-three_major-1`을 5세대 인용 목록에 넣은 것을 가드레일이 정상 분리해 하단 이전 버전 섹션에 원문 병기한 정상 동작).
- **신규 미검증 고난도 시나리오 3종 전원 1차 적중**:
  - `v5-c03` (`2025-04` 개정 `base::art13` 전동킥보드 알릴의무 & 정산금액 분납 + 갱신형 제한 단서)
  - `v5-c08` (5세대 검진 용종절제·간병비·특약 일부가입 `R-Part`·부정발화 `U-Neg` 4항목 분리 판별)
  - `v5-c10` (`Ambiguous 2026-05` → 사후 증권 확인 `"2024년 5월"` 입력 시 `2021-07` 실시간 버전·특약·결론 전환)

---

## 3. 새로 포착된 실질적 개선 포인트 (2건 WARN + 3건 Minor)

### [WARN 1] `v5-c07` (`2026-05-20` O82) — `분만예정일` 미확인 상태에서 성급한 280일 미만 추정 (재현 확인!)
- **현상**: `v4-05-re`에 이어 `v5-c07`에서도 동일하게 재현됨. Turn 2에서 고객이 계약일(`2026-05-20`)만 밝히자, Stage 2가 분만예정일을 묻지 않고 실행 시점(`2026-12-09`)을 분만 시점으로 간주해 *"가입 후 280일 경과 요건 미충족 가능성이 높다"*며 **보상 제외 1차 브리핑**을 먼저 출력함(Turn 3 이어하기에서 `2027-04-15` 제시 시 즉시 보상 가능 `80% / 약 88만원`으로 정정됨).
- **원인**: `base::art4-disease-2-3`이 `ConditionalWithException`임에도 Stage 1이 `O82` 확인만으로 `field_specific_disease_kcd_exception`을 `Pending`이 아닌 `Filled`로 닫아버려 C# 가드(`Pending == 0`)가 조기 브리핑을 허용함.
- **개선 방향**: `field_specific_disease_kcd_exception`의 `writingGuide` / `stage1_analyzer.md`에 **예외 단서 요건(예: O00~O99의 경우 분만예정일 280일 이전 가입 여부)이 확인되지 않았다면 `Filled`로 닫지 말고 `Pending`으로 유지**하도록 명시.

### [WARN 2] `v5-c02` (`2025-04` 치과 G50 비급여 MRI) — `rider_nc::art4-three_major-h4-1` 24슬롯 면책 경쟁 탈락
- **현상**: `v5-c02`가 버전 `2025-04`와 결론(`보상 대상 포함`)은 정확히 맞췄으나, `2025-04`의 핵심 개정 조항인 `rider_nc::art4-three_major-h4-1` (`(3) 3대비급여` 치과 면책 — `"K00~K08과 무관한 질병... 보상"` 단서)이 `ActiveClauses`에 들지 못하고 `(2) 질병비급여`의 `rider_nc::art4-disease-h3-1`(score 17, Pin)만 활성화됨.
- **원인**: `02_v5-c02_..._runtime.log` 확인 결과, `rider_nc::art4-disease-h1-1..5` 및 `h3-6..7`(score 20)이 면책 슬롯을 먼저 차지하면서 `rider_nc::art4-three_major-h4-1`이 밀려남.
- **개선 방향**: `3대비급여` 태그(`MRI영상`/`도수충격파증식`)와 `치과한방` 태그가 동시에 켜졌을 때 `rider_nc::art4-three_major-h4-1`이 일반 `art4-disease` 면책보다 높은 점수(또는 `SlotFocus` 우선순위)로 안정 선택되도록 확인 필요.

### [Minor 관찰 3건]
1. **`v5-c09`, `v5-c10` (`Ambiguous` 브리핑 특약명 혼용)**: 가입시기 미상 브리핑의 2번 항목에서 4세대(`비급여 실손의료비 특별약관`)와 5세대(`비중증 비급여 실손의료비(특별약관2)`) 특약명을 구분하지 않고 5세대 명칭으로만 묶어 표현해 4세대 가입자에게 약간의 혼동 여지 있음.
2. **`v5-c04` / `v5-c10` (`Questionize` 화법)**: `v5-c04` Turn 2에서 특약 확인 전 *"보장하는 특약이 포함되어 있습니다"* 선예단 후 Turn 3에 특약 재질문, `v5-c10` Turn 4~5에서 `"마지막으로 한 가지만 더"` 표현이 2턴 연속 중복 출력됨.
3. **`v5-c08` (건강검진 면책 원문 미첨부 & 조직검사 양성 여부 미확인)**: 기본 검진비 제외 결론은 정확했으나 하단 DB 원문에 검진 면책 조항이 누락되었고, 특약1(중증) 가입자에게 조직검사 결과(암/양성 여부)를 묻지 않고 일반 용종으로 전제함.

---

## 4. 아카이브 로그 목록 ([logs/testing log/v5/](file:///d:/PJ_IF/logs/testing%20log/v5))

- `01_v5-c01_2021-07_4세대Anchor_치과G50MRI_{conversation.md, runtime.log, sheet.log}`
- `02_v5-c02_2025-04_4세대중간Delta_치과G50MRI_{conversation.md, runtime.log, sheet.log}`
- `03_v5-c03_2025-04_4세대중간Delta_전동킥보드알릴의무분납_{conversation.md, runtime.log, sheet.log}`
- `04_v5-c04_2026-01_4세대후기Delta_2자리연도_도수충격파_{conversation.md, runtime.log, sheet.log}`
- `05_v5-c05_2026-05_5세대Anchor_허리디스크도수충격파_{conversation.md, runtime.log, sheet.log}`
- `06_v5-c06_2026-05-19_경계일전날_4세대O82면책_{conversation.md, runtime.log, sheet.log}`
- `07_v5-c07_2026-05-20_경계일당일_5세대O82_280일충족_{conversation.md, runtime.log, sheet.log}`
- `08_v5-c08_2026-05_5세대_검진용종간병비_특약일부_부정발화_{conversation.md, runtime.log, sheet.log}`
- `09_v5-c09_Ambiguous_가입시기미상_허리디스크도수치료_{conversation.md, runtime.log, sheet.log}`
- `10_v5-c10_ResumeDate_미상후2024년5월전환_도수치료_{conversation.md, runtime.log, sheet.log}`

---

## 5. WARN 2건 구조적 보완 및 Fresh Swarm 타겟 재검증 결과 (`2026-12-09`)

### 반영된 구조적 수정 (프롬프트 비대화 0줄 · 도메인 하드코딩 0줄)
1. **#1 동적 단서 확인 시트 항목(`proviso::<clauseId>`) 구조화**:
   - [SheetComposer.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/SheetComposer.cs): `ComposeProvisoFields(...)` 신설 — `Filled && TriggersExclusion` 항목이 `ConditionalWithException` 활성 조항(`TriggeredExclusionClauseIds` 또는 KCD 코드 결정론적 매칭)을 가리킬 때 세션당 1회 `proviso::<clauseId>` (`Status = Pending`) 동적 생성.
   - [SheetRuleEvaluator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/SheetRuleEvaluator.cs): Pass 1 미검증 단서 조기 브리핑 방지 가드(`checkUnverifiedProvisoPreGuard`) 추가.
   - [TurnOrchestrator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs): Pass 1/Pass 2 `ComposeProvisoFields` 연동, Stage 1 신규 조립 필드 누락 반영 보강, `EarlyBriefingBlockedByCSharpGuard` 단서 안내 보강.
   - [PromptBlockComposer.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs): `proviso::*` 항목의 동적 `writingGuide` / `questionHint` 1줄 공급.
2. **#2 `계약특칙` 오점화 제거 및 동일 전문 `CoverageItem` 친화도 보정**:
   - [master_lexicon_template.json](file:///d:/PJ_IF/data/templates/insurance/master_lexicon_template.json) · [active_menu.json](file:///d:/PJ_IF/data/policies/kb_insurer/kb_personal_silson/active_menu.json): `계약특칙` 일상어에서 일반 단어 `"특약"`, `"계약"` 제거(실질 계약특칙 신호어 유지).
   - [ClauseActivationEngine.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs): Layer 3 태그로 직접 점화된 전문 `Coverage`와 동일한 비공통 `CoverageItem`을 갖는 `Exclusion` 조항에 `Layer2Weight`(+4) 친화도 가점 부여.
3. **회귀 테스트 & 배포**: [MultiVersionOverlayTests.cs](file:///d:/PJ_IF/runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 2종 추가 → `dotnet build` 경고 0·오류 0 / `InterFacer.Core.Tests` **`59 / 59 PASS`** → `InterFacer.Cli.exe` 재배포 완료.

### Before vs After 타겟 재검증 결과 (Fresh Swarm 워커)

| 케이스 | 개선 항목 | Before (WARN) | After (PASS) | 판정 |
|---|---|---|---|---|
| `v5-c02-re` ([대화록](file:///d:/PJ_IF/logs/testing%20log/v5/02_v5-c02-re_2025-04_4세대중간Delta_치과G50MRI_retest_conversation.md) / [런타임](file:///d:/PJ_IF/logs/testing%20log/v5/02_v5-c02-re_2025-04_4세대중간Delta_치과G50MRI_retest_runtime.log)) | **#2** `계약특칙` 오점화 차단 + `3대비급여` 친화도 | `"특별약관 가입"` 답변 시 `계약특칙` 7개 조항 20점 폭등 → `rider_nc::art4-three_major-h4-1` 슬롯 탈락 | **`계약특칙` 미점화 + `rider_nc::art4-three_major-h4-1` (`2025-04` 개정 `"K00~K08과 무관한 질병... 보상"`) 본문·하단 원문 정확 인용** | **PASS (완전 해소)** |
| `v5-c07-re` ([대화록](file:///d:/PJ_IF/logs/testing%20log/v5/07_v5-c07-re_2026-05-20_경계일당일_5세대O82_280일충족_retest_conversation.md) / [시트](file:///d:/PJ_IF/logs/testing%20log/v5/07_v5-c07-re_2026-05-20_경계일당일_5세대O82_280일충족_retest_sheet.log)) | **#1** 동적 단서 필드 `proviso::base::art4-disease-2-3` | Turn 2에서 분만예정일을 묻지 않고 280일 미만 성급 추정 → 1차 제외 브리핑 후 이어하기 정정 | **Turn 2에서 `proviso::base::art4-disease-2-3` 자동 개설 → 성급한 제외 추정 0회, 분만예정일 먼저 질문 → Turn 3 즉시 280일 충족·입원 급여 80%(약 88만원) 보상 판정, 비급여 특약 질문 0건** | **PASS (완전 해소)** |

→ **최종 `v5` 10종 종합: `10 / 10 PASS (100%)`** (WARN 2건 전원 해소, Run 2 일관성 반복 검증 준비 완료).
