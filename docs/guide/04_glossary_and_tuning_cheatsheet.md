# 04. 프로젝트 쉬운 용어 번역 사전 & 직접 만져보는 설정·데이터 지도

> **이 문서의 목적**: `InterFacer` 안에서 쓰이는 고유 용어들이 헷갈릴 때 바로 찾아보는 **쉬운 우리말 사전**이자, AI 할당량을 쓰지 않는 날에도 메모장/VS Code로 직접 열어보거나 문구·숫자를 고쳐볼 수 있도록 정리한 **파일별 치트시트**입니다.

---

## 1. 입문자를 위한 `InterFacer` 전용 용어 번역 사전

### 🛠️ Part A. 컨트랙트 컴파일러(`compiler/`) 용어

| 프로젝트 용어 | 한 줄 쉬운 뜻 | 일상 비유 / 실제 보험 예시 |
| :--- | :--- | :--- |
| **컨트랙트 컴파일러**<br>(`Contract Compiler`) | 계약서 PDF 원문을 런타임 상담용 JSON 패키지로 자동 변환·검증하는 오프라인 도구 | 통생선을 손질해 뼈를 발라내고 부위별 라벨을 붙여 진열대에 올리는 **사전 손질 공장** ([InterFacer.Normalizer](file:///d:/PJ_IF/compiler/src/InterFacer.Normalizer/Program.cs)) |
| **규범 영역 vs 비규범 영역**<br>(`NormativeContract` vs `ReferenceContext`) | 실제 법적 보상 효력이 있는 약관 본문 vs 이해를 돕기 위한 요약표·예시 그림·부록 | 컴파일러 Stage N1에서 비규범 영역은 과감히 버리고 효력 있는 규범·정의 조항(349개)만 남김 |
| **조문 선별 정책**<br>(`articleInclusionPolicy`) | 약관 조문(`제N조`) 중 보상 상담과 무관한 순수 금융행정 조문을 컴파일 제외하는 기준 | *보험금 지급·면책·청구서류* 조문은 수록하고, *보험사 파산·관할법원·예금자보호 안내* 조문은 패스 |
| **`V1 ~ V6` 허용 직렬화** | 원문 글자는 1글자도 안 바꾸면서 PDF의 표·분수 산식·각주가 깨지지 않게 텍스트로 옮기는 규칙 | 2칸짜리 표는 `[입원] 본인부담금의 80%`(`V5a`), 3칸 이상 복잡한 표는 마크다운 표 `\| 구분 \| 한도 \|`(`V5b`)로 변환 |
| **3-Layer 책갈피 태그**<br>(`L1` / `L2` / `L3` + `implies`) | 조항을 빠르게 찾기 위해 붙이는 3단계 깊이 라벨과 자동 연쇄 스위치 | • `L1(2점)`: 큰 행위 (`입원`, `통원`, `검사촬영`)<br>• `L2(3점)`: 보장 축 (`급여`, `비급여`, `질병`, `상해`)<br>• `L3(5점)`: 족집게 특칙 (`MRI영상`, `도수충격파증식`)<br>• `implies`: `'MRI영상'`이 켜지면 `'검사촬영'`도 자동으로 같이 켜짐! |
| **`ExclusionMode`**<br>(`ConditionalWithException` vs `StrictShortCircuit`) | 면책 조항 안에 **"다만, ~는 보상합니다"** 같은 구제 예외 단서가 있는지 표시한 안전핀 | • `ConditionalWithException`: 영양제는 원래 면책이지만 *"다만, 치료목적 처방 시 보상"* 단서가 있으니 성급히 상담 종료 금지!<br>• `StrictShortCircuit`: 예외가 전혀 없는 100% 절대 면책 |
| **`ExclusionScope`**<br>(`EncounterWide` vs `ItemSpecific`) | 면책이 **병원 방문 전체**에 걸리는지, **특정 세부 비용 하나**에만 걸리는지 구분하는 마커 | • `EncounterWide`: 미용 성형 입원 → 입원 전체가 보상 제외<br>• `ItemSpecific`: 암 입원 중 **간병비** → 간병비만 안 나오고 나머지 암 입원비는 정상 보상! |
| **계약 전용 메뉴판**<br>(`active_menu.json`) | 전체 마스터 태그(47종) 중 이번 보험 약관에 실제 쓰인 태그(44종)만 추려 만든 맞춤형 선택지 | 실손보험 상담하는데 AI 메뉴판에 `'운전자형사합의'`, `'치아임플란트'`가 있으면 헷갈리니까 컴파일 때 미리 빼버림 |
| **골든 쿼리 리콜 시뮬레이션**<br>(`RecallSimulator`) | 컴파일 직후 대표 질문들을 가상으로 던져 꼭 필요한 조항이 켜지는지 시험 보는 자동 채점기 | [golden_queries_kb_silson.json](file:///d:/PJ_IF/compiler/sources/golden_queries_kb_silson.json) 19문항이 100% 통과해야만 컴파일 합격! |

---

### 💬 Part B. 실시간 상담 런타임(`runtime/`) 용어

| 프로젝트 용어 | 한 줄 쉬운 뜻 | 일상 비유 / 실제 보험 예시 |
| :--- | :--- | :--- |
| **초반 파악 & 누적 발화 합산**<br>(`ContextGathering`) | 아직 무슨 보험인지 모를 때 편하게 상황을 듣고, 보험이 확정되는 순간 앞선 대화를 전부 합쳐 분석하는 기능 | 1턴에 *"혹 뗐어요"*, 2턴에 *"KB실손이요"*라고 나눠 말해도 1턴의 *"혹 뗐어요"*를 잊지 않고 합쳐서 약관 검색! |
| **0토큰 선매칭**<br>(`KeywordTagMatcher`) | AI를 부르기 전에 C# 코드가 사용자 문장에서 일상어·질병코드를 공짜(0토큰)로 먼저 찾아 태그를 켜는 기능 | 사용자가 *"입원해서 MRI 찍었어"*라고 치면 0.001초 만에 `입원`, `MRI영상` 태그가 즉시 켜지고 가산점(`+2점`) 획득 |
| **닫힌 집합 화이트리스트**<br>(`Closed-Set Whitelist Guard`) | AI가 메뉴판(`active_menu.json`)에 없는 태그를 멋대로 지어내면 C#이 입구에서 잘라내는 검문소 | AI가 마음대로 `"목디스크특약"` 같은 가짜 태그를 만들어 내도 엔진이 즉시 무시함 |
| **`Sticky Pin` (고정핀)** | 상담 시트에서 확인 중인 조항이 다음 턴 짧은 대답(*"네"*, *"모르겠어요"*) 때 점수에서 밀려 꺼지지 않게 붙잡아 두는 핀 | *(주의: 최근 테스트에서 이미 다 채워진 공통 항목까지 핀을 영구 유지해 48슬롯이 꽉 찬 원인이 되어 개선 예정!)* |
| **지연 확인**<br>(`Lazy Resolution`) | 보험 가입시기나 선택특약 가입 여부를 처음부터 다 묻지 않고, **실제로 그 조항이 켜졌을 때만** 물어보는 방식 | 감기 통원(보통약관 급여)만 물어봤다면 굳이 비급여 특약 가입 여부를 물어보지 않고 넘어감 |
| **`Questionize`** | 약관의 전문 요건을 소비자가 직접 겪은 **일상 경험이나 영수증 표기 사실 질문**으로 번역해 묻는 핵심 철학 | ❌ *"요양급여 대상인가요?"*<br>⭕ *"병원 영수증에 비용이 '급여' 칸에 적혀 있나요, '비급여' 칸에 적혀 있나요?"* |
| **무질문 쟁점 포착**<br>(`Silent Flagging` / `detectedIssues`) | 애매하고 분쟁 소지가 있는 조항은 대화 중에 추궁하지 않고 시트 뒤편에 몰래 메모만 해두는 기능 | 자의적 입원 경계 조항이 켜지면 캐묻지 않고 두었다가, 마지막 브리핑 3번 섹션에서 *"의사 소견서 기재를 챙기세요"*라고 안내 |
| **결격 단락 종료**<br>(`Short-Circuit`) | 예외 없는 전체 면책 사유가 확정되면, 남아 있는 다른 시트 빈칸을 더 묻지 않고 즉시 안내로 끝내는 기능 | 단순 미용 쌍꺼풀 수술임이 확인되면 *"몇 인실 쓰셨나요? 영수증은요?"* 묻는 헛수고 없이 바로 면책 브리핑으로 직행! |
| **단일 턴 즉시 전환**<br>(`ReadyForBriefing`) | 한 마디에 필요한 정보가 다 들어 있으면 질문 모드를 건너뛰고 **그 턴 안에서 바로 최종 브리핑까지 뽑아주는** 가속 페달 | 첫 질문부터 조건을 완벽히 말한 사용자에게 억지 확인 질문을 던지지 않고 한 방에 답변 제공 |
| **원문 귀속형 브리핑 & 비파괴 결합**<br>(`ResponseGuardrail`) | *"지급됩니다"* 대신 **"약관 제O조상 보상 대상으로 명시되어 있습니다"**라고 쓰고, 맨 아래엔 DB 진짜 원문을 C#이 직접 붙이는 방식 | AI가 원문 숫자를 잘못 베껴 적는 사고를 막기 위해, 하단 약관 전문은 AI 타이핑이 아니라 C#이 `clauses.json`에서 직접 복사해 붙임 |

---

## 2. "이걸 바꾸려면 어느 파일을 열까?" 직접 만져보는 튜닝 지도

코드를 전혀 건드리지 않고 **텍스트 파일(`.md`, `.json`)만 열어서 내용을 읽어보거나 수정해 볼 수 있는 포인트**들입니다.

### 🎨 A. AI의 말투 · 질문 순서 · 브리핑 구성을 보고 싶거나 고치고 싶을 때 (`재빌드 불필요!`)
> 아래 마크다운 파일들은 프로그램이 실행될 때마다 실시간으로 읽어오므로, **메모장으로 고치고 저장하면 다음 실행/턴부터 바로 적용**됩니다! *(단, `dist/` 폴더의 `.exe`로 실행 중이라면 `runtime/publish/data/prompts/`가 아닌 워크스페이스 루트 `data/prompts/`를 바라보는지 확인하세요.)*

| 바꾸고 싶은 동작 | 열어볼 파일 경로 | 핵심 포인트 |
| :--- | :--- | :--- |
| 첫인사 후 보험 상품 물어보는 말투 | [stage0_context_gathering.md](file:///d:/PJ_IF/data/prompts/stage0_context_gathering.md) | 보험 미확정 상태에서 상황 공감 + 상품명 확인 프롬프트 |
| 사용자 말에서 태그 고르고 시트 적는 기준 | [stage1_analyzer.md](file:///d:/PJ_IF/data/prompts/stage1_analyzer.md) | 메뉴판 안의 태그만 고르게 하는 닫힌 집합 지시문 |
| Stage 2 모든 모드의 공통 규칙 & JSON 모양 | [00_common_rules.md](file:///d:/PJ_IF/data/prompts/stage2/00_common_rules.md) | 시트 상태(`Filled`/`Unknown`/`NotApplicable`) 판정 공통 헌법 |
| **추가 확인 질문(`Questionize`) 순서와 말투** | [mode_questionize.md](file:///d:/PJ_IF/data/prompts/stage2/mode_questionize.md) | 1순위(보장/면책 핵심 사실) → 2순위(비용·비율·특약) 질문 규칙 |
| 앞뒤 대답이 모순됐을 때 되묻는 말투 | [mode_conflict.md](file:///d:/PJ_IF/data/prompts/stage2/mode_conflict.md) | 부드럽게 사실관계를 재확인하는 지시문 |
| **최종 결론 브리핑 3축 구성 & 이중부정 금지** | [mode_final_briefing.md](file:///d:/PJ_IF/data/prompts/stage2/mode_final_briefing.md) | `[1. 약관 원문 기준 안내]` / `[2. 추가 확인 사항]` / `[3. 실무 서류 가이던스]` 작성법 |
| 최종 브리핑 맨 밑에 붙는 법적 면책 문구 | [disclaimer.txt](file:///d:/PJ_IF/data/prompts/disclaimer.txt) | C# 가드레일이 마지막에 그대로 이어 붙이는 안내문 |

---

### 🧩 B. 태그 단어장 · 상담 시트 항목 · 점수 규칙을 보고 싶거나 고치고 싶을 때 (`수정 후 컴파일러 1회 실행!`)
> `data/templates/insurance/` 안의 파일들은 **컴파일러의 금형 틀**이자 **런타임 참조 사전**입니다. 여기를 수정한 뒤에는 컴파일러 명령어를 한 번 돌려야 `data/policies/`의 메뉴판(`active_menu.json`)과 메타데이터(`metadata.json`)에도 새 규칙이 반영됩니다!

| 바꾸고 싶은 데이터 | 열어볼 파일 경로 | 어디를 보면 되나요? |
| :--- | :--- | :--- |
| 소비자 일상어 단어 추가 / 약관 매칭 신호어 수정 | [master_lexicon_template.json](file:///d:/PJ_IF/data/templates/insurance/master_lexicon_template.json) | `everydayTerms`(소비자 말) / `policySignals`(약관 본문 신호어) |
| **상담 시트 질문 힌트(`questionHint`) · 기입 가이드 수정** | [sheet_field_template.json](file:///d:/PJ_IF/data/templates/insurance/sheet_field_template.json) | 12개 시트 항목의 `writingGuide`, `questionHint`, `triggerClauseRoles` |
| 3-Layer 태그 목록 및 자동 함의(`implies`) 관계 | [master_tag_template.json](file:///d:/PJ_IF/data/templates/insurance/master_tag_template.json) | `layer` (1, 2, 3) 및 `implies` 배열 |
| 실무 심사 쟁점 설명 및 서류 체크포인트 | [master_issue_template.json](file:///d:/PJ_IF/data/templates/insurance/master_issue_template.json) | `guidanceSummary`, `documentCheckpoints` |
| 인용 법령 해설 추가 / 미등록 후보 확인 | [master_statute_template.json](file:///d:/PJ_IF/data/templates/insurance/master_statute_template.json)<br>[statute_candidates.json](file:///d:/PJ_IF/compiler/candidates/insurance/statute_candidates.json) | 후보함(`candidates/`)에서 필요한 법령·순화어를 골라 마스터 템플릿으로 옮겨 등록 |
| 태그 계층별 점수 가중치 · 단서/세부면책 판별어 | [normalization_rules.json](file:///d:/PJ_IF/data/templates/insurance/normalization_rules.json) | `scoring` (`layer1Weight: 2`, `layer2Weight: 3`, `layer3Weight: 5`), `provisoMarkers` |

💡 **템플릿 수정 후 재컴파일 터미널 명령어 (1초 소요, LLM 토큰 소모 0!)**:
```powershell
dotnet run --project compiler/src/InterFacer.Normalizer
```
*(종료 코드 `0`과 함께 `19/19 PASS`가 뜨면 `data/policies/kb_insurer/kb_personal_silson/` 패키지가 최신 상태로 자동 업데이트됩니다!)*

---

### ⚙️ C. 연결할 LLM 모델 · 켜지는 조항 개수 · 인스펙터 창 옵션을 바꿀 때
- 개발 중 소스 실행 설정: [runtime/src/InterFacer.Cli/appsettings.json](file:///d:/PJ_IF/runtime/src/InterFacer.Cli/appsettings.json) (또는 개인 키가 들어 있는 `appsettings.Local.json`)
- 바탕화면 바로가기 배포본 설정: [runtime/dist/appsettings.json](file:///d:/PJ_IF/runtime/dist/appsettings.json)
  - `Llm.Default.BaseUrl` / `ModelName` / `ApiKey`: 연결할 로컬 Ollama 또는 외부 API 주소와 모델명
  - `Engine.MaxActiveClauses`: 기본 점수 상위 조항 개수 (현재 `24`)
  - `Engine.MaxActivatedClausesHardCap`: 핀·링크 포함 최대 조항 안전 상한 (현재 `48`)
  - `Diagnostics.LaunchInspectorWindow`: `true`면 채팅창 실행 시 옆에 실시간 내부 관측 창(`Inspector`)이 함께 뜸, `false`면 채팅창만 깔끔하게 뜸

> ⚠️ **꼭 기억할 배포 팁!**  
> 나중에 C# 코드(`.cs`)를 수정했을 때는 소스 코드만 바뀌고 `runtime/dist/InterFacer.Cli.exe` 실행 파일은 옛날 버전 그대로 남아 있습니다. C# 코드를 고친 뒤 바로가기로 테스트할 때는 꼭 아래 배포 스크립트를 한 번 실행해 주어야 새 코드가 `.exe`에 구워집니다:
> ```powershell
> .\runtime\publish.ps1
> ```

---

### 🧠 D. C# 코어 엔진(`runtime/src/InterFacer.Core/Engine/`) 코드 읽을 때 길잡이 표
혹시 쉬는 동안 C# 코드 파일도 직접 한 번 열어보고 싶으시다면, 아래 순서대로 읽어보시면 훨씬 쉽게 읽힙니다.

1. **[TurnOrchestrator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs)**: 1턴 전체의 시나리오 감독관 (전체 흐름 파악 1순위!)
2. **[KeywordTagMatcher.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/KeywordTagMatcher.cs)**: 사용자 말에서 단어·질병코드를 0토큰으로 낚아채는 매처
3. **[ClauseActivationEngine.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs)**: 3-Layer 태그 점수 계산 + 24슬롯 + `Sticky Pin` + 논리 순서 정렬기
4. **[SheetComposer.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/SheetComposer.cs)**: 켜진 조항의 `requiredFieldIds`를 모아 상담 시트 빈칸을 조립하는 건축가
5. **[VersionAndRiderScanner.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/VersionAndRiderScanner.cs)**: 가입시기와 선택특약 가입 여부를 언제 물어볼지 스캔하는 레이더
6. **[SheetRuleEvaluator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/SheetRuleEvaluator.cs)**: 모순(`Conflict`), 실무 쟁점(`detectedIssues`), 면책 단락 종료(`Short-Circuit`)를 판정하는 심판관
7. **[ResponseGuardrail.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ResponseGuardrail.cs)**: 가짜 조항 인용을 걸러내고 진짜 약관 원문(`clauses.json`)과 면책 고지문을 붙여주는 최종 검문소
