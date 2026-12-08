# AUTHORING_GUIDE — 계약 원문(`source.json`) 및 도메인 템플릿 작성 표준 가이드

> **규범 우선순위**: `AUTHORING_GUIDE.md` & `PATTERN_AND_BOUNDARY_SPEC.md` > `insurance_mini_silson/` 예시 > 기존 초기 데이터(`kb_personal_silson_202605_source.json`).

---

## 1. 절대 원칙 (Process Purity & Parser Rules)

1. **수동 메타데이터 기재 절대 금지**:
   - `source.json`에는 오직 약관 원문과 문서 구조 정보만 기록합니다.
   - 태그(`tagLayers`), 시트 항목(`requiredFieldIds`), 연결 조항(`linkedClauseIds`), 면책 마커(`exclusionMode`/`exclusionScope`), 실무 쟁점(`issuePatternIds`)을 수동 기입하거나, 특정 태그를 유도하기 위해 **원문에 없는 단어를 `verbatimText`, `parentLeadText`, `articleTitle`에 끼워 넣는 행위를 엄격히 금지**합니다.
2. **JSON 주석 표준 (`"_comment"` 전용)**:
   - `InterFacer.Normalizer`는 `System.Text.Json` 기본 옵션(`//` 및 `/* */` 주석 파싱 실패, 후행 쉼표 실패)을 사용합니다.
   - 입력 JSON 내에 패턴 근거·주의사항을 남길 때는 반드시 **`"_comment": "..."` 문자열 속성**만 사용합니다(역직렬화 시 자동 무시되며 산출물에 누출되지 않음).
3. **고유 식별자 중복 금지 (`ArgumentException` 크래시 방지)**:
   - `clauseId`, `scopeId`, `tagId`, `fieldId`, `issuePatternId`에 중복 문자열이 있으면 검증 리포트 출력 전에 `ToDictionary()` 단계에서 즉시 예외 종료되므로 유일성을 보장해야 합니다.

---

## 2. 원문 무변형의 정의 — 허용 변환 화이트리스트 (`V1 ~ V6`)

컴파일러(`PolicyPackageValidator`)는 `source.verbatimText == clauses.text`만 대조하므로, PDF 추출 텍스트를 `source.json`의 `verbatimText`로 옮길 때 아래 **`V1~V6` 외의 텍스트 수정은 일절 금지**합니다.

