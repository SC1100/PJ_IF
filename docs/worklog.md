# InterFacer — Work Log

> 프로젝트 `InterFacer` (`PJ_IF`)의 주요 설계, 구조 변경, 기능 구현 및 리팩토링 이력을 시간순으로 기록하는 작업 로그 문서.

---

## 2026-11-24 — 1차 백엔드 아키텍처·로직·파이프라인 설계 완료

### 작업 내용
- [WhitePaper.md](../WhitePaper.md)의 철학과 핵심 개념(`Questionize`, 선별적 `Verification`, 상담 시트, 원문 중심 가이던스)을 바탕으로 구현 기준 설계서 [architecture.md](architecture.md) 최초 작성.
- 작업 이력 관리를 위한 `docs/worklog.md` 초기화.

### 주요 아키텍처 의사결정 및 이유
1. **실행 타겟 & 인터페이스 분리 (C# / .NET)**:
   - 1차 목표를 실행 파일과 로컬 데이터만으로 동작을 검증하는 백엔드 PoC로 한정.
   - 이용자용 콘솔 채팅 창(`InterFacer.Cli`)과 실시간 디버그·상담 시트 관측 창(`InterFacer.Inspector`)을 분리해, 관측 창 옵션만 끄면 그대로 이용자 모드로 동작하도록 설계.
2. **2-Stage 턴 파이프라인 + C# 결정론적 엔진(토큰 0원)**:
   - 태그 기반 조항 ON/OFF 구조에서 발생하는 단일 호출의 선후 모순을 해결하고 토큰 소모·환각을 동시에 줄이기 위해 `Stage 1 (경량 추출·태그 매핑)` → `DeterministicRuleEngine (C# 순수 코드)` → `Stage 2 (ON된 원문 기반 판단·질문/리포트)`로 분리.
3. **원문 + 책갈피 태그 + 개정 차이(Diff) 지연 평가 구조**:
   - 판매기간별 약관 원문(`clauses.json`)에 쟁점 단위 태그·재확인 속성(`isVerificationTarget`)·직전 판매기간 대비 변경점(`diffFromPrevious`)을 기록(`metadata.json`).
   - 활성화된 태그가 개정 이력(`VersionDiffIndex`)과 충돌할 때만 경계일 기준으로 가입시기를 묻는 지연 확인(Lazy Resolution)을 적용해 이용자 진입 장벽을 최소화.
4. **동적 상담 시트 & 조건부 분기 리포트 + 이어하기**:
   - 강제 종료 게이트 대신 말 번복(`Conflict`)·재확인(`Verification`)·미인지 1차 안내(`Unknown_Prompted`)를 거친 뒤, 끝내 모르는 항목이 남아도 조건부 분기 결과를 제공하고 추후 입력 시 기존 시트에서 증분 재계산하도록 설계.
5. **설정 외부화 및 저장소 교체성**:
   - `appsettings.json`에 LLM URL, 모델명, API 키, 추가 파라미터, 외부 프롬프트 경로 및 Stage별 Override 설정을 분리해 Ollama API 및 타 프로바이더 교체 용이성 확보.
   - `IPolicyRepository` / `ISessionRepository` 인터페이스 분리로 1차는 수정이 쉬운 JSON 파일 기반으로 구현하고, 구조 확정 후 엔진 수정 없이 SQLite로 전환 가능한 경로 확보.

### 결과
- 생성 파일: [docs/architecture.md](architecture.md), [docs/worklog.md](worklog.md)
- 다음 단계: Phase 1(C# 솔루션 뼈대 구축 및 `appsettings.json` 기반 Ollama API 연동 검증) 착수 전 세부 확인.

---

## 2026-11-24 — 문서 용어 교정 및 개인 리마인더 문서 추가

### 작업 내용
- [architecture.md](architecture.md) 3장의 가상 예시 표기 `C시술`을 실제 의학 시술명으로 오해하지 않도록 `시술`(`diff_202204_procedure`)로 일괄 교정.
- 작업자 본인의 리마인드 전용 문서 [reminder.md](reminder.md) 신규 생성 (`Did` 빈 섹션, `To Do`에 `키워드 태그 매핑 마커들 추가 및 구조화` 등록).

---

## 2026-11-26 — WhitePaper.md 개정에 따른 아키텍처 전면 동기화

### 작업 내용
- 최신 개정된 [WhitePaper.md](../WhitePaper.md)의 변경 철학(4.3절 경계 사례 무질문 처리, 3.4/5.5절 원문 귀속형 명확성과 선별적 유보의 3축 산출물, 실무 맥락 보조 활용, 5.4절 특약 구성 및 사적 계약 확장성, 8장 민감정보 보호 TBD)을 [architecture.md](architecture.md) 전 장에 동기화.

### 주요 변경 및 반영 사항
1. **대화 중 재확인(`Verification`) 루프 제거 → 무질문 내부 쟁점 포착(`detectedIssues`) 전환**:
   - 모순 답변(`Conflict`) 외에는 이용자에게 되묻지 않도록 `NeedsVerification` 상태 및 재확인 질문 디렉티브를 제거하고, 경계 조항(`hasContestedBoundary`) 활성 시 시트의 `detectedIssues`에 조용히 마킹 후 최종 3축 브리핑의 선별 가이던스로 연결.
2. **`Unknown` 즉시 패스 + 결격 사유 단락 평가(`Short-Circuit Exclusion`) 도입**:
   - "모름" 응답 시 중간 재요청(`Unknown_Prompted`) 없이 즉시 `Unknown`으로 넘어가며, 다른 확인된 사실에서 이미 원문상 보상 제외(결격)가 확정되면 미확인 서류를 확인하게 하는 헛수고를 막고 즉시 브리핑으로 단락 전환.
   - 결격 사유가 없고 `Unknown` 항목에서 실제 보장 여부가 갈릴 때만(`Decisive Unknown`) 결과 분기와 확인 서류를 구체적으로 안내.
3. **원문 귀속형 3축 최종 브리핑(`FinalBriefing`) 및 실무 맥락(`operationalContext`) 분리**:
   - 일괄적 조건부 리포트 대신 ① 원문 주어의 명확한 해당·제외 브리핑 / ② 결정적 미확인 항목 분기 안내 / ③ 선별적 핵심 쟁점·서류 가이던스 구조로 개편하고, 판정 기준인 `clauses.json`과 보조 맥락인 `operationalContext`를 분리.
4. **특약(`Rider`) 지연 확인(`Lazy Rider Resolution`), 사적 계약 확장 경계 및 TBD 갱신**:
   - 특약 조항이 실제 상황에 영향을 줄 때만 가입 여부를 확인하도록 스캐너 역할을 확장하고, 향후 사적 계약 원문 공급(`IContractSourceProvider`) 경계와 민감정보 보호·메타데이터 세부 스키마 심화 TBD를 명시.


---

## 2026-11-26 — 3-Tier 모듈형 약관 정규화 파이프라인(`InterFacer.Normalizer`) 구축 및 KB실손 특약1 검증 완료

### 작업 내용
- 수백 개 약관 확장 시 어휘·안내문 중복을 원천 제거하는 **3-Tier 모듈형 데이터 분리 아키텍처** 확정 및 전용 설계서 [policy_normalization.md](policy_normalization.md) 작성.
- [architecture.md](architecture.md)의 데이터 스키마(3장), 하이브리드 태그 매칭(`KeywordTagMatcher` + Stage 1, 4장), 설정 경로(6장) 및 TBD(7.2절) 동기화.
- 독립 C#(.NET 8.0) 프로젝트 `src/InterFacer.Normalizer` 및 `InterFacer.sln` 신규 구축.
- Tier 1 보험 도메인 공통 사전(`data/domains/insurance/`: `tag_taxonomy.json`, `keyword_lexicon.json`, `issue_playbooks.json`, `normalization_rules.json`) 구축.
- 실제 [20260520_KB개인실손의료비보험 약관.pdf](../policy/20260520_KB개인실손의료비보험%20약관.pdf) 중 **특별약관1(중증 비급여) 제3조 질병비급여, 제4조 질병비급여·공통 및 연결 정의·한도** 원문을 대상으로 정규화 및 리콜 시뮬레이션 검증 완료.

### 주요 아키텍처 의사결정 및 이유
1. **3-Tier 데이터 모듈화 (공통 사전 vs 약관 전용 경량 가이드 분리)**:
   - 개별 약관 메타데이터마다 동의어 사전이나 장문의 실무 안내문을 넣으면 약관 수 증가에 비례해 중복과 유지보수 결합도가 폭증함.
   - 표준 태그·동의어/순화어/KCD코드·공통 실무 쟁점은 Tier 1(`data/domains/insurance/`)에 1벌만 두고, 개별 약관의 `metadata.json`은 조항별 ID 포인터와 제어 마커만 갖도록 경량화.
   - 신규 약관의 순화표에서 발견된 미등록 용어는 `metadata.json`에 섞지 않고 `lexicon_candidates.json` 후보 큐로 분리 배출해 검수 후 공통 사전에만 병합하도록 구현.
2. **외부 법령·시행령·시행규칙·고시 인용 별도 기록 (`external_refs.json`)**:
   - `「국민건강보험법」 제5조, 제53조, 제54조`, `「의료급여법」 제4조, 제15조, 제17조`, `「본인일부부담금 산정특례에 관한 기준」` 등 외부 법규 인용 시 외부 원문을 임의 추측하지 않고, 인용된 법규명·구분(법률/시행령/시행규칙/고시)·조항·별표 번호 및 인용 `clauseId`를 `external_refs.json`에 결정론적으로 색인화(추후 법조문 참조 파이프라인 결합 대비).
3. **단서(`다만`) 보호형 단락 평가 마커 (`exclusionMode`) 및 과다 활성화 임계값 (`minActivationScore`)**:
   - 원문에 `"다만, ~는 보상"` 등 예외 재보상 단서가 있는 면책 조항을 `ConditionalWithException`으로 자동 분류하고, `StrictShortCircuit` 오지정 시 검증기가 차단하도록 안전장치 구축.
   - 부수 태그(`#비급여` 등) 단독 매칭으로 무관한 조항이 동시 ON 되는 현상을 막기 위해 `normalization_rules.json`에 `minActivationScore` 임계값을 두어 정밀 타겟팅 달성.

### 결과 및 검증 요약
- **무결성 검증 (`PolicyPackageValidator`)**: 규범·정의 조항 40개 원문 100% 일치(변형 0건, 비규범 블록 2개 자동 필터링), 외래 참조 오류 0건, 단서 보호형 면책 12개 / 절대 면책 15개 정확 분류, 외부 법규 19종(세부 인용 30건) 자동 색인, 미등록 순화어 후보 3건 분리 배출.
- **골든 발화 리콜 시뮬레이션 (`RecallSimulator`)**: 10개 실전 상담 발화 케이스(영양수액 허가사항 예외, 항암주사 귀속, 건보 미적용 법령 인용, 치질 K60.2 코드 매칭, 건강검진 이상소견 추가검사, 수면무호흡 G47.3 코드 매칭, 유방암 재건술 예외, 간병비/해외병원 절대면책, 대학병원 응급실 비응급관리료) **10/10 (100%) 통과**.


---

## 2026-11-26 — 3-Layer 느슨한 표지(Soft Bookmark) 태그 체계 및 단일 명사 구어체 사전 고도화

### 작업 내용
- 지엽적인 복합 태그를 해체하고 재사용성과 경량 모델(Gemma 4 26B/31B) 적합성을 높이기 위해 Tier 1 [tag_taxonomy.json](../data/domains/insurance/tag_taxonomy.json)을 **3-Layer(`Layer 1 대분류 진입층 11종` / `Layer 2 공통 분기축 11종` / `Layer 3 세부 특칙층 22종`, 총 44종)** 구조로 개편.
- [keyword_lexicon.json](../data/domains/insurance/keyword_lexicon.json)에서 타이트한 동사구 제약을 제거하고, 비전문가 이용자의 투박한 발화를 놓치지 않도록 **`"혹"`, `"살점"`, `"조직"`, `"영상"`, `"사진"`, `"암"`, `"약"`, `"점"` 등 단일 명사 중심**으로 평이화.
- [policy_normalization.md](policy_normalization.md), [architecture.md](architecture.md) 및 `src/InterFacer.Normalizer` 전체 파이프라인·검증기·시뮬레이터에 3-Layer 스키마(`tagLayers`) 반영.

### 주요 변경 이유 및 기술 포인트
1. **느슨한 표지(Recall-First Soft Bookmark) 철학 반영**:
   - 태그·키워드는 확정 판정기가 아니라 원문 스트링 탐색용 책갈피이므로, `"영상"`, `"혹"`, `"주사"` 같은 짧은 단일 명사만으로도 `Layer 1` 후보 조항이 넉넉히 켜지도록 설계하고, 정반대 `Layer 2` 배타 속성(`급여` ↔ `비급여` 등)이 확정된 경우에만 반대 전용 조항을 소거.
2. **1글자 한글 단일 명사의 어절·조사 경계 자동 처리 (`KeywordTagMatcher`)**:
   - 사전에는 `"혹"`, `"암"`, `"약"`, `"점"`, `"침"` 단일 글자만 간결하게 등록하되, C# 매처가 외부 설정(`singleCharKoreanParticles`) 기반으로 조사·공백 경계를 자동 판별하여 `"혹시"`, `"약관"`, `"예약"`, `"점심"` 등 일상 어휘 오작동을 100% 차단.
3. **경량 LLM(Gemma 4 26B/31B) 추론 부담 제로화 (`implies` C# 전담 확장)**:
   - `항암항생희귀약제` → `["약제투여", "질병"]`처럼 100% 성립하는 상위 함의만 `implies`에 선언하고(유동적인 경우는 비워둠), 연쇄 확장을 AI 프롬프트가 아닌 C# 코드가 토큰 0원으로 처리.

### 결과 요약
- 무결성 및 층위 일치 검증(`PolicyPackageValidator`) 오류 0건 통과.
- 단일 명사 구어체 케이스(`"영상만 찍었는데"`, `"대장에 작은 혹이 있고 살점 조직도 봤대요"`, `"주사 맞고 약을 타왔는데"`) 및 1글자 경계 방어 케이스(`"혹시 해외병원에서 암 치료 받은 비급여 약관 내용도..."`)를 포함한 **13개 골든 발화 시뮬레이션 13/13 (100%) 통과**.

---

## 2026-11-26 — 오프라인 마스터 템플릿 vs 계약 전용 런타임 메뉴판(`active_menu.json`) 분리 및 100% 프로세스 자동 생성 전환

### 작업 내용
- 기존 런타임 공용 `data/domains/` 구조를 폐지하고, **오프라인 컴파일 전용 마스터 템플릿(`data/templates/insurance/`)** 과 **계약 하위 레벨 런타임 전용 메뉴판(`data/policies/<보험사>/<상품>/active_menu.json`)** 으로 이원화.
- AI가 키워드·태그를 자의적으로 창작하지 못하고 주입된 메뉴판 안에서만 고르도록 강제하는 외부 프롬프트([stage1_analyzer.md](../data/prompts/stage1_analyzer.md), [normalizer_tagger.md](../data/prompts/normalizer_tagger.md)) 및 C# 닫힌 집합 가드레일([ActiveMenuWhitelistGuard.cs](../src/InterFacer.Normalizer/Validation/ActiveMenuWhitelistGuard.cs)) 구축.
- 테스트 원문 입력 소스([kb_personal_silson_202605_source.json](../data/sources/kb_personal_silson_202605_source.json))에서 수동 메타데이터(`curatedTagLayers`, `linkedClauseIds`, `issuePatternIds`, `factSeeds`)를 전량 제거하여 **100% 순수 원문 텍스트만 남기고**, `InterFacer.Normalizer` 프로세스 단독 실행으로 모든 산출물을 자동 생성·검증하도록 고도화.

### 주요 아키텍처 의사결정 및 프로세스 개선 사항
1. **컴파일 타임 마스터 거푸집 vs 런타임 계약 전용 메뉴판 분리 (`ContractMenuCompiler`)**:
   - `data/templates/insurance/`(`master_tag_template.json`, `master_lexicon_template.json`, `master_issue_template.json`, `normalization_rules.json`)는 신규 약관 정규화 시 통일된 3-Layer 기준을 제공하는 거푸집으로만 작동하며 실제 상담 런타임에는 로드되지 않음.
   - 정규화 Stage N5에서 해당 계약(전 버전 합집합)의 조항들에 실제 쓰인 태그·단일명사·코드만 발췌하여 계약 폴더 직하위에 `active_menu.json`을 컴파일하고, 해당 계약과 무관한 타 상품 마스터 태그(`치아보철임플란트`, `운전자형사합의`, `화재누수배상`)를 자동 소거(`prunedTagIds`).
2. **자연어 분석 단계의 닫힌 집합(Closed-Set Enum) 선택 강제**:
   - LLM이 임의 키워드를 생성해 사후 대조하는 방식 대신, Stage 1 프롬프트에 `active_menu.json`의 경량 메뉴(`tagId`, `layer`, `description`, `sampleKeywords`)를 주입해 그 안에서만 선택하도록 주문하고 `ActiveMenuWhitelistGuard`로 미등록·소거 태그를 2중 차단.
3. **프로세스 단독 추론 정밀화 (수동 데이터 배제)**:
   - 비교·제외 괄호 문구 마스킹(`ignoredParentheticalPatterns`), 스코프 구조 추론(`scopeStructuralInference`), 조건 기반 자동 조항 링킹(`autoLinkingRules`), 단서 문장 기반 `factSeeds` 자동 추출을 통해 수동 큐레이션 없이 메타데이터를 생성.
   - 한국어 부정 접두사(`비급여` 내 `급여` 오매칭 방지) 처리 및 `Layer 3` 미일치 특칙 조항의 다중 `Layer 1` 점수 누적 상한(`capLayer1WhenLayer3Unmatched`)을 규칙화하여 판정 안전성 확보.

### 결과 및 검증 요약
- **프로세스 단독 생성 및 무결성 검증 (`PolicyPackageValidator`)**: 순수 원문 40개 조항 100% 무변형 일치, 마스터 47종 중 계약 활성 44종 컴파일 및 타 상품 불용 태그 3종 자동 제거 확인, `ActiveMenuWhitelistGuard` 적대적 임의 태그 차단 검증 **PASS (오류 0건)**.
- **계약 전용 메뉴판 단독 리콜 검증 (`RecallSimulator`)**: 마스터 템플릿 참조를 완전히 끊고 오직 생성된 `active_menu.json`과 `metadata.json`만으로 **13개 골든 발화 케이스 13/13 (100%) 통과**.

---

## 2026-11-26 — 조항 단일 매핑 기반 최소 상담 시트 동적 조립 및 런타임 템플릿 참조 구조 확정

### 작업 내용
- [architecture.md](architecture.md) 2장·3장·4장·5장·6장을 개정하여 **조항(`requiredFieldIds`) 단일 매핑 기반 C# 최소 상담 시트 동적 조립 + AI 서술 작성 구조**, **런타임 `data/templates/` 공동 참조**, **배타 속성 강제 소거 배제 원칙**을 반영.

### 주요 변경 및 아키텍처 의사결정
1. **런타임 `data/templates/` 참조 명확화**:
   - 기존 오해를 유발하던 *"상담 시 `data/templates/` 미작동"* 문구를 제거하고, 실제 상담 실행 시에도 업로드된 도메인 공통 템플릿(`sheet_field_template.json`, `master_issue_template.json`, `normalization_rules.json`)을 계약 정규화 패키지와 함께 참조하도록 아키텍처 및 `appsettings.json`(`TemplatesRootPath`)에 명시.
2. **배타 속성 강제 소거 제거**:
   - 긍정·부정 태그를 인위적으로 나누지 않고, 특정 키워드·태그가 매칭됐다는 이유로 반대 속성 조항(예: `'비급여'` 언급 시 `'급여'` 조항)을 코드에서 강제 탈락시키지 않도록 규정. 관련 책갈피 조항들을 함께 켜두어 AI가 원문과 대화 문맥으로 판별하게 함.
3. **C# 조항 단일 매핑 시트 조립(`SheetComposer`) + AI 내용 작성(`Sheet Writer`) 분리**:
   - 확장성과 일관성을 위해 각 약관 조항 메타데이터(`metadata.json`)가 필요한 표준 시트 항목 ID(`requiredFieldIds`)를 단일 매핑으로 보유하고, C# `SheetComposer`가 ON 된 조항들의 항목 합집합만으로 목적별 최소 상담 시트 양식을 AI 없이 즉시 조립.
   - 호출된 AI는 조립된 정규화 칸(`recordedContent`)에 실제 상담 사실 내용을 직접 서술 기입하며, 느슨한 책갈피로 함께 올라왔으나 문맥상 해당하지 않는 항목은 질문 없이 `NotApplicable`(`해당없음`)로 닫도록 5단계 상태(`Pending / Filled / NotApplicable / Conflict / Unknown`) 확정.


---

## 2026-11-26 — `InterFacer.Normalizer` 아키텍처 전면 동기화 (`sheet_field_template` 단일 매핑 · 배타 소거 및 레거시 잔재 완전 제거)

### 작업 내용
- 개정된 [architecture.md](architecture.md)와 100% 일치하도록 정규화 설계서([policy_normalization.md](policy_normalization.md)), 프롬프트([stage1_analyzer.md](../data/prompts/stage1_analyzer.md), [normalizer_tagger.md](../data/prompts/normalizer_tagger.md)), 도메인 템플릿 및 `src/InterFacer.Normalizer` 전체 파이프라인·검증기·시뮬레이터 동기화.
- 정규화된 개별 상담 시트 항목 템플릿 [sheet_field_template.json](../data/templates/insurance/sheet_field_template.json)(11종 표준 항목 + 프로세스 자동 부착 규칙) 신설.
- 기존 `data/policies` 산출물과 빌드 캐시를 초기화한 뒤 클린 빌드·재실행 및 전수 잔재 감사(`ResidualHitsCount: 0`) 완료.

### 주요 변경 및 정리 내역
1. **런타임 `data/templates/` 공동 참조 구조 통일**:
   - 문서·주석·템플릿 설명 전반에서 오해를 유발하던 *"상담 시 미작동 / 오프라인 전용"* 표현을 전량 제거하고, 업로드된 `data/templates/`(`sheet_field_template.json`, `master_issue_template.json`, `normalization_rules.json`)를 런타임에도 함께 참조하는 구조로 일원화.
2. **배타 강제 소거(`exclusiveGroup` / `IsContradictedByExclusiveLayer2`) 완전 제거**:
   - `master_tag_template.json`, `active_menu.json`, C# 모델 및 `RecallSimulator`에서 배타 그룹 필드와 반대 조항 탈락 로직을 완전히 삭제하여, 긍·부정 발화 구분 없이 관련 책갈피를 켜고 AI가 문맥으로 판단(`NotApplicable` 닫기 포함)하도록 정렬.
   - `ContractMenuCompiler`도 대칭축 명목의 미사용 태그 편입 없이 실제 계약 원문에 쓰인 태그만 남기도록 정밀화(마스터 47종 중 계약 활성 41종 컴파일, 미사용 6종 자동 소거).
3. **`factSeeds` 폐기 → `requiredFieldIds` 조항 단일 매핑 전환**:
   - 중복 텍스트와 기계적 슬롯 인상을 유발하던 `defaultFactSeed` / `factSeeds`를 완전히 제거하고, `DomainTagAndIssueMapper`가 `sheet_field_template.json` 규칙에 따라 조항별 `requiredFieldIds` 포인터 배열만 자동 생성하도록 개편(보조 한도·단순 참조 정의 조항은 시트 비대화 방지를 위해 비움).
   - `PolicyPackageValidator`에 보장·면책 조항의 `requiredFieldIds` 필수 매핑 및 외래키 무결성 검사를 추가하고, `RecallSimulator`에 `SheetComposer` 최소 시트 동적 조립 시뮬레이션을 통합.

### 결과 및 검증 요약
- **클린 재생성 & 무결성 검증**: 원문 40/40 무변형 일치, 38개 실질 조항 `requiredFieldIds` 단일 매핑 무결성 통과, 화이트리스트 가드레일 통과 (**오류 0건**).
- **순수 책갈피 리콜 & 시트 조립 시뮬레이션**: 배타 강제 소거 없이 **13/13 (100%) 통과** 및 전 케이스 목적별 최소 상담 시트 항목(`assembledSheetFieldIds`) 정상 조립 확인.
- **레거시 잔재 전수 감사**: `src/`, `data/`, 설계 문서(`architecture.md`, `policy_normalization.md`) 전체 재귀 스캔 결과 폐기 키워드·필드(`exclusiveGroup`, `IsContradicted`, `factSeeds`, `defaultFactSeed`, `slotUpdates`, `"상담 시 미작동"` 등) **잔존 0건(`ResidualHitsCount: 0`) 확인**.


---

## 2026-11-26 — AI API 호출 및 런타임 채팅 파이프라인 세부 설계 확정 · `architecture.md` 동기화

### 작업 내용
- 런타임 AI 호출 및 채팅 파이프라인의 순차 구현(Phase 1~4) 착수에 앞서, 합의된 6대 설계 디테일 및 설정 규격을 [architecture.md](architecture.md) 1장·2장·3장·4장·6장·7장에 전면 동기화.

### 주요 반영 사항
1. **하드코딩 제로 및 공란 기본값 원칙 (`appsettings.json` & `appsettings.Local.json`)**:
   - `BaseUrl`, `ModelName`, `ApiKey` 기본값을 빈 문자열(`""`)로 유지해 사용자 직접 기입(또는 비커밋 `appsettings.Local.json` 자동 딥 머지 및 `"ENV:..."` 참조)만 허용하고, `Stage0Override`·`Stage1Override`·`Stage2Override` 슬롯 및 임의 JSON `AdditionalParameters` 병합 규격 확정.
2. **초반 계약 확인(`ContextGathering`) 경량 분리 및 최초 매칭 시 누적 발화 합산**:
   - 보험 미특정 구간에서는 경량 `Stage 0`과 독립 모듈 `IContractCatalogMatcher`(상품 별칭 및 향후 상품 태그·키워드 확장 지원)로 대응하고, 계약 최초 매칭 턴에는 앞선 `ContextGathering` 구간의 유저 발화 전체를 합산해 초기 단서 유실을 방지.
3. **`ClauseActivationEngine` 보강 (`Sticky Pin` & 논리 순서 정렬)**:
   - 열린 시트 항목(`Pending`/`Conflict`)의 원인 조항(`sourceClauseIds`)이 단답 턴에 꺼지지 않도록 Sticky 고정하고, 프롬프트 주입 순서를 `Definition → Coverage → Limit → Exclusion` 순으로 정렬.
4. **Stage 2 조건부 블록 조립(`PromptBlockComposer`) 및 `ReadyForBriefing` 단일 턴 즉시 전환**:
   - Stage 2 프롬프트를 `00_common_rules.md` + 3개 행동 모드(`mode_questionize`, `mode_conflict`, `mode_final_briefing`) 동적 조립 구조로 모듈화하여 지시 간섭을 차단하고, 단번에 전 항목이 채워지거나 결격이 확정될 경우 억지 질문 없이 같은 턴 내에 즉시 최종 3축 브리핑으로 전환하는 고리 반영.


---

## 2026-11-27 — 1단계 구현 완료: `runtime/` 격리 구조 · API 호출 인프라 · 기본 멀티턴 콘솔 (`InterFacer.Cli`)

### 작업 내용
- 기존 정규화기(`src/InterFacer.Normalizer/`) 및 문서·데이터와 작업물을 명확히 분리하기 위해 런타임 구현 전용 루트 폴더 `runtime/`을 신설하고 4개 `.NET 8` 프로젝트(`InterFacer.Core`, `InterFacer.Infrastructure`, `InterFacer.Cli`, `InterFacer.Core.Tests`)를 생성해 [InterFacer.sln](../InterFacer.sln)에 편입.
- [implementation_roadmap.md](../implementation_roadmap.md) 1단계 및 [Orchestrate.md](../Orchestrate.md) 확정 규격에 따라 외부 설정 로더, OpenAI 호환 `/chat/completions` 클라이언트, 출력 정제·JSON 자동 보정 재시도, 기본 멀티턴 콘솔 채팅 및 xUnit 단위 테스트 구현.

### 주요 구현 내역
1. **`runtime/src/InterFacer.Core/` (외부 NuGet 의존성 0)**
   - `Utilities/WorkspacePathResolver.cs`: 실행 위치 무관 워크스페이스 루트(`InterFacer.sln` / `data/`) 탐색 및 상대 경로 해석.
   - `Utilities/JsonDeepMerger.cs`: `JsonObject` 키 단위 재귀 딥 머지(설정 오버라이드 및 `AdditionalParameters` 병합 공용).
   - `Options/AppSettingsOptions.cs`: `Llm`(`Default`, `Stage0Override`, `Stage1Override`, `Stage2Override`), `Engine`(`Stage2PromptsDirectory` 포함), `Storage`, `Diagnostics` 강타입 바인딩 및 `ValidateLlmConnectionConfig()`(공란·잘못된 URL·미설정 `ENV:` 환경변수 검사).
   - `Models/ChatModels.cs` & `Abstractions/`(`ILlmClient`, `IPromptProvider`, `IChatSessionService`): 향후 3단계 `TurnOrchestrator` 무수정 교체를 위한 세션 경계 분리.
   - `Engine/LlmOutputSanitizer.cs`: `<think>...</think>` 다중 블록 분리 추출, 코드펜스 제거, 문자열/이스케이프 존중 균형 `{...}` 최외곽 JSON 슬라이싱.
   - `Engine/BasicChatSessionService.cs`: 외부 시스템 프롬프트 주입 및 `RecentHistoryWindowTurns` 슬라이딩 윈도우 기반 멀티턴 세션 관리.
2. **`runtime/src/InterFacer.Infrastructure/` (외부 NuGet 의존성 0)**
   - `Config/JsonAppSettingsLoader.cs`: `appsettings.json` 로드 후 동일 경로 `appsettings.Local.json` 존재 시 자동 딥 머지 및 실제 참조 경로 보고.
   - `Llm/ConfigurableLlmClient.cs`: `/chat/completions` URL 정규화, `ApiKey`(`""` / 일반 문자열 / `"ENV:..."`) 해석, `Default`+`StageXOverride` `AdditionalParameters` 재귀 딥 머지 + 코어 프로토콜 키(`model`, `messages`, `stream`, 구조화 시 `response_format`) 보호, 한글 원형 유지 직렬화(`UnsafeRelaxedJsonEscaping`), `CompleteStructuredAsync<T>` 오류 사유 첨부 자동 보정 재시도(`MaxJsonRetryCount`).
   - `Prompts/FilePromptProvider.cs`: 외부 프롬프트 파일 로드 및 수정 시각 기반 캐싱/자동 리로드.
3. **`runtime/src/InterFacer.Cli/` & `data/prompts/`**
   - `runtime/src/InterFacer.Cli/appsettings.json`: `BaseUrl`, `ModelName`, `ApiKey` 공란(`""`) 기본값 유지 및 `appsettings.Local.json` 조건부 출력 복사 설정.
   - `data/prompts/chat_default.md`, `data/prompts/json_selftest.md`: 기본 채팅 및 `/json-test` 점검용 외부 프롬프트 파일.
   - `runtime/src/InterFacer.Cli/Program.cs`: UTF-8 콘솔 설정, 공란 설정 시 참조 파일 경로 포함 안내 출력 후 정상 종료(ExitCode 0), 응답 대기 스피너 및 `/help`, `/clear`, `/json-test`, `/exit` 지원.

### 검증 결과
- **솔루션 전체 빌드 (`dotnet build InterFacer.sln`)**: `InterFacer.Normalizer` 포함 5개 프로젝트 **경고 0개, 오류 0개** (`src/InterFacer.Normalizer/` 무수정).
- **단위 테스트 (`dotnet test InterFacer.sln`)**: `runtime/tests/InterFacer.Core.Tests` **19/19 통과 (100%)** (`LlmOutputSanitizer`, `JsonAppSettingsLoader` 딥 머지·공란 방어, `ConfigurableLlmClient` URL 정규화·파라미터 병합·코어 키 보호·`ENV:` 키·Repair Retry, `BasicChatSessionService` 슬라이딩 윈도우).
- **공란 설정 CLI 실행 검증**: `dotnet run --project runtime/src/InterFacer.Cli` 실행 시 미입력 키, 실제 참조 경로 및 소스 설정 경로 안내 출력 후 정상 종료(`ExitCode: 0`) 확인.


---

## 2026-11-27 — `InterFacer.Cli` 더블클릭 실행용 단일 `.exe` 배포 패키지(`runtime/dist/`) 구성

### 작업 내용
- 파워셸 명령 없이 탐색기에서 바로 실행할 수 있도록 `InterFacer.Cli`를 `win-x64` 프레임워크 종속 단일 파일(`.exe`)로 퍼블리시하는 구성 및 간편 배포 스크립트([runtime/publish.ps1](../runtime/publish.ps1)) 추가.
- 더블클릭 실행 시 설정 오류·미입력 안내가 출력된 직후 콘솔 창이 즉시 닫히지 않도록 대화형 환경 키 입력 대기(`PauseBeforeExitIfInteractive`) 및 배포 경로 친화 안내 보강.
- `appsettings.json` / `appsettings.Local.json`에 `<ExcludeFromSingleFile>true</ExcludeFromSingleFile>`을 지정해 실행 파일 내부에 묶이지 않고 옆에서 바로 편집 가능하도록 분리.
- 사용자가 로컬 `appsettings.json`에 실제 연결값을 기입해도 테스트가 깨지지 않도록 빈 설정 검증 단위 테스트를 독립 JSON 픽스처 기반으로 보정.

### 산출물 및 검증 결과
- 생성 배포물: `runtime/dist/InterFacer.Cli.exe` (~241KB), `runtime/dist/appsettings.json`
- 실행 파일 단독 기동 및 `/exit` 정상 종료(`ExitCode: 0`) 확인, 솔루션 전체 단위 테스트 19/19 통과.


---

## 2026-11-27 — Windows 콘솔 한글 IME 입력 깨짐 버그 수정 및 재배포

### 작업 내용
- Windows 대화형 콘솔(`conhost.exe`)에서 `Console.InputEncoding = UTF-8(CP65001)` 설정 시 한글 IME 입력이 손상되는 .NET + Windows 콘솔 이슈를 해결하기 위해 [Program.cs](../runtime/src/InterFacer.Cli/Program.cs)의 `ConfigureConsoleEncoding()`을 수정.
  - Windows 대화형 입력(`OperatingSystem.IsWindows() && !Console.IsInputRedirected`)에서는 `Encoding.Unicode`(UTF-16LE → 네이티브 `ReadConsoleW`) 사용, 파이프 리다이렉트 및 비-Windows 환경은 UTF-8 유지.
- `runtime/publish.ps1`로 `runtime/dist/InterFacer.Cli.exe` 재배포 및 단위 테스트 검증.


---

## 2026-11-27 — 실시간 관측 창(`InterFacer.Inspector`) 및 실시간 로그 저장(`yyyyMMdd-HH-mm-ss`) 조기 통합

### 작업 내용
- 지속적인 대화·파이프라인 테스트를 지원하기 위해 로드맵 4단계의 진단 파이프라인(`IDiagnosticSink`, `JsonlDiagnosticSink`, `InterFacer.Inspector`)을 조기 구현·통합하고 [InterFacer.sln](../InterFacer.sln) 및 [publish.ps1](../runtime/publish.ps1)에 편입.
- CLI 채팅 화면에서 응답시간·토큰 메타데이터를 제거해 사용자 뷰를 깔끔하게 유지하고, 입력 처리 전 단계와 응답시간·토큰·`<think>` 추론 내용을 실시간 로그 창과 로그 파일로 이관.

### 주요 구현 내역
1. **`runtime/src/InterFacer.Core/`**:
   - `Models/DiagnosticEvent.cs`, `Abstractions/IDiagnosticSink.cs`(`NullDiagnosticSink` 포함), `Utilities/DiagnosticEventFormatter.cs` 신설.
   - `BasicChatSessionService.cs`: `UserInputReceived` → `PromptLoaded` → `HistoryPrepared` → `TurnCompleted` 및 `SessionReset` 이벤트 발행 추가.
2. **`runtime/src/InterFacer.Infrastructure/`**:
   - `Diagnostics/JsonlDiagnosticSink.cs`: 최초 작성 시각 기반 파일명(`logs/yyyyMMdd-HH-mm-ss.log` + `.jsonl`, 동일 초 충돌 시 `-2` 접미사)으로 `FileShare.ReadWrite` + 즉시 `Flush()` 실시간 동시 기록 구현 (`LogFullLlmPayloads` 옵션에 따라 `.jsonl` 내 페이로드 전문 포함/제외).
   - `Llm/ConfigurableLlmClient.cs`: `LlmRequestSent`, `LlmResponseReceived`(응답시간·입력/출력/총 토큰·`<think>`), `OutputSanitized`, `LlmRepairRetry`, `LlmHttpError` 등 전 LLM 단계 이벤트 발행.
3. **`runtime/src/InterFacer.Inspector/` & `runtime/src/InterFacer.Cli/`**:
   - `InterFacer.Inspector` 콘솔 앱 신설: `.jsonl` 실시간 Tail 구독 + 단계/심각도별 컬러 렌더링, CLI 종료 시 창 유지 및 종료 배너 표시, 단독 실행 시 최신 `.jsonl` 자동 탐색 지원.
   - `InterFacer.Cli/Program.cs`: `Diagnostics.Enabled && Diagnostics.LaunchInspectorWindow` 시 같은 폴더의 `InterFacer.Inspector.exe`를 별도 콘솔 창으로 자동 실행, UTF-8 파이프 BOM(`\uFEFF`) 트림 보강, 종료 시 `SessionEnded` 이벤트 발행.
   - `runtime/publish.ps1`: `InterFacer.Cli.exe`와 `InterFacer.Inspector.exe` 모두 `runtime/dist/`로 단일 파일 배포.

### 검증 결과
- **단위 테스트 (`InterFacer.Core.Tests`)**: **22/22 통과 (100%)** (`yyyyMMdd-HH-mm-ss` 파일명·동시 읽기·`LogFullLlmPayloads` 토글·7단계 턴 이벤트 순서 및 토큰/추론 추적 검증 포함).
- **단일 파일 배포 및 스모크 테스트**: `runtime/dist/InterFacer.Cli.exe`(262KB) + `runtime/dist/InterFacer.Inspector.exe`(218KB) 생성 및 `logs/yyyyMMdd-HH-mm-ss.{log,jsonl}` 실시간 기록·`/exit` 정상 종료(`ExitCode: 0`) 확인.


---

## 2026-11-27 — 진단 로그 `.jsonl` 하위 폴더(`logs/jsonl/`) 분리 및 최대 20개 자동 정리 적용

### 작업 내용
- `DiagnosticsSettings` 및 `runtime/src/InterFacer.Cli/appsettings.json`에 `JsonlSubDirectory: "jsonl"`, `MaxRetainedLogFiles: 20` 외부 설정 추가(하드코딩 배제).
- `JsonlDiagnosticSink`가 `.log`는 `logs/`에, `.jsonl`은 `logs/jsonl/`에 분리 저장하고 각 폴더별로 20개를 초과하면 가장 오래된 파일부터 자동 삭제(`PruneExcessFiles`)하도록 개선.
- `InterFacer.Inspector` 단독 실행 시 `logs/jsonl/` 하위 폴더를 우선 탐색하도록 보강 및 `runtime/dist/` 재배포.


---

## 2026-11-27 — 면책 적용 범위 마커(`exclusionScope`: `EncounterWide` vs `ItemSpecific`) 컴파일 및 검증 반영

### 작업 내용
- [Orchestrate.md](../Orchestrate.md) 지시 사항에 따라 런타임 2단계(`SheetRuleEvaluator` 결격 단락 평가)의 세부 항목 오판 방지를 위해 `InterFacer.Normalizer` 파이프라인에 `exclusionScope`(`"None"` | `"EncounterWide"` | `"ItemSpecific"`) 자동 판별·컴파일·검증 기능을 추가하고 패키지를 클린 재생성.
- [policy_normalization.md](policy_normalization.md) 및 [architecture.md](architecture.md)(3.4절)에 `exclusionScope` 스키마·역할 동기화.

### 주요 변경 내역
1. **외부 규칙 주입 기반 자동 판별 (`normalization_rules.json` & `RuleMarkerExtractor`)**:
   - 원문 수동 수정 및 코드 하드코딩 없이 `data/templates/insurance/normalization_rules.json`의 `exclusionScopeDetection.itemSpecificMarkers` 규칙만으로 방문·질환·진료 전반 면책(`EncounterWide`)과 특정 세부 비용·약제·재료·부대비 한정 면책(`ItemSpecific`)을 자동 분류(`clauseRole != "Exclusion"`은 `"None"`).
2. **무결성 검증(`PolicyPackageValidator`) 및 골든 시뮬레이터(`RecallSimulator`) 확장**:
   - 면책 조항의 `exclusionScope` 유효성 및 비면책 조항의 `"None"` 일치 여부를 전수 검사하고 `ExclusionScopeBreakdown` 집계 항목 추가.
   - `golden_queries_kb_silson.json`에 `expectedExclusionScopeForTopExclusion` 검증을 추가하고, 동점 조항 발생 시 미일치 `Layer 3` 특칙이 없는 직접 관련 조항을 우선 배치하는 타이브레이커(`HasNoUnmatchedLayer3`) 반영.

### 결과 및 검증 요약
- **무결성 및 범위 분류 검증**: 전체 40개 조항 중 `EncounterWide` **22개**(외국 의료기관 `4-disease-3-8`, KCD 면책 질환군 등), `ItemSpecific` **5개**(영양제 `3-2`, 호르몬·의약외품 `3-3`, 보조기·재료비 `3-4`, 간병비·증명료 `3-5`, 비응급 응급의료관리료 `3-9`), 비면책 `None` **13개** 정확 분류 (**오류 0건**).
- **골든 발화 리콜 시뮬레이션**: `GQ-08`(간병비·서류비 → `ItemSpecific`), `GQ-09`(비응급 응급의료관리료 → `ItemSpecific`), `GQ-10`(해외병원 → `EncounterWide`) 포함 **13/13 (100%) 통과**.
- **솔루션 비간섭 통합 검증**: `runtime/` 무수정 유지 및 `dotnet test InterFacer.sln` **23/23 통과 (100%)**.


---

## 2026-11-27 — 2단계 구현 완료: 계약 패키지·템플릿 JSON 로더 & C# 결정론적 규칙/시트 엔진

### 작업 내용
- [implementation_roadmap.md](../implementation_roadmap.md) 2단계 및 [Orchestrate.md](../Orchestrate.md) Q1~Q6 확정 규격에 따라 AI 호출 0회로 동작하는 런타임 모델·JSON 저장소·C# 결정론적 엔진 전체를 `runtime/` 하위에 구현 (`src/InterFacer.Normalizer/` 및 `InterFacer.Cli` 무수정).

### 주요 구현 내역
1. **런타임 모델 및 인터페이스 (`runtime/src/InterFacer.Core/`)**
   - `Models/PolicyRuntimeModels.cs`: 도메인 공통 템플릿(`sheet_field_template`, `master_issue_template`, `normalization_rules`), `ProductManifest`(향후 확장용 Optional `productTags`/`categoryKeywords` 포함), `ContractActiveMenu`, 무변형 `NormalizedClause`, `ClauseBookmarkGuide`(`exclusionMode` + `exclusionScope` 2축 마커 및 레거시 JSON 하위호환 `EffectiveExclusionScope`), `VersionDiffIndex`, Optional `ExternalReferences` 모델.
   - `Models/ConsultationSheetModels.cs`: `ConsultationSheet`, `SessionPhase`, `VersionResolutionState`(`Unresolved`/`Resolved`/`Ambiguous`), `RiderSubscriptionState`(`Unasked`/`Subscribed`/`NotSubscribed`/`Unknown`), `SheetField`(5단계 상태 + `TriggersExclusion` + `TriggeredExclusionClauseIds`), `DetectedIssue`, `ExcludesEntireGoal`.
   - `Models/EngineModels.cs` & `Abstractions/`(`IPolicyRepository`, `ISessionRepository`, `IContractCatalogMatcher`).
2. **C# 결정론적 엔진 8종 (`runtime/src/InterFacer.Core/Engine/`)**
   - `ContractCatalogMatcher.cs`: `displayName`/`aliases` 유일 일치 `ExactMatch` vs `productTags`/`categoryKeywords`·복수 후보 `Candidates` 2-Tier 신뢰도 구분(임의 추측 배제) 및 단일 버전 상품 즉시 `Resolved` 초기화.
   - `KeywordTagMatcher.cs` & `ActiveMenuWhitelistGuard.cs`: 1글자 조사 경계, 영문 약어 경계, `'비'/'미'` 부정 접두사 보호, KCD 범위 매칭, `implies` BFS 확장, 닫힌 집합 화이트리스트 차단 및 Stage 1 경량 메뉴 JSON 렌더링.
   - `PolicyIndexBuilder.cs`: 전 버전 `diffFromPrevious` 메모리 인덱싱(`VersionDiffIndex`).
   - `ClauseActivationEngine.cs`: 배타 강제 소거 배제, 세션 누적 태그 기반 3-Layer 점수화 + `HasNoUnmatchedLayer3` 동점 타이브레이커, `NotApplicable` 제외 전 유효 시트 항목(`Pending`/`Conflict`/`Filled`/`Unknown`) Sticky Pin 보호, 합집합(`Top MaxActiveClauses` ∪ `AlwaysOn` ∪ `Sticky Pin` ∪ `linkedClauseIds`) + `MaxActivatedClausesHardCap` 안전 상한, `Definition → Coverage → Limit → Exclusion` 논리 순서 정렬, `NotSubscribed` 특약 최우선 제외 및 독점 `Pending` 항목 자동 `NotApplicable` 마감.
   - `SheetComposer.cs`: ON 조항 `requiredFieldIds` 단일 매핑 합집합 기반 최소 상담 시트 동적 조립 및 `SourceClauseIds` 증분 갱신.
   - `VersionAndRiderScanner.cs`: `ContractContext` + `TurnDirective` 전담 지연 확인(`Fields` 가상 필드 비오염), 선택특약 실질 판별 조항(`Coverage`/`Exclusion`/`Limit`) 한정 트리거.
   - `SheetRuleEvaluator.cs`: `Conflict` 원본 보존·`Filled` 보충 갱신·`Unknown` 즉시 패스, 무질문 경계 쟁점 포착(`detectedIssues`), 3대 안전 조건(`Conflict` 부재 · `ConditionalWithException` 단서 보호 · `EncounterWide`/`ItemSpecific` + `ExcludesEntireGoal` 복합 청구 보호) 기반 단락 평가 및 우선순위 `TurnDirective` 산출.
3. **JSON 저장소 (`runtime/src/InterFacer.Infrastructure/Storage/Json/`)**
   - `JsonPolicyRepository.cs`: `data/templates/` 및 `data/policies/` 내 `product_manifest.json` 재귀 탐색·버전별 `clauses`/`metadata`/Optional `external_refs` 로드·캐싱.
   - `JsonSessionRepository.cs`: `data/sessions/<sessionId>.json` 원자적 저장·복원·최근 세션 목록·삭제.

### 검증 결과
- **전체 솔루션 빌드 (`dotnet build InterFacer.sln`)**: 6개 프로젝트 **경고 0개, 오류 0개**.
- **단위 테스트 (`dotnet test InterFacer.sln`)**: **34/34 통과 (100%)** — 실제 `kb_personal_silson` 패키지(`exclusionScope` `EncounterWide` 22 / `ItemSpecific` 5 / `None` 13) + 골든 쿼리 **13/13 (100%)** 리콜·시트 조립·논리 정렬·쟁점 포착 검증 및 Q1~Q6 전 시나리오 검증 통과.


---

## 2026-11-27 — 3단계 구현 완료: 초반 매칭 · 본 `2-Stage` 상담 파이프라인 · 프롬프트 블록 · CLI 통합 및 배포

### 작업 내용
- [implementation_roadmap.md](../implementation_roadmap.md) 3단계에 따라 외부 프롬프트 블록 7종, `PromptBlockComposer`, `ResponseGuardrail`, `SessionStateMachine`, `TurnOrchestrator`를 구현하고 `InterFacer.Cli` 및 `InterFacer.Inspector`에 통합 완료 (`src/InterFacer.Normalizer/` 무수정).

### 주요 구현 내역
1. **외부 프롬프트 블록 및 면책 문구 (`data/prompts/`)**
   - `stage0_context_gathering.md`: 계약 미특정 구간 상황 수용 + 후보/지원 상품 확인 JSON 프롬프트.
   - `stage1_analyzer.md`: 닫힌 집합 태그 선택 + 기존 시트 항목 기입 + 구조화 `detectedContractClues`(`mentionedSubscriptionDate`, `isSubscriptionDateUnknown`, `riderUpdates`) 정합성 보완.
   - `stage2/`: `00_common_rules.md`(원문 유일 기준 · 신규 조립 항목 범위 잠금 · `triggersExclusion`/`excludesEntireGoal` 판별) + 3대 행동 모드(`mode_questionize.md`, `mode_conflict.md`, `mode_final_briefing.md`).
   - `disclaimer.txt`: 최종 3축 브리핑 하단 자동 결합용 면책 고지 문구.
2. **코어 파이프라인 오케스트레이션 (`runtime/src/InterFacer.Core/`)**
   - `Models/PipelineDtoModels.cs` & `ConsultationSheetModels.cs`(`TurnMessage.CitedClauseIds` 추가).
   - `Engine/PromptBlockComposer.cs`: KV/Prompt Cache 친화 정적 프리픽스 상단 고정, Stage 2 단일 행동 모드 동적 결합, `[SOURCE_CLAUSES]`와 `[OPERATIONAL_CONTEXT_ISSUES]` 슬롯 물리 분리.
   - `Engine/ResponseGuardrail.cs`: `citedClauseIds` ON 조항 실존 검증(환각 ID 차단), `FinalBriefing` 시 DB `clauses.json` 무변형 원문 + 이어하기 안내 + 외부 `disclaimer.txt` 비파괴 결합(세션 파일에는 ID만 저장해 이어하기 토큰 비대화 방지).
   - `Engine/SessionStateMachine.cs` & `Engine/TurnOrchestrator.cs`(`IChatSessionService` 정식 구현체):
     - `Opening → ContextGathering → ActiveExploration → FinalBriefing → (추가 입력 시 ActiveExploration 복귀)` FSM 전이 및 매 턴 `JsonSessionRepository` 자동 저장.
     - **디테일 ①**: 계약 최초 매칭 턴에서 앞선 `ContextGathering` 누적 유저 발화 전체를 합산해 `KeywordTagMatcher` 선매칭 및 `Stage 1` 분석 실행.
     - **디테일 ②**: `mode_questionize` 이후 전 항목 마감 또는 C# 3대 가드 통과 결격 확정 시 동일 턴 내 `mode_final_briefing` 즉시 전환(턴당 최대 1회), 반대로 C# 단서 보호 가드(`ConditionalWithException`)가 조기 브리핑을 차단한 경우 질문 생성으로 자동 보정.
     - 전 단계(`ContractMatch`, `KeywordMatcher`, `Stage1`, `DetEngine`, `ReadyForBriefing`, `Guardrail`, `TurnCompleted`) `IDiagnosticSink` 실시간 이벤트 발행.
3. **`InterFacer.Cli` & `InterFacer.Inspector` 통합 및 `runtime/dist/` 재배포**
   - `InterFacer.Cli/Program.cs`: `TurnOrchestrator`·`JsonPolicyRepository`·`JsonSessionRepository` 연결, `/sheet`(현재 상담 시트 요약), `/sessions`(저장 세션 목록), `/resume <id>`(이어하기), `/new`(새 상담), 단계별 동적 스피너(`1/2 상담 내용 분석 중...` → `2/2 약관 원문 대조 중...`) 활성화.
   - `InterFacer.Inspector/Program.cs`: Stage 3 파이프라인 이벤트별 컬러 구분 보강.

### 검증 결과
- **전체 솔루션 빌드 (`dotnet build InterFacer.sln`)**: 6개 프로젝트 **경고 0개, 오류 0개**.
- **단위 및 E2E 테스트 (`dotnet test InterFacer.sln`)**: **39/39 통과 (100%, 315ms)** — [TurnOrchestratorE2ETests.cs](../runtime/tests/InterFacer.Core.Tests/TurnOrchestratorE2ETests.cs) 5대 핵심 E2E 시나리오(① 2턴 보험 매칭 누적 합산, ② 단번에 절대면책 `ReadyForBriefing` 당일 턴 전환 + 가드레일 원문/면책 결합 및 환각 ID 차단, ③ 부정 발화 `NotApplicable`, ④ `ConditionalWithException` 단서 보호 차단 및 `Unknown` 패스, ⑤ `FinalBriefing` 후 세션 복원 이어하기 재계산) 전수 통과.
- **단일 파일 재배포**: `runtime/dist/InterFacer.Cli.exe`, `runtime/dist/InterFacer.Inspector.exe` 최신 배포 및 CLI `/sheet`·`/exit` 스모크 검증 완료.


---

## 2026-11-27 — 4단계 마감 완료: 실시간 상담 시트 스냅샷(`SheetSnapshot`) · Inspector 컬러 테이블 · 통합 검증 및 배포

### 작업 내용
- [implementation_roadmap.md](../implementation_roadmap.md) 4단계 최종 마감을 위해 매 턴 완료 시점의 상담 시트 전체 상태·기입 내용·활성 조항(점수/Pin/Link/면책마커)·포착 쟁점을 표 형태로 자동 출력하는 `SheetSnapshot` 진단 이벤트 및 Inspector 상태별 컬러 렌더링을 추가.
- `Diagnostics.Enabled == false` 무파일 순수 사용자 모드 및 `TurnOrchestrator` → `JsonlDiagnosticSink` 전 단계 실시간 스트리밍(`logs/yyyyMMdd-HH-mm-ss.log` + `logs/jsonl/*.jsonl`) 통합 테스트 추가.
- `runtime/publish.ps1`로 최종 `runtime/dist/InterFacer.Cli.exe` 및 `runtime/dist/InterFacer.Inspector.exe` 단일 파일 재배포 완료 (`src/InterFacer.Normalizer/` 무수정).

### 검증 결과
- **전체 솔루션 빌드 (`dotnet build InterFacer.sln`)**: 6개 프로젝트 **경고 0개, 오류 0개**.
- **전체 자동 테스트 (`dotnet test InterFacer.sln`)**: **41/41 통과 (100%)** — 1~4단계 전 모듈(LLM 클라이언트·정제·복구, 2-Tier 매처, 3-Layer 활성화·Sticky·논리정렬, 골든 쿼리 13/13, 3대 가드 단락 평가, 5대 E2E 파이프라인, 실시간 `SheetSnapshot`·20개 롤링 정리·순수 사용자 모드) 전수 통과.
- **최종 배포물**: `runtime/dist/InterFacer.Cli.exe`, `runtime/dist/InterFacer.Inspector.exe`, `runtime/dist/appsettings.json`.


---

## 2026-11-27 — 실사용 로그 기반 버그 수정: Stage 0 동의 확정 전이(`confirmedContractGroupId`) & 빈 시트 조기 브리핑 차단

### 문제 원인 (`logs/20261127-03-16-52.log`)
1. 이용자가 `"kb 실비보험이었나"` 후 확인 질문에 `"아 그거 맞을거야"`로 동의했으나, `stage0_context_gathering.md`에 `confirmedContractGroupId` 확정 필드가 없어 `mentionedProductName: null`이 반환되며 세션이 `ContextGathering`(Stage 0)에 영구 고착되는 현상 발생.
2. 계약 확정 직후 아직 증상·진료 단서가 없어 활성 조항·시트 항목이 0개일 때 `SheetRuleEvaluator`가 `pendingFieldIds.Count == 0`만으로 `FinalBriefing`에 조기 진입할 잠재 위험 발견.

### 수정 내역
- [stage0_context_gathering.md](../data/prompts/stage0_context_gathering.md), [PipelineDtoModels.cs](../runtime/src/InterFacer.Core/Models/PipelineDtoModels.cs), [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs): `confirmedContractGroupId` 추가 및 DB 화이트리스트 검증 후 동일 턴 `ActiveExploration` 즉시 전환 구현, Stage 0의 헛된 대기 멘트("잠시만 기다려 주세요") 금지.
- [SheetRuleEvaluator.cs](../runtime/src/InterFacer.Core/Engine/SheetRuleEvaluator.cs), [mode_questionize.md](../data/prompts/stage2/mode_questionize.md): `activeClauses.Count == 0 || sheet.Fields.Count == 0`일 때 `FinalBriefing` 진입 차단 및 `AskQuestion` 유지 가드 추가.
- [TurnOrchestratorE2ETests.cs](../runtime/tests/InterFacer.Core.Tests/TurnOrchestratorE2ETests.cs): 실제 대화 흐름 재현 회귀 테스트 추가 및 `runtime/dist/` 재배포.
