# Runtime Engine Feedback — C# 결정론적 엔진 · 상태 전이 · 가드레일 피드백

> **책임 층위**: C# 런타임 코어 및 오케스트레이션 엔진 층 (`Runtime Engine`)
> **주요 수정 대상**: `d:\PJ_IF\runtime\src\InterFacer.Core\Engine\` (`TurnOrchestrator.cs`, `ClauseActivationEngine.cs`, `KeywordTagMatcher.cs`, `ScopePrerequisiteEvaluator.cs`, `ResponseGuardrail.cs`, `SheetRuleEvaluator.cs`)
> **관리 원칙**: 프롬프트나 약관 템플릿 수정만으로는 해결되지 않는 **C# 코드 레벨의 태그 누적 알고리즘, 스코프 필터링 경계, `ReadyForBriefing` 재호출 시 조항 유지, 가드레일 원문 인용 규칙** 이슈를 기록·추적한다.

---

## 이슈 요약 대시보드

| ID | 상태 | 우선순위 | 이슈 제목 | 발견 테스트 / 로그 스템 | 재검증 결과 (Round 1.5) | 연관 타 층위 |
| :---: | :---: | :---: | :--- | :--- | :--- | :---: |
| **`RE-01`** | `[RESOLVED]` | **P1** | AI 확인 질문에 대한 이용자의 단순 부정 답변(*"영양제 주사 안 맞았어요"*)을 0-토큰 `KeywordTagMatcher`가 `ActivatedTags`에 영구 누적해 Layer 3 고득점 조항 역점화 | `Pilot-03` (`20261202-09-36-09`) | `TurnOrchestrator` 데이터 기반(`sheet_field_template`) 신규 `NotApplicable` 태그 억제 적용 + E2E 회귀 테스트(`Scenario_PilotRE01`) 통과 + `retest-3` 오염 0건 | `CC-01`, `CC-03`, `CD-03` |
| **`RE-02`** | `[RESOLVED]` | **P1** | `NotSubscribed` 확정 직후 기존 시트에 기록된 `triggeredExclusionClauseIds` 원문까지 완전 제거되어 `ResponseGuardrail`에서 인용 차단 및 LLM 역추측 유발 | `Pilot-02` (`20261202-09-35-12`) | 구형 면책 ID 정리 + 필수 계약 라우팅 조항(`base::art4bis`) 자동 보호 → `retest-2` (`20261203-02-35-01` T2) `Guardrail` 차단 `0건` 및 `base::art4bis` 원문 정상 첨부 | `CD-01`, `CD-02` |
| **`RE-03`** | `[RESOLVED]` | **P2** | `Turn 4` `ReadyForBriefing → mode_final_briefing` 동일 턴 재전환 시 `NotApplicable` 변경으로 인해 1차 호출에 있던 `rider_severe` 조항들이 2차 호출에서 일괄 증발 | `Pilot-02` (`20261202-09-35-12`) | `ScopePrerequisiteEvaluator` 위반 항목 기반 `Subscribed` 특약 `Definition` 보존 → `retest-2` (`20261203-02-35-01` T2) `rider_severe::art1`, `art2-severe-disease` 원문 정상 첨부 | `CD-02` |
| **`RE-04`** | `[OPEN]` | **P1** | 미질의(`Unasked`) 특약의 `Unknown` 무단 전이 방어 부재 및 `Unknown` 특약 포함 `FinalBriefing` 시 분기 강제·`base::art4bis` 보호 누락 | `Core-10` (`20261203-20-27-10`)<br/>`retest-1` (`20261203-02-34-23`) | — *(Core Round 2 신규)* | `CD-07` |
| **`RE-05`** | `[OPEN]` | **P1** | `ClauseActivationEngine` 동점 슬롯 알파벳 편중(`rider_non_severe` < `rider_severe`)으로 중증 정의·질병 조항 탈락 및 `field_severe_disease_status` 미생성 | `Core-09` (`20261203-20-26-54`) | — *(Core Round 2 신규)* | `CC-05` |
| **`RE-06`** | `[OPEN]` | **P2** | `RE-01` 부정 응답 태그 역점화 억제 우회(`Filled` 부정 응답 및 `Turn 1`·비질문 부정 발화 시 `영양비타민호르몬`/`도수`/`응급진료` 누적) | `Core-04` (`20261203-20-25-47`)<br/>`Core-05` (`20261203-20-26-07`)<br/>`Core-07` (`20261203-20-26-33`) | — *(Core Round 2 신규)* | — |

---

## 상세 이슈 내역 (Pilot Round 1 — 2026-12-02)

### [RE-01] `[OPEN]` (P1) 직전 AI 질문 단어를 따라 말한 부정 답변이 `KeywordTagMatcher`를 통해 Layer 3 고득점 태그를 역점화

- **발견 로그 및 위치**:
  - Main Log: [20261202-09-36-09.log](file:///d:/PJ_IF/logs/20261202-09-36-09.log#L441-L485) (`Turn 3 AI 질문 → Turn 4 유저 부정 답변 → LexicalTagsMatched → DeterministicEngineEvaluated`)
  - Sheet Log: [20261202-09-36-09.log](file:///d:/PJ_IF/logs/sheet/20261202-09-36-09.log#L127-L136) (`Turn 4 활성 태그: <약제투여>, <영양비타민호르몬>, <산재자보> 신규 추가, 활성 조항 35개 → 47개 급증`)
  - Session JSON: [sess_20261202_093609_18f054.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093609_18f054.json#L41-L44), [L413-L423](file:///d:/PJ_IF/data/sessions/sess_20261202_093609_18f054.json#L413-L423)
  - JSONL Stream: [20261202-09-36-09.jsonl](file:///d:/PJ_IF/logs/jsonl/20261202-09-36-09.jsonl) (`Turn 4 LexicalTagsMatched & DeterministicEngineEvaluated`)
- **발견된 현상**:
  - `Turn 3` AI 질문: *"혹시 이번 진료 중에 **영양제나 비타민 주사**처럼 별도의 주사 치료를 받으신 적이 있으신가요?"*
  - `Turn 4` 이용자 답변: *"아니요, **영양제나 비타민 주사** 같은 건 전혀 맞은 적 없어요. ... **산재나 자동차보험** 처리 없이 건강보험 적용해서 전부 제 카드로 직접 결제했습니다."*
  - 이용자는 AI가 먼저 꺼낸 단어를 그대로 받아 *"안 맞았다 / 산재·자보 아니다"*라고 대답했을 뿐인데, C# `KeywordTagMatcher`가 문자열 매칭으로 `약제투여`, `영양비타민호르몬`(`Layer 3, +16점`), `산재자보`(`Layer 3, +16점`)를 추출하고 `ClauseActivationEngine`이 이를 `sheet.ActivatedTags`에 영구 합산함.
  - 그 결과 `Turn 4`(최종 브리핑 생성 턴!)에서 전혀 무관한 영양제·호르몬 면책 조항 7개(`40점`)와 산재·자보 조항들이 최상위 슬롯을 대거 점령해 활성 조항이 `35개 → 47개`로 부풀어 오르고, 정작 중요했던 응급실 면책 조항(`CC-01`)의 진입 여지를 더욱 좁힘.
- **원인 및 관련 엔진 파일**:
  - [TurnOrchestrator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs#L260-L261) 및 [ClauseActivationEngine.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs#L43-L57).
  - *참고*: 이용자가 **자발적으로 첫 고민을 말할 때** 부정어를 쓰더라도 책갈피를 켜서 예외/반대 조항을 확인하는 설계(백서·아키텍처 원칙)는 타당하나, **2턴 이후 AI가 시트 빈칸을 닫기 위해 던진 확인 질문의 예시 단어를 이용자가 단순 복창하며 부정한 경우(`fieldUpdates`에서 해당 항목이 즉시 `NotApplicable`로 닫히는 턴)**까지 신규 Layer 3 태그로 누적 가산하는 부작용이 있음.
- **개선 방향**:
  - 이번 턴 Stage 1 `fieldUpdates`가 특정 시트 항목을 `NotApplicable`로 닫기만 한 응답이거나, 이미 닫힌(`NotApplicable`) 항목에 해당하는 주제어는 신규 Layer 3 점수 증폭에서 제외하거나 Stage 1의 문맥 필터와 결합하는 방안 검토 (`CC-01`, `CC-03`과 연계).

---

### [RE-02] `[OPEN]` (P1) `NotSubscribed` 확정 시 기존 시트에 마킹된 `triggeredExclusionClauseIds` 원문 소거로 가드레일 차단 발생

- **발견 로그 및 위치**:
  - Main Log: [20261202-09-35-12.log](file:///d:/PJ_IF/logs/20261202-09-35-12.log#L519-L523) (`Turn 4 GuardrailApplied — 유효 인용 2건, 차단 2건`)
  - Session JSON: [sess_20261202_093512_7597c4.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093512_7597c4.json#L94-L97), [L162-L165](file:///d:/PJ_IF/data/sessions/sess_20261202_093512_7597c4.json#L162-L165), [L357-L360](file:///d:/PJ_IF/data/sessions/sess_20261202_093512_7597c4.json#L357-L360)
  - JSONL Stream: [20261202-09-35-12.jsonl](file:///d:/PJ_IF/logs/jsonl/20261202-09-35-12.jsonl) (`Turn 4 GuardrailApplied`: `DroppedClauseIds: rider_non_severe::art4-injury-3-16, rider_non_severe::art4-injury-3-2`)
- **발견된 현상**:
  - `Pilot-02` `Turn 2`에서 도수치료(`field_rehab_musculoskeletal`)와 비타민 수액(`field_medication_injection_purpose`) 시트 항목에 각각 `triggeredExclusionClauseIds: ["rider_non_severe::art4-injury-3-16"]` 및 `["rider_non_severe::art4-injury-3-2"]`가 기록됨.
  - `Turn 4`에서 이용자가 `rider_non_severe = NotSubscribed`라고 밝히자, [ClauseActivationEngine.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs#L83-L90)가 `notSubscribedScopes`를 `IsEligibleClause` 최상위에서 차단하여 `rider_non_severe::*` 조항을 `[SOURCE_CLAUSES]`에서 모두 제거함 (단, 상담 시트의 `field.TriggeredExclusionClauseIds` 텍스트에는 여전히 그 ID들이 남아 있어 Stage 2가 이를 보고 `citedClauseIds`에 기재했고, `ResponseGuardrail`이 비활성 조항으로 간주해 2건을 `DroppedClauseIds`로 삭제함!).
  - 동시에 `base::art4bis`(기본형 계약에서의 비급여 미보장 안내 조항)도 Top 슬롯에 들지 못해, 최종 브리핑 하단 `[근거 약관 원문]`에는 비급여 거절 근거 조문이 하나도 붙지 못하고 급여 통원 조항 2개만 출력됨 (`CD-01` 참조).
- **원인 및 관련 엔진 파일**:
  - [ClauseActivationEngine.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs#L83-L90) 및 [ResponseGuardrail.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ResponseGuardrail.cs).
- **개선 방향**:
  1. 비급여 특약 미가입(`NotSubscribed`) 상태에서 비급여 비용 청구가 포함된 경우, 기본형의 비급여 제외 근거 조항인 **`base::art4bis`(제4조의2 비급여 의료비 관련 안내)**가 자동으로 활성화되도록 보장하여 미가입 거절의 정확한 원문 근거를 `[SOURCE_CLAUSES]`에 공급.
  2. `NotSubscribed`로 제외된 스코프의 과거 `field.TriggeredExclusionClauseIds` 잔재가 Stage 2 프롬프트에서 유효 인용 후보처럼 혼선을 주지 않도록 정리(또는 참고용 면책 정보 분리).

---

### [RE-03] `[OPEN]` (P2) 동일 턴 `ReadyForBriefing → mode_final_briefing` 전환 시 `rider_severe` 조항 증발 현상

- **발견 로그 및 위치**:
  - Main Log: [20261202-09-35-12.log](file:///d:/PJ_IF/logs/20261202-09-35-12.log#L465-L520) (`Turn 4` 1차 `DetEngine` 32개 ON → `ReadyForBriefingTransitioned` → 2차 `FinalBriefing` 시 `activatedClauseIds` 25개로 축소)
  - Sheet Log: [20261202-09-35-12.log](file:///d:/PJ_IF/logs/sheet/20261202-09-35-12.log#L134-L136)
  - Session JSON: [sess_20261202_093512_7597c4.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093512_7597c4.json#L43-L69) (`activatedClauseIds`에 `base::*`만 남고 `rider_severe::*` 전수 소실)
- **발견된 현상**:
  - `Pilot-02` `Turn 4`의 1차 평가에서는 `rider_severe::art2-severe-disease` 등 중증 비급여 특약 조항이 16개나 ON 되어 있었으나(총 32개), `ReadyForBriefing`으로 같은 턴 내 `mode_final_briefing`을 호출할 때는 `rider_severe::*`가 전부 빠지고 `base::*` 25개만 남음.
  - 그 결과 최종 브리핑 본문에서는 *"가입하신 '중증 비급여(특별약관1)'는 산정특례 대상 질환 치료 시에만 적용됩니다"*라고 설명했음에도 정작 `[SOURCE_CLAUSES]`와 하단 원문 인용에 `rider_severe::art2-severe-disease`를 인용할 수 없었음.
- **원인 및 관련 엔진 파일**:
  - `CD-02`로 인해 `rider_severe`가 `Subscribed`가 아닌 `Unasked`로 남아 있던 상태에서, `field_severe_disease_status == NotApplicable`이 되자 [ScopePrerequisiteEvaluator](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs#L67-L70)가 `rider_severe_non_covered` 스코프를 일시 억제(`Suppressed`) 처리함.
  - 그런데 **이용자가 실제로 가입한 특약(`Subscribed`)이더라도** 일반 질환 문의 시 중증 특약이 왜 적용 안 되는지 원문 근거(`rider_severe::art2-severe-disease`)를 들어 설명해야 할 필요가 있음!
- **개선 방향**:
  - `CD-02`(Stage 1 복합 특약 추출 보강) 해결과 함께, 이용자가 명시적으로 `Subscribed`임을 밝힌 특약의 경우 산정특례 비해당(`NotApplicable`)으로 판명되더라도 최소한 **해당 특약의 적용 대상 정의 조항(`art2-severe-disease` / `art1`)**은 최종 브리핑에서 비해당 근거 원문으로 인용될 수 있도록 보존하는 규칙 검토.


---

## 상세 이슈 내역 (Core Round 2 — 2026-12-03)

### [RE-04] `[OPEN]` (P1) 미질의(`Unasked`) 특약의 `Unknown` 무단 전이 방어 부재 및 `Unknown` 특약 포함 `FinalBriefing` 시 분기 강제·`base::art4bis` 보호 누락

- **발견 로그 및 위치**:
  - Main Log (`Core-10`): [20261203-20-27-10.log](file:///d:/PJ_IF/logs/20261203-20-27-10.log#L318-L360) (`Turn 3 ContractCluesApplied: Rider[rider_non_severe_non_covered]=Unknown` → `RequireRider: false` → `ActionMode: FinalBriefing`)
  - Sheet Log (`Core-10`): [20261203-20-27-10.log](file:///d:/PJ_IF/logs/sheet/20261203-20-27-10.log#L93)
  - 참고 (`retest-1` T3): [20261203-02-34-23.log](file:///d:/PJ_IF/logs/20261203-02-34-23.log) (`rider_non_severe=Unknown` 분기 안내에서 `base::art4bis` 인용 시 Guardrail 1건 차단)
- **발견된 현상**:
  1. `Core-10` Turn 3에서 직전 AI 질문은 *"도수·충격파·주사 치료 여부"*였고 이용자도 특약을 전혀 언급하지 않았는데 Stage 1이 `Rider[rider_non_severe_non_covered]=Unknown`을 반환함. C# 엔진(`TurnOrchestrator` / `ContractContextResolver`)이 이를 무검증 수용하면서 `RequireRider=false`로 특약 질문을 생략한 채 즉시 `FinalBriefing`으로 넘어감(`CD-07` 연계).
  2. 또한 실제로 특약이 `Unknown`인 채 `FinalBriefing`에 진입할 때, `ClauseActivationEngine`은 `NotSubscribed`일 때만 `base::art4bis`를 보호 핀하므로 `Unknown` 상태에서 "특약 미가입 시 기본형 제외" 분기 근거로 `base::art4bis`를 인용하면 Guardrail이 차단함(`retest-1` T3).
- **개선 방향**:
  - C# `ContractContextResolver` / `TurnOrchestrator`에서 `Unasked → Unknown` 전이는 **직전 턴에 특약 확인 질문을 했거나 이용자 발화에 특약/기억/모름 관련 단서가 있는 경우에만 허용**하도록 가드 추가.
  - `riderStatus == Unknown`인 비급여 특약이 남아 `FinalBriefing`에 진입할 때도 `base::art4bis`를 자동 보호 핀하고, Stage 2 시스템 컨텍스트에 `[UNKNOWN_RIDERS]` 명시 블록을 주입해 `[추가 확인이 필요한 사항]` 분기 출력을 강제.

---

### [RE-05] `[OPEN]` (P1) `ClauseActivationEngine` 동점 슬롯 알파벳 편중(`rider_non_severe` < `rider_severe`)으로 중증 정의·질병 조항 탈락

- **발견 로그 및 위치**:
  - Main Log (`Core-09`): [20261203-20-26-54.log](file:///d:/PJ_IF/logs/20261203-20-26-54.log#L184-L216) (`Turn 2 ActiveClauses`: `rider_non_severe` 22개 독식)
  - Sheet Log (`Core-09`): [20261203-20-26-54.log](file:///d:/PJ_IF/logs/sheet/20261203-20-26-54.log#L34-L44) (`field_severe_disease_status` 시트 항목 미생성)
- **발견된 현상**:
  - `Core-09`(간암 산정특례 환자, 특약1·2 모두 가입)에서 `신의료첨단재생` 태그가 `rider_non_severe` 22개 조항과 `rider_severe` 조항들에 전부 동일 `score=36, Pin`을 부여하자, 알파벳 정렬(`rider_non_severe` < `rider_severe`, `'3' < 'd'`)로 인해 `rider_non_severe`가 슬롯을 독식함.
  - 그 결과 중증 환자의 핵심 조항인 `rider_severe::art2-severe-disease`와 `rider_severe::art4-disease-3-10-na-to-ra`가 슬롯에서 탈락해 `field_severe_disease_status` 시트 항목 자체가 생성되지 않고 3대비급여 조항(`art4-3major-4-10-na-to-ra`)만 살아남음(`CC-05` 연계).
- **개선 방향**:
  - `ClauseActivationEngine` 슬롯 컷오프 시 **스코프별 공정 쿼터/라운드 로빈**(또는 `산정특례중증` 태그 활성 시 `rider_severe` 우선순위 가중 + `rider_severe::art2-severe-disease` 우선 핀)을 도입해 단일 스코프 동점 면책 조항이 타 스코프 핵심 정의·질병 조항을 전멸시키지 못하도록 개선.

---

### [RE-06] `[OPEN]` (P2) `RE-01` 부정 응답 태그 역점화 억제 우회 (`Filled` 부정 응답 및 `Turn 1`/자발 부정 발화)

- **발견 로그 및 위치**:
  - `Core-07` Turn 3: [sheet/20261203-20-26-33.log](file:///d:/PJ_IF/logs/sheet/20261203-20-26-33.log#L96-L110) (*"영양제나 비타민 같은 건 안 맞았어요"* → `field_medication_injection_purpose=Filled` 기록으로 `RE-01` 우회, `영양비타민호르몬` 누적)
  - `Core-04` Turn 1: [sheet/20261203-20-25-47.log](file:///d:/PJ_IF/logs/sheet/20261203-20-25-47.log#L22-L36) (*"입원이나 주사, 도수치료는 안 했어요"* → `turnNumber == 1` 제외로 `입원`, `도수충격파증식`, `재활물리치료` 누적)
  - `Core-05` Turn 3: [sheet/20261203-20-26-07.log](file:///d:/PJ_IF/logs/sheet/20261203-20-26-07.log#L91-L100) (*"입원/응급실 아님, 산재/자보 무관"* → `입원`, `응급진료`, `산재자보` 누적)
- **발견된 현상**:
  - 현재 `RE-01`은 `turnNumber > 1`에서 `fieldUpdates`가 `NotApplicable`로 닫힌 필드 전용 태그만 억제하므로, ① `Turn 1`에서 이미 `NotApplicable`로 닫힌 필드(`Core-04` 입원)나 ② 부정 답변을 Stage 1이 `Filled`로 기록한 경우(`Core-07` 영양제·비타민 안 맞음, `Core-05` 산재·자보 무관)에는 여전히 부정 언급 키워드가 `ActivatedTags`에 누적됨.
- **개선 방향**:
  - `Turn 1`에서도 `Stage 1`이 `NotApplicable`로 확정한 필드 전용 `Layer 3` 태그는 억제하고, `KeywordTagMatcher` 또는 `TurnOrchestrator`에서 Stage 1의 `allowedTags`에 포함되지 않은 0-토큰 매칭 전용 부정 태그의 `ActivatedTags` 유입 정책 정교화 검토.
