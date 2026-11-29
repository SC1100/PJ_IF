# 02. 컨트랙트 컴파일러 해부: 112p PDF 계약서가 정제 데이터로 변신하는 과정과 결과물

> **이 문서의 목적**: `InterFacer` 프로덕트의 가장 독창적인 핵심 자산인 **컨트랙트 컴파일러(`compiler/`)**가 어떻게 날것의 계약서 PDF를 런타임 엔진용 정제 데이터로 탈바꿈시키는지, **과정(Process)**과 **결과물(Output JSON)**을 입문자 눈높이에서 실제 `KB개인실손의료비보험(112p)` 예시로 해부한 문서입니다.  
> *(세부 정규화 공학 규격 원문은 [policy_normalization.md](file:///d:/PJ_IF/docs/policy_normalization.md) 및 [AUTHORING_GUIDE.md](file:///d:/PJ_IF/compiler/examples/AUTHORING_GUIDE.md)에 정의되어 있습니다.)*

---

## 1. 왜 '컨트랙트 컴파일러(Contract Compiler)'라고 부를까?

프로그래밍에서 사람이 읽고 쓴 코드(`.cs`)를 컴퓨터가 즉시 실행할 수 있는 프로그램(`.exe`)으로 번역하고 문법 오류까지 잡아주는 도구를 **컴파일러(Compiler)**라고 부릅니다.

우리 프로젝트의 **컨트랙트 컴파일러**도 똑같습니다.
- **입력 (사람용 문서)**: 112페이지짜리 복잡한 표·각주·법령 인용·예외 단서가 뒤엉킨 보험약관 PDF ([20260520_KB개인실손의료비보험 약관.pdf](file:///d:/PJ_IF/policy/20260520_KB개인실손의료비보험%20약관.pdf))
- **번역 및 검증 공정**: 오프라인에서 단 한 번 정밀하게 분해·태깅·검증 수행 ([InterFacer.Normalizer](file:///d:/PJ_IF/compiler/src/InterFacer.Normalizer/Program.cs))
- **출력 (기계+AI 실행용 패키지)**: 런타임 엔진이 대화 중 0.001초 만에 필요한 조항과 시트 빈칸을 꺼내 쓸 수 있는 **정규화 JSON 패키지 세트** (`data/policies/...`)

### 💡 컨트랙트 컴파일러의 2대 철칙
1. **원문 무변형 원칙 (Verbatim 100%)**: 약관 본문 글자를 AI나 사람이 임의로 요약하거나 고쳐 쓰면 법적·약관적 의미가 왜곡됩니다. 따라서 본문 텍스트는 **오타까지 포함해 원문 그대로 보존**합니다.
2. **수동 태깅 제로 (100% 규칙 기반 자동 생성)**: 사람이 조항 349개마다 일일이 *"이 조항엔 입원 태그 붙이고, 저 시트 항목 연결하고..."* 수작업으로 적으면 실수가 생기고 기준이 흔들립니다. 그래서 **원문 입력본(`source.json`)에는 오직 순수 원문 블록만 담고, 모든 태그·시트 연결·단서 마커·법령 색인은 도메인 공통 템플릿 규칙에 따라 C# 컴파일러가 100% 자동으로 찍어냅니다.**

---

## 2. 전체 컴파일 공정 한눈에 보기

먼저 PDF 한 권이 어떤 재료들과 만나 어떤 결과물 파일들로 쪼개져 나오는지 전체 지도를 보겠습니다.

```mermaid
flowchart LR
    subgraph INPUT["1. 두 가지 투입 재료"]
        PDF["원본 약관 PDF (112p)"] -->|"COMPILE_PROMPT.md<br/>V1~V6 원문 발췌"| SRC["계약별 순수 원문 입력본<br/>(kb_personal_silson_202605_source.json)<br/>※ 수동 태그·시트 매핑 0건!"]
        TPL["보험 도메인 공통 금형 틀 6종<br/>(data/templates/insurance/*.json)<br/>태그 · 신호어 · 시트항목 · 쟁점 · 법령 · 규칙"]
    end

    subgraph COMPILER["2. C# 컨트랙트 컴파일러 (InterFacer.Normalizer)"]
        N1["Stage N1: 비규범 노이즈 제거"]
        N2["Stage N2: 무변형 조항 & 계층 경로 조립"]
        N3["Stage N3: 인용 법령 + KCD + 단서/면책범위 추출"]
        N4["Stage N4: 3-Layer 태그 · 시트항목 · 링크 · 쟁점 자동 부착"]
        N5["Stage N5: 불용 태그 소거 & 전용 메뉴판 생성"]
        N6["Stage N6: 무결성 검증 & 골든 쿼리 리콜 모의고사"]
        N1 --> N2 --> N3 --> N4 --> N5 --> N6
    end

    subgraph OUTPUT["3. 정제 완료된 실행 결과물"]
        PKG["data/policies/kb_insurer/kb_personal_silson/<br/>① product_manifest.json (상품·특약 신분증)<br/>② active_menu.json (이 보험 전용 44종 메뉴판)<br/>③ clauses.json (349개 100% 무변형 원문)<br/>④ metadata.json (자동 부착된 책갈피·제어 마커)<br/>⑤ external_refs.json (인용 법령 68건 색인)<br/>⑥ validation_report.json (검증 성적표)"]
        QUEUE["compiler/candidates/insurance/<br/>⑦ lexicon_candidates.json (미등록 순화어 47건)<br/>⑧ statute_candidates.json (미등록 법령 61건)"]
    end

    SRC --> COMPILER
    TPL --> COMPILER
    COMPILER -->|"검증 100% 통과 시 저장"| PKG
    COMPILER -->|"사전에 없는 새 항목만 분리"| QUEUE
```

---

## 3. 투입 재료 뜯어보기: 무엇을 넣어야 컴파일러가 돌아갈까?

컴파일러를 돌리려면 **(A) 이번 계약서의 순수 원문 파일 1개**와 **(B) 모든 보험 계약이 함께 돌려쓰는 도메인 공통 템플릿 6개**가 필요합니다.

### 재료 A. 계약별 순수 원문 입력본 (`compiler/sources/*_source.json`)
새 약관 PDF가 들어오면 시동 지시서([COMPILE_PROMPT.md](file:///d:/PJ_IF/compiler/examples/COMPILE_PROMPT.md))와 작성 표준([AUTHORING_GUIDE.md](file:///d:/PJ_IF/compiler/examples/AUTHORING_GUIDE.md))에 따라 PDF를 구간별로 읽으며 `source.json`을 만듭니다. 이때 핵심 작업은 딱 3가지입니다.

1. **조문 한정 도메인 선별 (`articleInclusionPolicy`)**:
   - 112페이지 중 보장·면책·한도·청구서류 등 **실제 보상 상담에 쓰이는 규범 조항(349개)**과 용어순화표(51쌍)는 빠짐없이 담습니다.
   - 반면 앞부분의 상품요약서/분쟁사례집 같은 비규범 영역이나, *"보험회사가 파산하면 예금자보호법이 어쩌고..."*, *"소송 관할법원은..."* 같은 순수 금융행정 조문은 런타임 슬롯만 어지럽히므로 기준에 따라 깔끔히 패스합니다.
2. **표·산식 깨짐 방지 직렬화 (`V1 ~ V6` 허용 변환)**:
   - PDF의 표를 그냥 복사하면 줄이 다 깨집니다. 그래서 글자는 한 글자도 바꾸지 않되, **2열 표는 `[항목명] 내용` 형태(`V5a`)**로, **3열 이상의 복잡한 표(예: 3대 비급여 한도 표)는 마크다운 파이프 표 `| 열1 | 열2 | 열3 |` 형태(`V5b`)**로 옮기고, 페이지 밑으로 밀려난 `주)` 각주를 제자리로 붙여줍니다.
3. **판단 동질성 단위로 블록 나누기**:
   - 한 조항 안에서도 **예외 단서(`"다만, ~는 보상"`)가 있는 하위 목**과 **예외가 전혀 없는 절대 면책 하위 목**이 섞여 있으면 나중에 엔진이 헷갈리므로 별도 블록(`-ga`, `-na-to-ra` 등)으로 쪼개고, 공통 머릿말은 `parentLeadText`에 넣어 문맥이 끊기지 않게 합니다.

실제 [kb_personal_silson_202605_source.json](file:///d:/PJ_IF/compiler/sources/kb_personal_silson_202605_source.json#L380-L398)에 들어 있는 원문 블록 하나를 볼까요? 보시다시피 **태그나 시트 필드 ID는 단 한 줄도 적혀 있지 않은 깨끗한 원문**입니다.

```json
{
  "clauseId": "base::art3-summary",
  "zone": "NormativeContract",
  "scopeId": "base",
  "coverageItem": "",
  "clauseRole": "Coverage",
  "articleTitle": "제3조(보장종목별 보상내용) 보장종목 요약표",
  "hierarchyPath": [
    "KB개인실손의료비보험 보통약관 (급여 실손의료비)",
    "제2관 회사가 보상하는 사항",
    "제3조(보장종목별 보상내용)",
    "요약표"
  ],
  "parentLeadText": "회사가 이 계약의 보험기간 중 보장종목별로 각각 보상하거나 공제하는 내용은 다음과 같습니다.",
  "verbatimText": "[상해급여] 피보험자가 상해로 인하여 의료기관에 입원 또는 통원하여 급여주)치료를 받거나 급여 처방조제를 받은 경우에 보상\n[질병급여] 피보험자가 질병으로 인하여 의료기관에 입원 또는 통원하여 급여 치료를 받거나 급여 처방조제를 받은 경우에 보상\n주)「국민건강보험법」에서 정한 요양급여 또는 「의료급여법」에서 정한 의료급여",
  "sourcePage": 10,
  "isAlwaysOn": false
}
```

### 재료 B. 보험 도메인 공통 템플릿 6종 (`data/templates/insurance/`)
KB실손뿐 아니라 나중에 삼성화재 실손, 현대해상 실손을 컴파일할 때도 **그대로 재사용하는 '공통 금형 틀'**입니다. 런타임 상담 엔진도 이 폴더를 함께 읽습니다.

| 템플릿 파일 | 쉬운 비유 | 담고 있는 핵심 데이터 |
| :--- | :--- | :--- |
| **[master_tag_template.json](file:///d:/PJ_IF/data/templates/insurance/master_tag_template.json)** | **표준 책갈피 도감 (47종)** | • `Layer 1`(대분류: 입원, 통원, 검사촬영, 약제투여 등)<br>• `Layer 2`(분기축: 급여, 비급여, 질병, 상해, 산정특례중증 등)<br>• `Layer 3`(세부특칙: 도수충격파증식, MRI영상, 영양비타민호르몬 등)<br>• `implies`: 하위 태그가 켜지면 상위 태그를 자동으로 같이 켜주는 연결고리 |
| **[master_lexicon_template.json](file:///d:/PJ_IF/data/templates/insurance/master_lexicon_template.json)** | **양방향 통역 단어장** | • `policySignals`: 컴파일할 때 **약관 원문**에서 이 단어를 발견하면 해당 태그를 붙임<br>• `everydayTerms`: 상담할 때 **소비자 말**에서 이 단어를 발견하면 해당 태그를 켬 |
| **[sheet_field_template.json](file:///d:/PJ_IF/data/templates/insurance/sheet_field_template.json)** | **상담 시트 레고 블록 (12종)** | 상담 시트에 조립될 확인 항목 제목, AI 기입 가이드(`writingGuide`), 질문 힌트(`questionHint`), 확인 서류(`defaultDocHint`), 그리고 **어떤 조항에 이 항목을 자동 연결할지 정한 트리거 조건(`trigger*`)** |
| **[master_issue_template.json](file:///d:/PJ_IF/data/templates/insurance/master_issue_template.json)** | **실무 분쟁 주의보 사전 (8종)** | 자의적 입원 경계, 도수치료 치료목적 경계 등 실제 보험 심사에서 자주 다투는 쟁점 해설 및 구비서류 체크포인트 |
| **[master_statute_template.json](file:///d:/PJ_IF/data/templates/insurance/master_statute_template.json)** | **공통 법령·고시 해설집** | 약관이 자주 인용하는 국민건강보험법·산정특례 고시 등의 핵심 내용 정리 (질환이 수백 개 나열된 거대 별표는 `statute_tables/` 외장 파일로 연결) |
| **[normalization_rules.json](file:///d:/PJ_IF/data/templates/insurance/normalization_rules.json)** | **컴파일 & 점수 판정 법전** | 조문 선별 정책, `"다만"` 단서 판별 규칙, 전체 면책 vs 세부비용 면책 판별 마커, 조항 간 자동 링크 규칙, 런타임 24슬롯 점수 가중치 |

---

## 4. C# 컴파일러의 6단계 자동 정제 공정 (`Stage N1 ~ N6`)

[PolicyNormalizationPipeline.cs](file:///d:/PJ_IF/compiler/src/InterFacer.Normalizer/Pipeline/PolicyNormalizationPipeline.cs)가 실행되면 순식간에 아래 6단계를 거치며 데이터를 빚어냅니다.

### 🔹 Stage N1. 비규범 영역 필터링 (`JsonDocumentSourceExtractor`)
- 입력 파일에 섞여 있는 안내문·예시 도해·법규 부록(`ReferenceContext`, `ExcludedBoilerplate`, `StatuteAppendix`) 블록을 걸러내고, 오직 실제 효력이 있는 **규범 조항(`NormativeContract`)과 용어 정의(`Terminology`)** 블록만 통과시킵니다. *(KB실손 기준 노이즈 7개 배제, 349개 통과)*

### 🔹 Stage N2. 무변형 조항 & 길잡이 주소 조립 (`ClauseDecompositionService`)
- 원문(`verbatimText`)은 단 한 글자도 건드리지 않고 그대로 `text`에 담습니다.
- 대신 잘게 쪼개진 하위 조항이라도 AI가 어느 특약의 몇 조 몇 항인지 길을 잃지 않도록 계층 배열을 `"실손의료보험 특별약관2 > 제3조 > (2) 질병비급여 > 제1항"` 같은 **길잡이 주소(`breadcrumb`)** 문자열로 예쁘게 이어 붙입니다.

### 🔹 Stage N3a. 외부 법령·고시 인용 자동 추출 (`StatuteCitationExtractor`)
- 약관 본문 속에 등장하는 `「국민건강보험법 시행규칙」 제16조 및 별표6` 같은 법령·시행령·고시 이름을 정규식으로 싹 긁어내 고유 ID(`statute::nhis_enf_rule::art16_tbl6`)를 부여하고 색인표를 만듭니다.
- 이때 아직 우리 공통 법령 사전(`master_statute_template.json`)에 해설이 안 적힌 새 법령이 발견되면, 에러를 내는 대신 **[statute_candidates.json](file:///d:/PJ_IF/compiler/candidates/insurance/statute_candidates.json) 후보 대기함**에 자동으로 모아둡니다. *(현재 61건 대기 중)*

### 🔹 Stage N3b. 질병코드 및 '면책 2축 마커' 판별 (`RuleMarkerExtractor`) ★핵심!
면책(`Exclusion`) 조항이라고 다 똑같은 면책이 아닙니다. 컴파일러가 문장을 정밀 분석해 **런타임 엔진의 브레이크 역할**을 하는 두 가지 마커를 자동으로 찍어줍니다.

1. **`exclusionMode` (예외 단서가 있는가?)**:
   - **`ConditionalWithException` (단서 보호형 — KB실손 79개)**: 조항 안에 `"다만, 의사가 치료 목적으로 처방한 경우에는 보상합니다"` 같은 예외 재보상 문구가 들어 있는 경우입니다. 이 마커가 찍히면 **런타임 엔진이 성급하게 '보상 불가'로 상담을 끝내버리지 못하도록 보호 브레이크**를 겁니다! *(괄호 안에 숨은 `"(~는 제외)"` 같은 역단서까지 잡아냅니다.)*
   - **`StrictShortCircuit` (절대 면책 — KB실손 170개)**: 어떤 예외도 없는 명백한 보상 제외 조항입니다.
2. **`exclusionScope` (방문 전체 면책인가, 그 비용만 면책인가?)**:
   - **`EncounterWide` (전체 방문·질환 면책 — KB실손 185개)**: 예: 단순 건강검진, 미용 성형수술처럼 이번 내원 목적 전체가 보상에서 제외되는 경우입니다.
   - **`ItemSpecific` (세부 비용 항목 한정 면책 — KB실손 64개)**: 예: **암 입원 중 쓴 '간병비'**, **비응급실 방문 시 '응급의료관리료'**처럼 그 세부 비용 항목만 안 나올 뿐 나머지 입원비·진료비는 정상 보상되는 경우입니다. 이 구분이 덕분에 *"간병비 썼다"*는 말 한마디에 암 입원비 전체를 면책 처리해 버리는 대형 사고를 막습니다!

### 🔹 Stage N4. 3-Layer 태그 · 시트 레고 블록 · 링크 · 쟁점 자동 부착 (`DomainTagAndIssueMapper`)
- 각 조항의 소속 스코프(`보통약관=급여`, `특약1=중증 비급여`, `특약2=비중증 비급여`)와 원문 신호어를 대조해 **3-Layer 태그**를 붙입니다.
- 이어서 [sheet_field_template.json](file:///d:/PJ_IF/data/templates/insurance/sheet_field_template.json)의 트리거 규칙을 보고 각 조항에 필요한 **상담 시트 확인 항목 ID(`requiredFieldIds`)**를 자동으로 꽂아줍니다.
- 본문에 *"제5조에서 정한 한도 내에서"*라는 말이 있으면 같은 특약 안의 제5조(`::art5`)를 **`linkedClauseIds` 꼬리표**로 자동 연결합니다.
- 약관의 의학용어 순화표(예: `신부전증 → 콩팥기능상실증`) 중 아직 단어장에 없는 새 단어는 **[lexicon_candidates.json](file:///d:/PJ_IF/compiler/candidates/insurance/lexicon_candidates.json) 후보함**으로 따로 챙겨둡니다. *(현재 47건 대기 중)*

### 🔹 Stage N5. 전용 메뉴판 다이어트 (`ContractMenuCompiler`)
- 보험 도메인 전체 마스터 태그는 **47종**이지만, `KB개인실손`에는 치과 보철이나 운전자 형사합의금, 일상생활 화재배상 특약이 없습니다.
- 컴파일러가 349개 조항 전체를 전수 조사해 **이 계약에서 단 한 번도 안 쓰인 불용 태그 3종(`치아보철임플란트`, `운전자형사합의`, `화재누수배상`)을 자동으로 도려내고**, 실제 살아 있는 **44종 태그만으로 구성된 맞춤형 메뉴판(`active_menu.json`)**을 구워냅니다. 덕분에 런타임에 AI가 엉뚱한 타 보험 태그를 고를 일도 없고 프롬프트 토큰도 절약됩니다!

### 🔹 Stage N6. 무결성 검증 & 골든 쿼리 모의고사 (`PolicyPackageValidator` & `RecallSimulator`)
컴파일러는 파일을 저장하기 직전 아주 깐깐한 졸업시험을 치릅니다. 하나라도 틀리면 불합격(`ExitCode: 2`)을 띄우고 멈춥니다.
- 원본 `source.json`의 349개 규범 문장과 출력된 `clauses.json`의 문장이 **글자 수·띄어쓰기까지 100% 똑같은가?**
- 한 면책 블록 안에 단서 있는 하위 목과 단서 없는 하위 목이 잘못 뒤섞여 있지는 않은가?
- 대표 질문 세트([golden_queries_kb_silson.json](file:///d:/PJ_IF/compiler/sources/golden_queries_kb_silson.json) 19문항)를 실제로 던졌을 때, **꼭 켜져야 할 목표 조항과 상담 시트 빈칸이 24슬롯 안에 100% 빠짐없이 올라오는가?**

---

## 5. 최종 결과물 완전 해부: 어떤 파일들이 생기고 어디에 쓰일까?

컴파일이 통과되면 `data/policies/kb_insurer/kb_personal_silson/` 폴더 안에 **런타임 엔진의 연료가 되는 파일들**이 탄생합니다.

### 핵심 비교: 같은 조항 하나가 두 파일로 나뉘어 저장되는 모습!
런타임에서 **약관 원문(`clauses.json`)**과 **책갈피 제어판(`metadata.json`)**은 `clauseId`라는 똑같은 주민등록번호로 1:1 짝을 이룹니다.

#### ① `versions/2026-05/clauses.json` — *"오직 깨끗한 무변형 원문만!"*
Stage 2 AI에게 약관 근거로 읽어주거나, 마지막 브리핑 하단에 고객에게 그대로 보여줄 때 쓰입니다.
```json
{
  "clauseId": "rider_non_severe::art3-mri-1",
  "scopeId": "rider_non_severe_non_covered",
  "coverageItem": "비급여 자기공명영상진단",
  "clauseRole": "Coverage",
  "articleTitle": "제3조(보장종목별 보상내용) (3)비급여 자기공명영상진단 제1항",
  "breadcrumb": "실손의료보험 특별약관2(비중증 비급여 실손의료비) > 제3조(보장종목별 보상내용) > (3) 비급여 자기공명영상진단 > 제1항",
  "parentLeadText": "회사가 이 계약의 보험기간 중 보상하거나 공제하는 내용은 보장종목별로 다음과 같습니다.",
  "text": "① 회사는 피보험자가 상해 또는 질병(산정특례 대상 질환은 제외합니다)의 치료목적으로 의료기관에 입원 또는 통원하여 비급여 자기공명영상진단을 받은 경우에는 ...(100% 원문 그대로 보존)...",
  "sourcePage": 64
}
```

#### ② `versions/2026-05/metadata.json` — *"C# 서기장 전용 초경량 스위치 보드!"*
설명문 하나 없이 오직 **태그 ID, 필요한 시트 빈칸 ID, 면책 스위치, 연결 조항 ID, 법령 ID 포인터**만 들어 있습니다.
```json
{
  "clauseId": "rider_non_severe::art3-mri-1",
  "tagLayers": {
    "layer1": ["검사촬영", "계약특칙"],
    "layer2": ["비중증", "비급여", "건보미적용감면", "한도공제연장"],
    "layer3": ["MRI영상"]
  },
  "requiredFieldIds": ["field_cost_category"],
  "exclusionMode": "None",
  "exclusionScope": "None",
  "extractedKcdCodes": [],
  "isAlwaysOn": false,
  "linkedClauseIds": ["rider_non_severe::art2-severe-disease"],
  "issuePatternIds": [],
  "statuteRefIds": [
    "statute::national_merit_act::general",
    "statute::independence_merit_act::general",
    "statute::civil_act::art768"
  ],
  "clauseSpecificNote": null
}
```
> 👀 **잠깐, 위 실제 JSON에서 눈여겨볼 점!**  
> 위 `rider_non_severe::art3-mri-1`(비급여 MRI 보상 조항)의 `requiredFieldIds`를 보면 `"field_cost_category"` 하나만 들어 있고, 정작 검사 종류를 묻는 `"field_exam_imaging_checkup"`이 빠져 있죠? 바로 이 작은 연결고리 하나가 최근 실전 테스트에서 비급여 MRI 질문이 누락된 원인 중 하나였습니다! *(이 흥미로운 이야기는 바로 다음 문서인 `03`번에서 자세히 다룹니다!)*

---

### 전체 산출물 요약 지도

| 산출물 파일 경로 | 한 줄 정체 | 런타임에서 누가, 언제 읽을까? |
| :--- | :--- | :--- |
| **[product_manifest.json](file:///d:/PJ_IF/data/policies/kb_insurer/kb_personal_silson/product_manifest.json)** | 보험 상품 신분증 | 상담 초반(`Stage 0`)에 상품명·별칭(`KB실손` 등)을 매칭할 때, 그리고 어떤 선택특약(`scopes`)이 있는지 확인할 때 읽음 |
| **[active_menu.json](file:///d:/PJ_IF/data/policies/kb_insurer/kb_personal_silson/active_menu.json)** | 이 보험 전용 44종 태그 메뉴판 | 매 턴 초반 `KeywordTagMatcher`(단어 선매칭)와 `Stage 1 AI`(태그 고르기 선택지), `WhitelistGuard`(창작 태그 차단)가 읽음 |
| **[clauses.json](file:///d:/PJ_IF/data/policies/kb_insurer/kb_personal_silson/versions/2026-05/clauses.json)** | 349개 100% 무변형 약관 원문집 | 조항이 활성화된 뒤 `Stage 2 AI` 프롬프트에 원문을 넣어줄 때, 그리고 최종 브리핑 하단에 `ResponseGuardrail`이 원문을 붙일 때 읽음 |
| **[metadata.json](file:///d:/PJ_IF/data/policies/kb_insurer/kb_personal_silson/versions/2026-05/metadata.json)** | 조항별 책갈피 & 제어 스위치 | `ClauseActivationEngine`(점수 계산·링크 확장), `SheetComposer`(시트 빈칸 조립), `SheetRuleEvaluator`(단서 보호·단락 평가·쟁점 포착)가 읽음 |
| **[external_refs.json](file:///d:/PJ_IF/data/policies/kb_insurer/kb_personal_silson/versions/2026-05/external_refs.json)** | 약관 내 인용 법령·고시 색인표 | 조항이 인용한 법률·시행규칙·별표의 정식 명칭과 위치를 추적하고 법령 사전(`master_statute_template.json`)과 연결할 때 사용 |
| **[validation_report.json](file:///d:/PJ_IF/data/policies/kb_insurer/kb_personal_silson/versions/2026-05/validation_report.json)** | 컴파일 무결성 & 리콜 성적표 | 사람이 컴파일 품질(349/349 원문 일치, 골든 쿼리 19/19 통과 등)을 한눈에 감사할 때 열람 (런타임 미사용) |
| **[lexicon_candidates.json](file:///d:/PJ_IF/compiler/candidates/insurance/lexicon_candidates.json)**<br>**[statute_candidates.json](file:///d:/PJ_IF/compiler/candidates/insurance/statute_candidates.json)** | 미등록 순화어(47건) · 법령(61건) 대기함 | 개발자/기획자가 검토 후 꼭 필요한 항목만 골라 공통 템플릿(`data/templates/insurance/`)에 승격시킬 때 열람 |

---

## 6. 한 줄 요약: 컨트랙트 컴파일러의 가치
> **"새로운 100페이지짜리 계약서가 추가되더라도 엔진 코드를 새로 짤 필요 없이, `source.json`으로 원문만 발췌해 컴파일러에 통과시키면 즉시 동일한 상담 품질과 안전장치를 갖춘 런타임 패키지가 찍혀 나온다."**

이제 아키텍처(`01`)와 컴파일러(`02`)의 원리를 모두 파악하셨습니다. 그렇다면 이 두 가지가 실제로 맞물려 돌아간 **가장 최근의 실전 상담 테스트(`testlog`)**에서는 왜 아까운 오답과 환각이 튀어나왔고, 쉬는 동안 어떤 설계 포인트를 고민해 두면 완벽하게 잡을 수 있을까요? **[03_recent_issues_and_thinking_notes.md](file:///d:/PJ_IF/docs/guide/03_recent_issues_and_thinking_notes.md)**로 이어집니다!
