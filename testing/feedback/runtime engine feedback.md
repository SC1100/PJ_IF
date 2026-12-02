# Runtime Engine Feedback — C# 결정론적 엔진 · 상태 전이 · 가드레일 피드백

> **책임 층위**: C# 런타임 코어 및 오케스트레이션 엔진 층 (`Runtime Engine`)
> **주요 수정 대상**: `d:\PJ_IF\runtime\src\InterFacer.Core\Engine\` (`TurnOrchestrator.cs`, `ClauseActivationEngine.cs`, `KeywordTagMatcher.cs`, `ScopePrerequisiteEvaluator.cs`, `ResponseGuardrail.cs`, `SheetRuleEvaluator.cs`)
> **관리 원칙**: 프롬프트나 약관 템플릿 수정만으로는 해결되지 않는 **C# 코드 레벨의 태그 누적 알고리즘, 스코프 필터링 경계, `ReadyForBriefing` 재호출 시 조항 유지, 가드레일 원문 인용 규칙** 이슈를 기록·추적한다.

---

## 이슈 요약 대시보드

| ID | 상태 | 우선순위 | 이슈 제목 | 발견 테스트 / 로그 스템 | 연관 타 층위 |
| :---: | :---: | :---: | :--- | :--- | :---: |
| **`RE-01`** | `[OPEN]` | **P1** | AI 확인 질문에 대한 이용자의 단순 부정 답변(*"영양제 주사 안 맞았어요"*)을 0-토큰 `KeywordTagMatcher`가 `ActivatedTags`에 영구 누적해 Layer 3 고득점 조항 역점화 | `Pilot-03` (`20261202-09-36-09`) | `CC-01`, `CC-03`, `CD-03` |
| **`RE-02`** | `[OPEN]` | **P1** | `NotSubscribed` 확정 직후 기존 시트에 기록된 `triggeredExclusionClauseIds` 원문까지 완전 제거되어 `ResponseGuardrail`에서 인용 차단 및 LLM 역추측 유발 | `Pilot-02` (`20261202-09-35-12`) | `CD-01`, `CD-02` |
| **`RE-03`** | `[OPEN]` | **P2** | `Turn 4` `ReadyForBriefing → mode_final_briefing` 동일 턴 재전환 시 `NotApplicable` 변경으로 인해 1차 호출에 있던 `rider_severe` 조항들이 2차 호출에서 일괄 증발 | `Pilot-02` (`20261202-09-35-12`) | `CD-02` |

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
