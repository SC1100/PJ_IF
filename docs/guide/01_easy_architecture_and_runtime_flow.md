# 01. 입문자 눈높이로 읽는 InterFacer 전체 아키텍처 & 실시간 상담 1턴의 흐름

> **이 문서의 목적**: 며칠 쉬고 돌아오더라도 커피 한 잔 마시며 10분 만에 **"아, 내 프로덕트가 이런 철학으로 돌아가고, 채팅 한 마디 칠 때마다 코드 안에서 이런 일이 벌어졌지!"** 하고 전체 그림을 머릿속에 다시 그릴 수 있도록 풀어쓴 쉬운 해설서입니다.  
> *(AI 에이전트가 코드 구현 시 참조하는 엄밀한 공학 설계 원문은 [architecture.md](file:///d:/PJ_IF/docs/architecture.md)에 그대로 보존되어 있습니다.)*

---

## 1. 왜 이렇게 복잡해 보이는 구조를 만들었을까? (3가지 핵심 철학)

처음 프로젝트를 다시 보면 *"그냥 챗GPT한테 보험약관 PDF 통째로 주고 질문에 답하라고 하면 안 되나?"* 하는 의문이 들 수 있습니다. `InterFacer`가 굳이 **컴파일러**와 **런타임 엔진**을 나누고, **C# 코드**와 **AI(LLM)**의 역할을 반반 쪼갠 데에는 아주 명확한 3가지 이유가 있습니다.

### ① "백과사전 통째로 던지기" 대신 "책갈피 꽂아 필요한 페이지만 펴기"
- KB개인실손 약관 하나만 해도 **112페이지(규범 조항 349개)**입니다. 매 질문마다 이걸 AI에게 통째로 읽히면 응답이 엄청나게 느려지고 비용이 폭발할 뿐 아니라, AI 특유의 **'중간 내용 놓치기(Lost-in-the-Middle)'** 현상 때문에 정작 중요한 면책 단서나 금액 한도를 빼먹고 거짓말(환각)을 하게 됩니다.
- 그래서 **평소에 미리 약관마다 색인표와 책갈피를 붙여두고(컴파일러)**, 실제 상담할 때는 **지금 대화에 꼭 필요한 10~20여 개 조항만 쏙 뽑아 AI 책상 위에 펼쳐주는 구조(런타임)**를 만든 것입니다.

### ② "AI 혼자 다 하기" 대신 "깐깐한 C# 서기장 + 친절한 AI 통역사" 역할 분담
AI는 말귀를 알아듣고 쉽게 풀어쓰는 능력은 뛰어나지만, 숫자 계산이나 엄격한 규칙 적용에서는 종종 실수를 합니다. 그래서 둘의 역할을 철저히 나눴습니다.

| 역할 비유 | 실제 담당 | 잘하는 일 (맡긴 업무) | 절대 못 하게 막은 일 |
| :--- | :--- | :--- | :--- |
| **친절한 통역사** | **AI (`LLM`)** | • 소비자의 일상어(*"목이 아파서 신경외과 갔어요"*) 알아듣기<br>• 어려운 약관 요건을 쉬운 경험 질문으로 번역하기<br>• 최종 결과를 읽기 편한 안내문으로 정리하기 | • 메뉴판에 없는 태그 마음대로 지어내기<br>• 약관 원문을 자기 마음대로 요약·변형해서 인용하기<br>• *"무조건 지급됩니다"*라고 심사관처럼 단정하기 |
| **깐깐한 서기장** | **C# 코어 엔진**<br>(`InterFacer.Core`) | • 0.001초 만에 태그 점수 계산해 관련 조항 켜기<br>• 켜진 조항에 필요한 **상담 시트 빈칸(체크리스트)** 조립하기<br>• 명백한 면책인지, 예외 단서(`"다만~"`)가 있는지 브레이크 걸기<br>• 마지막 안내문 밑에 **100% 무변형 진짜 약관 원문** 도장 찍듯 붙이기 | • 코드 안에 특정 보험 이름이나 병명을 하드코딩하기 (모든 규칙은 `data/` 폴더의 JSON에서 읽어옴) |

### ③ 판단을 떠넘기지 않는 `Questionize` & 조용한 메모 `Silent Flagging`
- **Questionize (근거 사실만 묻기)**: 소비자에게 *"본인 치료가 약관상 급여 요건에 해당하나요?"*라고 물으면 아무도 답하지 못합니다. 대신 **"병원 영수증에 비용이 '급여' 칸에 적혀 있나요, '비급여' 칸에 적혀 있나요?"**처럼 소비자가 직접 겪었거나 눈으로 볼 수 있는 **경험 사실(Fact)**만 묻고, 약관 대조는 시스템이 대신합니다.
- **Silent Flagging (경계 사례 무질문 처리)**: *"의사가 권유했나요, 본인이 해달라고 했나요?"*처럼 소비자를 추궁하거나 다툼의 여지가 있는 실무 쟁점은 대화 중에 캐묻지 않습니다. 대신 C# 서기장이 시트 뒤편(`detectedIssues`)에 조용히 메모해 두었다가, **마지막 최종 브리핑에서 "실제 심사에서는 의사 소견서의 이런 문구가 중요하니 서류를 미리 확인하세요"라고 안내**합니다.

---

## 2. 프로젝트 4대 공간 한눈에 보기 (대형 레스토랑 비유)

전체 폴더(`d:\PJ_IF`)는 크게 **4개의 방**으로 나뉘어 데이터가 위에서 아래로 한 방향으로만 흐릅니다.

```mermaid
flowchart TB
    subgraph P["1. policy/ (원재료 창고)"]
        PDF["원본 보험약관 PDF 보관<br/>(예: 112p KB개인실손 약관.pdf)"]
    end

    subgraph C["2. compiler/ (사전 손질 공장 — 오프라인)"]
        SRC["sources/*_source.json<br/>(PDF에서 발췌한 순수 원문 블록)"]
        NORM["InterFacer.Normalizer (C# 컴파일러)<br/>자동 태깅 · 단서 판별 · 시트 매핑 · 검증"]
        CAND["candidates/ (미등록 후보함)<br/>사전에 아직 없는 새 법령·순화어 대기열"]
    end

    subgraph D["3. data/ (냉장 진열대 — 순수 런타임 재료)"]
        TPL["templates/insurance/<br/>모든 보험이 함께 쓰는 6종 공통 기준 틀"]
        POL["policies/kb_insurer/kb_personal_silson/<br/>컴파일 완료된 실행용 약관 패키지"]
        PRM["prompts/<br/>Stage 0 · 1 · 2 AI 지시문 마크다운"]
        SES["sessions/<br/>고객과 나눈 상담 시트 저장본 (/resume 용)"]
    end

    subgraph R["4. runtime/ (실시간 상담 창구)"]
        CLI["InterFacer.Cli.exe<br/>고객과 대화하는 채팅 창"]
        CORE["InterFacer.Core (C# 서기장 엔진)<br/>조항 활성화 · 시트 조립 · 면책 평가 · 가드레일"]
        INFRA["InterFacer.Infrastructure<br/>LLM 통신 · JSON 파일 읽기/쓰기 · 로그 기록"]
        INSP["InterFacer.Inspector.exe<br/>옆에 띄워 속마음(시트·켜진 조항)을 보는 관측 창"]
    end

    PDF -->|"원문 발췌"| SRC
    SRC --> NORM
    TPL -.->|"공통 기준 제공"| NORM
    NORM -->|"합격 패키지 출력"| POL
    NORM -->|"미등록 단어 분리"| CAND

    POL --> INFRA
    TPL --> INFRA
    PRM --> INFRA
    INFRA <--> CORE
    CLI <--> CORE
    INFRA -.->|"실시간 로그 스트림"| INSP
    CORE -->|"자동 저장"| SES
```

### 💡 입문자를 위한 코드 폴더(`runtime/src/`) 쪼개기 이유
`runtime/src/` 안에 프로젝트가 4개(`Cli`, `Inspector`, `Core`, `Infrastructure`)로 나뉘어 있는 이유는 **"부품 교체"**를 쉽게 하기 위해서입니다.
- **[InterFacer.Core](file:///d:/PJ_IF/runtime/src/InterFacer.Core/InterFacer.Core.csproj)**: 핵심 두뇌입니다. 파일 경로도 모르고, 인터넷 통신도 모릅니다. 오직 "이런 데이터가 들어오면 어떤 조항을 켜고 어떤 시트를 만들지"만 계산합니다.
- **[InterFacer.Infrastructure](file:///d:/PJ_IF/runtime/src/InterFacer.Infrastructure/InterFacer.Infrastructure.csproj)**: 손발입니다. 실제 `data/` 폴더에서 JSON 파일을 읽어오거나(`JsonPolicyRepository`), Ollama/OpenAI 서버로 인터넷 요청을 보냅니다(`ConfigurableLlmClient`). 나중에 JSON 파일 대신 데이터베이스(SQLite)로 바꾸더라도 **손발(`Infrastructure`)만 갈아끼우면 두뇌(`Core`) 코드는 단 한 줄도 고칠 필요가 없습니다.**
- **[InterFacer.Cli](file:///d:/PJ_IF/runtime/src/InterFacer.Cli/Program.cs)** & **[InterFacer.Inspector](file:///d:/PJ_IF/runtime/src/InterFacer.Inspector/Program.cs)**: 얼굴(화면)입니다. 나중에 웹페이지나 카카오톡 챗봇으로 화면을 바꾸더라도 `Cli`만 웹 서버로 바꾸면 상담 엔진 전체가 그대로 작동합니다.

---

## 3. 실시간 상담 1턴의 1초 속사정 (입력 데이터 → 로직 흐름)

사용자가 채팅창에 한 마디를 치고 엔터를 누르는 순간, 총괄 지휘자인 **[TurnOrchestrator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs)** 안에서 어떤 순서로 데이터가 흘러가고 변신하는지 따라가 보겠습니다.

```mermaid
sequenceDiagram
    actor User as 사용자 (채팅 입력)
    participant Orch as TurnOrchestrator (총괄 지휘자)
    participant S0 as Stage 0 AI (보험 찾기)
    participant S1 as 키워드매처 + Stage 1 AI (분석기)
    participant Engine as C# 결정론 엔진 (서기장 4단 콤보)
    participant S2 as Stage 2 AI (통역·질문·브리핑)
    participant Guard as ResponseGuardrail (검문소)

    User->>Orch: 한 마디 입력!
    alt 아직 어떤 보험인지 확정 전 (ContextGathering)
        Orch->>S0: 상황 공감 + 가입 보험 상품명 확인 요청
        S0-->>Orch: JSON 응답 (상황 요약 + 추출된 상품명/동의 여부)
        Note over Orch: 상품이 확정 안 됐으면 바로 사용자에게 질문 출력!<br/>확정됐으면 앞선 대화들을 전부 합쳐 아래 본 파이프라인으로 직행!
    end
    Orch->>S1: ① 0토큰 단어 선매칭 + ② 메뉴판 태그 선택 & 기존 시트 빈칸 기입
    S1-->>Orch: JSON 응답 (선택된 태그들 + 채워진 시트 내용)
    Orch->>Engine: ③ 조항 켜기(24슬롯+핀) → 시트 빈칸 추가 조립 → 특약/버전 스캔 → 단락 평가
    Engine-->>Orch: 이번 턴 행동 지시서 (AskQuestion / ResolveConflict / FinalBriefing)
    Orch->>S2: ④ 지시서 모드에 맞는 프롬프트 블록 + 켜진 약관 원문 주입
    S2-->>Orch: JSON 응답 (새 시트 기입 + 다음 질문 또는 브리핑 초안)
    opt 한 번에 모든 조건 충족 / 명백한 면책 확정 시 (ReadyForBriefing)
        Orch->>S2: 중간 질문 생략! 즉시 같은 턴에 최종 브리핑 모드로 한 번 더 호출
        S2-->>Orch: 3축 최종 브리핑 JSON
    end
    Orch->>Guard: ⑤ 인용 조항 번호 실존 검사 + DB 무변형 원문 & 면책고지문 도장 결합
    Guard-->>User: 최종 화면 출력 (+ 세션 및 시트 로그 자동 저장)
```

이제 각 단계에서 **무슨 데이터가 들어가서 무엇으로 바뀌는지** 하나씩 뜯어보겠습니다.

---

### [구간 A] 아직 무슨 보험인지 모를 때 (`ContextGathering` / Stage 0)

처음 상담을 시작하면 시스템은 다짜고짜 *"보험 상품명부터 대세요"*라고 하지 않고, *"어떤 상황이신지 편하게 말씀해 주세요"*라고 묻습니다.
1. **1턴 입력**: 사용자가 *"대장내시경 하다가 혹을 뗐어요"*라고 입력합니다.
2. 아직 어떤 보험 약관을 펼쳐야 할지 모르므로, 무거운 약관 분석 대신 가벼운 **[stage0_context_gathering.md](file:///d:/PJ_IF/data/prompts/stage0_context_gathering.md)** 프롬프트로 상황을 한 줄 요약하고 *"가입하신 실손보험 상품명을 알려주실 수 있나요?"*라고 되묻습니다.
3. **2턴 입력**: 사용자가 짧게 *"KB실손이요"* (또는 *"그거 맞아"*)라고 답합니다.
4. **[매우 중요한 디테일 — 초반 누적 발화 합산]**:  
   이때 만약 방금 들어온 *"KB실손이요"* 네 글자만 가지고 본 상담(Stage 1)에 들어가면 어떻게 될까요? 1턴에 말했던 **"대장내시경 혹 제거"**라는 핵심 단서를 홀랑 까먹게 됩니다!  
   그래서 `TurnOrchestrator`는 **최초로 보험 상품이 확정되는 바로 그 턴에 한해, 앞서 나눴던 모든 사용자 발화(`"대장내시경 하다가 혹을 뗐어요\nKB실손이요"`)를 하나로 합쳐서** 다음 단계로 넘겨줍니다.

---

### [구간 B] 보험이 확정된 후 매 턴 도는 본 루프 (`ActiveExploration`)

보험이 `KB개인실손의료비보험`으로 확정되면, 이제 매 턴 아래 **5단계 릴레이**가 돌아갑니다.

#### Step 1. 0토큰 C# 단어 낚시꾼 (`KeywordTagMatcher`)
- **하는 일**: AI를 부르기도 전에 C# 코드가 사용자 문장을 훑어서, 계약 전용 메뉴판([active_menu.json](file:///d:/PJ_IF/data/policies/kb_insurer/kb_personal_silson/active_menu.json))에 적힌 일상어나 질병코드(예: `M50`, `도수`, `입원`)가 들어 있는지 **토큰 비용 0원, 0.001초** 만에 먼저 찾아냅니다.
- **디테일 안전장치**:
  - `'약'`, `'암'` 같은 **1글자 단어**는 아무 데서나 걸리지 않게 뒤에 조사(`이/가/을/를/만...`)가 붙었을 때만 잡습니다(예: `'예약'`에서 `'약'`이 잘못 켜지는 참사 방지).
  - `'비급여'`라는 말에서 `'급여'`가 켜지지 않도록 `'비'`·`'미'` 부정 접두사를 구별합니다.
  - 여기서 직접 잡힌 태그는 나중에 점수 계산할 때 **직접 매칭 보너스(`+2점`)**를 받습니다.

#### Step 2. Stage 1 AI 분석기 (`stage1_analyzer.md` + `ActiveMenuWhitelistGuard`)
- **왜 C# 단어 낚시꾼이 있는데 AI를 또 부를까?**: 소비자는 *"허리가 끊어질 듯 아파서 통에 들어가서 사진 찍었어요"*(= `MRI영상`), *"다섯 바늘 꿰맸어요"*(= `외과처치`)처럼 사전에 없는 비유적 표현을 쓰기 때문입니다.
- **입력 데이터**: 현재 상담 시트 요약본 + 이 보험의 전용 메뉴판(`active_menu.json` — 44개 태그 목록) + 사용자 발화.
- **출력 데이터 (JSON)**:
  1. `selectedTagIds`: 메뉴판 안에서 고른 관련 태그 ID 목록
  2. `fieldUpdates`: **이미 상담 시트에 열려 있던 칸**들 중 방금 사용자 답변으로 채울 수 있는 내용 (`Filled` / `Unknown` / `NotApplicable` / `Conflict`)
  3. `detectedContractClues`: 가입연도나 선택특약 가입 여부에 대한 언급
- **C# 문지기 (`ActiveMenuWhitelistGuard`)**: 혹시라도 Stage 1 AI가 메뉴판에 없는 태그(예: `"치아보철"`이나 멋대로 지어낸 `"목디스크태그"`)를 적어 내면, C# 문지기가 가차 없이 버리고 메뉴판 안에 있는 정식 태그만 통과시킵니다.

#### Step 3. 중간 C# 결정론 엔진 4단 콤보 (AI 호출 0회!)
태그와 1차 시트 기록이 모이면, C# 엔진 부품 4개가 차례대로 돌아가며 **이번 턴에 어떤 약관을 펼치고 어떤 질문을 던질지** 수학처럼 정확하게 결정합니다.

1. **`ClauseActivationEngine` (어떤 약관 조항을 켤까?)**:
   - 지금까지 누적된 태그들로 349개 전체 조항에 점수를 매깁니다 (`Layer 1 대분류: 2점`, `Layer 2 분기축: 3점`, `Layer 3 세부특칙: 5점`).
   - 점수 상위 **24개 조항(`MaxActiveClauses`)**을 뽑고, 여기에 **이미 시트에서 확인 중인 조항(`Sticky Pin`)**과 **꼬리표로 연결된 필수 참조 조항(`linkedClauseIds`, 예: 한도 조항 제5조)**을 합칩니다(최대 안전 상한 `48개`).
   - 마지막으로 AI가 약관을 사람처럼 논리적으로 읽을 수 있도록 점수순이 아니라 **`용어정의(Definition) → 보장(Coverage) → 한도(Limit) → 면책(Exclusion)` 순서로 재정렬**합니다.
2. **`SheetComposer` (상담 시트에 어떤 빈칸을 추가할까?)**:
   - 방금 켜진 조항들의 메타데이터를 보면 각 조항마다 `"나를 판별하려면 이 시트 항목을 꼭 확인해 줘!"`(`requiredFieldIds`)라는 포인터가 적혀 있습니다.
   - C#이 이 포인터들의 합집합을 구해, 아직 상담 시트에 없는 확인 항목만 [sheet_field_template.json](file:///d:/PJ_IF/data/templates/insurance/sheet_field_template.json)에서 꺼내 **빈칸(`Pending`)**으로 착착 조립합니다.
3. **`VersionAndRiderScanner` (가입시기나 특약을 지금 물어볼까? — 지연 확인)**:
   - 처음부터 *"특약 6개 가입 여부 다 대세요"*라고 귀찮게 하지 않습니다. 실제로 **선택특약의 보장/면책/한도 조항이 켜졌을 때만** *"혹시 비급여 특약에 가입되어 있으신가요?"*라고 묻도록 신호(`RequireRiderResolution`)를 켭니다.
4. **`SheetRuleEvaluator` (지금 질문할까, 모순을 확인할까, 바로 결론 낼까?)**:
   - 켜진 조항에 실무 분쟁 주의보(`issuePatternIds`)가 있으면 시트의 `detectedIssues`에 조용히 등록합니다.
   - 만약 사용자가 이전엔 *"입원 안 했어요"*라고 했다가 지금 *"3일 입원했어요"*라고 말을 바꾸면 `ResolveConflict`(모순 재확인 모드)를 지시합니다.
   - 모든 빈칸이 다 채워졌거나(`Pending == 0`), **예외 단서(`"다만, ~는 보상"`)가 없는 명백한 전체 면책(`StrictShortCircuit` + `EncounterWide`)**이 확정되면 남은 빈칸을 묻는 헛수고를 멈추고 즉시 `FinalBriefing`(최종 브리핑 모드)을 지시합니다.

#### Step 4. Stage 2 AI 통역·질문·브리핑 (`PromptBlockComposer`)
- C# 서기장이 결정한 행동 모드에 따라 프롬프트 조립기가 **공통 규칙 1개([00_common_rules.md](file:///d:/PJ_IF/data/prompts/stage2/00_common_rules.md)) + 현재 모드 규칙 딱 1개**만 레고처럼 합쳐서 AI에게 줍니다:
  - 빈칸을 물어봐야 할 때 👉 [mode_questionize.md](file:///d:/PJ_IF/data/prompts/stage2/mode_questionize.md) *(1순위: 보장/면책 핵심 사실 질문 → 2순위: 비용·비율·특약 질문)*
  - 앞뒤 말이 충돌했을 때 👉 [mode_conflict.md](file:///d:/PJ_IF/data/prompts/stage2/mode_conflict.md)
  - 결론을 내릴 때 👉 [mode_final_briefing.md](file:///d:/PJ_IF/data/prompts/stage2/mode_final_briefing.md) *(1축: 약관 원문 기준 안내 + 2축: 미확인 사항 분기 안내 + 3축: 실무 서류 점검 가이던스)*
- **[핵심 디테일 — 단일 턴 즉시 브리핑 전환(`ReadyForBriefing`)]**:  
  만약 사용자가 첫 마디에 *"KB실손이고 암 입원 중 간병인 비용 청구 되나요?"*처럼 결론에 필요한 사실을 한 번에 다 말한 경우, 처음 시트가 조립될 때는 빈칸이 `Pending` 상태라 일단 `mode_questionize`로 들어갑니다. 이때 Stage 2가 빈칸을 채워보니 더 물어볼 게 없거나 절대 면책임이 확인되면 억지 질문을 짜내는 대신 `"ReadyForBriefing"` 신호만 보냅니다. 그러면 C# 지휘자가 사용자 몰래 **그 자리에서 즉시 `mode_final_briefing`을 한 번 더 호출**해 한 턴 만에 깔끔한 최종 답변을 내놓습니다!

#### Step 5. 마지막 검문소 (`ResponseGuardrail`) & 자동 저장
- AI가 최종 브리핑에서 인용한 조항 번호(`citedClauseIds`)가 실제로 이번 턴에 켜진 조항 안에 존재하는지 C#이 검사합니다(없는 번호를 지어냈으면 자동 삭제!).
- 그리고 화면에 보여줄 때는 AI가 어설프게 요약한 약관이 아니라, **`clauses.json`에 저장된 토씨 하나 안 틀린 진짜 약관 원문 블록**과 **[disclaimer.txt](file:///d:/PJ_IF/data/prompts/disclaimer.txt)(법적 면책 고지문)**를 C#이 직접 하단에 이어 붙여 출력합니다.
- 동시에 상담 시트 전체 상태를 `data/sessions/sess_*.json`에 저장하고, 실시간 시트 변동 내역(`< >` 하이라이트)을 `logs/sheet/*.log` 및 `Inspector` 창으로 쏴주며 1턴이 마무리됩니다.

---

## 4. 한 줄 요약: 이 아키텍처의 진짜 강점
> **"AI는 사람의 말을 이해하고 번역하는 데만 집중하고, 어떤 약관을 펴고·무엇을 확인하고·언제 멈추고·어떤 원문을 보여줄지는 C# 엔진과 정규화된 JSON 데이터가 통제한다."**

그렇다면 이 런타임 엔진이 이렇게 똑똑하게 움직일 수 있게 해 주는 **정제된 약관 데이터(`clauses.json`, `metadata.json`, `active_menu.json`)**는 도대체 어떻게 만들어질까요? 바로 다음 문서인 **[02_contract_compiler_deep_dive.md](file:///d:/PJ_IF/docs/guide/02_contract_compiler_deep_dive.md)**에서 112페이지 PDF가 데이터로 변신하는 전 과정을 뜯어봅니다!