| 규칙 | 명칭 | 허용 변환 기준 |
| :--- | :--- | :--- |
| **V1** | 단락 내 물리적 줄바꿈 결합 | PDF 폭 때문에 문장 중간에서 끊긴 줄바꿈만 한 줄로 잇습니다. 어절 내부 분절(`입원실\n료`)은 공백 0칸(`입원실료`), 어절 경계 분절(`질병으로\n병원에`)은 공백 1칸(`질병으로 병원에`)으로 결합합니다. *(신호어 매칭 정확도에 직결)* |
| **V2** | 논리 단락 및 분수 산식 개행 보존 | 항(`①`), 호(`1.`), 목(`가.`), 각주(`주)`, `*`) 시작 앞에는 `\n`을 유지합니다. **분수·계산식**(`건강보험 본인부담률 =\n분자\n분모`)은 원문에 없는 `/`, `÷` 기호를 절대 임의 삽입하지 않고 행간 `\n` 개행을 그대로 보존합니다. |
| **V3** | 페이지 인공물 제거 (원문 오탈자 보존) | 추출 마커(`=== Page N ===`), 하단 쪽번호(`- 2 -`), 페이지 넘김으로 단순 반복된 표 머리글만 제거합니다. 원문 자체의 오탈자나 중복 어절(예: `"근골격계 이학요법치료 치료행위에"`, 깨진 꺾쇠 등)은 **임의 교정하지 않고 원문 그대로 보존**한 뒤 `"_comment"`에만 기록합니다. |
| **V4** | 세로쓰기 표 셀 복원 | 좁은 표 셀에서 한 글자씩 개행된 어절(`근\n골\n격\n계`)은 개행을 제거해 원래 어절(`근골격계`)로 복원합니다. |
| **V5a** | 2열 Key-Value 표 단일 직렬화 | 용어 정의 표, 보장 `구분/보상금액` 표, 긴 조건의 중첩 2열 `<표1>` 모두 길이와 무관하게 예외 없이 **`[좌측열 원문] 우측열 원문`** 으로 행당 1줄 직렬화합니다(`=>` 등 임의 기호 금지). 세로 병합 2열 정의표(`V5a-rowspan`)는 말단 용어별로 `[항암제] 정의...` 행을 평탄화하고 상위 그룹은 `hierarchyPath`에 기록합니다.<br/>예: `[「의료법」 제3조 제2항에 의한 의료기관(동법 제3조의3에 의한 종합병원은 제외)...] 1만원, 보장대상 의료비의 20%, 보장대상의료비에 건강보험 본인부담률을 곱한 금액주) 중 큰 금액` |
| **V5b** | 3열 이상 다열 표 파이프 직렬화 | 원문 최상단 헤더 열 수 그대로 **표준 GFM 파이프 표(`\| 헤더1 \| 헤더2 \| 헤더3 \|` + 구분선 `\| --- \| --- \| --- \|` 필수 포함)** 로 직렬화합니다(임의 서브헤더 열 추가 금지). 상위 헤더 아래 하위 2열이 병합 분할된 표(`V5b-colspan`, 예: `3대비급여 <표1>`)는 열 수를 늘리지 않고 첫 셀 안에서 **`항목명: 세부설명`** 으로 결합합니다. *(주의: 파이프 표에는 `[키]` 대괄호가 없으므로 비대괄호 `policySignals` 병행 등록 필수)* |
| **V5c** | 표 캡션 보존 및 역전 복원 | `<표1>`, `<부표>` 등 표 제목은 직렬화 표 바로 위에 보존합니다. PDF 추출 순서 역전으로 표 하단에 밀려 추출된 캡션은 표 상단으로 복원하고 `trace_map.md`에 기록합니다. |
| **V6** | 각주 부착 및 페이지 교차 혼입 복원 | 본문 내 `주)`, `*` 표지는 그대로 두고 각주 본문은 해당 블록 말미에 `\n주) ...`로 부착합니다. 다음 페이지 하단이나 타 조문 아래로 밀려 추출된 각주 꼬리·표 말미 행은 원래 논리 조항으로 복원 결합하고 `trace_map.md`에 비연속 줄 범위를 모두 기재합니다. |

---

## 3. 영역(`zone`) 및 역할(`clauseRole`) 판정 기준

### 3.1 `zone` 5종 분류 (대소문자 정확 일치 필수!)
Stage N1은 대소문자를 무시하나 Stage N6a 검증기는 **`"NormativeContract"`** 와 **`"GlossaryAndSynonym"`** 정확 일치만 인정하므로 대소문자 오타를 엄금합니다.

- **`"NormativeContract"` (통과)**: 해당 도메인의 상담·판별 목적에 부합하는 보장 요건, 지급 한도/공제, 면책 사유, 청구 서류·지급 절차, 알릴 의무·사기·시효, 다수보험·준용 규정, 지급이율 `<부표>` 등 핵심 본문·특약·추가약관 조문.
  - **조문 한정 도메인 선별 원칙**: 본문·특약의 **조문(`제N조`)** 에 한하여 도메인 판별 목적과 무관한 순수 일반 행정·보험료 납입/연체/환급·파산·관할법원·개인정보보호·예금자보호·단순 공시안내 조문은 억지로 수록하지 않고 패스(미수록)합니다. *(단, 이 선별 기준을 `<붙임1> 용어의 정의`나 `purifiedTermPairs` 등 조문 외 다른 영역으로 확대 적용하여 임의 삭제하는 것은 금지합니다.)*
- **`"GlossaryAndSynonym"` (통과)**: 보통약관 `<붙임1> 용어의 정의`, 각 특약 `제2조(용어의 정의)`, 부부/가족가입 특약의 `【용어풀이】` 등 규범적 정의 조문.
- **`"ReferenceContext"` (배제)**: 주요내용 요약서, 가입자 유의사항, 앞부분 비규범 `보험용어 해설`, 조문 아래 단순 보충 `【설명】`·`【예시】`·타임라인 화살표 도해, `※` 제도 안내, 민원·분쟁 사례.
- **`"ExcludedBoilerplate"` (배제)**: 표지, 목차, 갱신 보험료 단순 예시표.
- **`"StatuteAppendix"` (배제)**: 약관 말미 부록 `【법규1】~【법규N】` 외부 법령 원문 단순 전재(통과 시 `external_refs.json` 오염).

