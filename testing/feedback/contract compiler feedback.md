# Contract Compiler Feedback — 계약서 정규화 · 도메인 템플릿 · 점수/시트 매핑 피드백

> **책임 층위**: 오프라인 컨트랙트 컴파일러 및 도메인 공통 템플릿 층 (`Contract Compiler & Domain Templates`)
> **주요 수정 대상**: `d:\PJ_IF\compiler\` (`InterFacer.Normalizer`) 및 `d:\PJ_IF\data\templates\insurance\` (`master_tag_template.json`, `master_lexicon_template.json`, `sheet_field_template.json`, `master_issue_template.json`, `normalization_rules.json` → 수정 후 패키지 재컴파일)
> **관리 원칙**: 테스트 라운드에서 발견된 **태그 계층·신호어 설계, 349개 조항 슬롯 경합, 상담 시트 항목(`sheet_field_template`) 입도, 자동 링크(`autoLinkingRules`), 실무 쟁점 트리거** 관련 이슈를 기록·추적한다.

---

## 이슈 요약 대시보드

| ID | 상태 | 우선순위 | 이슈 제목 | 발견 테스트 / 로그 스템 | 재검증 결과 (Round 1.5) | 연관 타 층위 |
| :---: | :---: | :---: | :--- | :--- | :--- | :---: |
| **`CC-01`** | `[RESOLVED]` | **P1** | `응급진료` 태그가 Layer 1(9점)에 머물러 상급종합병원 비응급 `응급의료관리료` 면책(`art4-*-3-9`)이 상위 슬롯에서 탈락 | `Pilot-03` (`20261202-09-36-09`) | `응급진료` Layer 3 승격 → `retest-3` (`20261203-02-35-38` T2~T4) `field_emergency_room_status`·`issue_emergency_status` 포착 및 응급관리료 안내 성공 | `RE-01` |
| **`CC-02`** | `[RESOLVED]` | **P2** | 포괄 시트 항목(`field_institution_and_special_exclusion`)에 이질적 요건 5종이 합쳐져 문맥 외 질문을 유발 | `Pilot-01` (`20261202-09-34-23`)<br/>`Pilot-03` (`20261202-09-36-09`) | 3분할(`12→14종`) 재컴파일(`20/20`) → `retest-1` (`20261203-02-34-23`) 응급실 오질문 0건, 3턴 완료 | `CD-03` |
| **`CC-03`** | `[RESOLVED]` | **P2** | MRI·심장 검사 질의 시 무관한 `[주사료]` 정의 조항이 함께 활성화되어 불필요한 주사 시트 항목(`field_medication_injection_purpose`) 조립 | `Pilot-03` (`20261202-09-36-09`) | `"용어의 뜻은"` → `"용어의 뜻은 <붙임1>"` 정밀화 → `retest-3` (`20261203-02-35-38`) 주사 항목 미조립·영양제 오질문 0건 | `CD-03`, `RE-01` |
| **`CC-04`** | `[RESOLVED]` | **P3** | 응급실 언급이 없는 건강검진 내시경 질의에서 `rider_non_severe::art4-mri-4-9`가 켜져 `issue_emergency_status` 부수 포착 | `Pilot-01` (`20261202-09-34-23`) | `응급진료` Layer 3화로 `onlyWhenLayer3Empty` 오부착 차단 → `retest-1` (`20261203-02-34-23`) `issue_emergency_status` 혼입 0건 | — |
| **`CC-05`** | `[OPEN]` | **P1** | `rider_severe::art4-*-10-na-to-ra` 조건부 신의료기술 면책의 과잉 `StrictShortCircuit` 판정 및 `신의료첨단재생` 22+조항 동점 슬롯 독식 | `Core-09` (`20261203-20-26-54`) | — *(Core Round 2 신규)* | `RE-05`, `CD-08` |
| **`CC-06`** | `[OPEN]` | **P2** | 한국어 2음절 부분일치 오탐: `비만요실금`의 `"비만"` 키워드가 `"치료비만"`(`~비용만`)에 오매칭되어 무관 조항 6건·시트 오염 | `Core-06` (`20261203-20-26-24`) | — *(Core Round 2 신규)* | — |
| **`CC-07`** | `[OPEN]` | **P3** | 해외 의료기관 단독 청구 시 `보통약관(base)` 국내 요양기관 전제 조항 원문 매핑 보강 및 무관 질병·MRI 해외 면책 혼재 | `Core-06` (`20261203-20-26-24`) | — *(Core Round 2 신규)* | `CD-11` |

---

## 상세 이슈 내역 (Pilot Round 1 — 2026-12-02)

### [CC-01] `[OPEN]` (P1) `응급진료` 태그의 점수 열세로 상급종합병원 비응급 `응급의료관리료` 면책 조항(`art4-*-3-9`) 슬롯 탈락

- **발견 로그 및 위치**:
  - Main Log: [20261202-09-36-09.log](file:///d:/PJ_IF/logs/20261202-09-36-09.log#L180-L195) (`Turn 2 DetEngine`), [L470-L485](file:///d:/PJ_IF/logs/20261202-09-36-09.log#L470-L485) (`Turn 4 DetEngine`)
  - Sheet Log: [20261202-09-36-09.log](file:///d:/PJ_IF/logs/sheet/20261202-09-36-09.log#L58), [L81-L85](file:///d:/PJ_IF/logs/sheet/20261202-09-36-09.log#L81-L85), [L163-L166](file:///d:/PJ_IF/logs/sheet/20261202-09-36-09.log#L163-L166)
  - Session JSON: [sess_20261202_093609_18f054.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093609_18f054.json#L27-L93), [L348-L369](file:///d:/PJ_IF/data/sessions/sess_20261202_093609_18f054.json#L348-L369)
  - JSONL Stream: [20261202-09-36-09.jsonl](file:///d:/PJ_IF/logs/jsonl/20261202-09-36-09.jsonl) (`Turn 2~4 DeterministicEngineEvaluated`)
- **발견된 현상**:
  - `Pilot-03` 이용자가 `Turn 2`에서 ***"대학병원 응급실로 들어갔었고"***라고 명확히 발화하여 `응급진료` 태그가 정상 활성화되었음.
  - 그러나 `Turn 2 ~ Turn 4` 내내 `activatedClauseIds`(최대 47개 ON)에 상급종합병원·권역응급의료센터 비응급 응급의료관리료 면책 조항인 **`rider_severe::art4-disease-3-9`(및 `base::art4-disease-3-4` 외 특약 응급관리료 조항)**와 실무 쟁점 **`issue_emergency_status`가 끝내 진입하지 못함**.
  - 결과적으로 최종 브리핑에서 대학병원 응급실 이용 시 응급환자 해당 여부에 따른 응급의료관리료 면책 경계 안내가 누락됨(`tester-3`도 소감에서 직접 아쉬운 점으로 피드백함).
- **원인 및 관련 템플릿 파일**:
  - [master_tag_template.json](file:///d:/PJ_IF/data/templates/insurance/master_tag_template.json#L65-L70)에서 `응급진료`가 **Layer 1(`6점 + 어휘매칭 3점 = 9점`)**으로만 분류되어 있고 별도의 Layer 3(`+16점`) 특칙 태그가 없음.
  - 반면 동일 세션에서 함께 켜진 `MRI영상`(`Layer 3, +16점`), `산재자보`(`Layer 3, +16점`), `영양비타민호르몬`(`Layer 3, +16점`, `RE-01` 참조) 보유 조항들이 `37~56점`대를 형성하면서, `21점` 수준에 그친 `rider_severe::art4-disease-3-9`가 `MaxActiveClauses: 24` 커트라인 밖으로 밀려남.
- **개선 방향**:
  - `상급종합병원·권역응급의료센터 응급의료관리료`는 약관 제4조 내에서도 매우 구체적인 표적 면책 특칙이므로, `응급진료`(또는 `응급실관리료특칙`)를 Layer 3 수준으로 승격·분리하거나 세부 표적 면책 태그 가중치를 보강하여 `"응급실"` 발화 시 `art4-*-3-9` 및 `issue_emergency_status`가 다른 담보 조항들에 밀리지 않고 확실히 Top 슬롯에 진입하도록 개선.

---

### [CC-02] `[OPEN]` (P2) 포괄 시트 항목(`field_institution_and_special_exclusion`) 과밀 설계로 인한 이질적 질문 유도

- **발견 로그 및 위치**:
  - Main Log: [20261202-09-34-23.log](file:///d:/PJ_IF/logs/20261202-09-34-23.log#L366-L370), [L491](file:///d:/PJ_IF/logs/20261202-09-34-23.log#L491) (`Turn 3`)
  - Sheet Log: [20261202-09-34-23.log](file:///d:/PJ_IF/logs/sheet/20261202-09-34-23.log#L46), [L122](file:///d:/PJ_IF/logs/sheet/20261202-09-34-23.log#L122), [L162-L163](file:///d:/PJ_IF/logs/sheet/20261202-09-34-23.log#L162-L163)
  - Session JSON: [sess_20261202_093423_a6b1c7.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093423_a6b1c7.json#L262-L284)
- **발견된 현상**:
  - `Pilot-01`(건강검진 내시경 용종 제거)에서 일반 질병 면책 조항(`art4-disease-3-5` 간병비·제증명료, `art4-disease-3-6` 산재·자보 등)이 부수로 켜지자 `field_institution_and_special_exclusion` 시트 필드가 조립됨.
  - 해당 필드의 `questionHint`가 *"방문 병원 종류(해외병원·대학병원 응급실 등), 산재·자보 처리 여부 또는 청구하려는 비용 항목 확인"*으로 묶여 있다 보니, AI가 이 필드를 채우기 위해 종합검진센터 내시경 환자에게 *"대학병원 응급실을 통해 진료받으셨거나 산재·자보 처리하셨나요?"*라고 한데 묶어 질문함 (`CD-03` 참조).
- **원인 및 관련 템플릿 파일**:
  - [sheet_field_template.json](file:///d:/PJ_IF/data/templates/insurance/sheet_field_template.json#L97-L105)에서 성격이 전혀 다른 5개 태그(`해외병원`, `응급진료`, `산재자보`, `부대비진료비용`, `고의자의입원`)가 단일 시트 항목 `field_institution_and_special_exclusion` 하나에 모두 매핑되어 있음.
  - 그중 하나(예: 산재·자보 또는 간병비 조항)만 스쳐서 켜져도 해당 복합 필드가 열리고, LLM은 필드의 `title`·`questionHint` 전체를 보고 응급실까지 묶어서 질문하게 됨.
- **개선 방향**:
  - `sheet_field_template.json`에서 ① **응급실 내원·응급환자 분류(`응급진료`)**, ② **타 보험(산재·자동차보험) 중복 처리 여부(`산재자보`)**, ③ **간병비·제증명료 등 비진료 부대비용(`부대비진료비용`)** 등 실제 질문 맥락이 다른 축을 분리하거나, 부수 면책 조항이 광역 시트 질문을 강제 유발하지 않도록 `triggerAnyTags` / `triggerTextKeywords` 매핑 입도를 세분화.

---

### [CC-03] `[OPEN]` (P2) 심장 MRI 질의에서 무관한 `[주사료]` 정의 조항(`art2-injection`)이 활성화되어 불필요한 주사 시트 항목 조립

- **발견 로그 및 위치**:
  - Main Log: [20261202-09-36-09.log](file:///d:/PJ_IF/logs/20261202-09-36-09.log#L180-L195) (`Turn 2 DetEngine: NewlyComposedFields에 field_medication_injection_purpose 포함`)
  - Sheet Log: [20261202-09-36-09.log](file:///d:/PJ_IF/logs/sheet/20261202-09-36-09.log#L76), [L84](file:///d:/PJ_IF/logs/sheet/20261202-09-36-09.log#L84), [L113](file:///d:/PJ_IF/logs/sheet/20261202-09-36-09.log#L113)
  - Session JSON: [sess_20261202_093609_18f054.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093609_18f054.json#L280-L301)
- **발견된 현상**:
  - `Pilot-03` 이용자는 협심증 응급실 방문·심장 MRI·피검사·간병비만 말했고 약이나 주사는 단 한 번도 언급하지 않았음(`약제투여` 태그 미활성 상태).
  - 그런데 `Turn 2`에서 `산정특례중증 + 비급여 + 질병 + 계약특칙` 등의 Layer 2 조합 점수만으로 **`rider_severe::art2-injection`(`24점`, `[주사료]` 정의 조항)**이 Top 24 안에 진입함!
  - 이로 인해 `field_medication_injection_purpose` 시트 항목과 `issue_nutrient_offlabel_purpose` 쟁점이 자동 조립되었고, 결국 `Turn 3`에서 *"혹시 영양제나 비타민 주사 맞으셨나요?"*라는 불필요한 질문을 유발함.
- **원인 및 관련 템플릿 파일**:
  - `rider_severe::art2-injection` 조항의 태그 구성을 보면 Layer 1(`약제투여`)이 매칭되지 않더라도 스코프 추론으로 부여된 다수의 Layer 2 태그(`비급여`, `산정특례중증`, `질병` 등) 합산 점수만으로 `MinActivationScore`를 훌쩍 넘어 상위권에 진입함.
  - 관련 파일: [normalization_rules.json](file:///d:/PJ_IF/data/templates/insurance/normalization_rules.json) (`scopeStructuralInference`, `scoring`), [metadata.json](file:///d:/PJ_IF/data/policies/kb_insurer/kb_personal_silson/versions/2026-05/metadata.json).
- **개선 방향**:
  - `[주사료]`(`art2-injection`)나 `[근골격계 이학요법치료]`(`art2-musculo` — `Pilot-03`에서도 20점으로 함께 켜짐!) 같은 **세부 치료수단 전용 `Definition` 조항**은 해당 Layer 1/3 핵심 행위 태그(`약제투여`, `재활물리치료`, `도수충격파증식` 등)가 하나도 켜지지 않은 상태에서는 스코프 공통 Layer 2 태그(`비급여+산정특례중증`)만으로 단독 상위 진입하지 않도록 스코프 추론 또는 점수 게이팅 규칙 정교화 검토.

---

### [CC-04] `[OPEN]` (P3) 응급실 언급 없는 검진 내시경 질의에서 `rider_non_severe::art4-mri-4-9` 진입으로 `issue_emergency_status` 부수 포착

- **발견 로그 및 위치**:
  - Sheet Log: [20261202-09-34-23.log](file:///d:/PJ_IF/logs/sheet/20261202-09-34-23.log#L53), [L90](file:///d:/PJ_IF/logs/sheet/20261202-09-34-23.log#L90), [L171](file:///d:/PJ_IF/logs/sheet/20261202-09-34-23.log#L171)
  - Session JSON: [sess_20261202_093423_a6b1c7.json](file:///d:/PJ_IF/data/sessions/sess_20261202_093423_a6b1c7.json#L69), [L324-L332](file:///d:/PJ_IF/data/sessions/sess_20261202_093423_a6b1c7.json#L324-L332)
- **발견된 현상**:
  - `Pilot-01`(건강검진 대장내시경 용종 제거) `Turn 1`부터 `rider_non_severe::art4-mri-4-9`(특약2 자기공명영상진단 제4조 제9호 비응급 응급의료관리료 면책)가 활성화되면서 시트의 `detectedIssues`에 `issue_emergency_status`가 끝까지 함께 올라옴(다행히 Stage 2가 문맥상 걸러내어 최종 브리핑 본문 오염은 없었음).
- **원인 및 관련 템플릿 파일**:
  - 특약2 `(3)비급여 자기공명영상진단` 하위의 면책 조항(`art4-mri-*`)들에 `검사촬영` 등 일반 태그가 붙어 있어, `MRI영상` 태그가 없는 일반 내시경·조직검사 질의에서도 동점권으로 Top 24에 진입함.
  - 관련 파일: [normalization_rules.json](file:///d:/PJ_IF/data/templates/insurance/normalization_rules.json#L110-L115) (`scopeStructuralInference` — 현재 `자기공명영상진단` `Coverage`에만 `MRI영상`(Layer 3)이 추론 부착되고 `art4-mri-*` `Exclusion`에는 `MRI영상`이 안 붙어 `HasNoUnmatchedLayer3 == true` 우대까지 받음!).
- **개선 방향**:
  - `normalization_rules.json`의 `scopeStructuralInference`에서 `matchInCoverageItem: "자기공명영상진단"`의 `onlyForRoles`를 `["Coverage"]`에서 **`["Coverage", "Exclusion"]`**으로 확장하면, `art4-mri-*` 면책 조항들도 `MRI영상`(Layer 3)을 보유하게 되어 MRI 미언급 일반 검사 질의에서 부당하게 상위 슬롯을 점유하는 현상이 즉시 해소됨!


---

## 상세 이슈 내역 (Core Round 2 — 2026-12-03)

### [CC-05] `[OPEN]` (P1) `rider_severe::art4-*-10-na-to-ra` 조건부 신의료기술 면책의 과잉 `StrictShortCircuit` 판정 및 `신의료첨단재생` 슬롯 독식

- **발견 로그 및 위치**:
  - Main Log: [20261203-20-26-54.log](file:///d:/PJ_IF/logs/20261203-20-26-54.log#L184-L270) (`Core-09` Turn 2 `ActiveClauses` 및 `StrictShortCircuit/EncounterWide`)
  - Sheet Log: [20261203-20-26-54.log](file:///d:/PJ_IF/logs/sheet/20261203-20-26-54.log#L30-L77)
- **발견된 현상**:
  1. `rider_severe::art4-disease-3-10-na-to-ra`와 `rider_severe::art4-3major-4-10-na-to-ra`의 상위 리드문(`parentLeadText`)은 `"의료법령에 따라 보건복지부장관이 고시한 사용목적, 사용대상, 시술방법 등에 **맞지 않게 사용된** 다음 각 목의 의료기술"`이라는 **조건부 면책**인데도, 컴파일러가 `StrictShortCircuit/EncounterWide`로 분류함(비중증 특약2 `art4-disease-3-11`의 무조건 면책과 약관 구조가 다름).
  2. `신의료첨단재생` 태그가 `rider_non_severe`의 22개 면책 조항(`art4-disease-3-10~15,19`, `art4-injury-3-9~14,18`, `art4-mri-4-10~15,19`)과 `rider_severe`에 전부 동일 `score=36, Pin`으로 매핑되어 슬롯을 독식, 간암 산정특례 환자에게 정작 필요한 `rider_severe::art2-severe-disease`와 `rider_severe::art4-disease-3-10-na-to-ra`가 탈락함(`RE-05` 연계).
- **개선 방향**:
  - 컴파일러 면책 강도 규칙에서 `parentLeadText`에 `"맞지 않게 사용된"` 등 조건부 위반 전제가 포함된 `rider_severe::art4-*-10-na-to-ra`는 `StrictShortCircuit` 대신 `ConditionalWithException`으로 분류.
  - `신의료첨단재생` 태그를 세부 항목(`제한적의료기술` vs `평가유예` vs `혁신의료기술` vs `첨단재생의료`)으로 입도 분리하거나 `rider_non_severe::art4-*-10~15,19` 과밀 매핑 완화.

---

### [CC-06] `[OPEN]` (P2) 한국어 2음절 부분일치 오탐: `비만요실금`의 `"비만"` 키워드가 `"치료비만"`(`~비용만`)에 오매칭

- **발견 로그 및 위치**:
  - Main Log: [20261203-20-26-24.log](file:///d:/PJ_IF/logs/20261203-20-26-24.log#L24-L55) (`Core-06` Turn 1 `LexicalTagsMatched`: `비만요실금`)
  - Sheet Log: [20261203-20-26-24.log](file:///d:/PJ_IF/logs/sheet/20261203-20-26-24.log#L30-L47) (`field_specific_disease_kcd_exception` 오염 조립)
  - Template: [master_lexicon_template.json](file:///d:/PJ_IF/data/templates/insurance/master_lexicon_template.json#L850-L862)
- **발견된 현상**:
  - `"오직 일본 현지 병원 치료비만 실손 청구하려고 하는데"` 발화에서 `everydayTerms`의 `"비만"`이 `"치료비만"`(`치료비` + 보조사 `만`)에 부분일치해 `비만요실금` 태그가 점화됨 → 무관한 비만·요실금 면책 조항 6개(`art4-disease-2-5/6`, `art4-mri-3-5/6`, `art4-3major-3-5/6`)와 시트 항목이 오염 유입됨.
- **개선 방향**:
  - `master_lexicon_template.json`에서 `"비만"` 단독 2음절 부분일치 대신 어절 경계/복합어(`"비만치료"`, `"비만증"`, `"고도비만"`, `"비만약"`, `"E66"`) 또는 `KeywordTagMatcher` 한국어 부정 선행문자 예외(`치료비만`/`진료비만`/`검사비만`/`입원비만`/`약제비만`/`수술비만` 등 `비` 뒤의 조사 `만` 차단) 도입.

---

### [CC-07] `[OPEN]` (P3) 해외 의료기관 단독 청구 시 `보통약관(base)` 국내 요양기관 전제 조항 매핑 보강

- **발견 로그 및 위치**:
  - Main Log: [20261203-20-26-24.log](file:///d:/PJ_IF/logs/20261203-20-26-24.log#L110-L150) (`Core-06` Turn 1 최종 인용)
- **발견된 현상**:
  - 일본 현지 병원 상해 외래 진료 청구에서 `rider_non_severe` 해외 면책 조항 3건(`art4-injury-3-7`, `art4-disease-3-8`, `art4-mri-4-8`)만 인용되고, 본문에서 언급한 보통약관 국내 요양기관 전제 조항(`base::art3-injury-1` 또는 `base::att1-hospital`) 원문이 함께 매핑·인용되지 못함.
- **개선 방향**:
  - `해외병원` 태그 활성 시 보통약관 국내 요양기관 정의(`base::att1-hospital` 등)가 기본 근거로 함께 공급될 수 있도록 태깅/연동 보강 검토(`CD-11` 연계).
