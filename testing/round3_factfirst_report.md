# InterFacer Round 3 블라인드 검증 보고서 — 3-Phase Fact-First + Fast-Track + SlotFocusRules

> **검증 일시**: 2026-12-07
> **검증 빌드**: `d:\PJ_IF\runtime\dist\InterFacer.Cli.exe` (`EnableFactFirstPhase: true`, `SlotFocusRules.enabled: true`)
> **자동 테스트 기준**: `InterFacer.Normalizer` (`kb_personal_silson` 20/20 PASS, `insurance_mini_silson` 10/10 PASS) / `InterFacer.Core.Tests` **50/50 PASS (0 경고 · 0 오류)**
> **실제 테스트 대화 & 런타임 로그 아카이브**: [logs/testing log/](file:///d:/PJ_IF/logs/testing%20log/) (총 5개 케이스 × 3종 파일 = 15개 파일)

---

## 1. 핵심 아키텍처 전환 요약 (`Fact-First, Law-Second`)

이전 2-트랙(Option A+) 실험에서 단답형 초반 진입(`"병원 다녀왔어" → "kb실손이야"`) 시 증상 파악 전 51개 조항이 한꺼번에 열리며 대화·질문 품질이 저하되었던 문제를 근본 해결하기 위해, **사용자 협의안(Q1-4 · Q2 · Q3)**을 반영한 **3-Phase Fact-First + SlotFocusRules** 구조를 구현·검증했습니다.

1. **Phase 1 (`FactCollection` — 약관 원문 0개 로딩 기초 사실 수집)**:
   - 외부 스키마([fact_collection_schema.json](file:///d:/PJ_IF/data/templates/insurance/fact_collection_schema.json))와 전용 프롬프트([stage1_fact_collection.md](file:///d:/PJ_IF/data/prompts/stage1_fact_collection.md))만으로 **3가지 큰 뼈대 사실**(`내원 원인/상해·질병`, `진료 형태`, `받은 처치·비용 구분`)을 자연스럽게 먼저 수집.
   - 단답형 발화에서는 조항 0개·시트 항목 0개 상태로 가벼운 일상어 질문 1회만 수행하고, 한 번에 충분한 사실을 말한 원샷 발화에서는 **추가 턴 소모 없이 같은 턴에 Phase 2로 즉시 승격**(중복 Stage 1 LLM 호출 생략).
2. **Q1-4 여지없는 절대 면책 Fast-Track (무의미한 추가 질문 0회)**:
   - `fact_collection_schema.json`의 `fastTrackExclusions`(`overseas_hospital_only`, `pure_cosmetic_only`) 감지 시 잔여 팩트 질문을 생략하고 즉시 Phase 2 원문 조회 → `ShortCircuitExcluded = true` → **질문 모드를 건너뛰고 동일 턴 즉시 `FinalBriefing` 출력**.
3. **Phase 2 (`ActiveExploration`) 정제 조회 + `SlotFocusRules` + `RE-04` / `RE-05` / `CC-06`**:
   - Phase 1의 정제된 `CollectedFacts` + `PositiveFactTags`로 원문 조회.
   - `normalization_rules.json`의 `slotFocusRules`로 단일 확정 상호배타 축(`상해` vs `질병`)의 반대 축 조항과 미언급 특화 면책(`자기공명영상진단`, `3대비급여`)을 사전 배제.
   - `RE-05`: 동점 구간 `ScopeId` 라운드로빈 공정 타이브레이커 적용(`rider_severe` 슬롯 탈락 해소).
   - `RE-04`: 미질문·미언급 `OptionalRider`의 선제적 `Unknown` 오염 차단 + `Unknown` 특약 시 `base::art4bis` 자동 보호 + Stage 2 `unknownRiderScopes` 분기 지시.
   - `CC-06`: `"치료비만"`의 `"비만"` 2음절 오탐 제거.

---

## 2. 블라인드 실사용자 테스트 5종 종합 채점표 (`Gemini 4 Neon High`, `fresh` 순차 실행)

| 케이스 | 세션 ID | 턴 수 | Phase 1 동작 | 핵심 검증 목표 | 판정 | 실제 대화 / 로그 |
| :--- | :--- | :---: | :--- | :--- | :---: | :--- |
| **01. `ff-short`**<br>단답형 → 목디스크 비급여 MRI | `sess_20261207_002717_d9ed11` | 5턴 | Turn 2 `FactCollection` (**원문 0개**) → Turn 3 즉시 승격 | 단답형 초반 가벼운 질문(51개 덤프 해소) & 정확한 MRI 브리핑 | **PASS** | [대화 전문](file:///d:/PJ_IF/logs/testing%20log/01_ff-short_%EB%8B%A8%EB%8B%B5%ED%98%95_%EB%AA%A9%EB%94%94%EC%8A%A4%ED%81%ACMRI_conversation.md) · [런타임](file:///d:/PJ_IF/logs/testing%20log/01_ff-short_%EB%8B%A8%EB%8B%B5%ED%98%95_%EB%AA%A9%EB%94%94%EC%8A%A4%ED%81%ACMRI_runtime.log) · [시트](file:///d:/PJ_IF/logs/testing%20log/01_ff-short_%EB%8B%A8%EB%8B%B5%ED%98%95_%EB%AA%A9%EB%94%94%EC%8A%A4%ED%81%ACMRI_sheet.log) |
| **02. `ff-core-06`**<br>도쿄 손목 상해 해외병원 단독 | `sess_20261207_003220_16ba1b` | **1턴** | `FastTrack: overseas_hospital_only` → **1턴 즉시 `FinalBriefing`** | Q1-4 추가 질문 0회 즉시 면책 안내, `"비만"`/질병/MRI 오염 0건 | **PASS** | [대화 전문](file:///d:/PJ_IF/logs/testing%20log/02_ff-core-06_%EB%8F%84%EC%BF%84%ED%95%B4%EC%99%B8%EB%B3%91%EC%9B%90_FastTrack_conversation.md) · [런타임](file:///d:/PJ_IF/logs/testing%20log/02_ff-core-06_%EB%8F%84%EC%BF%84%ED%95%B4%EC%99%B8%EB%B3%91%EC%9B%90_FastTrack_runtime.log) · [시트](file:///d:/PJ_IF/logs/testing%20log/02_ff-core-06_%EB%8F%84%EC%BF%84%ED%95%B4%EC%99%B8%EB%B3%91%EC%9B%90_FastTrack_sheet.log) |
| **03. `ff-core-09`**<br>간암(C22) 산정특례 제한적 의료기술 | `sess_20261207_003438_3a82be` | 2턴 | Turn 1 수집 완료 → 즉시 승격 | `RE-05` + `SlotFocus`로 `art4-disease-3-10-na-to-ra` (`다목`) 정확 활성화·인용 | **WARN**<br>*(슬롯/인용 PASS, `CC-05` 조건부 오독 잔존)* | [대화 전문](file:///d:/PJ_IF/logs/testing%20log/03_ff-core-09_%EA%B0%84%EC%95%94_%EC%A0%9C%ED%95%9C%EC%A0%81%EC%9D%98%EB%A3%8C%EA%B8%B0%EC%88%A0_conversation.md) · [런타임](file:///d:/PJ_IF/logs/testing%20log/03_ff-core-09_%EA%B0%84%EC%95%94_%EC%A0%9C%ED%95%9C%EC%A0%81%EC%9D%98%EB%A3%8C%EA%B8%B0%EC%88%A0_runtime.log) · [시트](file:///d:/PJ_IF/logs/testing%20log/03_ff-core-09_%EA%B0%84%EC%95%94_%EC%A0%9C%ED%95%9C%EC%A0%81%EC%9D%98%EB%A3%8C%EA%B8%B0%EC%88%A0_sheet.log) |
| **04. `ff-core-10`**<br>산재 어깨 급여+비급여 MRI (`R-Unk`) | `sess_20261207_003719_78278f` | 3턴 | Turn 1 수집 완료 → 즉시 승격 | `RE-04` 특약2 정상 질문 → `Unknown` → `base::art4bis` + 양쪽 분기 | **PASS**<br>*(경미 LaTeX 1건)* | [대화 전문](file:///d:/PJ_IF/logs/testing%20log/04_ff-core-10_%EC%82%B0%EC%9E%AC%EC%96%B4%EA%B9%A8MRI_%ED%8A%B9%EC%95%BD%EB%AA%A8%EB%A6%84_conversation.md) · [런타임](file:///d:/PJ_IF/logs/testing%20log/04_ff-core-10_%EC%82%B0%EC%9E%AC%EC%96%B4%EA%B9%A8MRI_%ED%8A%B9%EC%95%BD%EB%AA%A8%EB%A6%84_runtime.log) · [시트](file:///d:/PJ_IF/logs/testing%20log/04_ff-core-10_%EC%82%B0%EC%9E%AC%EC%96%B4%EA%B9%A8MRI_%ED%8A%B9%EC%95%BD%EB%AA%A8%EB%A6%84_sheet.log) |
| **05. `ff-core-05`**<br>코골이 수면다원검사 → `G47.3` `U-Resume` | `sess_20261207_004011_352f15` | 5턴 | Turn 1 수집 완료 → 즉시 승격 | `G47.3` 예외 분기 + `U-Resume` 결론 전환 (`FinalBriefing → Active → FinalBriefing`) | **PASS**<br>*(경미 LaTeX 1건)* | [대화 전문](file:///d:/PJ_IF/logs/testing%20log/05_ff-core-05_%EC%BD%94%EA%B3%A8%EC%9D%B4G473_%EC%9D%B4%EC%96%B4%ED%95%98%EA%B8%B0_conversation.md) · [런타임](file:///d:/PJ_IF/logs/testing%20log/05_ff-core-05_%EC%BD%94%EA%B3%A8%EC%9D%B4G473_%EC%9D%B4%EC%96%B4%ED%95%98%EA%B8%B0_runtime.log) · [시트](file:///d:/PJ_IF/logs/testing%20log/05_ff-core-05_%EC%BD%94%EA%B3%A8%EC%9D%B4G473_%EC%9D%B4%EC%96%B4%ED%95%98%EA%B8%B0_sheet.log) |

---

## 3. 항목별 상세 개선 확인 및 잔여 과제

### 해결 완료 (`RESOLVED`)
- **단답형 초반 대화 품질 복원 (`ff-short`)**: Turn 2(`"kb실손이야"`)에서 원문 조항 **0개** 상태로 *"어디가 불편하시거나 다쳐서 병원에 가셨는지, 입원인지 통원 진료인지"*만 부드럽게 질문(기존 2-트랙 51개 조항 덤프 완전 해소).
- **Q1-4 절대 면책 Fast-Track (`ff-core-06`)**: 도쿄 현지 병원 손목 상해 발화에서 1턴 만에 `overseas_hospital_only` 감지 → 추가 질문 0회로 즉시 `FinalBriefing` 출력, `CC-06` `"비만"` 오탐 및 질병·MRI 혼입 **0건**.
- **`RE-05` + `SlotFocusRules` (`ff-core-09`)**: Core Round 2에서 슬롯 탈락했던 `rider_severe::art4-disease-3-10-na-to-ra` (`다목` 제한적 의료기술) 정상 활성화·무변형 원문 인용 성공, `나목/다목` 오기 0건, 미가입 특약2 추측 언급 0건.
- **`RE-04` + `CD-07` (`ff-core-10`)**: 선제적 `Unknown` 오염을 차단하여 AI가 특약2 가입 여부를 정상 질문했고, `"모름"` 답변 후 `base::art4bis` 자동 보호 + `[특약 가입 시]` vs `[특약 미가입 시]` 양쪽 분기 및 증권·앱·고객센터 확인 방법 정확 안내.
- **`U-Resume` 이어하기 (`ff-core-05`)**: 1차 브리핑(`G47.3` 유무 분기) 직후 진단서 `G47.3` 추가 입력 시 1턴 만에 즉시 보상 가능 결론으로 재브리핑 완료.

### 후속 정교화 후보 (3건 — 소규모 보강 과제)
1. **`CD-09` LaTeX 후처리 (`ResponseGuardrail`)**: 프롬프트 금지 지시에도 Gemma4가 분기 화살표에서 `$\rightarrow$`를 간헐 출력함(`ff-core-10`, `ff-core-05`). `ResponseGuardrail`에서 결정론적 정규식 치환(`$\rightarrow$` → `→` 등)으로 100% 원천 제거 권장.
2. **`CC-05` 제한적 의료기술 `StrictShortCircuit` 조건부 전환 (`ff-core-09`)**: `rider_severe::art4-disease-3-10-na-to-ra`가 `GQ-19` 호환을 위해 `StrictShortCircuit`으로 유지되어 있어, 고시 기준(`사용목적·대상·시술방법`) 위반 여부를 묻지 않고 무조건 면책으로 단락 종료함. 향후 컴파일러에서 `ConditionalWithException`으로 전환 + `GQ-19` 동기화 시 완전 해결 가능.
3. **Phase 1 `riderUpdates` 스키마 예시 보강 (`stage1_fact_collection.md`)**: 1턴에 특약 가입/미가입을 명시한 경우(`ff-core-09`, `ff-core-05`) Phase 1이 `riderUpdates: []`로 비워두어 Phase 2에서 재확인한 현상. 프롬프트 출력 JSON 예시에 `{ "scopeId", "state" }` 형태를 명시하면 1턴 즉시 반영 가능.