> **`【…】` 박스 라벨 3분류 기준**: ① 단순 설명·예시(`【가지급보험금】`, 외부법령 전재형 `【용어해설】`)는 배제(`ReferenceContext`/`StatuteAppendix`), ② 특정 단일 조문 요건만 구체화하는 짧은 박스(제13조 `【직업】`)는 해당 조문 본문 말미 유지, ③ 스코프 전반의 피보험자 자격을 정하는 정의(부부가입 `【용어풀이】`)는 독립 `GlossaryAndSynonym`(`Definition`) 블록으로 분리합니다.

### 3.2 `purifiedTermPairs` 작성·정제 4원칙
약관 앞부분 `의학용어 순화` 표는 `blocks`가 아닌 최상위 `purifiedTermPairs` 배열에 수록합니다:
1. **필드명 엄수**: 반드시 **`"originalTerm"`**, **`"purifiedTerm"`**, **`"sourcePage"`**(물리 페이지 정수) 3개 키를 사용합니다(`sourceTerm` 오기 금지!).
2. **부연 괄호 정제**: `절제(수술로 제거함)` → `"절제"`, `담석증(쓸개돌증)` → `originalTerm: "담석증"`, `purifiedTerm: "쓸개돌증"`으로 핵심 용어만 추출합니다.
3. **슬래시 복합어 분리**: `근/근염 → 근육/근육염`은 `근→근육`, `근염→근육염` 두 쌍으로 분리합니다.
4. **중복 제거 및 원문 오타 보존**: 완전 중복 행은 1회만 수록하고, 원문 표 자체 오타(`담남염` 등)는 원문 그대로 둔 채 `"_comment"`로 표기합니다.

### 3.3 `clauseRole` 5종 결정 트리
1. 용어 뜻이나 적용 대상 정의 → **`"Definition"`**
2. 보상 제외 사유 또는 기본계약 미보상(제4조의2 특약 라우팅 등) → **`"Exclusion"`** *(유일하게 `exclusionMode`/`exclusionScope` 산출, `requiredFieldIds ≥ 1` 강제)*
3. 보상 사고·의료비·공제 기준(보장 내 축소 단서 `"다만, … 포함되지 않습니다"` 포함) → **`"Coverage"`** *(`requiredFieldIds ≥ 1` 강제)*
4. 연간 가입금액 한도, 통원 회당 한도, 보장한도 복원 기준 → **`"Limit"`** *(L1 태그 미매칭 시 컴파일러가 `"계약특칙"` 자동 주입)*
5. 청구 서류, 지급절차, 일반 준용규정(`"보통약관을 따릅니다"`) → **`"Procedure"`**

---

## 4. 판단 단위 블록 분할 및 메타데이터 규약

### 4.1 블록 분할 동질성 3원칙 (`1 블록 = 1 판단 단위`)
1. **이질 속성 혼합 금지**: 한 블록 안에 서로 다른 ① `clauseRole`, ② 단서 유무(`ConditionalWithException` vs `StrictShortCircuit`), ③ 면책 범위(`EncounterWide` vs `ItemSpecific`)를 절대 섞지 않습니다.
   - 예 1: 고의·자해 제1항에서 심신상실/일부수익자 단서가 있는 **1~2호**와 단서가 전혀 없는 **3호(계약자 고의)** 는 반드시 별도 블록으로 분리합니다.
   - 예 2: 상위 호 본문에 단서·비용한정어가 없는데 하위 **`가.`목에만 `(단, … 제외)` 단서가 있고 `나.~라.`목에는 단서가 없는 경우**(예: 신의료기술 면책 호)에는 상위 호 본문을 `parentLeadText`에 직렬 연결하고 **`가.`목(`ConditionalWithException`)과 `나.~라.`목(`StrictShortCircuit`)을 반드시 별도 블록으로 분리**합니다(묶을 경우 무단서 목 해당 시에도 단락 종료가 막혀 무관한 시트 빈칸 질문을 반복하게 되며, 컴파일러가 `[하위 목 단서 혼재 오류]`로 차단합니다).
