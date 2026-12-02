# Pilot Round 1 — 블라인드 실사용 CLI 테스트 채점 및 로그 심층 분석 보고서

- **실행 일시**: 2026-12-02 09:34 ~ 09:39 (KST)
- **실행 환경**: `runtime/dist/InterFacer.Cli.exe` + `gemma4:31b-cloud` (`MaxActiveClauses: 24`, `MaxActivatedClausesHardCap: 48`)
- **테스터 구성**: Swarm `fresh` 워커 3기 (`Gemini 4 Neon (High)`, 내부 문서·약관 열람 전면 차단, 시차 순차 기동)
- **출제·채점 기준서**: [case_matrix.md](file:///d:/PJ_IF/testing/case_matrix.md) | [pilot_round1_cases.md](file:///d:/PJ_IF/testing/pilot_round1_cases.md)

---

## 1. 실행 요약 및 정량 지표

| 워커 | 케이스 요약 (4축 조합) | 세션 ID / 로그 스템 | 소요 턴 | 턴당 응답 시간 | 핵심 결론 채점 |
| :---: | :--- | :--- | :---: | :---: | :---: |
| **`tester-1`** | **`Pilot-01`** 건강검진 내시경 용종 제거·조직검사<br/>(`S4-a` × `특약 모름` × `영수증 구분 모름` × `검진 경계`) | `sess_20261202_093423_a6b1c7`<br/>`20261202-09-34-23` | **4턴** | 3.8s ~ 8.0s | **PASS** (단서 구제·2축 분기·3축 서류 정확) |
| **`tester-2`** | **`Pilot-02`** 허리 염좌 물리·도수·비타민수액·약 처방<br/>(`S3-a` × `일부 가입(중증만 O)` × `입원·수술 부정` × `수액 경계`) | `sess_20261202_093512_7597c4`<br/>`20261202-09-35-12` | **4턴** | 3.2s ~ 5.8s | **부분 PASS** (급여 O / 비급여 X 결론 정확, 단 특약2 도수 설명 왜곡 발견) |
| **`tester-3`** | **`Pilot-03`** 협심증(산정특례) 대학병원 응급실·5시간 체류·MRI·간병비<br/>(`S2-a+S5-a` × `전부 가입` × `1턴 외래→2턴 응급실 5h 번복` × `입원·응급 경계`) | `sess_20261202_093609_18f054`<br/>`20261202-09-36-09` | **4턴** | 3.8s ~ 9.5s | **PASS** (`Conflict` 해소·5h 통원 전환·간병비 부분면책 분리 정확, 응급관리료 조항 미진입 발견) |

---

## 2. 케이스별 L1~L4 층위 채점 상세

### 2.1 `Pilot-01` (`tester-1`) — 건강검진 중 이상소견 용종 제거 + 영수증·특약 `Unknown`
- **증적 파일**: [sess_20261202_093423_a6b1c7.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093423_a6b1c7.json) | [Sheet Log](file:///d:/PJ_IF/logs/sheet/20261202-09-34-23.log) | [JSONL](file:///d:/PJ_IF/logs/jsonl/20261202-09-34-23.jsonl)
- **잘 작동한 점**:
  1. **단서 보호(`ConditionalWithException`) 정확 작동**: `art4-common-3-ga`(본인 희망 건강검진 면책 + 이상소견 추가 의료비용 보상 단서)를 정확히 활성화하여 조기 거절 없이 보상 대상으로 판별.
  2. **`Unknown` 무추궁 통과 및 2축 분기 브리핑**: 영수증 급여/비급여(`field_cost_category = Unknown`)와 특약 가입 여부(`rider_non_severe = Unknown`)에 대해 재차 추궁하지 않고 안심시킨 뒤, `[2. 추가 확인이 필요한 사항]`에서 급여일 때(보통약관 보상)와 비급여일 때(특별약관2 가입 여부에 따른 분기)를 명쾌하게 제시.
  3. **3축 서류 가이던스 적중**: `issue_checkup_abnormal_followup` 포착을 바탕으로 `진료비 세부산정내역서`(기본 검진비와 추가 처치비 분리) 및 `건강검진 결과통보서/진료기록부`(이상 소견 기재)를 정확히 안내.
- **발견된 문제점**:
  - **T3 조기 브리핑 가드 충돌 및 어색한 질문**: T3에서 AI는 `ReadyForBriefing`을 반환했으나, 포괄 필드 `field_institution_and_special_exclusion`이 `Pending`으로 남아 있어 C# 가드(`EarlyBriefingBlockedByCSharpGuard`)가 브리핑을 막고 재질문을 강제함 → 건강검진 내시경 환자에게 *"대학병원 응급실 이용이나 산재·자보 처리 여부"*를 묻는 부자연스러운 4번째 턴 발생.
  - **T2·T3 연속 `"마지막으로 한 가지만 더"` 발화**.

---

### 2.2 `Pilot-02` (`tester-2`) — 일반 허리 염좌(비중증) 복합 청구 + 특약 일부 가입(`중증만 O, 비중증 X`)
- **증적 파일**: [sess_20261202_093512_7597c4.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093512_7597c4.json) | [Sheet Log](file:///d:/PJ_IF/logs/sheet/20261202-09-35-12.log) | [JSONL](file:///d:/PJ_IF/logs/jsonl/20261202-09-35-12.jsonl)
- **잘 작동한 점**:
  1. **부정 발화(`NotApplicable`) 처리**: T1의 *"입원이나 수술은 안 했어요"*를 인식해 `field_admission_stay_details`와 `field_surgical_functional_purpose`를 질문 없이 `NotApplicable`로 마감.
  2. **복합 청구 항목별 분리 판별**: 비급여 항목 면책(`triggersExclusion: true`)이 감지되었음에도 급여 항목이 살아 있으므로 전체 단락(`ShortCircuit`)하지 않고 **급여(진료·일반물리치료·약값 = 보상 대상)**와 **비급여(도수·비타민수액 = 보상 불가)**를 정확히 나누어 결론 제시.
- **발견된 문제점 (핵심 수확)**:
  1. **`NotSubscribed` 스코프 원문 제거에 따른 LLM 역추측 왜곡 (중요)**:
     - T4에서 `rider_non_severe = NotSubscribed`가 반영되자 C# 엔진이 `rider_non_severe` 조항들을 `[SOURCE_CLAUSES]`에서 모두 제거함 (`Guardrail`에서도 `rider_non_severe::art4-injury-3-16`, `art4-injury-3-2` 인용이 비활성 조항으로 차단됨).
     - 그 결과 LLM이 현행 2026-05 약관의 특약2 도수치료 면책 원문을 보지 못하고, *"도수치료는 비중증 비급여(특별약관2)에서만 보장하며 미가입이라 못 받는다"*고 설명함 (실제 약관상 특약2에 가입했더라도 도수치료는 제4조 제16/17호로 면책임!).
  2. **복합 특약 발화에서 Stage 1의 부분 추출 누락**:
     - 유저가 T4에서 *"중증 비급여(특약1)만 넣고 비중증 비급여(특약2)는 안 넣었다"*고 동시에 말했으나, Stage 1이 `rider_non_severe=NotSubscribed`만 기록하고 `rider_severe=Subscribed` 기록을 누락(`Unasked` 유지)함. 이로 인해 T4 2차 `ReadyForBriefing → mode_final_briefing` 전환 시 `rider_severe` 조항들이 빠져 하단 원문 인용에 `특약1` 조문이 첨부되지 못함.
  3. **이미 말한 도수치료 재확인(T1)**: 유저가 1턴에 *"물리치료랑 도수치료 받고"*라고 말했으나 `field_rehab_musculoskeletal`이 T1에 `Pending`으로 남아 일반 물리치료인지 도수치료인지 한 번 더 물음.

---

### 2.3 `Pilot-03` (`tester-3`) — 협심증(산정특례) + 1턴 외래 → 2턴 응급실·5시간 체류 번복 + 간병비·MRI 복합
- **증적 파일**: [sess_20261202_093609_18f054.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093609_18f054.json) | [Sheet Log](file:///d:/PJ_IF/logs/sheet/20261202-09-36-09.log) | [JSONL](file:///d:/PJ_IF/logs/jsonl/20261202-09-36-09.jsonl)
- **잘 작동한 점**:
  1. **`Conflict` 감지 및 `mode_conflict` 비추궁 사실 확인 완벽 작동**:
     - T1 *"외래 진료만 받고 입원 없이 귀가"* → T2 *"죄송해요 대학병원 응급실로 들어가 병실 침대에 5시간 누워 있었어요"* 발화 시, Stage 1이 `field_outpatient_visit_prescription`을 정확히 `Conflict`로 마킹하고 C# 엔진이 `Action=ResolveConflict`로 전환하여 정중히 사실관계를 재확인한 뒤 T3에 깔끔히 해소함.
  2. **6시간 입원 기준(`base::att1-admission`) 원문 대조 정확성**: 5시간 체류 사실을 약관 `<붙임1>`의 `6시간 이상 체류` 기준과 대조해 입원이 아닌 **통원(외래)** 기준으로 보상됨을 명확히 설명.
  3. **산정특례 중증 3대비급여(심장 MRI) + `ItemSpecific` 간병비·제증명료 분리**: 간병비·진단서 발급비는 제외(`art4-*-3-5`), 급여 진료비 및 협심증 산정특례 심장 MRI·피검사는 보상 대상(`rider_severe::art3-3major-1`, `art3-disease-1`)으로 정확히 분리하고 8개 원문 조항을 환각 0건으로 인용.
- **발견된 문제점**:
  1. **부정 답변에 의한 Layer 3 태그 역점화 및 `응급의료관리료` 면책 조항(`art4-disease-3-9`) 슬롯 밀림**:
     - T3에 부수 조립된 `field_medication_injection_purpose`를 닫기 위해 AI가 *"영양제·비타민 주사 맞으셨나요?"*라고 묻고, T4에 유저가 *"아니요 영양제나 비타민 주사 맞은 적 없어요"*라고 답하자 `영양비타민호르몬(Layer 3, +16점)` 태그가 켜지며 영양제 면책 조항(40점)들이 대거 상위 슬롯을 차지함.
     - 반면 `응급진료`는 Layer 1(`9점`)뿐이라 `rider_severe::art4-disease-3-9`(상급종합병원 비응급 응급의료관리료 면책, 21점)가 상위 슬롯에 진입하지 못해 상급종합병원 응급실 비응급 관리료 주의사항이 안내되지 않음.
  2. **소제목 번호 점프**: 2번 축(미확인 사항)이 생략되면서 최종 브리핑 헤더가 `### [1. 약관 원문 기준 안내]` 다음 바로 `### [3. 실무 심사 주요 쟁점 및 서류 점검 가이던스]`로 출력됨.

---

## 3. 도출된 우선순위 개선 과제 요약 (우선순위순)

| 순위 | 구분 | 검출 이슈 | 개선 방향(안) |
| :---: | :---: | :--- | :--- |
| **P1** | **엔진/프롬프트** | `NotSubscribed` 특약 소거 시 해당 특약에서도 면책인 항목(비중증 도수치료 등)을 *"미가입이라 못 받는다"*고 오안내 + Stage 1 복합 특약 발화 부분 누락 (`Pilot-02`) | ① Stage 1 `riderUpdates`에서 가입(`Subscribed`)과 미가입(`NotSubscribed`) 동시 언급 시 양쪽 모두 추출하도록 프롬프트 예시 보강, ② 미가입 특약이라도 원문 없는 보장 범위 역추측 금지(또는 이미 시트에 기록된 면책 근거 보존) |
| **P1** | **태그/점수** | `응급진료`(상급종합병원 응급관리료 `art4-*-3-9`)가 Layer 1이라 타 Layer 3 조항에 밀려 탈락 + AI 질문에 대한 유저의 단순 `"안 맞았어요"` 부정 답변이 신규 Layer 3 고득점 태그를 역점화 (`Pilot-03`) | ① `응급의료관리료`/상급병원 응급특칙의 점수 경쟁력 보강 검토, ② 직전 AI 질문의 예시 단어를 유저가 단순 부정한 경우 Stage 1이 불필요한 신규 Layer 3 세부 태그를 추가하지 않도록 정교화 |
| **P2** | **시트/UX** | 포괄 시트 항목(`field_institution_and_special_exclusion`, 부수 주사 항목)이 끝까지 `Pending`으로 남아 맥락과 동떨어진 확인 질문(검진 중 응급실 질문, 협심증 중 영양제 질문)을 1턴 추가 유발 (`Pilot-01`, `Pilot-03`) | 이미 대화 문맥상 명백히 무관한 부수 면책 확인 항목은 Stage 2가 억지 질문 대신 `NotApplicable`로 닫을 수 있도록 기준 구체화 |
| **P2** | **프롬프트(UX)** | ① 2턴 연속 *"마지막으로 한 가지만 더"* 반복 (`Pilot-01`, `Pilot-02`), ② 2축 생략 시 `[1]` → `[3]` 번호 점프 (`Pilot-03`), ③ 1턴에 이미 말한 도수치료 재질문 (`Pilot-02`) | ① `mode_questionize.md`에서 섣부른 `"마지막으로"` 상투어 금지 및 1턴 기언급 처치 즉시 `Filled` 강화, ② `mode_final_briefing.md` 소제목 번호 자동 순번화(또는 무번호 소제목) |
