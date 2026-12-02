# Chat Design Feedback — 대화 흐름 · 질문 생성(`Questionize`) · 프롬프트 설계 피드백

> **책임 층위**: 대화 및 프롬프트 설계 층 (`Chat Design`)
> **주요 수정 대상**: `d:\PJ_IF\data\prompts\` (`stage0_context_gathering.md`, `stage1_analyzer.md`, `stage2/00_common_rules.md`, `stage2/mode_questionize.md`, `stage2/mode_conflict.md`, `stage2/mode_final_briefing.md`)
> **관리 원칙**: 테스트 라운드에서 발견된 **질문 생성 품질, 상담 시트 기입 정확도, 어투·포맷, 원문 귀속 서술 규칙** 관련 이슈를 기록·추적한다. 타 층위(`contract compiler`, `runtime engine`)와 맞물리는 이슈는 교차 ID를 함께 표기한다.

---

## 이슈 요약 대시보드

| ID | 상태 | 우선순위 | 이슈 제목 | 발견 테스트 / 로그 스템 | 연관 타 층위 |
| :---: | :---: | :---: | :--- | :--- | :---: |
| **`CD-01`** | `[OPEN]` | **P1** | 미가입(`NotSubscribed`) 특약의 보장 범위를 원문 근거 없이 역추측해 잘못 설명 | `Pilot-02` (`20261202-09-35-12`) | `RE-02` |
| **`CD-02`** | `[OPEN]` | **P1** | 복합 특약 발화(*"중증만 넣고 비중증은 뺌"*)에서 Stage 1이 가입 특약(`Subscribed`) 추출 누락 | `Pilot-02` (`20261202-09-35-12`) | — |
| **`CD-03`** | `[OPEN]` | **P2** | 대화 맥락상 명백히 무관한 부수 시트 항목 미마감(`Pending` 방치)으로 뜬금없는 질문 추가 유발 | `Pilot-01` (`20261202-09-34-23`)<br/>`Pilot-03` (`20261202-09-36-09`) | `CC-02`, `RE-01` |
| **`CD-04`** | `[OPEN]` | **P2** | 1턴 발화에서 이미 명시한 처치 내역(`도수치료`)을 Stage 2가 선기입하지 않고 재확인 질문 | `Pilot-02` (`20261202-09-35-12`) | — |
| **`CD-05`** | `[OPEN]` | **P2** | 잔여 확인 사항이 여러 개 남았는데 2턴·3턴 연속으로 `"마지막으로 한 가지만 더"` 상투어 반복 | `Pilot-01` (`20261202-09-34-23`)<br/>`Pilot-02` (`20261202-09-35-12`) | — |
| **`CD-06`** | `[OPEN]` | **P3** | 최종 브리핑에서 2번 축(미확인 사항) 생략 시 소제목 번호가 `[1]` → `[3]`으로 건너뛰어 출력됨 | `Pilot-03` (`20261202-09-36-09`) | — |

---

## 상세 이슈 내역 (Pilot Round 1 — 2026-12-02)

### [CD-01] `[OPEN]` (P1) 미가입(`NotSubscribed`) 특약의 보장 범위를 원문 근거 없이 역추측해 잘못 설명

- **발견 로그 및 위치**:
  - Main Log: [20261202-09-35-12.log](file:///d:/PJ_IF/logs/20261202-09-35-12.log#L519-L595) (`Turn 4` 최종 브리핑 본문)
  - Sheet Log: [20261202-09-35-12.log](file:///d:/PJ_IF/logs/sheet/20261202-09-35-12.log#L127-L160) (`Turn 4`)
  - Session JSON: [sess_20261202_093512_7597c4.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093512_7597c4.json#L353-L362) (`Turn 4 assistant`)
  - JSONL Stream: [20261202-09-35-12.jsonl](file:///d:/PJ_IF/logs/jsonl/20261202-09-35-12.jsonl) (`Turn 4 GuardrailApplied`)
- **발견된 현상**:
  - 일반 허리 염좌(비중증)로 비급여 도수치료·비타민 수액을 받은 이용자가 4턴에서 `'비중증 비급여(특별약관2)'`는 가입하지 않았다고 답하자, 최종 브리핑에서 다음과 같이 안내함:
    > *"고객님께서는 '비중증 비급여(특별약관2)'를 제외하고 가입하셨습니다. **도수치료와 같은 근골격계 이학요법은 해당 특약에서만 보장하며**, 가입하지 않으신 경우 약관상 보상 범위에 포함되지 않습니다."*
  - 그러나 현행 `KB개인실손 2026-05` 약관상 **`특별약관2(비중증 비급여)`에 가입했더라도 도수치료 등 근골격계 이학요법은 제4조 제16호/제17호에 의해 보상 제외(면책)** 대상임 (`Turn 2` 시트에서도 이미 `triggeredExclusionClauseIds: ["rider_non_severe::art4-injury-3-16"]`로 감지되었음).
- **원인 및 관련 프롬프트**:
  - `rider_non_severe = NotSubscribed` 확정 시 해당 스코프 원문이 `[SOURCE_CLAUSES]`에서 빠지자(`RE-02` 참조), Stage 2 LLM이 `[SOURCE_CLAUSES]`에 없는 미가입 특약의 보장 내용을 구세대 실손 상식으로 임의 추측해 서술함.
  - 수정 대상 후보: [00_common_rules.md](file:///d:/PJ_IF/data/prompts/stage2/00_common_rules.md), [mode_final_briefing.md](file:///d:/PJ_IF/data/prompts/stage2/mode_final_briefing.md).
- **개선 방향**:
  - 미가입(`NotSubscribed`)으로 확인된 특약에 대해서는 *"해당 비급여 특약에 가입하지 않으셨으므로 비급여 항목은 보상 대상에서 제외됩니다"*라는 계약 범위 사실만 고지하고, **`[SOURCE_CLAUSES]`에 원문이 제공되지 않은 미가입 특약 내부에서 무엇이 보장되는지("그 특약에 가입했으면 보장됐을 것" 등)를 임의 단정·역추측하지 말 것**을 브리핑 절대 규칙에 명시 (엔진 측 `RE-02`와 병행 검토).

---

### [CD-02] `[OPEN]` (P1) 복합 특약 발화에서 Stage 1이 가입 특약(`Subscribed`) 상태를 누락하고 미가입(`NotSubscribed`)만 추출

- **발견 로그 및 위치**:
  - Main Log: [20261202-09-35-12.log](file:///d:/PJ_IF/logs/20261202-09-35-12.log#L458-L462) (`Turn 4 ContractCluesApplied`)
  - Sheet Log: [20261202-09-35-12.log](file:///d:/PJ_IF/logs/sheet/20261202-09-35-12.log#L134) (`Turn 4 선택특약`)
  - Session JSON: [sess_20261202_093512_7597c4.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093512_7597c4.json#L17-L24), [L348-L350](file:///d:/PJ_IF/data/sessions/sess_20261202_093512_7597c4.json#L348-L350)
- **발견된 현상**:
  - 이용자 발화(`Turn 4`): *"올해 2026년 7월에 가입할 때 월 보험료를 좀 아끼려고 **'중증 비급여(특별약관1)'만 넣고 '비중증 비급여(특별약관2)'는 빼고 가입 안 했거든요.**"*
  - Stage 1 분석 결과 `ContractCluesApplied`에 `Rider[rider_non_severe_non_covered]=NotSubscribed`만 기록되고 **`rider_severe_non_covered`는 `Subscribed`로 갱신되지 않은 채 끝까지 `Unasked`로 남음**.
  - 그 여파로 `Turn 4` 내부 `ReadyForBriefing → mode_final_briefing` 전환 재평가 시 `rider_severe` 스코프가 일시 억제(Suppressed)되어 하단 `[근거 약관 원문]`에 특별약관1 조문이 첨부되지 못함.
- **원인 및 관련 프롬프트**:
  - 직전 `Turn 3` AI 질문이 `'비중증 비급여 실손의료비'` 위주로 물어보다 보니, Stage 1이 질문 대상 특약 1개만 `riderUpdates`에 담고 같은 문장에서 함께 밝힌 다른 특약(`중증 비급여만 넣음`) 업데이트를 놓침.
  - 수정 대상 후보: [stage1_analyzer.md](file:///d:/PJ_IF/data/prompts/stage1_analyzer.md) (규칙 4번 `detectedContractClues.riderUpdates`).
- **개선 방향**:
  - `stage1_analyzer.md`의 `riderUpdates` 지시에 *"이용자가 한 문장에서 특정 특약은 가입(`Subscribed`)하고 다른 특약은 미가입(`NotSubscribed`)했다고 함께 언급한 경우, 직전 질문 여부와 무관하게 언급된 모든 특약의 `scopeId`를 빠짐없이 `riderUpdates` 배열에 기록하십시오"* 명시.

---

### [CD-03] `[OPEN]` (P2) 문맥상 명백히 무관한 부수 시트 항목 미마감(`Pending` 방치)으로 문맥 외 확인 질문 1턴 추가 유발

- **발견 로그 및 위치**:
  - 사례 A (`Pilot-01` 검진 내시경 환자에게 대학병원 응급실 질문):
    - Main Log: [20261202-09-34-23.log](file:///d:/PJ_IF/logs/20261202-09-34-23.log#L366-L392), [L491](file:///d:/PJ_IF/logs/20261202-09-34-23.log#L491) (`Turn 3 EarlyBriefingBlockedByCSharpGuard` → 재질문)
    - Sheet Log: [20261202-09-34-23.log](file:///d:/PJ_IF/logs/sheet/20261202-09-34-23.log#L122) (`Turn 3 field_institution_and_special_exclusion Pending`)
    - Session JSON: [sess_20261202_093423_a6b1c7.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093423_a6b1c7.json#L373-L377)
  - 사례 B (`Pilot-03` 협심증 응급실·심장 MRI 환자에게 영양제·비타민 주사 질문):
    - Main Log: [20261202-09-36-09.log](file:///d:/PJ_IF/logs/20261202-09-36-09.log#L441) (`Turn 3`)
    - Sheet Log: [20261202-09-36-09.log](file:///d:/PJ_IF/logs/sheet/20261202-09-36-09.log#L113) (`Turn 3 field_medication_injection_purpose Pending`)
    - Session JSON: [sess_20261202_093609_18f054.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093609_18f054.json#L411-L417)
- **발견된 현상**:
  - `Pilot-01` T3에서 Stage 2는 이미 핵심 사실이 충분하다고 보고 `ReadyForBriefing`을 내려 했으나, `field_institution_and_special_exclusion`을 `NotApplicable`로 닫지 않고 `Pending`으로 남겨 두어 C# 가드가 브리핑을 차단함 → 결국 종합건강검진 대장내시경 환자에게 *"대학병원 응급실을 통해 진료받으셨거나 산재·자보 처리하셨나요?"*라는 어색한 질문이 나감.
  - `Pilot-03` T3에서도 심장 MRI와 응급실 관찰만 논의하던 중 부수 링크로 켜진 주사료 정의 조항 때문에 열린 `field_medication_injection_purpose`를 닫지 못해 *"영양제나 비타민 주사 맞으셨나요?"*를 뜬금없이 질문함(그리고 이에 대한 부정 답변이 `RE-01` 슬롯 오염까지 연쇄 유발).
- **원인 및 관련 프롬프트**:
  - [00_common_rules.md](file:///d:/PJ_IF/data/prompts/stage2/00_common_rules.md) 규칙 2번과 [mode_questionize.md](file:///d:/PJ_IF/data/prompts/stage2/mode_questionize.md) 1단계에서, 이용자가 직접 부정 발화를 한 경우(*"주사는 안 맞고"*)만 예시로 들어져 있어 **이용자의 내원 경위(예: 종합검진센터 내시경) 자체로 이미 무관함이 자명한 부수 항목**을 적극적으로 `NotApplicable` 처리하지 못하고 `Pending`으로 방치함 (`CC-02` 시트 필드 과밀 문제와 연동).
- **개선 방향**:
  - `00_common_rules.md` 및 `mode_questionize.md`에서: ① 이미 파악된 내원 장소·진료 목적상 해당 없는 부수 항목(예: 건강검진센터 방문이 확인된 상태에서의 응급실/해외병원 여부, 주사 언급이 전혀 없는 영상검사·수술 단독 문의에서의 영양제 여부 등)은 억지 질문 대신 `NotApplicable`로 정리하도록 지시 구체화, ② 만약 확인이 꼭 필요한 공통 사항(산재·자보 여부 등)을 묻더라도 **현재 상황에 맞는 표현만 골라서** 질문하고 문맥과 충돌하는 예시(검진 환자에게 응급실 언급 등)를 그대로 읽지 않도록 지시 보강.

---

### [CD-04] `[OPEN]` (P2) 1턴 발화에서 이미 명시한 처치(`도수치료`)를 선기입하지 않고 재질문

- **발견 로그 및 위치**:
  - Sheet Log: [20261202-09-35-12.log](file:///d:/PJ_IF/logs/sheet/20261202-09-35-12.log#L22-L47) (`Turn 1 field_rehab_musculoskeletal Pending`)
  - Session JSON: [sess_20261202_093512_7597c4.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093512_7597c4.json#L303-L313) (`Turn 1 user & assistant`)
- **발견된 현상**:
  - 이용자가 `Turn 1`에서 *"동네 정형외과 가서 **물리치료랑 도수치료 받고** 비타민 수액 맞고 약도 타왔는데"*라고 이미 `물리치료`와 `도수치료`를 둘 다 명시했음에도, `Turn 1` Stage 2가 `field_rehab_musculoskeletal`을 `Pending`으로 두고 *"받으신 물리치료가 일반적인 치료였나요, 아니면 치료사가 직접 손으로 교정해 주는 도수치료였나요?"*라고 재차 물어봄.
- **원인 및 관련 프롬프트**:
  - `Turn 1`은 최초 계약 매칭 턴이라 `SheetComposer`가 모든 시트 항목을 처음 조립(`Pending`)해 Stage 2에 넘기는데, Stage 2가 일부 항목(`field_treatment_context`, `field_outpatient_visit_prescription`)만 `Filled`로 채우고 이미 답이 나온 `field_rehab_musculoskeletal`과 `field_medication_injection_purpose` 선기입을 빠뜨림.
  - 수정 대상 후보: [mode_questionize.md](file:///d:/PJ_IF/data/prompts/stage2/mode_questionize.md) (`1단계 — 신규 Pending 시트 항목 먼저 채우기`).
- **개선 방향**:
  - `mode_questionize.md` 1단계 및 3단계에 **"질문을 작성하기 전, 생성하려는 질문의 답이 이미 이용자의 첫 발화·이전 발화에 들어 있는지 반드시 대조하고(예: 이용자가 이미 '도수치료', '비타민 수액'을 명시한 경우), 이미 언급된 사실은 재질문하지 말고 즉시 `newFieldUpdates`에 `Filled`로 기록하십시오"** 검증 규칙 강화.

---

### [CD-05] `[OPEN]` (P2) 잔여 `Pending`이 남았는데 2턴·3턴 연속으로 `"마지막으로 한 가지만 더"` 상투어 반복

- **발견 로그 및 위치**:
  - `Pilot-01`: [20261202-09-34-23.log](file:///d:/PJ_IF/logs/20261202-09-34-23.log#L301) (`Turn 2`) 및 [L491](file:///d:/PJ_IF/logs/20261202-09-34-23.log#L491) (`Turn 3`) / [sess_20261202_093423_a6b1c7.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093423_a6b1c7.json#L361-L376)
  - `Pilot-02`: [20261202-09-35-12.log](file:///d:/PJ_IF/logs/20261202-09-35-12.log#L293) (`Turn 2`) 및 [L430](file:///d:/PJ_IF/logs/20261202-09-35-12.log#L430) (`Turn 3`) / [sess_20261202_093512_7597c4.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093512_7597c4.json#L325-L343)
- **발견된 현상**:
  - 블라인드 워커(`tester-1`, `tester-2`) 두 명이 공통으로 지적한 UX 이슈.
  - `Turn 2`에서 *"마지막으로 한 가지만 더 여쭤볼게요... 이 부분만 확인되면 바로 정리해서 안내해 드릴게요"*라고 말해 놓고, 답변 직후 `Turn 3`에서 또다시 *"마지막으로 한 가지만 더 확인하겠습니다"*라고 질문을 이어감.
- **원인 및 관련 프롬프트**:
  - 남은 `Pending` 항목이 2개 이상이거나, 시트 항목 완료 후 다음 턴에 선택특약 지연 확인(`requireRiderResolution`) 질문이 추가로 남아 있음에도 LLM이 친절한 쿠션어로 습관적인 `"마지막으로"` 표현을 남발함.
  - 수정 대상 후보: [mode_questionize.md](file:///d:/PJ_IF/data/prompts/stage2/mode_questionize.md).
- **개선 방향**:
  - `mode_questionize.md`에 **섣부른 종료 예고 표현 금지 규칙** 추가: 후속 확인 항목이나 특약·가입시기 확인이 이어질 수 있으므로 *"마지막으로"*, *"이것만 확인되면 끝납니다"*, *"거의 다 확인되었습니다"* 같은 단정적 예고 문구를 쓰지 말고 담백하게 질문하도록 지시.

---

### [CD-06] `[OPEN]` (P3) 최종 브리핑에서 2번 축 생략 시 소제목 번호가 `[1]` → `[3]`으로 점프

- **발견 로그 및 위치**:
  - Main Log: [20261202-09-36-09.log](file:///d:/PJ_IF/logs/20261202-09-36-09.log#L618-L636) (`Turn 4 FinalBriefing`)
  - Session JSON: [sess_20261202_093609_18f054.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093609_18f054.json#L429)
- **발견된 현상**:
  - `Pilot-03`에서는 미확인(`Unknown`) 항목이 없어 2번째 축이 정상 생략되었으나, 출력된 마크다운 소제목이 `### [1. 약관 원문 기준 안내]` 다음 곧바로 `### [3. 실무 심사 주요 쟁점 및 서류 점검 가이던스]`로 나와 `2번`이 빠진 오타처럼 보임.
- **원인 및 관련 프롬프트**:
  - [mode_final_briefing.md](file:///d:/PJ_IF/data/prompts/stage2/mode_final_briefing.md#L39-L48)에 소제목 템플릿이 고정 번호 `[1. ...]`, `[2. ...]`, `[3. ...]`로 박혀 있기 때문.
- **개선 방향**:
  - 소제목에서 고정 숫자를 제거(`### [약관 원문 기준 안내]`, `### [추가 확인이 필요한 사항]`, `### [실무 심사 주요 쟁점 및 서류 점검 가이던스]`)하거나, 실제 출력되는 섹션에 맞춰 `1, 2, 3` 순번을 매기도록 변경(무번호 소제목이 가장 깔끔하고 오류 가능성이 0%).