2. **상위 호 단서·비용한정어 상속**: `RuleMarkerExtractor`는 `verbatimText`와 `parentLeadText`를 함께 검사하여 조건부 단서(`다만`, `맞지 않게 사용된` 등)를 판별합니다. 단, 세부항목 한정어(`소요된 비용`)가 상위 호 본문에만 있고 하위 `가./나.` 목에는 없을 때는 하위 목으로 쪼개지 않고 상위 호 단위 1블록으로 유지합니다.
3. **다중 스코프 독립 원칙**: 보통약관·특약1·특약2 간 유사 조항은 문언 차이와 법적 독립성을 보존하기 위해 스코프별 독립 블록으로 수록하되, `autoLinkingRules`에서 특약 내부 규칙은 `sameScopeOnly: true`로 격리합니다.

### 4.2 `scopes` 및 필수 메타데이터 필드 규약
- **`scopes` 선별 원칙**:
  - `BaseContract`(`isMandatory: true`), `Addendum`(`isMandatory: true`), `Rider`(`isMandatory: false`), `EligibilityRider`(`isMandatory: false`).
  - **행정 특약 배제**: 보험료 분납·자동납입·단체취급·지정대리청구 및 **`장애인전용보험전환 특별약관`(연말정산 소득세 세액공제용 순수 행정 특약)** 은 청구 판단과 무관하며 등록 시 런타임에 불필요한 특약 가입 질문을 유발하므로 `scopes`에 넣지 않습니다. 실제 보상 비율·피보험자 범위를 바꾸는 `국민건강보험 미가입자 특약`, `부부/가족가입 특약`만 `EligibilityRider`로 등록합니다.
- **`coverageItem` 표준 어휘**: 원문 보장종목명(`"상해급여"`, `"질병급여"`, `"상해비급여"`, `"질병비급여"`, `"3대비급여"`, 공통 면책은 `"공통"`)을 기입하며, 특정 보장종목에 속하지 않는 정의·한도·절차·추가약관은 빈 문자열 `""`로 둡니다.
- **`hierarchyPath`**: `[스코프 표제, 관(있을 때), 조 제목, 보장종목(있을 때), 항/호]` 배열로 작성합니다.
- **`articleTitle`**: 태깅 스캔 대상이므로 원문 조문명+위치만 기입합니다(편집자 요약어 절대 금지).
- **`parentLeadText`**: 원문 상위 리드문 체인만 공백 1칸으로 직렬 연결합니다(원문에 없는 합성 문장 창작 금지).
- **`sourcePage`**: 하단 인쇄 쪽번호가 아닌 PDF 물리 시작 페이지 번호를 기입합니다.
- **`isAlwaysOn`**: **`false`를 기본값**으로 합니다(`true`는 `+100점`으로 상위 슬롯을 고정 잠식하므로 남용 금지).
- **다중 판매기간 · 세대 메타데이터 (`effectiveFrom`, `effectiveTo`, `baseVersionId`, `generationLabel`)**:
  - `baseVersionId`: 세대별 첫 약관(Anchor Base)이나 스코프 구조가 달라진 세대 교체 버전은 `null`(Full `clauses.json` 저장), 같은 세대 후속·중간 버전은 해당 세대 Anchor의 `versionId`를 직접 지정(Flat `delta_clauses.json` 저장, 체이닝 금지).
  - 동세대 Flat Delta 버전은 반드시 세대 Anchor와 동일한 `clauseId` · `scopeId` · 블록 분할 단위로 1:1 정렬해야 실제 변경 조항만 정밀 분리됩니다.
  - `generationLabel`: `"4세대"`, `"5세대"` 등 세대 구분 레이블을 기재합니다(런타임 최종 브리핑 및 세대 경계 Diff 안내에 활용).

---

## 5. 도메인 템플릿 확장 및 `golden_queries.json` 작성 규범

