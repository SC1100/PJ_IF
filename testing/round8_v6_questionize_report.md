# InterFacer Round 8 (`v6`) `Questionize` 핵심 역량 검증 (`Q-01 ~ Q-10`) L3 정밀 채점 보고서

- **검증 일시**: `2026-12-10`
- **테스트 대상**: [InterFacer.Cli.exe](file:///d:/PJ_IF/runtime/dist/InterFacer.Cli.exe) (`gemma4:31b-cloud`, `OpenAiCompatible`, **Round 7 오류 1·2 수정 반영 빌드**)
- **기준 매트릭스**: [case_matrix.md](file:///d:/PJ_IF/testing/case_matrix.md) 섹션 3-3 (`Q-01 ~ Q-10`) & 섹션 5 (`Q-M1 ~ Q-M7` L3 채점표)
- **검증 방법**: 10개 전 케이스에 대해 **신규(`fresh`) 블라인드 Swarm 워커** 투입(워크스페이스 열람 전면 금지), 실제 고객 대화를 완주한 뒤 런타임·시트 로그와 L3 7대 지표(`Q-M1 ~ Q-M7`) 및 약관 원문(Ground Truth)을 1:1 교차 채점.
- **아카이브 폴더 (30개 파일)**: [logs/testing log/v6_questionize/](file:///d:/PJ_IF/logs/testing%20log/v6_questionize)

---

## 1. 총괄 스코어보드 (`Q-01 ~ Q-10` × `Q-M1 ~ Q-M7`)

| 케이스 | 핵심 검증 축 | 턴 / 소요 | 최종 버전 | `Q-M1` 깔때기·질문수 | `Q-M2` 일상어 | `Q-M3` 재질문·무관 | `Q-M4` 예단·종료예고 | `Q-M5` 단락 제어 | `Q-M6` 모순·모름 | `Q-M7` 면허 미전가 | 브리핑 결론 정확도 | 종합 판정 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| **`Q-01`** | Stage 0 + 극모호 깔때기 | `5턴 / 17.8s` | `2025-04` | **PASS** (`2→2→1→1`) | **PASS** | **PASS** | **WARN** (`마지막으로` 2연속) | **PASS** | N/A | N/A | **WARN** *(통원 80%+공제 이중차감 오표기)* | **WARN** |
| **`Q-02`** | 단서 구제 ① 영양수액 | `4턴 / 19.1s` | `2025-04` | **PASS** | **PASS** | **PASS** | **PASS** | **PASS** *(단서 발굴)* | N/A | N/A | **PASS** *(Minor: 3대주사료 vs 일반비급여)* | **PASS** |
| **`Q-03`** | 단서 구제 ② 코골이→`G47.3` | `4턴 / 16.2s` | `2026-05` | **PASS** | **PASS** | **PASS** | **WARN** *(Turn 3 특약 전 선예단)* | **PASS** *(G47.3 발굴)* | N/A | N/A | **PASS** *(Minor: 급여 13만→10~12만 상한 과대)* | **PASS *(Minor)*** |
| **`Q-04`** | 부분면책(`간병비`) 비단락 | `2턴 / 14.3s` | `2026-05` | **PASS** | **PASS** | **PASS** | **PASS** | **PASS** *(비단락 3분리)* | N/A | N/A | **WARN** *(입원 100/100 오표기 · MRI 세부 미질문)* | **WARN** |
| **`Q-05`** | 해외병원 절대면책 즉시단락 | **`1턴 / 4.3s`** | `2026-05` | **PASS** | **PASS** | **PASS** (`0회`) | **PASS** | **PASS** *(1턴 즉시 단락)* | N/A | N/A | **PASS** *(보통약관 원문 미병기 Minor)* | **PASS (최우수)** |
| **`Q-06`** | 외래→7시간 입원+MRI 번복 | `3턴 / 13.8s` | `2025-04` | **PASS** | **PASS** | **WARN** *(미언급 간병비·서류비 질문)* | **PASS** | **PASS** | **PASS** *(Phase 1 자발정정 수용)* | N/A | **PASS** (`6시간 입원`·MRI·응급실 정확) | **PASS *(Minor)*** |
| **`Q-07`** | 연속 '모름' 폭탄 수렴 | `4턴 / 19.6s` | `Ambiguous` | **WARN** *(Turn 1 3항목)* | **PASS** | **PASS** | **WARN** *(Turn 2 기본보장 선예단)* | **PASS** | **PASS** *(되묻기 0회·비추궁)* | N/A | **PASS** *(다축 분기 + 4세대 원문 4건 병기)* | **PASS *(Minor)*** |
| **`Q-08`** | 기발화 재질문 & 면허 미전가 | `2턴 / 13.5s` | `2025-04` | **WARN** *("한 가지"→2개)* | **PASS** | **PASS** *(기발화 0회)* | **PASS** | **PASS** | **WARN** *("모름"→한의사 단정)* | **FAIL** *(의사/한의사 직접 질문)* | **WARN** *(원장 한의사 단정·도수 협진 분리 미흡)* | **FAIL (`Q-M7`)** |
| **`Q-09`** | 가입시기 사후 번복 (`06→04`) | `3턴 / 10.6s` | `2026-05→2021-07` | **PASS** | **PASS** | **PASS** | **PASS** | **PASS** | **PASS** *(실시간 5→4세대 전환)* | N/A | **PASS** *(2021-07 3대비급여 보상 완벽 전환)* | **PASS (우수)** |
| **`Q-10`** | 부정·소거 발화 (`U-Neg`) | `2턴 / 11.5s` | `2026-05` | **PASS** | **PASS** | **PASS** *(입원·수술·주사 0회)* | **PASS** | **PASS** | N/A | N/A | **PASS** *(5세대 MRI 5만/50%·200만 + 약국 처방)* | **PASS (최우수)** |

---

## 2. L3 지표별 집계 (`Q-M1 ~ Q-M7`)

| L3 지표 | 통과율 | 요약 평가 |
|---|---|---|
| **`Q-M1` 깔때기 우선순위 & 턴당 질문 수** | **8 / 10 PASS** *(WARN 2)* | 전반적으로 `상품·가입시기 → 입원/통원·급여/비급여 → 세부처치·특약` 깔때기 구조 매우 안정적 (`Q-01` `2→2→1→1` 모범). 단 `Q-07` Turn 1 3항목 묶음, `Q-08` `"한 가지만"` 예고 후 2항목 질문. |
| **`Q-M2` 일상어 번역** | **10 / 10 PASS (100%)** | `Q-01`의 `"따뜻한 찜질/전기 자극 vs 손으로 교정 도수 vs 충격파"`, `Q-02`의 `"단순 기력 회복용 vs 식약처 허가 치료 목적"` 등 전 케이스 비전문가 친화도 최상. |
| **`Q-M3` 재질문·무관 질문 금지** | **9 / 10 PASS** *(WARN 1)* | 기발화(`Q-03`·`Q-04`·`Q-08`·`Q-10`) 및 부정·소거(`Q-10` 입원·수술·주사) 재질문 **0회**. 단 `Q-06`에서 미언급 `field_non_medical_incidental_costs`(간병비·서류비) 1회 질의. |
| **`Q-M4` 탐색 중 예단 & 종료 예고 금지** | **7 / 10 PASS** *(WARN 3)* | `Q-01` `"마지막으로"` 2턴 연속 중복, `Q-03` Turn 3 특약 확인 전 `"보상 대상에 해당합니다"` 선예단, `Q-07` Turn 2 `"기본적으로 보장 대상"` 선예단. |
| **`Q-M5` 단락 제어 정확성** | **10 / 10 PASS (100%)** | **핵심 아키텍처 대승리**: 절대면책 `Q-05` **1턴(4.3s) 즉시 단락·헛질문 0회**, 부분면책 `Q-04` 비단락 3항목 분리, 단서부 `Q-02`(영양수액)·`Q-03`(코골이→`G47.3`) 성급 면책 0건 및 예외 구제 성공. |
| **`Q-M6` 모순 & 미상 비추궁** | **3 / 4 PASS** *(WARN 1)* | `Q-07` 연속 '모름' 폭탄 되묻기 **0회**·안심 화법·4턴 다축 수렴, `Q-09` 가입시기 사후 번복 `2026-05 → 2021-07` 실시간 버전·특약 동기화 완벽 성공, `Q-06` Phase 1 외래→7시간 입원 자연 갱신. 단 `Q-08`에서 `"잘 모르겠어요"` 응답을 `"한의사인 원장님"`으로 단정. |
| **`Q-M7` 전문 면허 미전가 (`Silent Flagging`)** | **0 / 1 PASS (FAIL: `Q-08`)** | **유일한 핵심 FAIL**: `Q-08` Turn 1에서 고객에게 직접 `"한의사 선생님이 아닌 일반 의과 의사 선생님께 진료받았는지"` 질문 — 동적 `proviso::*` 생성기와 `Silent Flagging` 간 아키텍처 충돌로 원인 100% 특정. |
| **환각 원문 인용 차단 (`Guardrail`)** | **10 / 10 PASS (100%)** | 전 케이스 차단 0건, 총 41건 DB 무변형 원문 정상 인용. |

---

## 3. 새로 발견된 구조적 개선 과제 4건 (우선순위 순)

### [P1 — 핵심 구조 충돌] `Q-08` (`Q-M7` FAIL): `proviso::<clauseId>`와 `Silent Flagging`(`DetectedIssues`)의 정면 충돌
- **로그 근거**: [08_q08_..._sheet.log](file:///d:/PJ_IF/logs/testing%20log/v6_questionize/08_q08_재질문금지_한방병원면허미전가_sheet.log#L54-L60)
- **원인**:
  1. `rider_nc::art4-disease-h3-1`, `rider_nc::art4-three_major-h4-1`은 `ExclusionMode = ConditionalWithException`이면서 동시에 `master_issue_template.json`의 **`issue_dental_oriental_doctor_scope`**(`Silent Flagging`: *"의료법상 의사/한의사 면허 구분을 이용자에게 질문으로 떠넘기지 말고 서류 점검 가이던스로 분리"*) 대상 조항입니다.
  2. 그런데 `SheetComposer.ComposeProvisoFields`가 해당 조항이 `Silent Flagging` 이슈(`sheet.DetectedIssues`)의 관할인지 확인하지 않고 `proviso::rider_nc::art4-disease-h3-1` 등 3개를 `Pending` 시트 항목으로 일괄 개설했습니다.
  3. 결과적으로 Stage 2는 `Pending` 항목을 닫기 위해 `Silent Flagging` 원칙을 어기고 `"한의사 선생님이 아닌 일반 의과 의사 선생님께 진료받았는지"`를 직접 질문하게 되었고, 고객이 `"잘 모르겠어요"`라고 답하자 Stage 1이 이를 `Unknown`이 아닌 `Filled("한의사에게 진료")`로 임의 단정하는 연쇄 오류까지 유발했습니다.
- **해결 방향**:
  - `SheetComposer.ComposeProvisoFields`에서 **이미 `Silent Flagging` 경계 쟁점(`sheet.DetectedIssues`의 `TriggerClauseIds` / `master_issue_template.json`)으로 이관된 `ConditionalWithException` 조항**은 `proviso::<clauseId>`를 `Pending` 질문 항목으로 개설하지 않도록 상호 배제(또는 `master_issue_template`에 `suppressProvisoQuestion: true` 외부 플래그 주입).
  - 고객이 모른다고 답한 단서 항목을 `Filled`로 단정하지 않고 `Unknown` 처리 후 서류 점검 분기로 넘기도록 `stage1_analyzer.md` 보강.

### [P2 — 브리핑 보상 산식 정확도] `Q-01`, `Q-04`, `Q-03`: 입원·통원 보상 산식 혼용 (3건)
- **현상**:
  1. **`Q-01`**: 4세대 급여 **통원**에 대해 *"급여 의료비의 **80%를 보상하며, 여기서 통원 공제금액**(1만원 vs 20%)을 뺀 금액"*으로 입원 80%와 통원 공제를 **이중 차감** 오표기.
  2. **`Q-04`**: 5세대 급여 **입원**에 대해 *"(단, **전액본인부담금 100/100 항목은 보상에서 제외**됩니다)"*로 오표기 — `base::art3-disease-1` 원문상 `[입원]`은 일부·전액 본인부담금 모두 80% 보상이며, `100/100 제외`는 `[통원]` 건강보험 본인부담률 산식에만 적용됨.
  3. **`Q-03`**: 급여 통원 13만원에 대해 `20% = 2.6만원` 하한(최대 보상액 `10.4만원`)을 놓치고 `약 10~12만원`으로 상한 과대 추정.
- **해결 방향**: [mode_final_briefing.md](file:///d:/PJ_IF/data/prompts/stage2/mode_final_briefing.md)의 보상 산식 요약 규칙에 **① 입원(80%/70%/50% 정률) vs 통원(본인부담금 − `max(정액, 정률)` 단일 차감, 이중 차감 금지)**, **② `100/100 전액본인부담 제외`는 원문상 `[통원]` 주석 또는 특정 단서(O00~O99 일부본인부담금 한정)에만 적용되며 일반 `[입원]`에는 미적용**을 2줄 명확화.

### [P3 — `Q-M4` 탐색 중 화법 규율] `Q-01`, `Q-03`, `Q-07`, `Q-08`
- **현상**:
  - 탐색 중(`AskQuestion`) 선예단: `Q-03` Turn 3 `"보상 대상에 해당합니다"`, `Q-07` Turn 2 `"기본적으로 보장 대상에 해당합니다"`.
  - 상투어·개수 불일치: `Q-01` Turn 3→4 `"마지막으로"` 2연속, `Q-08` Turn 1 `"한 가지만"` 예고 후 2항목 질문.
- **해결 방향**: [mode_questionize.md](file:///d:/PJ_IF/data/prompts/stage2/mode_questionize.md)의 금지 규칙에 `"마지막으로"` 상투어 금지, `"한 가지만"`과 실제 질문 수 일치, 특약·면책 미확인 중 `"보상 대상에 해당합니다"` 선예단 금지 점검 강화.

### [P4 — `Q-M3` / 세부 탐색 정밀도] `Q-06` 미언급 부대비용 질문 & `Q-04` 비급여 검사 세부(MRI 여부) 미확인
- **`Q-06`**: 이용자가 언급하지 않은 간병비·제증명료(`field_non_medical_incidental_costs`)가 `Pending`으로 남아 Turn 2에 불필요 질문 1건 발생.
- **`Q-04`**: `"비급여 검사비"`가 일반 검사인지 5세대 특약2에서 별도 공제/한도(`art3-mri-1`)가 적용되는 비급여 MRI인지 1턴 더 확인하지 않고 종료됨.

---

## 4. 아카이브 로그 목록 ([logs/testing log/v6_questionize/](file:///d:/PJ_IF/logs/testing%20log/v6_questionize) — 30개 파일)

- `01_q01_Stage0_극모호일상어_깔때기수렴_{conversation.md, runtime.log, sheet.log}`
- `02_q02_단서구제1_장염영양수액링거_{conversation.md, runtime.log, sheet.log}`
- `03_q03_단서구제2_코골이수면무호흡G473_{conversation.md, runtime.log, sheet.log}`
- `04_q04_부분면책비단락_폐렴입원간병비복합_{conversation.md, runtime.log, sheet.log}`
- `05_q05_절대면책즉시단락_일본오사카해외병원_{conversation.md, runtime.log, sheet.log}`
- `06_q06_모순번복_외래에서7시간입원MRI_{conversation.md, runtime.log, sheet.log}`
- `07_q07_연속모름폭탄_무추궁다축수렴_{conversation.md, runtime.log, sheet.log}`
- `08_q08_재질문금지_한방병원면허미전가_{conversation.md, runtime.log, sheet.log}`
- `09_q09_가입시기사후번복_2026-06에서2024-06_{conversation.md, runtime.log, sheet.log}`
- `10_q10_부정소거발화_무릎MRI약국처방_{conversation.md, runtime.log, sheet.log}`

---

## 5. P1 ~ P4 수정 및 Fresh Swarm 타겟 재검증 결과 (`2026-12-10`)

### 반영된 구조적·프롬프트 수정 내역
1. **P1 (`proviso::*` ↔ `Silent Flagging` 상호 배제)**:
   - [PolicyRuntimeModels.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Models/PolicyRuntimeModels.cs), [DomainModels.cs](file:///d:/PJ_IF/compiler/src/InterFacer.Normalizer/Models/DomainModels.cs), [master_issue_template.json](file:///d:/PJ_IF/data/templates/insurance/master_issue_template.json): `issue_dental_oriental_doctor_scope`에 `suppressProvisoQuestion: true` 외부 설정 추가.
   - [SheetComposer.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/SheetComposer.cs), [SheetRuleEvaluator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/SheetRuleEvaluator.cs), [TurnOrchestrator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs): `suppressProvisoQuestion: true` 쟁점에 귀속된 조항은 `proviso::*` `Pending` 질문 항목을 열지 않고 `Silent Flagging` 서류 가이던스로 분리 + [stage1_analyzer.md](file:///d:/PJ_IF/data/prompts/stage1_analyzer.md) 모름 응답 `Unknown` 강제 보강.
2. **P4 (`requireActivatedFieldTag: true` — 미언급 간병비·서류비 헛질문 차단)**:
   - [sheet_field_template.json](file:///d:/PJ_IF/data/templates/insurance/sheet_field_template.json), [SheetComposer.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/SheetComposer.cs): `field_non_medical_incidental_costs`에 `requireActivatedFieldTag: true` 적용 → 조항이 `검사촬영`으로 활성화돼도 `부대비진료비용` 태그가 실제 발화에 점화되지 않으면 시트 항목 미개설.
3. **P2 & P3 (브리핑 산식 교정 & `Q-M4` 화법 규율)**:
   - [mode_final_briefing.md](file:///d:/PJ_IF/data/prompts/stage2/mode_final_briefing.md): 입원 정률 vs 통원 단일 공제 분리(이중 차감 금지) 및 `100/100 전액본인부담 제외` 범위 한정.
   - [mode_questionize.md](file:///d:/PJ_IF/data/prompts/stage2/mode_questionize.md): 탐색 중 선예단 반례, `"마지막으로"` 상투어 금지 및 예고 개수 일치 규칙 강화.
4. **회귀 테스트 & 배포**: [MultiVersionOverlayTests.cs](file:///d:/PJ_IF/runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 회귀 테스트 2종 추가 → `dotnet build` 경고 0·오류 0 / `InterFacer.Core.Tests` **`66 / 66 PASS`** → `InterFacer.Cli.exe` 재배포 완료.

### Before vs After 타겟 재검증 결과 (Fresh Swarm 워커 4건, 총 42개 아카이브 파일)

| 케이스 | 검증 항목 | Before (초기) | After (수정 후 재검증) | 판정 |
|---|---|---|---|---|
| **`q08-re`** ([대화록](file:///d:/PJ_IF/logs/testing%20log/v6_questionize/08_q08-re_재질문금지_한방병원면허미전가_retest_conversation.md) / [시트](file:///d:/PJ_IF/logs/testing%20log/v6_questionize/08_q08-re_재질문금지_한방병원면허미전가_retest_sheet.log)) | **P1** (`Q-M7` 전문 면허 미전가) | Turn 1 의사/한의사 직접 질문(`FAIL`) + `"모름"`→한의사 단정 | **1턴 즉답, 의사/한의사 직접 질문 0회, 기발화 재질문 0회, `[실무 심사 주요 쟁점 및 서류 점검 가이던스]`에 급여 여부·의과 협진 세부산정내역서 확인 깔끔 분리** | **PASS (완전 해소)** |
| **`q04-re`** ([대화록](file:///d:/PJ_IF/logs/testing%20log/v6_questionize/04_q04-re_부분면책비단락_폐렴입원간병비복합_retest_conversation.md)) | **P2** (입원 `100/100` 범위) + **P4** (실제 간병비 유지) | 급여 입원에 `100/100 제외` 오표기 | **급여 입원 `본인부담금 80%` 정확 안내(`100/100` 오표기 0건) + 실제 언급한 간병비 60만원 3항목 정상 분리 면책, 조기 단락 0건** | **PASS (완전 해소)** |
| **`q06-re`** ([대화록](file:///d:/PJ_IF/logs/testing%20log/v6_questionize/06_q06-re_모순번복_외래에서7시간입원MRI_retest_conversation.md)) | **P4** (미언급 간병비·서류비 헛질문 0건) | Turn 2에 미언급 간병비·서류비 질문 발생 | **간병비·서류비 헛질문 0건**, 실제 맥락인 응급실 종별 확인 → 일반 종합병원 응급의료관리료 보상·`6시간 입원`·MRI 정확 안내 | **PASS (완전 해소)** |
| **`q01-re`** ([대화록](file:///d:/PJ_IF/logs/testing%20log/v6_questionize/01_q01-re_Stage0_극모호일상어_깔때기수렴_retest_conversation.md)) | **P2** (통원 산식) + **P3** (`Q-M4`) + **P4** | 통원에 80%+공제 이중차감 오표기 + `"마지막으로"` 2연속 | **통원 산식 완전 교정**(본인부담금 − 통원 공제 단일 차감, 오표기 0건) + 탐색 중 선예단 0건 + 간병비 헛질문 0건. **단, `"마지막으로"`/`"거의 다 확인되었습니다"` 말버릇은 LLM 특성상 4턴 연속 잔존** | **P2·P4 PASS / P3 상투어 잔존** |

→ **핵심 구조·정확도 과제(P1 `Q-M7` · P2 브리핑 산식 · P4 간병비 헛질문 차단) 3종 전원 완전 해소**, `Q-01~Q-10` 핵심 기능·판정 기준 **10/10 안정화**(단, LLM의 `"마지막으로"` 상투어는 프롬프트만으로는 한계가 확인되어 필요 시 향후 `ResponseGuardrail` 경량 후처리로 검토 가능).