### 5.1 컴파일 실패 시 대응 ("소스를 왜곡하지 말고 템플릿을 보강하라")
신규 조항 컴파일 시 `[태그 누락]` 또는 `[시트 항목 매핑 누락]`(`exit 2`)이 발생하면 절대 `source.json`을 왜곡하지 말고, 도메인 템플릿(`master_tag`, `master_lexicon`, `sheet_field`, `normalization_rules`)에 정식 태그·신호어·트리거를 추가합니다.
- **부정 접두사 충돌 원천 차단**: 컴파일러 `DomainTagAndIssueMapper`는 단순 `Contains`를 사용하므로 `"급여의료비"`는 `"비급여의료비"`에 100% 오매칭됩니다. `급여`, `중증`, `비중증`, `상해`, `질병`은 본문 `policySignals`를 빈 배열(`[]`)로 비우고 `scopeStructuralInference`의 단일 문자열 규칙(`"(급여 실손"`, `"상해급여"`, `"질병급여"`, `"(중증 비급여"`, `"(비중증 비급여"`)으로만 분기하십시오.
- **가산형 느슨한 책갈피 & 깔때기 수렴 원칙 (과잉 포착 허용, 억지 삭제 금지)**:
  - `InterFacer` 엔진은 배타 탈락 구조가 아닌 **순수 가산형 책갈피(24슬롯 기준)** 구조로, 초반 단발성 발화에서는 보통약관·특약1·특약2 등 다수 조항과 보조 쟁점이 넓게 켜진 뒤 대화를 통해 무관한 특약(`NotSubscribed`)과 시트 항목(`NotApplicable`)이 닫히며 좁혀집니다.
  - 따라서 수록 대상 조문(`제7조 청구서류`, `제15조 사기에 의한 계약` 등) 내 서류명·예시 병명에 의한 연관 태그 매칭, `implies`에 의한 `상해`+`질병` 동시 부착, `issuePatternIds`의 넓은 포착을 버그로 오인하여 기존 `implies`나 신호어를 임의로 깎아내거나 마스킹하지 마십시오(**누락보다 과잉 포착이 안전함**).
  - 반대로 `normalization_rules.json`의 `articleInclusionPolicy.skipArticleCategories`에 해당하는 도메인 무관 행정 조문을 수록한 뒤 태그 누락을 피하려고 `계약특칙.policySignals`에 범용 문장 조각(`"보험금을 지급합니다"`, `"개인정보를"` 등)을 마구 추가하는 행위는 엄격히 금지합니다.
- **도메인 공통 법령·별표 사전 (`master_statute_template.json` & `statute_candidates.json` → Stage 2 `[REFERENCED_STATUTES]` 주입)**:
  - 모든 계약은 조항별 `statuteRefIds` **개별 조문·별표 단위 원자 좌표**(예: `statute::nhis_care_rule::art9-1`, `statute::nhis_care_rule::tbl2` — 다중 조문 연속 인용도 개별 좌표로 자동 분해)를 통해 도메인 폴더의 단일 법령 사전(`master_statute_template.json`)을 공동 참조합니다(계약 버전별 `external_refs.json`은 인용 조·항 색인으로 유지).
  - 런타임 Stage 2 호출 시 활성화된 조항들의 `statuteRefIds` 좌표에 해당하는 법령 사전 엔트리(`contentText`, `checkPointNote`)가 자동으로 `[REFERENCED_STATUTES]` 블록으로 주입되어, 약관 내 법령 용어(예: `의료법 제2조`상 `'치과의사'`는 `'의사'`에 미포함) 오독을 방지합니다.
  - 일반 법조문과 짧은 별표는 `master_statute_template.json`의 `contentText`에 직접 기재(`"tableFilePath": null`)하고, 수백 개 질환·시술이 나열된 거대 별표만 `statute_tables/*.json` 외장 파일로 분리해 `tableFilePath`로 연결합니다.
  - 아직 사전에 등록되지 않은 신규 인용 법령·별표는 컴파일 시 에러 없이 `statute_candidates.json` 후보 큐로 자동 분리됩니다.
- **깔때기 수렴용 도메인 템플릿 3대 제어 속성 (`source.json` 수동 삽입 금지 — 위반 시 `[수동 전제조건 혼입 금지]` 차단)**:
  - `normalization_rules.json`의 **`scopePrerequisiteInference`**: 선택특약 표시명(`matchInScopeDisplayName`) 기준으로 `product_manifest.json`의 `scopes[].prerequisites`를 자동 컴파일합니다(런타임에서 전제 불충족 시 일시 보류하되 `RiderStates` 원본을 보존해 번복·추가 시 즉시 복구. 주의: `negatedPhrasesToStrip`에는 반드시 `keepActiveWhenFilledContainsAny` 긍정 전제어가 부정된 어구만 넣어야 하며, `"급여 대상"`처럼 `"비급여 대상"`에 부분문자열로 먹히는 표현은 사용 금지).
  - `normalization_rules.json`의 **`ScopeInferenceRule.onlyWhenLayer3Empty`**: 보장종목 단위 구조 추론 시 이미 세부 질환·시술 `Layer 3` 태그가 붙은 면책 조항들에 범용 `Layer 1` 태그(`검사촬영` 등)가 중복 부착되어 일반 발화 슬롯을 과점하는 현상을 방지할 때 `true`로 지정합니다.
  - `sheet_field_template.json`의 **`excludeFromStickyPin`**: 수십 개 조항이 공통 매칭되는 범용 공유 칸(`field_treatment_context`, `field_cost_category` 등)에만 `true`로 설정하여 무차별 영구 핀 고정을 막습니다(개별 구체 쟁점 필드는 `false`).
  - `master_issue_template.json`의 **`governingFieldId`**: 각 실무 쟁점을 지배하는 시트 `fieldId`를 지정하여, 해당 항목이 `NotApplicable`로 닫히면 무관 쟁점이 런타임 `detectedIssues`에서 자동 정리되도록 연동합니다.

### 5.2 `golden_queries.json` 작성 및 `24슬롯` 표준
1. 다중 스코프 전수 계약에서 세부 면책·정의 조항이 커트라인 밖으로 밀리지 않도록 `normalization_rules.json`의 `defaultMaxActiveClauses` 및 `golden_queries.json`의 `maxActiveClauses`는 **`24`**를 표준 기본값으로 사용합니다.
2. 모든 케이스는 최소 1개 이상의 `Coverage` 또는 `Exclusion` 조항을 활성화해 `assembledSheetFieldIds`가 1개 이상 조립되어야 통과(`exit 0`)합니다.
3. `expectedExclusionModeForTopExclusion` / `expectedExclusionScopeForTopExclusion` 검증 시에는 거짓 통과(`topExclusion == null`)를 막기 위해 반드시 대상 면책 조항을 `expectedClauseIds`에 병기합니다.
4. `.NET \b` 정규식 특성상 한글 조사가 붙은 `"G47.3으로"`는 KCD 선매칭에서 누락되므로 `"진단코드 G47.3"` 형태로 어절을 띄워 테스트 케이스를 구성합니다.

---

## 6. 제출 전 체크리스트 & 오답 반례 10종 (Anti-Patterns)

### 6.1 제출 전 10대 자가 점검표
- [ ] `appsettings.DomainId` == `source.domainId` == 템플릿 5종 `domainId`가 100% 일치하는가?
- [ ] `contractGroupId`가 `"{insurerId}::{productId}"` 형식과 정확히 일치하는가?
- [ ] 모든 `block.scopeId`가 `scopes` 배열에 실존하며, 순수 행정/세액공제 특약이 혼입되지 않았는가?
- [ ] 모든 입력 JSON에 `//` 주석이나 후행 쉼표가 없고 설명은 `"_comment"`로만 작성되었는가?
- [ ] 통과 대상 블록의 `zone`이 `"NormativeContract"` 또는 `"GlossaryAndSynonym"` 대소문자 정확 일치인가?
- [ ] `purifiedTermPairs`가 `originalTerm` + `purifiedTerm` + `sourcePage` 3필드로 작성되었는가?
- [ ] 2열 표는 `[좌측] 우측`(`V5a`), 3열 이상 표는 `| --- |` 구분선 포함 GFM 파이프 표(`V5b`)로 일관 직렬화되었는가?
- [ ] `parentLeadText`에 합성 문장이 없고, `articleTitle`에 편집자 요약어가 없는가?
- [ ] `policySignals`에 `"급여의료비"`처럼 부정 접두사(`비`/`미`) 어구에 부분문자열로 먹히는 단어가 없는가?
- [ ] 전용 `appsettings`로 실행했을 때 `exit 0` 및 리콜 `100%`를 달성하며 실운영 폴더 변경이 0건인가?

### 6.2 절대 따라 하지 말아야 할 오답 반례 10종
| # | 잘못된 작성 반례 | 실제 발생하는 장애 / 무음 오작동 |
| :--- | :--- | :--- |
| **1** | `purifiedTermPairs`에 `"sourceTerm"` 키 사용 | 예외 없이 무시되어 `lexicon_candidates.json`에 `"policyTerm": ""` 불량 후보 무음 생성 |
| **2** | `급여` 신호어에 `"급여의료비"` 또는 `"급여 실손의료비"` 등록 | `"비급여의료비"`·`"비급여 실손의료비"`에 100% 매칭되어 모든 비급여 조항에 `급여` 오태깅 |
| **3** | `중증` 신호어에 `"산정특례 대상 질환"` 등록 | 특약2 `"산정특례 대상 질환 외 치료"` 및 특약2 제2조 정의에 매칭되어 비중증 특약이 `중증`으로 오염 |
| **4** | `ScopeInferenceRule`에 `["상해급여", "질병급여"]` 배열 입력 | C# 모델이 단일 `string?`이므로 `JsonException` 파싱 크래시 발생 (개별 규칙 객체로 분리 필수) |
| **5** | `ignoredParentheticalPatterns`에 광범위한 `"\([^)]*제외\)"` 사용 | 면책 조항 `예방접종(파상풍 혈청주사 ... 예방주사 제외)`의 핵심 키워드가 통째로 삭제되어 태깅 실패 |
| **6** | `V5b` 파이프 표 조항인데 템플릿에 `[주사료]` 대괄호 신호어만 등록 | 파이프 표 본문에는 대괄호가 없어 3대비급여 핵심 보장 조항에서 주사·도수·MRI 태그 전멸 |
| **7** | `zone: "normativecontract"` 소문자 표기 | Stage N1은 통과하나 Stage N6a 검증기에서 `[원본 매핑 누락]`으로 `exit 2` 실패 |
| **8** | `block.scopeId` 오타 (미등록 `scopeId` 기입) | 검증기 에러 없이 무음 통과하면서 `scopeStructuralInference` 태그만 조용히 전부 누락됨 |
| **9** | 상위 호에만 `"다만"`이 있는데 하위 `가./나.` 목을 개별 블록 분리 | `RuleMarkerExtractor`가 `parentLeadText`를 안 읽으므로 하위 목들이 전부 `StrictShortCircuit`으로 오판됨 |
| **10** | 초기 파일(`kb_personal_silson_202605_source.json`)의 합성 리드문·`=>` 모방 | 원문 무변형 감사 불가 및 타 조문 오태깅·자동 링크 깨짐 유발 |
| **11** | `articleInclusionPolicy`상 패스 대상인 일반 행정 조문을 수록한 뒤 `계약특칙`에 `"보험금을 지급합니다"` 등 범용 문구 남발 | 도메인 무관 행정 조문이 활성 슬롯을 오염시키고 거의 모든 일반 조항에 `계약특칙` 과잉 매칭 유발 |
| **12** | 수록 대상 조문 내 서류명·예시 병명 매칭이나 `상해+질병` 가산 태깅을 버그로 오인해 신호어·`implies` 임의 삭제 | 가산형 책갈피·깔때기 수렴 구조가 훼손되어 실제 상담 시 연관 조문 리콜 누락 발생 |
| **13** | 상위 호에 단서가 없는데 단서 보유 하위 목(`가.`)과 무단서 하위 목(`나.~라.`)을 1블록으로 병합 | 무단서 목 사안에서도 `ShortCircuit`이 차단되어 무관한 시트 빈칸 질문을 끝까지 묻게 됨 (`[하위 목 단서 혼재 오류]`) |
