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


---

## 2026-11-27 — 비전문가 일상어 가독성(이중부정·지시어 방지) 프롬프트 개선 및 `.log` 응답 전문 설정화

### 작업 배경 (`logs/jsonl/20261127-03-25-57.jsonl`)
1. 실사용 상담 로그 Turn 5에서 산재보험 면책 조항(`rider_severe::4-disease-3-6`) 안내 시 *"보상하지 않는 사항으로 명시되어 있습니다. 다만 실제 본인 부담 의료비는 청구가 가능합니다. 현재 본인이 직접 결제하셨으므로 이 부분은 해당 사항이 없습니다."*처럼 **이중부정 + 단서 문장 직후 모호한 지시어(`"이 부분"`)**가 결합되어 비전문가 이용자가 정반대로 오해할 수 있는 표현이 생성됨.
2. 일반 텍스트 로그(`.log`)의 `TurnCompleted` 응답이 `TurnOrchestrator.cs` 내 `280`자 하드코딩으로 잘려 프롬프트 품질 검수가 불편함.

### 수정 내역
1. **Stage 2 프롬프트 일상어·오해 방지 규칙 강화**:
   - [00_common_rules.md](../data/prompts/stage2/00_common_rules.md): 모든 Stage 2 모드 공통으로 비전문가 일상어 우선, 이중부정 및 모호한 지시어 금지 원칙 추가.
   - [mode_final_briefing.md](../data/prompts/stage2/mode_final_briefing.md): 이중부정 금지, `"이 부분"`/`"해당 사항"` 등 모호한 지시어 금지 및 구체적 주어 명시, 결론 먼저(두괄식) → 약관 근거 순서, 전문 용어 일상어 풀이 병기, 무관한 면책 조항 억지 나열 금지 원칙 및 실제 사례 기반 `❌ 금지 vs ✅ 권장` Few-shot 예시 추가.
2. **`.log` 응답 전문 기록 설정화 (하드코딩 제거)**:
   - [AppSettingsOptions.cs](../runtime/src/InterFacer.Core/Options/AppSettingsOptions.cs): `DiagnosticsSettings.TurnSummaryMaxChars` 속성 추가(기본값 `0` = 줄바꿈 유지 전문 출력, 양수 지정 시 해당 길이 미리보기).
   - [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs): `EmitTurnCompletedDiagnostic()`의 280자 하드코딩을 `_settings.Diagnostics.TurnSummaryMaxChars` 참조로 전환.
   - [appsettings.json](../runtime/src/InterFacer.Cli/appsettings.json): `Diagnostics.TurnSummaryMaxChars: 0` 추가(사용자 `Llm.Default` 설정 무수정 보존).

### 검증 결과
- **전체 솔루션 빌드 (`dotnet build InterFacer.sln`)**: 6개 프로젝트 **경고 0개, 오류 0개**.
- **전체 자동 테스트 (`dotnet test InterFacer.sln`)**: **43/43 통과 (100%, 743 ms)** (`TurnCompletedDiagnostic_RespectsTurnSummaryMaxChars_ZeroPreservesFullTextAndPositiveTruncates` 신규 테스트 포함).
- **단일 파일 재배포**: `runtime/publish.ps1`로 `runtime/dist/InterFacer.Cli.exe`, `runtime/dist/InterFacer.Inspector.exe`, `runtime/dist/appsettings.json` 갱신 완료.


---

## 2026-11-27 — CLI 채팅 화면 AI 응답 위아래 구분선 적용 및 여백 다듬기

### 작업 내용
- [Program.cs](../runtime/src/InterFacer.Cli/Program.cs): 사용자 입력(`You>`)과 AI 응답(`InterFacer>`) 사이의 시각적 구분을 명확히 하기 위해 전용 헬퍼 `WriteAssistantReply()`를 추가하고, 단색 유지 + 얇은 실선 `─` 20개(`────────────────────`) 위아래 구분선 및 구분선-본문 사이 빈 줄 1칸 여백을 오프닝, 일반 턴 응답, `/new`, `/resume`, `/exit` 출력에 일괄 적용.

### 검증 결과
- `dotnet build InterFacer.sln`: 6개 프로젝트 **경고 0개, 오류 0개**.
- `dotnet test InterFacer.sln`: **43/43 통과 (785 ms)**.
- `runtime/dist/InterFacer.Cli.exe` 단일 파일 재배포 완료.


---

## 2026-11-27 — 단일 소스 실시간 시트 미러링 창(`--mode sheet`), 턴별 `< >` 변동 표시 및 `logs/sheet/` 누적 로그 구현

### 작업 내용
- 기존 CLI `/sheet` 명령을 유지하면서, `/sheet`가 호출하는 `TurnOrchestrator.RenderSheetSummary()` 단일 메서드를 그대로 재사용해 실시간 시트 미러링 창과 `logs/sheet/yyyyMMdd-HH-mm-ss.log` 누적 로그를 연동(추후 시트 형식 변경 시 `RenderSheetSummary()` 한 곳만 수정하면 3곳 동시 반영).
- 매 턴 직전 스냅샷 대비 이번 턴에 새로 추가되거나 변동된 항목(상태·목적·상황·계약·선택특약·신규 태그·활성 조항 수·단락 결격·신규/변경 시트 항목 및 내용·신규 쟁점)을 `< >`로 감싸 표시하도록 `RenderSheetSummary()` 확장.

### 주요 수정 내역
1. **외부 설정 및 인터페이스 (`AppSettingsOptions.cs`, `appsettings.json`, `IDiagnosticSink.cs`)**:
   - `DiagnosticsSettings.LaunchSheetWindow`(기본값 `true`), `DiagnosticsSettings.SheetLogSubDirectory`(기본값 `"sheet"`) 추가(하드코딩 배제, 기존 `Llm.Default` 설정 보존).
   - `IDiagnosticSink.SheetLogFilePath` 추가.
2. **단일 소스 미러링 및 턴별 `< >` Diff (`TurnOrchestrator.cs`)**:
   - `SheetTurnSnapshot` / `SheetTurnDiff`로 턴 전후 변경점을 산출하고 `RenderSheetSummary()`가 직접 `< >` 표시를 렌더링.
   - 세션 시작(`EmitInitialSheetMirror()`), Stage 0 턴, 본 파이프라인 턴, `/new`, `/resume` 시점마다 `RenderSheetSummary()` 원문을 `SheetMirrorUpdated` 이벤트로 발행.
3. **실시간 시트 로그 저장 (`JsonlDiagnosticSink.cs`)**:
   - `logs/*.log`, `logs/jsonl/*.jsonl`, `logs/sheet/*.log` 3개 파일이 동일 타임스탬프(`yyyyMMdd-HH-mm-ss`)를 공유하고 각 폴더별 최대 20개 롤링 자동 정리 적용.
   - `SheetMirrorUpdated` 수신 시 `logs/sheet/yyyyMMdd-HH-mm-ss.log`에 턴 번호·시각 헤더와 `RenderSheetSummary()` 원문을 실시간 누적 기록(`AutoFlush` + `FileShare.ReadWrite`), 메인 `logs/*.log` 중복 출력 방지.
4. **단색 시트 미러링 창 및 CLI 자동 실행 (`InterFacer.Inspector/Program.cs`, `InterFacer.Cli/Program.cs`)**:
   - `InterFacer.Inspector.exe --mode sheet` 추가: `SheetMirrorUpdated` 수신 시 화면을 지우고 최신 `RenderSheetSummary()` 원문을 단색으로 제자리 미러링(기본 로그 모드에서는 중복 표시 생략, CLI 종료 시 최종 시트 유지).
   - `InterFacer.Cli` 실행 시 `LaunchSheetWindow == true`면 미러링 창 자동 실행 및 초기 시트 즉시 발행.

### 검증 결과
- **전체 솔루션 빌드 (`dotnet build InterFacer.sln`)**: 6개 프로젝트 **경고 0개, 오류 0개**.
- **전체 자동 테스트 (`dotnet test InterFacer.sln`)**: **44/44 통과 (100%, 575 ms)** (`logs/sheet/*.log` 동일 타임스탬프·20개 롤링 정리·`RenderSheetSummary()` 턴별 `< >` 변동 표시 및 실시간 누적 검증 포함).
- **단일 파일 재배포**: `runtime/dist/InterFacer.Cli.exe`, `runtime/dist/InterFacer.Inspector.exe`, `runtime/dist/appsettings.json` 갱신 완료.


---

## 2026-11-28 — Swarm 다중 검증 기반 `data/examples/` 표준 예시·스켈레톤 세트 구축 및 컴파일러 경계 명세화

### 작업 배경 및 방법론
- 향후 다수 계약(100p+ 복합 약관) 및 타 도메인 확장, 다중 AI 세션 협업 시 스키마·직렬화 일관성을 보장하기 위해 런타임 스캔 루트(`data/templates/`, `data/policies/`)와 물리적으로 완전 격리된 **`data/examples/` 표준 예시·스켈레톤 세트**를 구축.
- 코디네이터(`Carbon High`) + 독립 설계 워커(`architect`, `Neon XHigh`) + 맥락 미보유 블라인드 시뮬레이션 워커(`simulator`, `Neon High`)의 2단계 Swarm 검증을 통해 미개척 112p 약관 7개 구간 시뮬레이션 결함 17건(`BUG-01~09`, `AMB-01~08`)을 사전 차단하고 `FINAL APPROVED` 규격을 확정.

### 주요 생성 및 업데이트 내역 (`data/examples/` 총 31개 파일)
1. **규범 문서 3종**:
   - [README.md](../data/examples/README.md): 5분 온보딩 순서, 런타임·실데이터 격리 경고, 레거시 초기 파일 모방 금지 선언 및 원커맨드 실행법.
   - [AUTHORING_GUIDE.md](../data/examples/AUTHORING_GUIDE.md): 원문 허용 변환 화이트리스트(`V1~V6`: 2열 `[키] 값` vs 3열+ GFM 파이프 표 `V5b-colspan`, 분수 산식 `\n` 보존, 세로쓰기 복원), `zone`/`clauseRole` 결정 트리, 블록 동질성 분할 규칙, 제출 전 체크리스트 및 오답 반례 10종.
   - [PATTERN_AND_BOUNDARY_SPEC.md](../data/examples/PATTERN_AND_BOUNDARY_SPEC.md): 112p 약관 실전 원문 패턴 25종(`P01~P25`) 및 현행 `InterFacer.Normalizer` 기술 경계 16종(`B01~B16`) 대응 지침·컴파일러 고도화 백로그.
2. **신규 계약·도메인 착수용 빈 골격 (`data/examples/_skeletons/`)**:
   - `source.skeleton.json`, `golden_queries.skeleton.json`, `normalizer.appsettings.skeleton.json` 및 `templates/__domain_id__/` 5종 템플릿 골격(`__UPPER_SNAKE__` 플레이스홀더, JSON 기본 파서 검증 통과).
3. **112p 실전 약관 발췌 자급자족 미니 세트 (`data/examples/insurance_mini_silson/`)**:
   - `0_raw_excerpt/`: `raw_excerpt.txt`(PDF 추출 원본) 및 `trace_map.md`(비연속 페이지 결합·`V1~V6` 적용 추적표).
   - `1_templates_sample/insurance_mini/`: 18개 태그(16활성 + 불용 더미 2종 자동 제거), 부정 접두사 오염 0% 구조(`급여`/`중증`/`비중증` `policySignals: []` + 단일 문자열 `ScopeInferenceRule`), 6종 시트 필드, 3종 쟁점, 정밀 괄호 마스킹 규칙.
   - `2_source_sample/` → `3_compiled_output_sample/`: 4개 스코프(`base`, `addendum_y2k`, `rider_severe`, `rider_non_severe`) 정예 17블록(규범 14 + 노이즈 3 + 순화어 3쌍)과 골든 쿼리 10건 및 CLI 자동 생성 스냅샷(`RUN_LOG.txt` 포함).
   - `non_insurance_canary/README.md`: 컴파일러 보험 하드코딩(`B06`) 외부화 이후 2단계 비보험 표준약관 확장 명세.
4. **설계 문서 동기화**: [policy_normalization.md](policy_normalization.md)(2.2절) 및 [reminder.md](reminder.md) 갱신.

### 검증 결과
- **미니 예시 격리 컴파일 (`dotnet run --project src/InterFacer.Normalizer -- data/examples/insurance_mini_silson/normalizer.appsettings.json`)**: **`ExitCode: 0`**
  - 원문 무변형 `14/14` 일치 (비규범 노이즈 `3개` 자동 배제), 마스터 `18종` → 계약 메뉴판 `16종` 컴파일 및 불용 더미 `2종` 자동 소거, 화이트리스트 가드레일 `PASS`, 골든 쿼리 **`10/10 (100%)` 통과**.
- **실운영 데이터 및 런타임 비간섭 검증**: `data/templates/insurance/` 및 `data/policies/` 타임스탬프 변경 `0건`, 런타임 자동 테스트(`InterFacer.Core.Tests`) **`44/44 (100%)` 통과**.


---

## 2026-11-28 — 시동 모터 프롬프트(`COMPILE_PROMPT.md`) 및 도메인 공통 법령·외장 별표 사전(`master_statute_template.json` & `statute_candidates.json`) 구축

### 작업 배경 및 목적
1. 새 세션에서 계약서 PDF와 프롬프트 파일 1개만 지정해 구간 분할 발췌(원문 소실 방지)·컴파일·검증·후보 보고까지 일괄 수행시킬 수 있는 시동 모터 지시서 구축.
2. 다수 보험 약관에서 반복 인용되는 법률·보건복지부 시행령·고시 설명을 계약마다 중복 작성하지 않고 도메인별 단일 사전(`master_statute_template.json`)으로 공동 참조하되, 수백 개 질환·시술이 나열된 거대 별표만 외장 파일(`statute_tables/*.json`)로 분리 연결하고 미등록 인용은 후보 큐(`statute_candidates.json`)로 자동 추출.

### 주요 구현 내역
1. **컨트랙트 컴파일러 확장 (`src/InterFacer.Normalizer/`)**:
   - `NormalizerOptions.cs` & `appsettings.json`: `StatuteCandidatesOutputPath` 외부 설정 추가.
   - `DomainModels.cs` & `PolicyPackageModels.cs`: `MasterStatuteTemplateDocument`(`contentText` + 선택적 `tableFilePath`), 외장 명단형 `StatuteTableDocument`, 후보 큐 `StatuteCandidatesDocument` 추가.
   - `StatuteCitationExtractor.cs`: `제16조 및 별표6`, `[별표]` 등 후속 별표 체인 추출 정규식 보강 및 미등록 인용 후보 자동 수집(`CollectNewStatuteCandidates`) 구현.
   - `PolicyPackageValidator.cs`: 법령 사전 ID 중복 검사, 외장 `tableFilePath` 파일 실존·스키마·ID 일치 무결성 검사 및 `StatuteDictionaryCoverage` 리포트 집계 추가.
2. **시동 모터 지시서 및 실운영·예시 템플릿 반영**:
   - 시동 모터 프롬프트 신설: [COMPILE_PROMPT.md](../data/examples/COMPILE_PROMPT.md).
   - 실운영 보험 법령 사전 시드 생성: [master_statute_template.json](../data/templates/insurance/master_statute_template.json) 및 외장 별표 샘플 [copay_special_tbl4_rare_sample.json](../data/templates/insurance/statute_tables/copay_special_tbl4_rare_sample.json), 자동 후보 큐 [statute_candidates.json](../data/templates/insurance/statute_candidates.json).
   - `data/examples/` 내 `_skeletons/` 및 `insurance_mini_silson/`(`제16조 및 별표6` 외장 별표 연결 포함) 동기화.

### 검증 결과
- **컴파일러 빌드**: 경고 0개, 오류 0개.
- **실운영 `kb_personal_silson` 재컴파일**: `ExitCode: 0`, 원문 무변형 `40/40`, 외장 별표 검증 `PASS`, 인용 `30건` 중 사전 매칭 `8건` / 미등록 후보 `22건` 분리, 골든 쿼리 **`13/13 (100%)` 통과**.
- **미니 예시 `insurance_mini_silson` 재컴파일**: `ExitCode: 0`, `제16조 및 별표6` 추출 및 외장 별표 검증 `PASS`, 골든 쿼리 **`10/10 (100%)` 통과**.
- **스켈레톤 파싱 및 런타임 테스트**: 스켈레톤 JSON `10/10` 유효, `InterFacer.Core.Tests` **`44/44 (100%, 518 ms)` 통과**.


---

## 2026-11-28 — `compiler/` · `runtime/` · 순수 구동용 `data/` 3축 디렉토리 구조 재정렬 완료

### 작업 배경 및 이유
- 루트 `src/`에 `InterFacer.Normalizer`가 단독 배치되어 `runtime/`과 대칭이 맞지 않고, `data/` 내부에 실제 런타임 구동 데이터와 컴파일러 전용 자산(`examples/`, `sources/`, `normalizer_tagger.md`, `*_candidates.json`)이 혼재되어 있던 구조를 명확히 분리.

### 주요 변경 내역
1. **`compiler/` 전용 루트 통합 및 빈 `src/` 제거**:
   - `src/InterFacer.Normalizer/` → `compiler/src/InterFacer.Normalizer/` ([InterFacer.sln](../InterFacer.sln) 프로젝트 경로 갱신)
   - `data/examples/` → `compiler/examples/` ([COMPILE_PROMPT.md](../compiler/examples/COMPILE_PROMPT.md) 포함)
   - `data/sources/` → `compiler/sources/` ([DeterministicRuleEngineTests.cs](../runtime/tests/InterFacer.Core.Tests/DeterministicRuleEngineTests.cs) 참조 경로 1줄 동기화)
   - `data/prompts/normalizer_tagger.md` → `compiler/prompts/normalizer_tagger.md`
   - `data/templates/insurance/*_candidates.json` → `compiler/candidates/insurance/`
   - 루트 `policy/`(약관 PDF 원본 보관함)는 현행 루트 위치 유지.
2. **`data/` 폴더 순수 런타임 데이터화**:
   - `data/` 하위에는 실제 구동에 쓰이는 정제 완료 자산 4종(`policies/`, `templates/`, `prompts/`, `sessions/`)만 깔끔하게 유지.
3. **설정 및 문서 전수 동기화**:
   - 컴파일러 `appsettings.json`, 미니 예시 `normalizer.appsettings.json`, `normalization_rules.json`, [COMPILE_PROMPT.md](../compiler/examples/COMPILE_PROMPT.md), [policy_normalization.md](policy_normalization.md), [implementation_roadmap.md](../implementation_roadmap.md), [reminder.md](reminder.md) 갱신.

### 검증 결과
- **구경로 잔재 전수 스캔**: 미갱신 잔존 경로 **`0건`**.
- **컴파일러 빌드 및 양대 패키지 실행**: `InterFacer.Normalizer` 경고·오류 `0개`, 실운영(`13/13`) 및 미니 예시(`10/10`) 모두 `ExitCode: 0` 통과.
- **런타임 테스트 재빌드 및 실행 (`InterFacer.Core.Tests`)**: **`44/44 (100%, 501 ms)` 통과**.


---

## 2026-11-28 — `20260520_KB개인실손의료비보험 약관.pdf` (112p) 전 규범 조항 표준 정규화·컴파일 완료

### 작업 배경 및 원칙
- [COMPILE_PROMPT.md](../compiler/examples/COMPILE_PROMPT.md) 6단계 표준 절차와 [AUTHORING_GUIDE.md](../compiler/examples/AUTHORING_GUIDE.md)(`V1~V6`), [PATTERN_AND_BOUNDARY_SPEC.md](../compiler/examples/PATTERN_AND_BOUNDARY_SPEC.md)(`P01~P25`, `B01~B16`)를 준수하여 112페이지 전체 약관을 8개 구간으로 분할 발췌·병합하고 런타임 패키지로 컴파일.
- 순수 행정/납입/단체취급/세액공제/사망수익자 특약 12종(p.74~83, 87~88, 90~93)과 비규범 영역(`ReferenceContext`, `ExcludedBoilerplate`, `StatuteAppendix`)은 배제하고, 규범 8개 스코프(`base`, `addendum_y2k`, `rider_severe_non_covered`, `rider_non_severe_non_covered`, `rider_couple`, `rider_family`, `rider_family_ext`, `rider_nhis_non_subscriber`) 전 조항을 무변형 수록(68개 규범 페이지 전수 대조 누락 0건).

### 주요 생성 및 수정 내역
1. **원문 소스·골든 쿼리·설정 구성 (`compiler/`)**:
   - [kb_personal_silson_202605_source.json](../compiler/sources/kb_personal_silson_202605_source.json): 규범·용어정의 **381개 블록** + 비규범 필터링 검증 노이즈 **7개 블록** + p.9 의학용어 순화표 **51쌍**(`purifiedTermPairs`, 중복 `담석증` 제거·`근/근염` 분리·원문 오타 `담남염`/`눌물`/`안화`/`홍제` 보존).
   - [golden_queries_kb_silson.json](../compiler/sources/golden_queries_kb_silson.json): 기본형 급여·제4조의2 라우팅·특약1 중증(3대비급여 `V5b` 파이프 표·영양제 단서)·특약2 비중증(도수 면책 반전·MRI `V5b` 표)·괄호 역단서(`예방접종`)·세부항목 면책(`간병비`/`성장호르몬제`/`응급의료관리료`)·해외병원·KCD(`G47.3`, `F04~F99`, `O00~O99`) **18건** 검증 세트.
   - [kb_personal_silson_202605.appsettings.json](../compiler/sources/kb_personal_silson_202605.appsettings.json) 생성 및 [appsettings.json](../compiler/src/InterFacer.Normalizer/appsettings.json) 경로 연결.
2. **도메인 공통 템플릿 정공법 보강 (`data/templates/insurance/`)**:
   - [normalization_rules.json](../data/templates/insurance/normalization_rules.json): `B05` 부정 접두사 충돌 방지 단일 문자열 `scopeStructuralInference` 분기(`(급여 실손`, `(중증 비급여`, `(비중증 비급여`), `B08` 정밀 괄호 마스킹 및 `"제외)"`/`"제외합니다)"` 단서 마커, `B09` 세부항목 한정 마커 보강(`"소요된 비용"`, `"치료행위에 수반된 일체의 의료비"`, `"사전 또는 사후 환급이 가능한 금액"`, `"전액본인부담)인 의료비"`), `B12` 특약 내부 `sameScopeOnly: true` 링크 격리, 신규 인용 법령 14종 `lawSlugMap` 영문 슬러그 등록.
   - [master_lexicon_template.json](../data/templates/insurance/master_lexicon_template.json): `급여`/`질병`/`산정특례중증`/`비중증` `policySignals: []` 처리 및 `비중증` 엔트리 추가, `V5b` 파이프 표 비대괄호 신호어·신의료/첨단재생·보통약관 전 관 계약특칙 신호어 보강, `MRI영상`의 특약2 `(4)공통 주)` 오매칭 차단.
   - [sheet_field_template.json](../data/templates/insurance/sheet_field_template.json): 전역 특칙·위험활동·포괄 비급여 면책용 12번째 표준 시트 필드(`field_contract_scope_or_special_exclusion`) 추가 및 기존 필드 트리거 정교화.
3. **컴파일 산출물 및 후보 큐 자동 생성**:
   - 런타임 패키지: `data/policies/kb_insurer/kb_personal_silson/` (`product_manifest.json`, `active_menu.json`, `versions/2026-05/{clauses,metadata,external_refs,validation_report}.json`).
   - 미등록 후보 큐: [lexicon_candidates.json](../compiler/candidates/insurance/lexicon_candidates.json) (`47건`), [statute_candidates.json](../compiler/candidates/insurance/statute_candidates.json) (`70건`).

### 검증 결과
- **컨트랙트 컴파일러 실행 (전용 & 기본 `appsettings.json`)**: **`ExitCode: 0`**, 오류 `0건`.
  - 원문 무변형 `381/381` (비규범 제외 `7개`), 마스터 `47종` → 활성 메뉴판 `44종` (`L1:11, L2:11, L3:22`, 불용 `3종` 소거: `치아보철임플란트`, `운전자형사합의`, `화재누수배상`).
  - `ExclusionMode`: 단서보호형 `79개` / 절대면책 `167개`, `ExclusionScope`: 전체면책 `182개` / 세부항목한정 `64개`.
  - 메타데이터 교차 오염 감사: `B05` 부정 접두사 오염 `0건`, 한글 법령 슬러그 `0건`, 특약 간 교차 링크 `0건`.
  - 골든 쿼리 리콜: **`18/18 (100%)` 통과**.
- **미니 예시 격리 컴파일 (`insurance_mini_silson`)**: **`ExitCode: 0` (`10/10`, 회귀 없음)**.
- **런타임 테스트 (`InterFacer.Core.Tests`, `runtime/` 무수정 원칙 준수)**: `32/44 통과`, `12건 실패` — 실패 12건은 모두 기존 초기 40조항 프로토타입의 고정 수치(`11개 시트필드`, `40개 조항`, `13개 골든쿼리`) 및 구 `clauseId`(`rider_severe::4-disease-3-2` 등)를 하드코딩 단언한 테스트로 확인됨.


---

## 2026-11-28 — 클린룸(`fresh` 워커) 전수 컴파일 코디네이터 심층 감사·사유 질의 및 디버그 보고서 작성

### 작업 내용
1. **구버전 40조항 프로토타입 산출물 완전 격리 보관**:
   - 시뮬레이션 중 에어갭 격리했던 기존 40조항 테스트 산출물 일체(`source`, `golden_queries`, `policies/kb_insurer`, `candidates`, 실행 전 템플릿 스냅샷)를 삭제 없이 [compiler/_legacy_test_quarantine/](../compiler/_legacy_test_quarantine/README.md)에 보존.
2. **워커 결과물 무수정 전수 감사 및 중립 사유 질의**:
   - `worker-1`(`Gemini 4 Neon XHigh`, `fresh`)이 생성한 381개 규범 조항 및 수정 템플릿을 1바이트도 손대지 않은 채 112페이지 원문 전체와 1:1 대조하고, 의문 지점 7건에 대해 워커의 작성 기준·사유를 질의하여 기록.
   - 감사 전문 및 개선 안건 정리: [COMPILATION_AUDIT_REPORT.md](../compiler/COMPILATION_AUDIT_REPORT.md).
3. **런타임 테스트(`InterFacer.Core.Tests`) 구형 ID·스냅샷 기대값 동기화 및 381조항 경합 실증**:
   - [PolicyRepositoryAndMatcherTests.cs](../runtime/tests/InterFacer.Core.Tests/PolicyRepositoryAndMatcherTests.cs), [DeterministicRuleEngineTests.cs](../runtime/tests/InterFacer.Core.Tests/DeterministicRuleEngineTests.cs), [TurnOrchestratorE2ETests.cs](../runtime/tests/InterFacer.Core.Tests/TurnOrchestratorE2ETests.cs)의 구형 조항 ID(`4-disease-3-2` → `art4-disease-3-2` 등) 및 스냅샷 수치를 동기화한 결과 **`40/44 통과`**(리포지토리·결정론 엔진·18개 골든 쿼리 전수 통과), 실전 대화 E2E **`4건 실패`**를 통해 381조항 다중 스코프 환경의 `MaxActiveClauses: 8` 슬롯 경합 및 미응답 병렬 특약 블로킹 현상을 재현 가능한 상태로 확보.


---

## 2026-11-28 — 감사 보고서 이슈 1~4 협의 반영: 조문 한정 도메인 선별(346조항) 및 활성 슬롯 24개 상향 (`44/44 PASS`)

### 반영 내용
1. **조문(`제N조`) 한정 도메인 적합성 선별 프로세스 도입**:
   - [COMPILE_PROMPT.md](../compiler/examples/COMPILE_PROMPT.md)(Step 2) 및 [AUTHORING_GUIDE.md](../compiler/examples/AUTHORING_GUIDE.md)(3.1절)에 컴파일러의 도메인 상담 목적을 주지시키고, **본문·특약의 '조문'에 한해서만** 도메인 판별에 불필요한 일반 행정·보험료 납입·파산·관할법원·개인정보보호·예금자보호·공시안내 조문을 미수록(패스) 처리하는 기준 추가(`purifiedTermPairs`·`<붙임1>` 등 비조문 정의 영역은 전수 수록 유지).
   - [kb_personal_silson_202605_source.json](../compiler/sources/kb_personal_silson_202605_source.json)에서 순수 행정·납입 조문 35건을 정리(`381` → **`346개` 규범 조항**)하고 [master_lexicon_template.json](../data/templates/insurance/master_lexicon_template.json)에서 해당 행정 조문 전용 채움 신호어 29개 제거(`제7조 청구서류`·`제15조 사기계약 HIV` 태깅, `항암항생희귀약제.implies`, `DetectedIssues`는 설계 철학에 따라 원형 보존).
2. **활성 조항 슬롯 `MaxActiveClauses: 8 → 24` 상향 (`MaxActivatedClausesHardCap: 16 → 48`)**:
   - [AppSettingsOptions.cs](../runtime/src/InterFacer.Core/Options/AppSettingsOptions.cs), [appsettings.json](../runtime/src/InterFacer.Cli/appsettings.json), `runtime/dist/appsettings.json`, [normalization_rules.json](../data/templates/insurance/normalization_rules.json), [golden_queries_kb_silson.json](../compiler/sources/golden_queries_kb_silson.json) 및 `_skeletons/` 기본값을 `24` 슬롯으로 일괄 상향.

### 검증 결과
- **컴파일러 실행**: `kb_personal_silson`(`346/346`, 골든 `18/18 PASS`, 법령 후보 큐 `70→61건`으로 무관 금융행정 법령 자연 감소) 및 `insurance_mini_silson`(`10/10 PASS`) 모두 `ExitCode: 0`.
- **런타임 자동 테스트 (`InterFacer.Core.Tests`)**: **`44 / 44 전원 통과 (100%, 888 ms)`** — 슬롯 24개 상향만으로 앞서 8슬롯 커트라인에 걸려 탈락했던 `Scenario2`(간병비 단락 종료) 및 `Scenario3`(`[주사료]` 부정 발화) 경합이 태그 계층 변경 없이 즉시 해소됨을 실증 확인.


---

## 2026-11-28 — 컴파일 프로세스 자체에 조문 한정 도메인 선별 정책(`articleInclusionPolicy`) · 가산형 책갈피 철학 · 24슬롯 표준 정식 내재화

### 작업 배경 및 목적
- 개별 계약 산출물(`kb_personal_silson`)만 수작업 보정하는 데 그치지 않고, **향후 어떤 신규 계약서 PDF를 컴파일하더라도 동일한 선별·태깅·슬롯 기준이 프로세스 자체에 의해 작동·검증**되도록 컴파일러 C# 코드, 도메인 규칙 데이터, 스켈레톤, 시동 프롬프트 및 작성 가이드 전반에 정식 반영.

### 주요 반영 내역
1. **컨트랙트 컴파일러 C# 고도화 (`compiler/src/InterFacer.Normalizer/`)**:
   - [NormalizerOptions.cs](../compiler/src/InterFacer.Normalizer/Options/NormalizerOptions.cs): `NormalizationRulesConfig`에 `ArticleInclusionPolicyConfig`(`domainCompilationPurpose`, `applyOnlyTo: "ArticleClausesOnly"`, `nonArticlePolicyNote`, `includeArticleCategories`, `skipArticleCategories`) 정식 추가 및 `ScoringConfig.DefaultMaxActiveClauses` 코드 기본값을 `8 → 24`로 변경.
   - [PolicyPackageValidator.cs](../compiler/src/InterFacer.Normalizer/Validation/PolicyPackageValidator.cs): 도메인 `articleInclusionPolicy` 필수 설정 및 `applyOnlyTo == "ArticleClausesOnly"` 무결성 검증 추가, `validation_report.json` 내 `ArticleInclusionPolicy` 요약 자동 출력 반영.
   - [RecallSimulator.cs](../compiler/src/InterFacer.Normalizer/Validation/RecallSimulator.cs): 동점 조항 타이브레이커(`.ThenBy(ClauseId)`)를 런타임 `ClauseActivationEngine`과 100% 동일하게 정합화.
2. **도메인 규칙 데이터 · 스켈레톤 · 미니 예시 전수 동기화**:
   - [normalization_rules.json](../data/templates/insurance/normalization_rules.json), [_skeletons/.../normalization_rules.json](../compiler/examples/_skeletons/templates/__domain_id__/normalization_rules.json), [insurance_mini/.../normalization_rules.json](../compiler/examples/insurance_mini_silson/1_templates_sample/insurance_mini/normalization_rules.json)에 `articleInclusionPolicy` 및 `24슬롯` 표준 반영.
   - 실운영 [master_lexicon_template.json](../data/templates/insurance/master_lexicon_template.json) 전수 정합성 점검을 통해 `[주사료]` 정의에 오매칭되던 포괄 `"따릅니다"`와 범용 `"보험금을 지급합니다"`를 `"준용규정"`·`"보통약관을 따릅니다"`·`"특별약관을 따릅니다"`·`"보험금의 지급절차"`로 정밀 교정.
3. **시동 프롬프트 및 작성·경계 문서 표준화 (`compiler/examples/`, `docs/`)**:
   - [COMPILE_PROMPT.md](../compiler/examples/COMPILE_PROMPT.md), [AUTHORING_GUIDE.md](../compiler/examples/AUTHORING_GUIDE.md)(오답 반례 #11·#12 포함), [PATTERN_AND_BOUNDARY_SPEC.md](../compiler/examples/PATTERN_AND_BOUNDARY_SPEC.md), [policy_normalization.md](policy_normalization.md)에 `articleInclusionPolicy` 데이터 기반 조문 선별 절차, 가산형 느슨한 책갈피 & 깔때기 수렴 철학(예시 병명·서류명 연관 발동 및 다중 태그 유지, 억지 범용 신호어 남발 금지), `24슬롯` 기본 기준 반영.

### 검증 결과
- **컴파일러 빌드**: 경고 0개, 오류 0개.
- **실운영(`kb_personal_silson`) 및 미니 예시(`insurance_mini_silson`) 컴파일**: 모두 **`ExitCode: 0`** (`ArticleInclusionPolicy` 검증 `PASS`, 골든 `18/18` 및 `10/10` 리콜 `100%`), 스켈레톤 JSON `10/10` 파싱 유효.
- **런타임 테스트 (`InterFacer.Core.Tests`)**: **`44 / 44 전원 통과`**.


---

## 2026-11-28 — Stage 2 질문 우선순위 개편: 보장 가부·면책 사실 최우선 확인 → 보장 비율·액수·특약·가입시기 후순위 (`mode_questionize.md`)

### 수정 배경 및 내역
- 기존 [mode_questionize.md](../data/prompts/stage2/mode_questionize.md)의 3단계 질문 순서가 `① 가입시기 → ② 선택특약 → ③ 시트 Pending 사실` 순으로 되어 있어, 애초에 보장 대상인지(또는 면책인지) 파악하기도 전에 특약·비율·액수 관련 조건부터 묻게 되는 흐름 개선.
- **1순위**: 보장 가부 및 면책·예외 여부를 가르는 핵심 진료·증상·치료목적·의료기관 사실(`Pending` 항목) 최우선 질문(면책 확정 시 불필요한 비율·특약 질문 없이 즉시 종료).
- **2순위**: 보장 가능성이 열려 있는 상태에서 급여/비급여 비용 구분, 건보 적용·감면 비율, 병실·통원 산정 기준 및 선택특약(`requireRiderResolution`)·가입시기(`requireVersionResolution`) 확인.
- 검증: `InterFacer.Core.Tests` **`44 / 44 전원 통과`**.


---

## 2026-11-28 — 감사 보고서 이슈 5 완결: 하위 목 단서 혼재 컴파일 검증기 탑재 및 신의료기술 면책 조항(`가목` vs `나~라목`) 분리

### 작업 배경 및 목적
- 상위 호 본문에 단서나 비용한정어가 없는데 단서가 있는 하위 목(`가.` — 경미 변경 예외)과 단서가 없는 하위 목(`나.~라.` — 평가유예·제한적·혁신의료기술)을 한 블록으로 묶을 경우, 무단서 목 사안에서도 C# 단서 보호 가드가 발동해 즉시 단락 종료(`StrictShortCircuit`)를 막고 무관한 시트 빈칸 질문을 반복하게 되는 현상 차단.

### 주요 반영 내역
1. **컴파일 프로세스 내재화 (`compiler/`)**:
   - [PolicyPackageValidator.cs](../compiler/src/InterFacer.Normalizer/Validation/PolicyPackageValidator.cs): 면책 조항 내 상위 리드문에 단서·비용한정어가 없는 상태에서 단서 보유 목과 무단서 목이 함께 묶여 있으면 `[하위 목 단서 혼재 오류]`(`ExitCode: 2`)로 자동 차단하는 정적 검증 규칙 추가(분할 전 소스에서 3건 정확히 검출 확인, 상위 호 단서 조항인 `2호 영양제`는 정상 통과).
   - [COMPILE_PROMPT.md](../compiler/examples/COMPILE_PROMPT.md)(Step 3) 및 [AUTHORING_GUIDE.md](../compiler/examples/AUTHORING_GUIDE.md)(4.1절 예 2 및 오답 반례 #13)에 분리 기준 명문화.
2. **현행 컴파일 데이터 분리 및 골든 검증 보강**:
   - [kb_personal_silson_202605_source.json](../compiler/sources/kb_personal_silson_202605_source.json): 특약1의 신의료기술 면책 3건(`art4-injury-3-9`, `art4-disease-3-10`, `art4-3major-4-10`)의 상위 호 본문을 `parentLeadText`로 내리고 각각 `-ga`(`ConditionalWithException`)와 `-na-to-ra`(`StrictShortCircuit`)로 분리(`346 → 349개` 규범 조항, `StrictShortCircuit: 167 → 170개`).
   - [golden_queries_kb_silson.json](../compiler/sources/golden_queries_kb_silson.json): `GQ-19`(제한적 의료기술 고시 위반 → `-na-to-ra` 활성화 및 `StrictShortCircuit` 검증) 추가(`19/19 PASS`).

### 검증 결과
- **컴파일러 실행**: `kb_personal_silson`(`349/349`, 골든 **`19/19 (100%)`**) 및 `insurance_mini_silson`(`10/10 (100%)`) 모두 **`ExitCode: 0`**.
- **런타임 테스트 (`InterFacer.Core.Tests`)**: **`44 / 44 전원 통과`**.


---

## 2026-11-29 — 프로젝트 전체 폴더·파일 도식화 및 역할 주석 안내서(`PROJECT_STRUCTURE.md`) 생성

### 작업 내용
- 프로젝트 규모 확장에 따라 전체 구성을 한눈에 참조할 수 있도록 루트 경로에 [PROJECT_STRUCTURE.md](../PROJECT_STRUCTURE.md) 생성.
- 상단 4대 핵심 축(`policy/` → `compiler/` → `data/` → `runtime/`) 데이터 흐름 요약과 함께, 전체 폴더·구조 파일 트리에 역할 및 수록 내용 주석을 상세 정리(`logs/`, `data/sessions/` 등 누적 기록용 파일은 폴더 단위로 요약).


---

## 2026-11-29 — 입문자 눈높이 아키텍처·컨트랙트 컴파일러 해설 및 최신 실전 이슈 고민 가이드 세트(`docs/guide/`) 구축

### 작업 배경 및 목적
- 작업 휴식기 동안 프로젝트 맥락과 데이터 흐름을 쉽게 복기하고, 최근 실전 상담 테스트(`logs/testlog/20261128-23-42-14.log`)에서 확인된 구조적 유도 오류에 대한 설계 방향을 편하게 고민해 볼 수 있도록 기존 공학 설계서(`architecture.md`, `policy_normalization.md`)와 분리된 사용자 열람 전용 가이드 4종을 신설.

### 생성 및 갱신 내역
1. **신규 가이드 문서 4종 생성 (`docs/guide/`)**:
   - [01_easy_architecture_and_runtime_flow.md](guide/01_easy_architecture_and_runtime_flow.md): C# 결정론 엔진과 LLM의 역할 분담 철학, 4대 디렉토리 구조 및 실시간 상담 1턴(`Stage 0 → 키워드 선매칭 → Stage 1 → C# 엔진 4단 콤보 → Stage 2 → 가드레일`) 데이터 흐름 해설.
   - [02_contract_compiler_deep_dive.md](guide/02_contract_compiler_deep_dive.md): 112p 약관 PDF 원문(`source.json`)과 도메인 공통 템플릿 6종이 `InterFacer.Normalizer` 6단계(`N1~N6`)를 거쳐 실행용 JSON 패키지(`product_manifest`, `active_menu`, `clauses`, `metadata`, `external_refs`) 및 후보 큐로 정제되는 전 과정과 실제 JSON 대조 해설.
   - [03_recent_issues_and_thinking_notes.md](guide/03_recent_issues_and_thinking_notes.md): 최근 목디스크 입원 상담 테스트의 '구조적 유도 오류(Induced Error)' 원인 도식화, 즉시 교정 대상(물리치료 4세대식 이분법 가이드·MRI 트리거 누락·`questionHint` 전문용어·Turn 7 무응답 버그) 및 4대 핵심 설계 고민 아젠다(`Sticky Pin` 공유 필드 핀 축소, 특약 전제조건 `prerequisiteFieldId` 데이터화, 제3조 입원/통원 블록 분리, 시트 항목 입도 균형)와 복귀 체크리스트 정리.
   - [04_glossary_and_tuning_cheatsheet.md](guide/04_glossary_and_tuning_cheatsheet.md): 컴파일러·런타임 전용 용어 번역 사전 및 코드 수정 없이 열람·조정 가능한 프롬프트·템플릿·설정 파일 매핑 치트시트.
2. **구조 안내서 동기화**:
   - [PROJECT_STRUCTURE.md](../PROJECT_STRUCTURE.md) 내 `docs/guide/` 트리 및 역할 주석 반영 (기존 코드 및 런타임/컴파일러 자산 변경 `0건`).


---

## 2026-12-02 — 외부 알파테스트 5종 로그 심층 진단 및 채팅 생성 파이프라인 6대 핵심 결함 전면 교정

### 작업 배경 및 목적
- 외부 알파테스트 5개 세션(`logs/AlphaTest log/`: 목디스크 입원 물리치료, 독감 응급실 수액, 교통사고 자보+자비 도수·충격파, 일반 치과 신경치료, 치과대학병원 턱관절 MRI) 로그 전수 분석을 통해 드러난 **무응답(0자 출력) 데드락**, **후속 턴 면책 마킹 잠금 사각지대(5세대 도수·충격파 역방향 오안내)**, **치과 `K00~K08` 법령 단서 오독**, **무관 선택특약 질문 강제**, **공유 필드발 `Sticky Pin` 슬롯 과포화·쟁점 오염**, **기응답 일반 질환의 산정특례 재질문·성급한 긍정 예단**을 근본 해결.

### 주요 구현 및 개선 내역
1. **조기 브리핑 차단 재호출 시 무응답(`""`) 데드락 원천 차단 ([TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs))**:
   - `EarlyBriefingBlockedByCSharpGuard` 보정 재호출(`retryGuidance != null`) 시 `InvokeStage2Async` 검증기에서 `ReadyForBriefing` 및 빈 `responseMessage` 반환을 거부하고, 최후 안전망으로 결정론적 한국어 확인 질문 생성(`BuildDeterministicFallbackQuestion`)을 추가하여 빈 콘솔 출력을 원천 방지.
   - 상대 시점 가입일(`"작년"`, `"올해"`, `"N년 전"` 등) 파싱 보강 및 직전 질문 대상 특약(`LastAskedRiderScopeIds`) 추적을 통한 미질문 자격 특약(`EligibilityRider`) `Unknown` 오염 차단·동반 질문 특약 상태 동기화.
2. **Stage 1 선반영 ↔ Stage 2 `Scope Lock` 사각지대 해소 ([TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs), [00_common_rules.md](../data/prompts/stage2/00_common_rules.md))**:
   - 기존 열린 항목을 Stage 1이 `Filled`로 채우면 같은 턴 Stage 2의 잠금 목록(`scopeLockedFieldIds`)에서 빠져 면책 마커(`triggersExclusion`)가 버려지던 사각지대를 해소(`editableFieldIds`로 개방하되 `Conflict` 항목은 보호).
   - 이를 통해 2턴 이후 밝혀진 면책 사안(5세대 특약2 도수·체외충격파 단독 청구 등)에서도 시트 `[면책감지]` 마킹과 `ShortCircuitExcluded` 단락 종료가 정상 작동하도록 교정.
3. **비파괴 복구형 선택특약 전제조건 평가 ([ScopePrerequisiteEvaluator.cs](../runtime/src/InterFacer.Core/Engine/ScopePrerequisiteEvaluator.cs), [ContractMenuCompiler.cs](../compiler/src/InterFacer.Normalizer/Pipeline/ContractMenuCompiler.cs), [normalization_rules.json](../data/templates/insurance/normalization_rules.json))**:
   - `normalization_rules.json`의 `scopePrerequisiteInference`로부터 컴파일 시 `product_manifest.json`의 선택특약별 `prerequisites`를 자동 부착(`source.json` 수동 수정 0건).
   - `급여 단독` 확정 시 비급여 특약, `일반 상병` 확정(`field_severe_disease_status = NotApplicable`) 시 중증 비급여 특약1을 일시 보류하되, `RiderStates` 원본(`Unasked`)을 보존하고 복합 영수증(`급여+비급여`) 보호 및 이용자 번복·추가 발화 시 즉시 자동 복구되도록 구현.
4. **복합 케이스 보존형 깔때기 `Sticky Pin` 슬림화 · 핵심 토픽 시트 조립 · 지배 항목 연동 쟁점 정리**:
   - 반대 축 강제 해제를 배제해 복합 케이스를 보존하면서, [sheet_field_template.json](../data/templates/insurance/sheet_field_template.json)의 범용 공유 칸 3종(`field_treatment_context`, `field_cost_category`, `field_contract_scope_or_special_exclusion`)에 `excludeFromStickyPin: true`를 부여해 무차별 48슬롯 고정 현상 해소([ClauseActivationEngine.cs](../runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs)).
   - [SheetComposer.cs](../runtime/src/InterFacer.Core/Engine/SheetComposer.cs)가 `Layer 1 / Layer 3` 토픽 매칭 핵심 조항(및 정의·상시 조항)으로만 신규 시트 항목을 열도록 개선해 미언급 변두리 항목(수술·보조기 등) 질문 폭발 방지.
   - [master_issue_template.json](../data/templates/insurance/master_issue_template.json)에 `governingFieldId`를 연동하여 통원 건(`field_admission_stay_details = NotApplicable`)에서 `issue_voluntary_admission` 등 무관 쟁점이 남지 않도록 정리([SheetRuleEvaluator.cs](../runtime/src/InterFacer.Core/Engine/SheetRuleEvaluator.cs)).
5. **좌표 기반 외부 법령 사전(`statuteRefIds` → `[REFERENCED_STATUTES]`) 런타임 연결 및 프롬프트 고도화**:
   - [JsonPolicyRepository.cs](../runtime/src/InterFacer.Infrastructure/Storage/Json/JsonPolicyRepository.cs)가 [master_statute_template.json](../data/templates/insurance/master_statute_template.json)을 로드하고, [PromptBlockComposer.cs](../runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs)가 활성 조항들의 `statuteRefIds` 좌표에 등록된 법령 해설을 Stage 2 `[REFERENCED_STATUTES]` 블록으로 자동 주입하도록 연결(`statute::medical_service_act::art2` 의료법 제2조 `'의사'` 범위 내 치과의사·한의사 제외 명시).
   - `비급여 자기공명영상진단` 면책 조항군 구조 추론(`검사촬영`) 보강으로 턱관절 비급여 MRI 면책 조항(`rider_non_severe::art4-mri-4-1`) 리콜 확보(`GQ-20` 추가).
   - [stage1_analyzer.md](../data/prompts/stage1_analyzer.md), [mode_questionize.md](../data/prompts/stage2/mode_questionize.md), [mode_final_briefing.md](../data/prompts/stage2/mode_final_briefing.md)에 큰 분기 우선 질문, 탐색 중 성급한 긍정 예단 금지, 일반 질환의 산정특례 자동 마감, 전문 면허 구분 질문 전가 금지 및 일상어 풀이 규칙 반영.

### 검증 및 배포 결과
- **컨트랙트 컴파일러**: `kb_personal_silson`(`349/349` 무변형 일치, 골든 쿼리 **`20/20 (100%) PASS`**) 및 `insurance_mini_silson`(`10/10 PASS`) 모두 `ExitCode: 0`.
- **런타임 테스트 (`InterFacer.Core.Tests`)**: 알파테스트 핵심 회귀 검증 2개 스위트 추가 포함 **`46 / 46 전원 통과`**.
- **실행 바이너리 재배포 (`runtime/publish.ps1`)**: `runtime/dist/InterFacer.Cli.exe` 및 `InterFacer.Inspector.exe` 최신화 완료.


---

## 2026-12-02 — 컨트랙트 컴파일러 검증기·시뮬레이터·스켈레톤·미니예제 전수 동기화 및 최종 검증 지시서(`Orchestrate.md`) 작성

### 작업 내용
1. **컴파일러 무결성 검증기 및 리콜 시뮬레이터 동기화 (`compiler/src/InterFacer.Normalizer/Validation/`)**:
   - [PolicyPackageValidator.cs](../compiler/src/InterFacer.Normalizer/Validation/PolicyPackageValidator.cs): `master_issue_template.json`의 `governingFieldId` 및 `normalization_rules.json`의 `scopePrerequisiteInference`(`fieldId`, `reopenWhenDirectTagIn`), `product_manifest.json`의 컴파일된 `scopes[].prerequisites` 외래 참조 무결성 검증 규칙 추가 및 `validation_report.json` 요약 지표(`ScopePrerequisiteRules`, 핀 제외 공유칸 수) 반영.
   - [RecallSimulator.cs](../compiler/src/InterFacer.Normalizer/Validation/RecallSimulator.cs): 시트 조립 시뮬레이션 로직을 런타임 [SheetComposer.cs](../runtime/src/InterFacer.Core/Engine/SheetComposer.cs)와 동일하게 `Layer 1 / Layer 3` 토픽 매칭 핵심 조항 기준으로 일치화.
2. **스켈레톤 · 미니 예제 · 컴파일 가이드 문서 일괄 동기화**:
   - `compiler/examples/_skeletons/templates/__domain_id__/` 및 `compiler/examples/insurance_mini_silson/1_templates_sample/insurance_mini/`에 `scopePrerequisiteInference`, `excludeFromStickyPin`, `governingFieldId` 반영 후 미니 예제 재컴파일(`10/10 PASS`).
   - [COMPILE_PROMPT.md](../compiler/examples/COMPILE_PROMPT.md), [AUTHORING_GUIDE.md](../compiler/examples/AUTHORING_GUIDE.md), [policy_normalization.md](policy_normalization.md)에 도메인 제어 속성 3종 및 법령 사전 좌표(`statuteRefIds` → Stage 2 `[REFERENCED_STATUTES]`) 연동 규격 명문화.
3. **컴파일러 세션용 최종 교차 검증 지시서 작성**:
   - [Orchestrate.md](../Orchestrate.md)를 갱신하여 이번 컴파일러·템플릿 변경 5대 내역과 컴파일러 세션이 수행할 5단계 정밀 감사 체크리스트(원문 순수성, MRI 구조 추론 점수 분포, `scopePrerequisiteInference` 부분문자열 경계, 검증기 네거티브 테스트, `statute_candidates.json` 좌표 정합성)를 구체적으로 정리.


---

## [2026-12-02] 컴파일러 교차 감사 및 4대 경계 허점 정밀 보완 (전제조건 누수 교정 · MRI 슬롯 정규화 · 법령 좌표 원자화)

### 1. 작업 배경 및 변경 이유
- [Orchestrate.md](../Orchestrate.md)의 5단계 검증 지시서에 따라 격리 시뮬레이션 및 네거티브 감사를 수행한 결과, ① `source.json` 내 수동 `prerequisites` 유입 미차단, ② 일반 `"검사"` 발화 시 `art4-mri-*` 무관 질병 MRI 면책 조항의 슬롯 과점 및 `art3-mri-1`의 `field_exam_imaging_checkup` 미매핑, ③ `scopePrerequisiteInference` 3종 규칙의 역방향 스트립(`국민건강보험 미가입자`)·부분문자열(`"급여 대상"` ↔ `"비급여 대상"`)·범용어(`"치료 진행 중"`) 누수, ④ 복수 법조문 연속 인용의 조합형 `statuteRefId`로 인한 사전 미매칭(고아 항목) 및 타 약관 재사용 저해 문제를 확인하여 일괄 보완함.

### 2. 주요 구현 및 변경 내역
1. **컴파일러 C# 코어 보강 (`compiler/src/InterFacer.Normalizer/`)**:
   - [PolicyNormalizationPipeline.cs](../compiler/src/InterFacer.Normalizer/Pipeline/PolicyNormalizationPipeline.cs) & [PolicyPackageValidator.cs](../compiler/src/InterFacer.Normalizer/Validation/PolicyPackageValidator.cs): `rawSource.Scopes` 참조 복제 격리 및 `source.json` 내 수동 `prerequisites` 기재 시 `[수동 전제조건 혼입 금지]`(`ExitCode: 2`) 차단 추가.
   - [NormalizerOptions.cs](../compiler/src/InterFacer.Normalizer/Options/NormalizerOptions.cs) & [DomainTagAndIssueMapper.cs](../compiler/src/InterFacer.Normalizer/Pipeline/DomainTagAndIssueMapper.cs): `ScopeInferenceRule.OnlyWhenLayer3Empty` 게이팅 추가(세부 질환·시술 L3가 없는 면책 조항에만 범용 L1 보조 태그 부착).
   - [StatuteCitationExtractor.cs](../compiler/src/InterFacer.Normalizer/Pipeline/StatuteCitationExtractor.cs): 괄호 내 타 하위법령(`시행령 별표2` 등) 표기 마스킹, 조사 생략 법령명의 정식 명칭 병합, 복수 인용 조문·별표의 개별 원자 좌표(`statute::{slug}::{single_prov}`) 분리 등록 구현.
2. **도메인 공통 템플릿 · 스켈레톤 · 미니 예제 · 실운영 패키지 동기화**:
   - [normalization_rules.json](../data/templates/insurance/normalization_rules.json) (v3.5.0): `scopePrerequisiteInference` 3종 역방향/부분문자열/범용어 누수 교정, `자기공명영상진단` 보장(`상해`·`질병` 추론 및 `link_to_scope_mri_definition`) 및 면책(`onlyWhenLayer3Empty: true`) 정밀화.
   - [sheet_field_template.json](../data/templates/insurance/sheet_field_template.json): `field_exam_imaging_checkup`에 `Coverage` 역할 및 `"자기공명영상진단"` 키워드 트리거 보강 (`310`개 조항 매핑).
   - [master_statute_template.json](../data/templates/insurance/master_statute_template.json) (v1.1.0, `15종`) & [copay_special_tbl4_rare_sample.json](../data/templates/insurance/statute_tables/copay_special_tbl4_rare_sample.json): 원자 법령 좌표(`art9-1`, `tbl2`, `art4`, `tbl3`, `art5`, `tbl4`, `tbl4-2`, `art5-2`, `tbl5`)로 분리 정렬.
   - `_skeletons/` 및 `insurance_mini_silson/` 템플릿·산출물·`RUN_LOG.txt` 전수 동기화 및 재컴파일 완료.

### 3. 검증 결과 요약
- **실운영 `kb_personal_silson`**: `ExitCode: 0`, 원문 무변형 `349/349`, 골든 리콜 `20/20 (100%) PASS`, 공통 법령 사전 `15/15` 전원 매칭(미등록 원자 후보 큐 `62건`, 다중 조문 합본 `0건`), `scopePrerequisiteInference` 15개 경계 시뮬레이션 `15/15 PASS`.
- **미니 예제 `insurance_mini_silson` & 네거티브 검증**: `ExitCode: 0` (`14/14` 원문 일치, 골든 `10/10 PASS`, 법령 사전 `5/5` 매칭) 및 수동 `prerequisites` 주입 네거티브 테스트 `ExitCode: 2` 정상 차단 확인.
- **런타임 통합 테스트 (`InterFacer.Core.Tests`)**: `runtime/` 코드 수정 없이 전체 `46/46 PASS` 확인.


---

## 2026-12-02 — `\testing` 4축 케이스 생성 매트릭스 구축 및 Swarm `fresh` 워커 3기 실전 CLI 파일럿 블라인드 테스트(Round 1) 수행

### 작업 배경 및 방법론
- 실제 비전문가 이용자 환경과 동일하게 맥락 오염(Leakage) 없는 상태에서 `InterFacer.Cli.exe` + `KB개인실손 2026-05 (349조항)` 패키지를 검증하기 위해, **출제·채점(`Coordinator`)**과 **블라인드 실사용 수행(`Swarm fresh 워커 — Gemini 4 Neon High` 3기)**을 분리한 테스트 체계를 `\testing` 폴더에 구축.
- 워커 3기를 시차 순차 기동(`09:34:23` → `09:35:12` → `09:36:09`)하여 로그 타임스탬프 순서를 정렬하고, 완료 후 생성된 세션 JSON·시트 미러 로그·JSONL 스트림을 전수 대조 채점함.

### 생성 문서 (`\testing`)
- [case_matrix.md](../testing/case_matrix.md): 4축 케이스 생성 매트릭스(축1 비중복 약관 시나리오 `S1~S6` × 축2 KB실손 고정 및 특약 4분류 `전부/일부/미가입/모름` × 축3 이용자 행동 패턴 × 축4 실무 심사 경계) 및 코어 10대 시나리오 로드맵.
- [pilot_round1_cases.md](../testing/pilot_round1_cases.md): 파일럿 3개 케이스(`Pilot-01~03`)의 워커 전달용 앞면 메모 및 코디네이터 뒷면 채점 기준표.
- [pilot_round1_report.md](../testing/pilot_round1_report.md): `sess_20261202_093423_a6b1c7` · `sess_20261202_093512_7597c4` · `sess_20261202_093609_18f054` 로그 전수 채점 및 L1~L4 루트코즈 분석 보고서.

### 파일럿 검증 결과 요약
1. **검증 성공 항목**: 3기 전원 4턴 내 정상 완주(오류·한글 깨짐 0건). 건강검진 이상소견 단서 구제(`Pilot-01`), `Unknown` 무추궁 통과 및 2축 분기 안내(`Pilot-01`), 부정 발화 `NotApplicable` 마감 및 급여/비급여 복합 청구 분리(`Pilot-02`), 1턴→2턴 말 바꾸기 `Conflict` 감지·해소 및 5시간 체류 통원 기준(`base::att1-admission`)·간병비 부분 면책(`ItemSpecific`) 분리(`Pilot-03`) 정상 작동 확인.
2. **로그 분석으로 도출된 주요 개선 과제**:
   - `NotSubscribed` 특약 조항 제거 시 LLM이 미가입 특약의 보장 범위를 역추측(특약2에서도 면책인 도수치료를 특약2 보장 영역으로 서술)하는 현상 및 복합 특약 발화 시 Stage 1 부분 추출 누락 (`Pilot-02`).
   - 직전 AI 질문에 대한 단순 부정 답변(`"영양제 주사 안 맞았어요"`)이 Layer 3 고득점 태그를 역점화하여 `응급진료(Layer 1)` 기반 상급종합병원 비응급 응급관리료 면책 조항(`art4-disease-3-9`)이 상위 슬롯에서 밀리는 현상 (`Pilot-03`).
   - 포괄 시트 항목(`field_institution_and_special_exclusion` 등) 잔류로 인한 문맥 외 확인 질문 추가, `"마지막으로"` 상투어 연속 반복, 최종 브리핑 2축 생략 시 `[1] → [3]` 번호 점프 현상.


---

## 2026-12-03 — `\testing\feedback\` 3대 수정 책임 층위별 테스트 피드백 분리 문서화

### 작업 배경 및 목적
- 블라인드 실사용 테스트(Pilot Round 1, 워커 3기 로그 `20261202-09-34-23` · `09-35-12` · `09-36-09`)에서 도출된 이슈들을 수정 책임 층위에 따라 독립 관리·처리할 수 있도록 `\testing\feedback\` 디렉토리를 신설하고 3개 층위별 피드백 문서로 분류 기록함.

### 생성 파일 및 수록 요약 (`\testing\feedback\`)
1. [chat design feedback.md](../testing/feedback/chat%20design%20feedback.md) (`data/prompts/` 대화·프롬프트 설계 층 — 총 6건 `CD-01 ~ CD-06`):
   - 미가입(`NotSubscribed`) 특약 보장 범위 역추측 서술 금지(`CD-01`), 복합 특약 발화 시 Stage 1 `Subscribed` 추출 누락(`CD-02`), 문맥 무관 부수 시트 항목 적극 `NotApplicable` 마감(`CD-03`), 1턴 기언급 처치 재질문 방지(`CD-04`), `"마지막으로"` 상투어 연속 발화 억제(`CD-05`), 2번 축 생략 시 소제목 번호 `[1]→[3]` 점프(`CD-06`).
2. [contract compiler feedback.md](../testing/feedback/contract%20compiler%20feedback.md) (`compiler/` & `data/templates/insurance/` 계약 정규화·템플릿 층 — 총 4건 `CC-01 ~ CC-04`):
   - `응급진료` Layer 1 점수 열세로 인한 상급종합병원 비응급 응급의료관리료 면책(`art4-*-3-9`) 슬롯 탈락(`CC-01`), 포괄 시트 항목(`field_institution_and_special_exclusion`) 이질적 요건 과밀(`CC-02`), 심장 MRI 질의 시 `[주사료]` 정의 조항 부수 진입(`CC-03`), 특약2 `art4-mri-4-9`에 `MRI영상` 태그 미부착으로 인한 일반 검진 질의 부수 포착(`CC-04`).
3. [runtime engine feedback.md](../testing/feedback/runtime%20engine%20feedback.md) (`runtime/src/InterFacer.Core/` C# 결정론적 엔진 층 — 총 3건 `RE-01 ~ RE-03`):
   - 직전 AI 확인 질문에 대한 단순 부정 답변 단어가 `KeywordTagMatcher`를 통해 Layer 3 고득점 태그를 역점화하는 현상(`RE-01`), `NotSubscribed` 스코프 제거 시 `base::art4bis` 공급 및 기존 `triggeredExclusionClauseIds` 가드레일 충돌 정리(`RE-02`), 동일 턴 `ReadyForBriefing` 전환 시 `rider_severe` 조항 일괄 증발(`RE-03`).
- 모든 항목에 해당 현상이 관측된 `Main Log` · `Sheet Log` · `JSONL` · `Session JSON` 파일 링크 및 정확한 턴·라인 위치를 함께 명기함.


---

## 2026-12-03 — Pilot Round 1 3대 층위 피드백 13건 수정 · 재컴파일 · 재배포 및 Round 1.5 Before/After 블라인드 재검증 완료

### 주요 수정 내역
1. **Contract Compiler & 도메인 템플릿 (`CC-01 ~ CC-04`)**:
   - [master_tag_template.json](../data/templates/insurance/master_tag_template.json): `응급진료`를 `Layer 1 → Layer 3`로 승격(`CC-01`, `CC-04` 동시 해결).
   - [master_lexicon_template.json](../data/templates/insurance/master_lexicon_template.json): `계약특칙.policySignals`의 `"용어의 뜻은"` → `"용어의 뜻은 <붙임1>"` 정밀화로 `art2-injection`/`art2-musculo` 오태깅 제거(`CC-03`).
   - [sheet_field_template.json](../data/templates/insurance/sheet_field_template.json) & [master_issue_template.json](../data/templates/insurance/master_issue_template.json): `field_institution_and_special_exclusion`을 3개 항목(`field_emergency_room_status`, `field_non_medical_incidental_costs`, `field_other_insurance_and_overseas`)으로 분리(`12→14종`, `CC-02`) 및 `issue_emergency_status.governingFieldId` 동기화.
   - `InterFacer.Normalizer` 재컴파일: `kb_personal_silson` (`349/349` 무변형, 골든 **`20/20 PASS`**) 및 `insurance_mini_silson` (**`10/10 PASS`**) `ExitCode: 0`.
2. **Runtime Engine (`RE-01 ~ RE-03`)**:
   - [PolicyRuntimeModels.cs](../runtime/src/InterFacer.Core/Models/PolicyRuntimeModels.cs) & [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs): `SheetFieldTemplateItem.TriggerAnyTags` 바인딩 및 2턴 이후 Stage 1이 `NotApplicable`로 닫은 항목 전용 트리거 태그의 신규 `ActivatedTags` 역점화 차단(`RE-01`).
   - [ScopePrerequisiteEvaluator.cs](../runtime/src/InterFacer.Core/Engine/ScopePrerequisiteEvaluator.cs) & [ClauseActivationEngine.cs](../runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs): `NotSubscribed` 구형 `TriggeredExclusionClauseIds` 정리 + 적용 가능 선택특약이 없을 때 필수 계약 라우팅 면책 조항(`base::art4bis`) 자동 보호(`RE-02`) + `Subscribed` 특약의 전제조건 미충족 시 해당 `Definition` 조항(`rider_severe::art2-severe-disease` 등) 인용 보존(`RE-03`).
   - 회귀 단위 테스트 2건 추가(`DeterministicRuleEngineTests`, `TurnOrchestratorE2ETests`).
3. **Chat Design (`CD-01 ~ CD-06`)**:
   - [stage1_analyzer.md](../data/prompts/stage1_analyzer.md), [00_common_rules.md](../data/prompts/stage2/00_common_rules.md), [mode_questionize.md](../data/prompts/stage2/mode_questionize.md), [mode_final_briefing.md](../data/prompts/stage2/mode_final_briefing.md): 복합 특약 전수 추출, 기언급 사실 재질문 금지, 문맥 무관 항목 적극 `NotApplicable`, 종료 예고 상투어 금지, 미가입 특약 역추측 금지, 무번호 브리핑 소제목 반영.

### 검증 결과
- **빌드 & 자동 테스트**: `dotnet build InterFacer.sln` 경고·오류 0개 / `dotnet test InterFacer.sln` **`48 / 48 통과 (100%)`** / `runtime/publish.ps1` 단일 실행 파일 재배포 완료.
- **Pilot Round 1.5 라이브 블라인드 재검증 (`retest-1~3`, `Gemini 4 Neon High`, `fresh`)**:
  - 로그: `20261203-02-34-23` (`retest-1`, 4턴→**3턴**), `20261203-02-35-01` (`retest-2`, 4턴→**2턴**, 가드레일 차단 2→**0건**, `base::art4bis` + `rider_severe::art2-severe-disease` 정상 첨부), `20261203-02-35-38` (`retest-3`, 응급관리료 정상 안내·영양제 오질문 0건·무번호 소제목 정상).
  - 총 13건 중 **12건 `[RESOLVED]`**, 1건(`CD-01`) `[PARTIAL]` — 상세 비교표: [pilot_round1_5_retest_report.md](../testing/pilot_round1_5_retest_report.md).


---

## 2026-12-03 — Core Round 2 확장 블라인드 테스트 (`Core-04 ~ Core-10`) 실행 및 3층위 피드백 분류

### 작업 목적 및 수행 내용
- Pilot Round 1.5 수정·재배포 빌드(`runtime/dist/InterFacer.Cli.exe`, 단위 테스트 `48/48 PASS`)를 대상으로 4축 케이스 매트릭스의 잔여 코어 7개 시나리오(`Core-04 ~ Core-10`)에 대한 출제·채점 기준서([core_round2_cases.md](file:///d:/PJ_IF/testing/core_round2_cases.md))를 작성하고, 신규 블라인드 `fresh` 워커 7기(`core-04`~`core-10`, `Gemini 4 Neon (High)`)를 시차 순차 실행하여 실사용 검증 수행.
- 생성된 7개 세션 로그 4종(`20261203-20-25-47` ~ `20261203-20-27-10`)을 전수 감사하여 종합 채점 리포트([core_round2_report.md](file:///d:/PJ_IF/testing/core_round2_report.md))를 작성하고, 발견된 11건의 신규 이슈를 책임 층위별 피드백 트래커에 분리 등록.

### 핵심 결과 요약
- **통과/강점 (`5 PASS / 1 WARN / 1 FAIL`, 최종 브리핑 Guardrail 차단 `0/8건`)**:
  - `Core-04` (`R-None` 기본형 단독 `base::art4bis` 분리, 3턴 PASS), `Core-05` (**`U-Resume` 최종 브리핑 직후 진단서 `G47.3` 추가 입력 → 1턴 즉시 확정 재브리핑 완벽 동작**, PASS), `Core-06` (**`U-OneShot` + `StrictShortCircuit` 1턴 즉시 단락**, PASS), `Core-07` (폐암 한방병원 급여/양방 의사/한의사 3분할 판별, PASS), `Core-08` (유방암 환측 유방재건술 예외 보상 단서 & 완전관해 재발방지 호르몬제 면책 동시 적중, 2턴 PASS).
- **신규 등록 이슈 (총 11건, P1 4건 / P2 5건 / P3 2건)**:
  - **Contract Compiler (`CC-05 ~ CC-07`)**: `rider_severe::art4-*-10-na-to-ra` 조건부 신의료기술 면책 과잉 `StrictShortCircuit`(`CC-05`, P1), `"비만"` 2음절 키워드의 `"치료비만"` 오매칭(`CC-06`, P2), 해외병원 보통약관 원문 매핑 보강(`CC-07`, P3).
  - **Runtime Engine (`RE-04 ~ RE-06`)**: 미질의 특약 `Unknown` 무단 전이 방어 및 `Unknown` 특약 분기·`base::art4bis` 보호 누락(`RE-04`, P1), 동점 슬롯 알파벳 편중(`rider_non_severe` < `rider_severe`)으로 중증 정의·질병 조항 탈락(`RE-05`, P1), `RE-01` 부정 응답 억제 우회(`RE-06`, P2).
  - **Chat Design (`CD-07 ~ CD-11`)**: Stage 1 미질의 `Unknown` 오추출 + Stage 2 `Unknown` 특약 단정 브리핑(`CD-07`, P1), 원문 목 오기(`다목`→`나목`)·상위 조건문 생략(`CD-08`, P1), LaTeX `$\rightarrow$` 노출 및 `\r` 깨짐(`CD-09`, P2), 1턴 기명시 `비급여`·`특약 가입` 선기입 누락(`CD-10`, P2), 무관 조항 혼재 인용·공제비율 본문 요약 누락(`CD-11`, P3).



---

## 2026-12-07 — 3-Phase Fact-First(`FactCollection` → `ActiveExploration`) · 절대 면책 Fast-Track · `SlotFocusRules` 구현 및 Round 3 블라인드 검증 완료

### 작업 배경 및 결정 경위
- 앞서 실험했던 2-트랙(Option A+) 시제품이 단답형 초반 진입(`"병원 다녀왔어" → "kb실손이야"`) 시 51개 조항을 일괄 활성화하여 대화·질문 품질을 저하시킨 문제를 사용자 피드백으로 확인·롤백하고, 소거법 중심 구조 대신 **시트 작성 + AI 주도 질문** 강점을 극대화하는 **3-Phase Fact-First (`Fact-First, Law-Second`) + Phase 2 `SlotFocusRules` + Q1-4 절대 면책 Fast-Track** 아키텍처로 정식 전환.

### 주요 구현 내역 (전 항목 외부 JSON/MD 분리 · 하드코딩 배제)
1. **외부 도메인 템플릿 및 정규화 패키지 갱신 (`data/templates/insurance/`)**:
   - [fact_collection_schema.json](../data/templates/insurance/fact_collection_schema.json) 신설: Phase 1 필수 기초 사실 3축(`causeAndCondition`, `visitType`, `treatmentsAndCost`) 및 여지없는 절대 면책 Fast-Track 규칙(`overseas_hospital_only`, `pure_cosmetic_only`, `forceImmediateBriefing: true`) 외부화.
   - [normalization_rules.json](../data/templates/insurance/normalization_rules.json): `slotFocusRules` 추가(단일 확정 상호배타 축 `["상해", "질병"]` 반대 축 배제 + 특화 면책 게이트 `자기공명영상진단`/`3대비급여`).
   - [master_lexicon_template.json](../data/templates/insurance/master_lexicon_template.json): `CC-06` 교정(`비만요실금`의 2음절 `"비만"` → `"비만치료"`, `"비만증"`, `"고도비만"`, `"체중감량"`).
   - `InterFacer.Normalizer` 재컴파일 완료 (`kb_personal_silson` 20/20 PASS, `insurance_mini_silson` 10/10 PASS).
2. **런타임 엔진 3-Phase Fact-First · `SlotFocusRules` · `RE-04`/`RE-05` 구현 (`runtime/src/`)**:
   - [PolicyRuntimeModels.cs](../runtime/src/InterFacer.Core/Models/PolicyRuntimeModels.cs), [JsonPolicyRepository.cs](../runtime/src/InterFacer.Infrastructure/Storage/Json/JsonPolicyRepository.cs), [ConsultationSheetModels.cs](../runtime/src/InterFacer.Core/Models/ConsultationSheetModels.cs), [AppSettingsOptions.cs](../runtime/src/InterFacer.Core/Options/AppSettingsOptions.cs), [SessionStateMachine.cs](../runtime/src/InterFacer.Core/Engine/SessionStateMachine.cs): `SessionPhase.FactCollection`, `CollectedFactSheet`, `LlmStageRole.Stage1FactCollection`, `Engine.EnableFactFirstPhase`(`appsettings.json` 활성 / C# 기본값 `false` 하위호환) 추가.
   - [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs): Phase 1(원문 0개 경량 수집) → 조건 충족 또는 Fast-Track 감지 시 동일 턴 Phase 2 승격(중복 Stage 1 호출 생략), Fast-Track 절대 면책 시 추가 질문 0회 즉시 `FinalBriefing` 출력, `RE-04` 미질문·미언급 `OptionalRider` 선제 `Unknown` 차단.
   - [ClauseActivationEngine.cs](../runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs): `SlotFocusRules`(`Layer 1/2` 단일 확정 상호배타 축 배제 + 특화 면책 게이트), `RE-05` `OrderWithScopeFairTieBreak`(`ScopeId` 라운드로빈 공정 분배), `RE-04` `Unknown` 특약 `base::art4bis` 자동 보호.
   - [PromptBlockComposer.cs](../runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs): `BuildFactCollectionMessages` 신설 및 Stage 2 `collectedFacts` · `unknownRiderScopes` 주입.
3. **프롬프트 신설 및 개선 (`data/prompts/`)**:
   - [stage1_fact_collection.md](../data/prompts/stage1_fact_collection.md) 신설, [stage1_analyzer.md](../data/prompts/stage1_analyzer.md), [00_common_rules.md](../data/prompts/stage2/00_common_rules.md), [mode_final_briefing.md](../data/prompts/stage2/mode_final_briefing.md) 갱신 (`CD-01`, `CD-07`, `CD-08`, `CD-09`).

### 검증 결과 및 실대화 로그 아카이브
- **빌드 & 자동 테스트**: `dotnet build InterFacer.sln` 경고 0개·오류 0개 / `dotnet test InterFacer.sln` **50 / 50 PASS (100%)** / `runtime/dist/` 단일 실행 파일 재배포(`CLI_EXIT=0`, `INSP_EXIT=0`).
- **Round 3 순차 블라인드 실사용자 검증 (`ff-short`, `ff-core-06`, `ff-core-09`, `ff-core-10`, `ff-core-05`)**:
  - 5개 케이스 실제 대화 전문(`*_conversation.md`) + 런타임 로그(`*_runtime.log`) + 시트 미러 로그(`*_sheet.log`) **총 15개 파일**을 `logs/testing log/`에 아카이브.
  - 종합 채점 리포트([round3_factfirst_report.md](../testing/round3_factfirst_report.md)) 및 아키텍처 설계서([architecture.md](architecture.md)) 최신화 완료.
  - 단답형 Turn 2 원문 0개 경량 질문 복원(`ff-short`), 도쿄 해외병원 1턴 무질문 즉시 면책(`ff-core-06`), 간암 제한적 의료기술 `다목` 원문 활성화(`ff-core-09`), 산재 어깨 특약2 `Unknown` 양쪽 분기(`ff-core-10`), `G47.3` `U-Resume` 결론 전환(`ff-core-05`) 확인. (후속 소규모 보강 후보 3건: `ResponseGuardrail` LaTeX 정규식 치환, `CC-05` 제한적 의료기술 조건부 전환, Phase 1 `riderUpdates` 스키마 예시 보강 기록.)



---

## 2026-12-07 — Round 3 v2 정교화 3종(`CD-09` LaTeX 정제 · `CC-05` 조건부 면책 · Phase 2 시트 조립 후 `Stage 1` 사전 스윕) 구현 및 v1 vs v2 5종 비교 검증 완료

### 주요 변경 내역
1. **`ResponseGuardrail` 결정론적 LaTeX 정제 (`CD-09`)**:
   - [ResponseGuardrail.cs](../runtime/src/InterFacer.Core/Engine/ResponseGuardrail.cs): `SanitizeLatexArtifacts()` 신설(`$\rightarrow$`·JSON `\r` 깨짐 → `→`, `\times` → `×`, `\le`/`\ge` → `≤`/`≥`, `$50\%$` → `50%`, 달러 금액 `$100` 보존).
2. **신의료기술 조건부 면책 전환 (`CC-05`)**:
   - [INormalizerComponents.cs](../compiler/src/InterFacer.Normalizer/Abstractions/INormalizerComponents.cs), [RuleMarkerExtractor.cs](../compiler/src/InterFacer.Normalizer/Pipeline/RuleMarkerExtractor.cs), [PolicyNormalizationPipeline.cs](../compiler/src/InterFacer.Normalizer/Pipeline/PolicyNormalizationPipeline.cs), [normalization_rules.json](../data/templates/insurance/normalization_rules.json), [golden_queries_kb_silson.json](../compiler/sources/golden_queries_kb_silson.json): `DetermineExclusionMode`가 `parentLeadText`까지 검사하도록 확장하고 외부 규칙에 `"맞지 않게 사용된"` 추가 → `art4-*-3-10-na-to-ra` 3개 조항 `ConditionalWithException` 전환(`79→82개`, `KB 20/20`, `Mini 10/10 PASS`).
3. **Phase 2 승격 시트 조립 직후 `Stage 1` 사전 스윕 및 프롬프트 보강**:
   - [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs): Phase 1 → Phase 2 승격 시(Fast-Track 제외) `Activate → SheetComposer` 직후 Phase 1 누적 발화 전체를 `Stage 1 Analyzer`로 1회 사전 스윕하여 이미 말한 사실·특약·가입시기를 먼저 반영한 뒤 C# 재평가 후 `Stage 2` 호출.
   - [stage1_fact_collection.md](../data/prompts/stage1_fact_collection.md) & [stage1_analyzer.md](../data/prompts/stage1_analyzer.md): `riderUpdates` 객체 예시 명시, 기언급 `"비급여"`의 `"미확인(Unknown)"` 꼬리표 금지, 사전 기입 지침 보강.

### 검증 및 v1 vs v2 비교 결과
- **자동 테스트 & 배포**: `InterFacer.Core.Tests` **`50/50 PASS`**, `runtime/dist/` 재배포 완료(`CLI_EXIT=0`, `INSP_EXIT=0`).
- **5종 블라인드 v2 재검증 (`logs/testing log/v2/` 15개 파일 저장) 및 비교 분석 ([round3_v1_vs_v2_comparison.md](../testing/round3_v1_vs_v2_comparison.md))**:
  - **총 대화 턴**: `16턴 → 11턴 (-31.3%)` / **총 LLM 호출**: `33회 → 26회 (-21.2%)` / **총 입력 토큰**: `633,169 → 434,827 (-31.3%)` / **총 처리 시간**: `72.7초 → 51.6초 (-29.0%)`.
  - **중복 재질문(`급여/비급여`·`특약`)**: `4/5 케이스 → 0/5 케이스 (0건)`, **LaTeX / `\r` 깨짐**: `6건 → 0건`, **`Core-09` 무조건 면책 오판**: 해소.



---

## 2026-12-07 — 컨트랙트 컴파일러(`InterFacer.Normalizer`) · 스켈레톤 · 미니 예제 · `COMPILE_PROMPT.md` 3-Phase Fact-First & `SlotFocusRules` 완전 동기화

### 작업 배경 및 목적
- 런타임에 도입된 3-Phase Fact-First(`fact_collection_schema.json`) · `SlotFocusRules` · `ScopeId` 라운드로빈 동점 분배(`RE-05`) · `parentLeadText` 조건부 면책 판별(`CC-05`)을 컴파일러 시뮬레이터·검증기·스켈레톤·지시서에 1:1 동기화하여, 향후 타 계약서/타 도메인 컴파일 시 즉시 동일한 현행 구조로 생성·검증되도록 완결.

### 주요 변경 내역
1. **컴파일러 C# 동기화 (`compiler/src/InterFacer.Normalizer/`)**:
   - [NormalizerOptions.cs](../compiler/src/InterFacer.Normalizer/Options/NormalizerOptions.cs), [DomainModels.cs](../compiler/src/InterFacer.Normalizer/Models/DomainModels.cs), [Program.cs](../compiler/src/InterFacer.Normalizer/Program.cs): `SlotFocusRulesConfig` 및 `FactCollectionSchemaDocument` 모델·로더 추가.
   - [RecallSimulator.cs](../compiler/src/InterFacer.Normalizer/Validation/RecallSimulator.cs): 런타임 `ClauseActivationEngine`과 동일한 `SlotFocusRules`(단일 확정 상호배타 축 `Layer 1/2` 배제 + 특화 면책 게이트) 및 `OrderWithScopeFairTieBreak`(`ScopeId` 라운드로빈) 적용.
   - [PolicyPackageValidator.cs](../compiler/src/InterFacer.Normalizer/Validation/PolicyPackageValidator.cs): `[단락평가 위험]` 검사를 `parentLeadText`까지 확장하고, `slotFocusRules` · `fact_collection_schema.json` 태그 외래 참조 무결성 검증 및 리포트 요약(`SlotFocusRules`, `FactCollectionSchema`) 추가.
2. **스켈레톤 · 미니 예제 · 시동 지시서 · 문서 동기화**:
   - [fact_collection_schema.json (스켈레톤)](../compiler/examples/_skeletons/templates/__domain_id__/fact_collection_schema.json) 및 [fact_collection_schema.json (미니 예제)](../compiler/examples/insurance_mini_silson/1_templates_sample/insurance_mini/fact_collection_schema.json) 생성, 양쪽 `normalization_rules.json`에 `slotFocusRules` 추가.
   - [COMPILE_PROMPT.md](../compiler/examples/COMPILE_PROMPT.md) (도메인 공통 템플릿 7종 반영), [policy_normalization.md](policy_normalization.md), [mode_final_briefing.md](../data/prompts/stage2/mode_final_briefing.md) (영문 enum 표기 제거) 동기화.

### 검증 결과
- `dotnet build InterFacer.sln`: 경고 0개 · 오류 0개.
- `kb_personal_silson` 재컴파일: `ExitCode: 0` (`SlotFocusRules` PASS, `FactCollectionSchema` PASS, 골든 **`20/20 (100%)`**).
- `insurance_mini_silson` 재컴파일: `ExitCode: 0` (`SlotFocusRules` PASS, `FactCollectionSchema` PASS, 골든 **`10/10 (100%)`**).
- 스켈레톤 JSON 파싱: **`11/11` 유효**, `InterFacer.Core.Tests`: **`50/50 PASS`**.



---

## 2026-12-08 — 다중 판매기간·세대 통합 (`Flat Anchor + Delta` · 버전별 `scopeIds` 격리 · Phase 1 가입시기 선제 수집 · 결정론적 버전 Diff 가드레일) 구현 및 Round 4 블라인드 검증 완료

### 작업 배경 및 아키텍처 결정
- 같은 보험 상품(`kb_insurer::kb_personal_silson`)에 여러 판매기간·세대 약관을 통합하기 위해, 체이닝 오차가 없는 **Star형 Flat Anchor + Delta (`A→B`, `A→C`)** 저장 구조와 **세대별 독립 Anchor + 버전별 유효 `scopeIds` 격리** 구조를 채택.
- 사전 원문 분석으로 `20210701`~`20260101`은 4세대 동세대(단일 `비급여 실손의료비 특별약관`, 183개 규범 조항 중 176개 동일 / 7개만 수정), `20260520`은 5세대(`특별약관1 중증` / `특별약관2 비중증` 분리 및 임신·출산 급여 조건부 편입)임을 확인.

### 주요 구현 내역
1. **컴파일러 다중 버전 · Flat Anchor + Delta 엔진 (`compiler/src/InterFacer.Normalizer/`)**:
   - [PolicyVersionDiffGenerator.cs](../compiler/src/InterFacer.Normalizer/Pipeline/PolicyVersionDiffGenerator.cs) 신설: 단일 Anchor 대비 `delta_clauses.json`(`added` / `modified` / `removed`) 산출, 1단계 `ApplyDelta` 복원, 직전 버전 대비 `diffFromPrevious` 자동 생성.
   - [RawSourceModels.cs](../compiler/src/InterFacer.Normalizer/Models/RawSourceModels.cs), [PolicyPackageModels.cs](../compiler/src/InterFacer.Normalizer/Models/PolicyPackageModels.cs), [PolicyNormalizationPipeline.cs](../compiler/src/InterFacer.Normalizer/Pipeline/PolicyNormalizationPipeline.cs), [Program.cs](../compiler/src/InterFacer.Normalizer/Program.cs): `baseVersionId`, `generationLabel`, `scopeIds` 메타 플래그 및 CLI 오버라이드(`--source`, `--effective-from`, `--effective-to`, `--base-version`, `--generation`, `--skip-golden`) 추가; 기존 `product_manifest.json` 병합 및 직전 버전 `effectiveTo` 자동 마감(`D-1`).
   - [PolicyPackageValidator.cs](../compiler/src/InterFacer.Normalizer/Validation/PolicyPackageValidator.cs): Flat Delta Round-Trip 원문 100% 일치, 체이닝 금지, 판매기간 겹침·역전, 다중 버전 `active_menu.json` 합집합 불용 태그 검증 추가.
2. **런타임 Overlay 로더 · 버전별 스코프 격리 · Phase 1 가입시기 수집 · 결정론적 Diff 가드레일 (`runtime/src/`, `data/prompts/`)**:
   - [JsonPolicyRepository.cs](../runtime/src/InterFacer.Infrastructure/Storage/Json/JsonPolicyRepository.cs): 2-Pass 로더(1차 Anchor `clauses.json` → 2차 Flat `delta_clauses.json` 1단계 합성, 체이닝 차단).
   - [PolicyRuntimeModels.cs](../runtime/src/InterFacer.Core/Models/PolicyRuntimeModels.cs), [ContractCatalogMatcher.cs](../runtime/src/InterFacer.Core/Engine/ContractCatalogMatcher.cs), [ClauseActivationEngine.cs](../runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs), [VersionAndRiderScanner.cs](../runtime/src/InterFacer.Core/Engine/VersionAndRiderScanner.cs): `GetActiveScopesForVersion()` / `SyncRiderStatesForVersion()`로 세대별 선택특약 완전 격리(`base::art4bis` 보호 포함) 및 `Ambiguous` 상태 Diff 스캔 지원.
   - [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs), [stage0_context_gathering.md](../data/prompts/stage0_context_gathering.md), [stage1_fact_collection.md](../data/prompts/stage1_fact_collection.md), [mode_final_briefing.md](../data/prompts/stage2/mode_final_briefing.md): 다중 버전 상품 Phase 1 가입시기 1회 선제 질문, 2자리 연도(`"26년 2월"`) 해석, Stage 0 가입시기 단서 즉시 이관.
   - [PromptBlockComposer.cs](../runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs) & [ResponseGuardrail.cs](../runtime/src/InterFacer.Core/Engine/ResponseGuardrail.cs): `Ambiguous` + Diff 경계 시 면책 모드 변화 최우선 `[CROSS_VERSION_DIFF_WARNING]`(Recency 배치) + C# 가드레일 `[가입시기(판매기간)별 약관 원문 차이 주의]` 이전 버전 원문 결정론적 비파괴 병기.
3. **실제 3버전 `kb_personal_silson` 통합 컴파일 (`data/policies/kb_insurer/kb_personal_silson/`)**:
   - `2021-07` (4세대 Anchor, `clauses.json` 213.9 KB / 183조항) + `2026-01` (4세대 Flat Delta, `delta_clauses.json` **21.2 KB — 90.1% 절감**, 수정 7조항 / 183조항 100% 복원) + `2026-05` (5세대 Anchor, `clauses.json` 419.1 KB / 349조항, 골든 **`20/20 PASS`**).
   - 4세대 표기 보강: [master_lexicon_template.json](../data/templates/insurance/master_lexicon_template.json) (`턱얼굴(안면)교정술`, `반흔(흉터)제거술`), [sheet_field_template.json](../data/templates/insurance/sheet_field_template.json) (`진료상의 경제성이 불분명`).

### 검증 결과
- **빌드 & 단위 테스트**: `dotnet build InterFacer.sln` 경고 0·오류 0 / `InterFacer.Core.Tests` **`54 / 54 PASS (100%)`** ([MultiVersionOverlayTests.cs](../runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 4종 신규 회귀 테스트 포함) / `runtime/dist/InterFacer.Cli.exe` 재배포 완료.
- **Round 4 Fresh Swarm 블라인드 검증 (`5 / 5 PASS`)**: [round4_multiversion_report.md](../testing/round4_multiversion_report.md) 및 `logs/testing log/v3_multiversion/` 아카이브 완료 (`mv-same-21` 4세대 Anchor, `mv-same-26` 4세대 Flat Delta 개정 단서 적중, `mv-gen-4th` 4세대 임신·출산 제외, `mv-gen-5th` 5세대 280일 단서 보상, `mv-gen-unk-v4` 가입시기 모름 경계일 양쪽 분기 및 이전 버전 원문 병기).

### 추가 보완 (2026-12-08) — 컴파일러 중간 버전 삽입·리포트 경로 자동 분리 · 시동 프롬프트 동기화 및 `2025-04` 실전 검증
- **컴파일러 코드 보강**:
  - [PolicyNormalizationPipeline.cs](../compiler/src/InterFacer.Normalizer/Pipeline/PolicyNormalizationPipeline.cs): 이미 등록된 버전 사이에 중간 판매기간 버전을 나중에 삽입할 때 앞 버전 `effectiveTo` 자동 단축(`nextFrom - 1일`) 및 전체 `previousVersionId` 체인 날짜순 자동 정합화 구현.
  - [Program.cs](../compiler/src/InterFacer.Normalizer/Program.cs): `--report` 옵션 추가 및 `--source`로 타 버전 컴파일 시 `versions/<versionId>/validation_report.json`으로 자동 분리 저장(타 버전 리포트 덮어쓰기 방지).
- **시동 지시서 · 가이드 · 스켈레톤 동기화**:
  - [COMPILE_PROMPT.md](../compiler/COMPILE_PROMPT.md): Step 2에 기존 `product_manifest.json` 선조회 → 동세대(Flat Delta) vs 세대 교체(신규 Anchor) 판별 브리핑 추가, Step 3에 동세대 버전의 Anchor `clauseId` · `scopeId` · 분할 단위 1:1 정렬 절대 규칙 명문화.
  - [AUTHORING_GUIDE.md](../compiler/examples/AUTHORING_GUIDE.md), [source.skeleton.json](../compiler/examples/_skeletons/source.skeleton.json): `baseVersionId`, `generationLabel`, Flat Delta 정렬 규약 반영.
- **`20250401_KB개인실손의료비보험 약관.pdf` (`2025-04`) 중간 동세대 삽입 실전 검증**:
  - `effectiveTo: null`, `previousVersionId: null`, `baseVersionId: "2021-07"`로 컴파일 → `ExitCode: 0`, `versions/2025-04/delta_clauses.json` (**12.7 KB — 94.3% 절감**, 수정 5조항, 188/188 Round-Trip 100% 복원 PASS).
  - 4개 버전 스케줄 자동 정합 확인: `2021-07[2021-07-01~2025-03-31]` → `2025-04[2025-04-01~2025-12-31]` → `2026-01[2026-01-01~2026-05-19]`(직전 `2025-04` 대비 `DiffFromPrevious` 2건) → `2026-05[2026-05-20~현재]`.
  - 4개 버전 독립 `validation_report.json` 분리 저장 확인 및 `InterFacer.Core.Tests` **`55 / 55 PASS`**.

- **Round 5 (`v4`) Fresh Swarm 블라인드 검증 (`6 / 6 핵심 결론 일치`) 및 시동 프롬프트 3분기 고도화**:
  - [COMPILE_PROMPT.md](../compiler/COMPILE_PROMPT.md): Step 2를 **Case A(신규 상품) / Case B(동일 상품·다른 세대 신규 Anchor) / Case C(동일 상품·동세대 Flat Delta)** 3분기 판별 체계로 명확화하고 Step 5 유형별 골든 검증 규칙 정비.
  - [round5_v4_multiversion_report.md](../testing/round5_v4_multiversion_report.md) 및 `logs/testing log/v4/` 아카이브(6건 전체 대화록·런타임·시트 로그): 4개 전 버전(`2021-07`, `2025-04`, `2026-01`, `2026-05`), 경계일 당일(`2026-05-20`), 가입시기 미상(`Ambiguous`) 대상 **독립 판단(Ground Truth) vs 프로덕트 실제 출력 1:1 교차검증** 완료.
    - 라우팅 `6/6 (100%)`, 세대별 메뉴·특약 격리 `6/6 (100%)`, 원문 인용 차단 `0건`.
    - 동세대 A/B (`v4-01` `2021-07` vs `v4-02` `2025-04` 개정 단서 반영) 및 이세대 A/B (`v4-03` `2026-01` 도수·충격파 보상 가능 vs `v4-04` `2026-05` 비중증 전면 면책) 완벽 분기.
    - 개선 포인트 도출: ① `v4-06`(`Ambiguous` 이세대 스코프 불일치) 시 C# 가드레일 이전 세대 원문 대조 미발동 및 첫 문장 화법(`"말씀하신 5세대..."`) 어색함, ② `v4-05` 본문 요약의 `80%` 입원 보상비율 누락 및 순수 급여 청구 시 비급여 특약 1회 불필요 질문.
- **P1 ~ P3 보완 완료 및 타겟 Fresh Swarm 재검증 (`v4-05-re`, `v4-06-re` PASS)**:
  - **P1 (Cross-Scope `Ambiguous` 대조)**: [CrossVersionClauseComparer.cs](../runtime/src/InterFacer.Core/Engine/CrossVersionClauseComparer.cs) 신설(`SameClauseId` + 세대 교체 `CrossScopeTagMatch`) 후 [PromptBlockComposer.cs](../runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs) · [ResponseGuardrail.cs](../runtime/src/InterFacer.Core/Engine/ResponseGuardrail.cs) 통합 → `v4-06-re`에서 5세대 도수 면책(`rider_non_severe::art4-disease-3-17`) 대비 4세대 3대비급여 보장(`rider_nc::art3-three_major-1`, 연 350만/50회·공제 3만 vs 30%) 본문 분기 및 하단 원문 병기 완전 동작 확인.
  - **P2 (브리핑 프롬프트 보강)**: [mode_final_briefing.md](../data/prompts/stage2/mode_final_briefing.md)에 `Ambiguous` 화법 분기(`"말씀하신 5세대..."` 금지), `hasVersionDiffCaveat == true` 시 결격 무관 `[추가 확인이 필요한 사항]` 필수 출력, `Coverage`/`Limit` 핵심 비율·공제·한도 요약 의무 추가 → `v4-05-re`에서 입원 급여 `80%`(`110만원 × 80% = 약 88만원`) 안내 및 `v4-06-re` 화법 교정 확인.
  - **P3 (순수 급여 청구 비급여 특약 억제)**: [normalization_rules.json](../data/templates/insurance/normalization_rules.json) 및 [product_manifest.json](../data/policies/kb_insurer/kb_personal_silson/product_manifest.json) 비급여 특약 전제조건에 `"급여 본인부담금"`, `"급여 의료비"`, `"급여 진료비"` 추가 → `v4-05-re` 불필요 비급여 특약 질문 0건 확인.
  - **회귀 테스트 & 배포**: [MultiVersionOverlayTests.cs](../runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 2종 추가, `InterFacer.Core.Tests` **`57 / 57 PASS`**, `runtime/dist/InterFacer.Cli.exe` 재배포 및 `logs/testing log/v4/` 아카이브 완료.

---

## 2026-12-09 — 테스트 케이스 매트릭스(`testing/case_matrix.md`) 5축 다중버전·세대 체계 확장

### 작업 내용
- [case_matrix.md](../testing/case_matrix.md)를 단일 5세대(4축) 기준에서 현행 **4개 버전 통합(`2021-07` · `2025-04` · `2026-01` · `2026-05`) · 4·5세대 기준 5축 매트릭스**로 확장.
  - **L0 채점 층위 신설**: 가입시기 파싱, Flat Anchor+Delta 1단계 합성 정합성, 세대별 스코프/메뉴 격리, `Ambiguous` Same-ID / Cross-Scope 가드레일 검증 기준 명시.
  - **`[축 1]` 다중버전·세대 시나리오(`S7-a ~ S7-e`) 추가**: 동세대 개정 Diff(치과 `K00~K08` 무관 질병 3대비급여, 계약 후 알릴 의무 위험증가 분납), 이세대 보장 반전(근골격계 도수·체외충격파, 임신·출산 280일 단서), 구세대(2·3세대) 확장 예약 슬롯.
  - **`[축 2]` 세대별 특약 체계 연동 및 `R-PureBenefit` 추가**, **`[축 3]` `U-ShortYear`(2자리 연도) 추가**, **`[축 5]` 가입시기·버전·세대 축(`V-4th-Anchor`, `V-4th-MidDelta`, `V-4th-LateDelta`, `V-5th-Anchor`, `V-Boundary`, `V-Ambiguous`, `V-ResumeDate`, `V-LegacyGen`) 신설**.
  - **섹션 3-2 다중버전·세대 정예 시나리오 로드맵(`MV-01 ~ MV-08`)** 및 **섹션 4 다중버전·세대 전용 채점 체크리스트(6항목)** 추가(기존 `Pilot-01 ~ Core-10` 이력 보존).
- **Round 6 (`v5`) 10종 확장 다중버전·세대 Fresh Swarm 블라인드 검증 완료 (`C01 ~ C10`)**:
  - [case_matrix.md](../testing/case_matrix.md)에 **`Questionize` 검증 세트 10종(`Q-01 ~ Q-10`, 가입시기 사후 번복 `Q-09`·부정/소거 발화 `Q-10` 포함)** 및 **L3 정밀 채점표(`Q-M1 ~ Q-M7`)** 추가.
  - [round6_v5_report.md](../testing/round6_v5_report.md) 및 `logs/testing log/v5/` 아카이브(10건 × 3종 = 30개 파일):
    - 버전·세대 라우팅 **`10 / 10 (100%)`**, 독립 판단(Ground Truth) 대비 최종 결론 일치 **`10 / 10 (100%)`** (완전 PASS 8건 + WARN 2건), 세대별 메뉴·특약 격리 **`10 / 10 (100%)`**.
    - 신규 고난도 3종 1차 적중: `v5-c03`(`2025-04` 개정 `base::art13` 전동킥보드 알릴의무 & 정산금액 분납·갱신형 단서), `v5-c08`(5세대 검진 용종·간병비·특약 일부가입 `R-Part`·부정발화 `U-Neg` 4항목 분리), `v5-c10`(`Ambiguous 2026-05` → 사후 `"2024년 5월"` 입력 시 `2021-07` 실시간 버전·특약·결론 전환).
    - 포착된 WARN 2건: ① `v5-c07`(5세대 `O82` 280일 분만예정일 미확인 상태 조기 `Filled` 마감 → 1차 제외 추정 후 이어하기 정정 재현), ② `v5-c02`(`2025-04` 치과 G50 MRI에서 `rider_nc::art4-three_major-h4-1`이 24슬롯 면책 경쟁에서 탈락해 개정 단서 원문 미노출).
- **Round 6 (`v5`) WARN 2건 구조적 해소 및 타겟 Fresh Swarm 재검증 (`v5-c02-re`, `v5-c07-re` PASS → `v5` 10/10 PASS)**:
  - **#1 동적 단서 확인 시트 항목(`proviso::<clauseId>`)**: [SheetComposer.cs](../runtime/src/InterFacer.Core/Engine/SheetComposer.cs) (`ComposeProvisoFields`), [SheetRuleEvaluator.cs](../runtime/src/InterFacer.Core/Engine/SheetRuleEvaluator.cs) (Pass 1 미검증 단서 가드), [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs), [PromptBlockComposer.cs](../runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs) 구현 → 시스템 프롬프트 증량 없이 `v5-c07-re` Turn 2에서 `proviso::base::art4-disease-2-3` 자동 개설·분만예정일 선제 질문 → Turn 3 즉시 입원 급여 80%(약 88만원) 보상 판정 및 비급여 특약 질문 0건 확인.
  - **#2 `계약특칙` 오점화 제거 & 동일 전문 `CoverageItem` 친화도 보정**: [master_lexicon_template.json](../data/templates/insurance/master_lexicon_template.json) · [active_menu.json](../data/policies/kb_insurer/kb_personal_silson/active_menu.json)에서 `"특약"`, `"계약"` 제거 및 [ClauseActivationEngine.cs](../runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs) Layer 3 점화 `CoverageItem` 친화도 `+Layer2Weight` 보정 → `v5-c02-re`에서 `계약특칙` 미점화 및 `2025-04` 개정 `rider_nc::art4-three_major-h4-1` 원문 정확 인용 확인.
  - **검증 & 배포**: [MultiVersionOverlayTests.cs](../runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 회귀 테스트 2종 추가, `dotnet build` 경고 0·오류 0, `InterFacer.Core.Tests` **`59 / 59 PASS`**, `runtime/dist/InterFacer.Cli.exe` 재배포 완료.
- **실사용 수동 테스트 로그(`20261209-22-43-00.log`, `20261209-22-40-10.log`) 진단 기반 3종 구조 개선 (A · B · C 1단계)**:
  - **A (상품명 어휘 마스킹 & 순수 팩트 선매칭)**: [KeywordTagMatcher.cs](../runtime/src/InterFacer.Core/Engine/KeywordTagMatcher.cs) (`StripProductNames`, 공백 허용 상품명·별칭 정규식 마스킹) 및 [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs) (`StripContractProductNames` + Phase 1 승격 어휘 선매칭에서 `situationSummary`/`userGoal` 제외) 구현 → 사전에 `"비보험"`을 유지한 채 `KB개인실손의료비보험` 내부 부분문자열 `"비보험"`이 `비급여` 태그를 오발화하는 현상 원천 차단.
  - **B (LLM 태그 축 기반 선택특약 자동 보류 `requireAnyTagWhenFieldFilled`)**: [PolicyRuntimeModels.cs](../runtime/src/InterFacer.Core/Models/PolicyRuntimeModels.cs), [PolicyPackageModels.cs](../compiler/src/InterFacer.Normalizer/Models/PolicyPackageModels.cs), [ContractMenuCompiler.cs](../compiler/src/InterFacer.Normalizer/Pipeline/ContractMenuCompiler.cs), [PolicyPackageValidator.cs](../compiler/src/InterFacer.Normalizer/Validation/PolicyPackageValidator.cs), [ScopePrerequisiteEvaluator.cs](../runtime/src/InterFacer.Core/Engine/ScopePrerequisiteEvaluator.cs), [normalization_rules.json](../data/templates/insurance/normalization_rules.json), [product_manifest.json](../data/policies/kb_insurer/kb_personal_silson/product_manifest.json) 확장 → 전제 필드가 `Filled` 확정되었을 때 LLM이 `비급여`/`산정특례중증`/`건보미적용감면` 태그를 활성화하지 않았으면 자연어 문구 변형(`"급여 항목 비용 발생"` 등)에 관계없이 비급여·중증·미가입 특약을 자동 보류(`keepActiveWhenFilledContainsAny` + `negatedPhrasesToStrip` 이중 보호로 복합 영수증 및 `"해당 확인됨"` 긍정 응답 안전 보존).
  - **C 1단계 (5세대 개시 경계일 `2026-05-06` 정정)**: PDF 약관 본문(`'26.5.6. 이후 체결된 계약`) 기준에 맞춰 [product_manifest.json](../data/policies/kb_insurer/kb_personal_silson/product_manifest.json)(`2026-01.effectiveTo: "2026-05-05"`, `2026-05.effectiveFrom: "2026-05-06"`), [2026-05/metadata.json](../data/policies/kb_insurer/kb_personal_silson/versions/2026-05/metadata.json), [kb_personal_silson_202601_source.json](../compiler/sources/kb_personal_silson_202601_source.json), [kb_personal_silson_202605_source.json](../compiler/sources/kb_personal_silson_202605_source.json), [mode_final_briefing.md](../data/prompts/stage2/mode_final_briefing.md), [case_matrix.md](../testing/case_matrix.md) 일괄 동기화.
  - **검증 & 배포**: [MultiVersionOverlayTests.cs](../runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 회귀 테스트 3종 추가, `dotnet build` 경고 0·오류 0, `InterFacer.Core.Tests` **`62 / 62 PASS`**, `runtime/dist/InterFacer.Cli.exe` 재배포(`appsettings.json` 보존) 완료.
- **Round 7 (`v5` Run 2) `C01 ~ C10` 일관성 반복 검증 완료 및 Run 1 대비 교차분석**:
  - [round7_v5_run2_consistency_report.md](../testing/round7_v5_run2_consistency_report.md) 및 `logs/testing log/v5_run2/` 아카이브(10건 × 3종 = 30개 파일):
    - **일관성 지표**: 버전·세대 라우팅 **`10 / 10 (100%)`** (정정된 `2026-05-05`/`2026-05-06` 경계일 포함), 최종 결론 일치 **`10 / 10 (100%)`**, 세대 격리 **`10 / 10 (100%)`**, 총 턴·시간 **`32턴/146.2s → 30턴/138.3s`** 단축(`C03` `-1턴`, `C10` `-1턴`).
    - **개선 확정**: `C02`(Fix #2 `2025-04` 개정 `rider_nc::art4-three_major-h4-1` 안정 적중), `C06`/`C07`(Fix A `KB개인실손의료비보험` `"비보험"` 오발화 0건 · Fix C `2026-05-05`/`05-06` 분기), `C09`(가입시기 재질문 0회), `C10`(중복 멘트 해소).
    - **신규 포착 오류 2건**: ① `r2-c07` Turn 2 `Pass 1(FinalBriefing)` → `Pass 2(proviso::* 개설 강등)` 시 `mode_questionize` 재호출 누락으로 1차 제외 오판 텍스트 노출, ② `r2-c06` Turn 2 `field_cost_category`의 `"(비급여 언급 없음)"` 문구가 `keepActiveWhenFilledContainsAny`를 먼저 통과해 `requireAnyTagWhenFieldFilled` 보류를 우회(`rider_nc::art4-disease-h2-3` 과잉 병기).
- **Round 7 (`v5` Run 2) 포착 오류 2건 구조적 수정 및 타겟 Fresh Swarm 재검증 (`r2-c06-re`, `r2-c07-re` PASS → Run 1·2 2회 연속 10/10 PASS)**:
  - **오류 1 수정**: [SheetComposer.cs](../runtime/src/InterFacer.Core/Engine/SheetComposer.cs) Pass 1 KCD 범위 코드(`O00-O99` 등, 단일 예외코드 제외) 결정론적 `proviso::*` 선제 개설 + [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs) `FinalBriefingDowngradedByPass2` 보정 재호출 분기 추가 → `r2-c07-re` Turn 2 Pass 1부터 `proviso::base::art4-disease-2-3` 개설·`AskQuestion` 진입·성급한 제외 추정 0회·Turn 3 약 344일/80%(약 88만원) 즉시 판정 확인.
  - **오류 2 수정**: [ScopePrerequisiteEvaluator.cs](../runtime/src/InterFacer.Core/Engine/ScopePrerequisiteEvaluator.cs), [PolicyRuntimeModels.cs](../runtime/src/InterFacer.Core/Models/PolicyRuntimeModels.cs), [PolicyPackageModels.cs](../compiler/src/InterFacer.Normalizer/Models/PolicyPackageModels.cs), [ContractMenuCompiler.cs](../compiler/src/InterFacer.Normalizer/Pipeline/ContractMenuCompiler.cs), [normalization_rules.json](../data/templates/insurance/normalization_rules.json), [product_manifest.json](../data/policies/kb_insurer/kb_personal_silson/product_manifest.json)에 `tagAxisPriority: true` 추가 → `r2-c06-re` Turn 2 `RequireRider: false` · 비급여 특약 조항 0건(`base::art4-disease-2-3` 단독 인용, 2턴 완결) 확인.
  - **검증 & 배포**: [MultiVersionOverlayTests.cs](../runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 회귀 테스트 2종 추가, `dotnet build` 경고 0·오류 0, `InterFacer.Core.Tests` **`64 / 64 PASS`**, `runtime/dist/InterFacer.Cli.exe` 재배포 및 [round7_v5_run2_consistency_report.md](../testing/round7_v5_run2_consistency_report.md) 섹션 7 갱신 완료.

---

## 2026-12-10 — Round 8 (`v6`) `Questionize` 집중 검증 (`Q-01 ~ Q-10`) L3 정밀 채점 완료
- [round8_v6_questionize_report.md](../testing/round8_v6_questionize_report.md) 및 `logs/testing log/v6_questionize/` 아카이브(10건 × 3종 = 30개 파일):
  - **핵심 합격 지표**: `Q-M2`(일상어 번역) **`10 / 10`**, `Q-M5`(단락 제어 — `Q-05` 1턴 즉시 단락·`Q-04` 부분면책 비단락·`Q-02`/`Q-03` 단서 구제) **`10 / 10`**, `Q-M3`(재질문·부정소거) **`9 / 10`**, `Q-M1`(깔때기) **`8 / 10`**, `Q-M6`(모순·연속 모름·가입시기 사후 번복 `2026-05→2021-07`) **`3 / 4`**, `Guardrail` **`10 / 10`**.
  - **포착된 개선 과제 4건**: ① **P1 (`Q-08` `Q-M7` FAIL)**: `proviso::*` 동적 생성기가 `Silent Flagging`(`issue_dental_oriental_doctor_scope`) 관할 조항에도 `Pending` 항목을 열어 의사/한의사 면허 직접 질문 유발, ② **P2 (`Q-01`/`Q-04`/`Q-03`)**: 브리핑 입원 80%·통원 공제 이중차감 및 입원 `100/100` 오표기, ③ **P3 (`Q-M4`)**: 탐색 중 선예단 및 `"마지막으로"` 연속 중복, ④ **P4 (`Q-06`/`Q-04`)**: 미언급 부대비용 질문 및 비급여 검사(MRI) 세부 미확인.
- **Round 8 P1 ~ P4 수정 및 Fresh Swarm 타겟 재검증 (`q01-re`, `q04-re`, `q06-re`, `q08-re`) 완료**:
  - **P1 (`suppressProvisoQuestion`)**: [PolicyRuntimeModels.cs](../runtime/src/InterFacer.Core/Models/PolicyRuntimeModels.cs), [DomainModels.cs](../compiler/src/InterFacer.Normalizer/Models/DomainModels.cs), [master_issue_template.json](../data/templates/insurance/master_issue_template.json)(`issue_dental_oriental_doctor_scope: true`), [SheetComposer.cs](../runtime/src/InterFacer.Core/Engine/SheetComposer.cs), [SheetRuleEvaluator.cs](../runtime/src/InterFacer.Core/Engine/SheetRuleEvaluator.cs), [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs), [stage1_analyzer.md](../data/prompts/stage1_analyzer.md) 반영 → `q08-re` 1턴 즉답·의사/한의사 직접 질문 **0회**·서류 가이던스 분리 **PASS**.
  - **P4 (`requireActivatedFieldTag`)**: [sheet_field_template.json](../data/templates/insurance/sheet_field_template.json)(`field_non_medical_incidental_costs: true`) 및 [SheetComposer.cs](../runtime/src/InterFacer.Core/Engine/SheetComposer.cs) 반영 → `q06-re` 미언급 간병비·서류비 헛질문 **0건 PASS**, `q04-re` 실제 언급 간병비 60만원 정상 분리 **PASS**.
  - **P2 & P3**: [mode_final_briefing.md](../data/prompts/stage2/mode_final_briefing.md) 입원·통원 산식 및 `100/100` 범위 교정(`q01-re`·`q04-re` 산식 오류 **0건 PASS**), [mode_questionize.md](../data/prompts/stage2/mode_questionize.md) `Q-M4` 보강(선예단 0건, 단 `"마지막으로"` 말버릇은 LLM 특성상 `q01-re`에 잔존 확인).
  - **검증 & 배포**: [MultiVersionOverlayTests.cs](../runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 회귀 테스트 2종 추가, `dotnet build` 경고 0·오류 0, `InterFacer.Core.Tests` **`66 / 66 PASS`**, `runtime/dist/InterFacer.Cli.exe` 재배포 및 [round8_v6_questionize_report.md](../testing/round8_v6_questionize_report.md) 섹션 5 갱신 완료.


---

## 2026-12-11 — 수동 테스트 로그(`20261211-04-40-25`) 진단 기반 4종 구조·UX 개선 (공시 범위 밖 세션대기 + LLM 문맥 주도 태깅 전환 + 약관 태그 탐색 예시 템플릿 + 재활 필드 가드)

### 작업 배경 및 원인 분석
- 수동 테스트(`20261211-04-40-25.{log, sheet.log, jsonl}`)에서 미등록 판매기간(`21년 3월` — 3세대, 공시 범위 `2021-07-01 ~ 현재` 이전) 입력 시 `VersionResolutionState`가 `Unresolved`로 고착되어 15턴 동안 `EarlyBriefingBlockedByCSharpGuard` 6회·집요한 가입시기 반복 추궁 루프가 발생.
- 독립 결함 3건 동시 포착:
  1. `"팔이 이[상해]서"`에서 `KeywordTagMatcher.MatchUtterance`가 2글자 부분문자열 `"상해"`를 오발화시켜 `sheet.ActivatedTags`에 영구 오염.
  2. Turn 11에서 Stage 1이 JSON 스키마 예시 문구(`"이용자가 확인하고자 하는 목적 한 줄 요약 (변동 없으면 기존 유지)"`)를 그대로 출력해 `UserGoal`을 덮어씀.
  3. MRI 단독 청구 시 3대 비급여 조항에 묶인 `field_rehab_musculoskeletal`이 `Pending`으로 고아 개설되어 헛질문 유발 가능성 확인.

### 구현 내용
1. **공시 계약서 범위 밖(`OutOfCatalogRange`) 즉시 대기 안내 & 가입시기 재질문 상한(`MaxVersionQuestionTurns`) + 플레이스홀더 가드**:
   - [out_of_catalog_range.txt](../data/prompts/out_of_catalog_range.txt) 신규 외부 템플릿 생성 (*"현재 해당 보험사에서 공시된 계약서(약관) 범위 밖"* 명시 + 가입일 정정 시 즉시 재확인 가능한 세션 대기 안내).
   - [AppSettingsOptions.cs](../runtime/src/InterFacer.Core/Options/AppSettingsOptions.cs) (`OutOfCatalogRangePath`, `MaxVersionQuestionTurns = 1`), [ConsultationSheetModels.cs](../runtime/src/InterFacer.Core/Models/ConsultationSheetModels.cs) (`VersionResolutionState.OutOfCatalogRange`, `UnregisteredSubscriptionDateText`, `VersionQuestionAskedCount`), [PromptBlockComposer.cs](../runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs) (`RenderOutOfCatalogRangeMessage`), [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs) (`EvaluateSubscriptionDate`, `FormatSupportedVersionRange`, `BuildOutOfCatalogRangeResponseAsync`, Phase 2 `VersionQuestionAskedCount` 상한 도달 시 `Unresolved → Ambiguous` 자동 전환, `IsPromptPlaceholderText` 가드) 구현.
2. **런타임 태깅을 LLM 문맥 판단 주도 + 결정론적 KCD 전용 + 0-토큰 유일 별칭 구제로 전환**:
   - [KeywordTagMatcher.cs](../runtime/src/InterFacer.Core/Engine/KeywordTagMatcher.cs)에 `MatchKcdCodesOnly(string utterance)` 추가(컴파일러 `RecallSimulator`용 `MatchUtterance`는 보존).
   - [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs) Phase 1 승격·Phase 2 본 턴 선매칭을 `MatchKcdCodesOnly`로 전환하고, `Stage1PromotionSweep`의 `SelectedTagIds`도 활성화 엔진에 반영.
   - [ActiveMenuWhitelistGuard.cs](../runtime/src/InterFacer.Core/Engine/ActiveMenuWhitelistGuard.cs) `FilterAllowedTags`에 0-토큰 유일 별칭 구제 추가(LLM이 `"제왕절개"`, `"간병비"`, `"도수치료"` 등 유의어 출력 시 `active_menu.json` 유일 `tagId`로 자동 구제, 모호한 복수 소속 어휘는 차단).
3. **도메인 공통 약관 태그 탐색 예시 템플릿(`tag_routing_examples.json`) & `field_rehab_musculoskeletal` 가드**:
   - [tag_routing_examples.json](../data/templates/insurance/tag_routing_examples.json) 신규 생성(일상 비유·부정 발화·동음이의어 소거·복합 청구·치과/한방+KCD 등 7종 Few-shot 예시).
   - [PolicyRuntimeModels.cs](../runtime/src/InterFacer.Core/Models/PolicyRuntimeModels.cs), [JsonPolicyRepository.cs](../runtime/src/InterFacer.Infrastructure/Storage/Json/JsonPolicyRepository.cs), [PromptBlockComposer.cs](../runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs), [stage1_analyzer.md](../data/prompts/stage1_analyzer.md), [stage1_fact_collection.md](../data/prompts/stage1_fact_collection.md)에 선택적 로딩 및 유효 메뉴 필터링 주입 연동.
   - [sheet_field_template.json](../data/templates/insurance/sheet_field_template.json) `field_rehab_musculoskeletal`에 `"requireActivatedFieldTag": true` 적용.

### 검증 및 결과
- **단위·회귀 테스트**: [MultiVersionOverlayTests.cs](../runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 회귀 테스트 4종 추가 → `dotnet build` **경고 0 / 오류 0**, `InterFacer.Core.Tests` **`70 / 70 PASS`**.
- **Fresh Swarm 타겟 블라인드 재검증 (`logs/testing log/v7_oob_llmtag/`)**:
  - `fix-oob` (**4/4 PASS**): Turn 2 `"맞아, 21년 3월 가입"` 입력 즉시 `OutOfCatalogRangeDetected` + 공시 범위(`2021-07-01 ~ 현재`) 밖 대기 안내 반환(Stage 2 미호출·반복 추궁 0회) → Turn 3 `"2024년 3월"` 정정 즉시 `2021-07 (Resolved)` 복귀 및 동일 턴 `FinalBriefing` 완결(`EarlyBriefingBlockedByCSharpGuard` **0회**, 유효 인용 4건).
  - `fix-llmtag` (**4/4 PASS**): `"다친 게 아니라 어느 날 갑자기 팔이 이상해서... 목디스크... 비급여 MRI... 따뜻한 찜질 물리치료만..."` 1턴 즉시 `FinalBriefing` 완결(`2025-04`), `ActivatedTags`에 `상해` **미포함**(동음이의어 오발화 0건), 도수치료·간병비·서류비 헛질문 **0회**.
- **바이너리 퍼블리시**: 기존 수동 CLI 창(PID `9588`)이 `runtime/dist/InterFacer.Cli.exe` 파일을 점유 중이어서 최신 단일 실행 파일을 `runtime/dist_latest/InterFacer.Cli.exe`(`appsettings.json` 동기화 완료)에 안전 퍼블리시 및 검증 완료.


---

## 2026-12-11 — 2단 복합 태깅 전환 (1차 C# 단순 매칭 후보 힌트 제안 → 2차 Stage 1 LLM 문맥 검수·확정)

### 작업 배경 및 설계 목적
- 순수 LLM 단독 태깅 전환으로 동음이의어·부정 발화 오발화는 해소되었으나, 복합 청구·희귀 약관어(`전동킥보드`, `제증명료`, `FIMS` 등)에서의 Recall 저하 및 `LexicalMatchBoost(+3)` 무력화 리스크가 존재.
- 기존 `KeywordTagMatcher` 단순 어휘 매칭을 **자동 ON이 아닌 '1차 후보 힌트 제안기'**로 재활용하고, **Stage 1 LLM이 `matchedTerm`과 원문 문맥을 대조해 최종 채택·기각하는 2단 복합 구조**로 개선(추가 LLM 호출 0회, 시스템 프롬프트 KV 캐시 불변).

### 구현 내용
1. **1차 후보 힌트 추출기**: [KeywordTagMatcher.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/KeywordTagMatcher.cs)에 `LexicalTagHint(TagId, MatchedTerm, IsKcdCode)` 레코드 및 기존 `IsTermMatched`/`TryMatchKcdPattern`을 재사용하는 `MatchUtteranceHints` 추가.
2. **동적 힌트 주입 및 확증 편향 방지 규칙**:
   - [PromptBlockComposer.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs) `BuildFactCollectionMessages` / `BuildStage1Messages` 하단 동적 User 메시지에 `[LEXICAL_CANDIDATE_HINTS]` 블록 선택적 첨부.
   - [stage1_fact_collection.md](file:///d:/PJ_IF/data/prompts/stage1_fact_collection.md), [stage1_analyzer.md](file:///d:/PJ_IF/data/prompts/stage1_analyzer.md)에 `matchedTerm` 대조 문맥 검수 원칙(긍정 특수어 채택 · 동음이의어/부정 발화 기각 · 비유 추가 선택) 명시.
3. **2단 검수 오케스트레이션 & `LexicalMatchBoost` 안전 복원**:
   - [TurnOrchestrator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs) Phase 1, Phase 1 승격, Phase 1 스윕, Phase 2 전 구간에 1차 후보 추출 → Stage 1 주입 → `ProposedHints / AcceptedHints / RejectedHints` 진단 기록 연동.
   - 오탐률 0% KCD 코드는 결정론 확정 유지, 일반 어휘는 `(1차 후보 힌트 ∩ LLM 최종 채택 태그)`에만 `LexicalMatchBoost(+3)` 안전 복원.

### 검증 및 결과
- **빌드 & 단위 테스트**: [MultiVersionOverlayTests.cs](file:///d:/PJ_IF/runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 회귀 테스트 2종 추가 → `dotnet build` **경고 0 / 오류 0**, `InterFacer.Core.Tests` **`72 / 72 PASS`**, [InterFacer.Cli.exe](file:///d:/PJ_IF/runtime/dist/InterFacer.Cli.exe) 퍼블리시 완료.
- **Fresh Swarm 블라인드 실전 검증 (`logs/testing log/v8_hybrid_hint/`)**:
  - `hyb-fp` (**4/4 PASS**): 1차 후보 8개 중 오탐·부정 힌트 3건(`상해[상해]`, `계약특칙[전동킥보드]`, `약제투여[주사]`)을 LLM이 **100% 기각**하고 힌트에 없던 `검사촬영`은 추가 선택 → 1턴 `FinalBriefing` 완결.
  - `hyb-recall` (**태깅·브리핑 핵심 PASS, `base::art13` 슬롯 경쟁 1건 관찰**): Turn 1 1차 후보(`입원`, `부대비진료비용[제증명료]`, `계약특칙[전동킥보드]`, `급여`, `비급여`, `상급병실[1인실]`, `상해`) 전량 채택(오탐 `외과처치[처치]` 기각), Turn 2 부정 발화 4건(`수술`, `도수치료`, `영양제`, `MRI`) **100% 기각** 및 `검사촬영[엑스레이]`만 채택. 상해 입원 급여(80%)/비급여(70%)·1인실 차액(50%, 일 10만원 한도)·제증명료 제외(`rider_nc::art4-injury-h3-5`) 모두 정확 안내. *(별도 관찰: 5중 복합 청구로 24슬롯이 고득점 조항으로 포화되면서 Layer1 단일 태그 9점인 `base::art13`이 슬롯 밖으로 밀림 — 태깅 이슈 아닌 점수/슬롯 배정 특성).*


---

## 2026-12-11 — 슬롯 엔진 고도화 (원문 문자 예산 기반 선별 + 잡음 조항 후순위화 + 세부 일치어 원문 직접 매칭 가점)

### 작업 배경
- `clauses.json`의 세세한 호(號) 입도(평균 91자, 최소 23자)를 유지하면서 기존 24개 고정 개수 컷으로 인해 짧은 `제4조` 면책 14개(합계 1,268자)가 슬롯 58%를 점유해 `base::art13`(1,457자) 등 핵심 조항을 밀어내는 병목을 구조적으로 해소.

### 구현 내용
1. **외부 설정화 (하드코딩 배제)**:
   - [AppSettingsOptions.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Options/AppSettingsOptions.cs), [CLI appsettings.json](file:///d:/PJ_IF/runtime/src/InterFacer.Cli/appsettings.json), [dist/appsettings.json](file:///d:/PJ_IF/runtime/dist/appsettings.json): `Engine.MaxActiveClausesCharBudget = 16000` 추가(`0`이면 기존 24개 개수 컷 하위 호환).
   - [PolicyRuntimeModels.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Models/PolicyRuntimeModels.cs), [normalization_rules.json](file:///d:/PJ_IF/data/templates/insurance/normalization_rules.json): `unmatchedLayer3ExclusionPenalty: 12`, `notApplicableFieldPenalty: 6`, `directTermInClauseBoost: 6`, `defaultMaxActiveClausesCharBudget: 16000` 추가.
   - [ConsultationSheetModels.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Models/ConsultationSheetModels.cs): LLM이 문맥 검증 후 채택한 세부 `matchedTerm`을 세션 간 유지하기 위한 `ConfirmedMatchedTerms` 추가.
2. **슬롯 선별 및 채점 보정**:
   - [ClauseActivationEngine.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs):
     - `MaxActiveClausesCharBudget > 0` 시 누적 원문 글자 수 예산(상한 `48개`) 기준 선별 적용.
     - `Layer 3` 미점화 면책 감점(`-12`), 연결 `requiredFieldIds` 전원 `NotApplicable` 조항 감점(`-6`, `Filled`는 보존), 상위 범용 `tagId`를 제외한 세부 `ConfirmedMatchedTerms`의 조항 원문 직접 매칭 가점(`+6`) 구현.
   - [TurnOrchestrator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs): Phase 1 승격·스윕·Phase 2에서 LLM 채택 `MatchedTerm` 전달 및 진단 로그 `ActiveChars`·`ConfirmedMatchedTerms` 메트릭 기록.

### 검증 및 결과
- **빌드·단위 테스트·배포**: [MultiVersionOverlayTests.cs](file:///d:/PJ_IF/runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 회귀 테스트 3종 추가 → `dotnet build` **경고 0 / 오류 0**, `InterFacer.Core.Tests` **`75 / 75 PASS`**, [InterFacer.Cli.exe](file:///d:/PJ_IF/runtime/dist/InterFacer.Cli.exe) 퍼블리시 완료.
- **Fresh Swarm 타겟 블라인드 재검증 (`logs/testing log/v9_char_budget/`)**:
  - `hyb-fp-re` (**4/4 PASS**): `ActiveChars: 13,745`, `ConfirmedMatchedTerms: 물리치료, MRI`, 오탐·부정 힌트 3건(`상해`, `계약특칙`, `약제투여`) 100% 기각, 1턴 `FinalBriefing`, 헛질문 0회.
  - `hyb-recall-re` (**슬롯 활성화·핵심 3항목 PASS / Stage 2 브리핑 주목도 1건 관찰**): `ActiveChars: 15,990` (36개 조항 ON), `ConfirmedMatchedTerms: 제증명료, 전동킥보드, 1인실` → 기존에 밀렸던 **`base::art13(Procedure:15)`가 `ActiveClauses`에 정상 활성화 성공**. 급여 80% / 비급여 70% / 1인실 50%(일 10만원 한도) / 제증명료 보상 제외 모두 정확 안내. *(관찰: `base::art13`이 `[SOURCE_CLAUSES]` 36개 중 말미 `Procedure`에 배치되고 연결 `issuePatternIds`/`requiredFieldIds`가 없어 Stage 2가 브리핑 본문 인용을 생략함 — 슬롯 탈락 문제는 완전 해소, 후속 과제는 Stage 2 주목도/이슈 연결).*


---

## 2026-12-11 — Round 9 (`v10_matrix_combo`) 케이스 매트릭스 신규 조합 6종 블라인드 검증 완료 (`M01 ~ M06`)
- [round9_v10_matrix_combo_report.md](../testing/round9_v10_matrix_combo_report.md) 및 `logs/testing log/v10_matrix_combo/` 아카이브(6건 × 3종 = 18개 파일):
  - **핵심 합격 지표**: 버전·세대 라우팅 **`6 / 6 (100%)`**, 2단 복합 태깅 Precision/Recall **`6 / 6 (100%)`**(부정·동음이의 힌트 `건강보험적용`, `간병비`, `미용`, `비중증`, `상해[이상해서]`, `입원` 전원 기각 + `신의료첨단재생`/`계약특칙` LLM 자체 추가), 가드레일 환각 차단 **`0건`**(유효 인용 24/24), `EarlyBriefingBlockedByCSharpGuard` **`0회`**, 독립 판단(Ground Truth) 결론 일치 **`6 / 6 (100%)`**(완전 PASS 4건 `M01/M02/M03/M05` + 미세 관찰 WARN 2건 `M04/M06`, 평균 1.83턴).
  - **신규 기능 실전 입증**: `M05`(`2020-05` `OutOfCatalogRange` 공시 범위 밖 대기 안내 → `2025-10` 정정 즉시 `2025-04` 복귀 + 3항목 완벽 분리), `M02`/`M03`/`M05`/`M06`(문자 예산 `10.3k~18.0k자` 내 22~48개 조항 여유 활성화).


---

## 2026-12-11 — 역할별 3버킷 슬롯 보존 · 원문/탐색 경량 뷰 물리 분리(`ClauseContextProjector`) 및 `M04`/`M06` 정밀 보강

### 작업 배경
- 문자 예산 단일 풀 적용 후 복합 케이스(`M02`·`M03`·`M06`)에서 `AskQuestion` 탐색 턴에도 48개 조항 전문(최대 42.3k 토큰)이 과잉 투입되고, `hyb-recall`의 `base::art13`이 36번 말미에 묻히며, `M04`(4세대 비급여 주사료 3대비급여 우선 분류)·`M06`(Turn 1 명시적 모름 수용 및 `base::art33` 원문 인용) 보강 수요가 확인됨.

### 구현 내용
1. **역할별 3버킷 최소 보장 예산 + 잔여 공유 (`ClauseActivationEngine`)**:
   - [AppSettingsOptions.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Options/AppSettingsOptions.cs) (`SlotBucketBudgetsSettings`: 보장 `6500` / 면책 `5500` / 절차 `2000`, `EnableBucketedSlotSelection`, `EnableExplorationOutlineMode`, `ExplorationOutlinePreviewChars: 100`) 및 [CLI/dist appsettings.json](file:///d:/PJ_IF/runtime/dist/appsettings.json) 외부화.
   - [ClauseActivationEngine.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs) `SelectBucketedByCharBudget` 구현(예외·면책 및 특칙·절차 영역 독립 보존 + 미사용 잔여 공유 + `sheet.RequestedClauseIds` 최우선 보호).
2. **원문 ↔ 내부 탐색·질문 뷰 물리 분리 (`ClauseContextProjector`)**:
   - [ClauseContextProjector.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ClauseContextProjector.cs) 신규 SRP 모듈 생성 및 [PromptBlockComposer.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs) · [TurnOrchestrator.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs) · [ConsultationSheetModels.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Models/ConsultationSheetModels.cs) · [PipelineDtoModels.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Models/PipelineDtoModels.cs) 연동.
   - `AskQuestion`/`ResolveConflict`: `[EXPLORATION_FOCUS_CLAUSES]`(핵심 선별 원문) + `[EXPLORATION_CLAUSE_INDEX]`(나머지 경량 목차) + `requestedClauseIds` 핸드오프.
   - `FinalBriefing`: DB 무변형 전문을 `[1-A. 보장·정의·한도]` / `[1-B. 면책·예외 단서]` / `[1-C. 계약 특칙·절차]` 3개 물리 섹션으로 분리.
3. **프롬프트 보강 (`M04` · `M06` · `1-C` 연계)**:
   - [00_common_rules.md](file:///d:/PJ_IF/data/prompts/stage2/00_common_rules.md), [mode_questionize.md](file:///d:/PJ_IF/data/prompts/stage2/mode_questionize.md)(`RequireVersion=false`/`Ambiguous` 가입시기 재질문 금지 + `requestedClauseIds`), [mode_final_briefing.md](file:///d:/PJ_IF/data/prompts/stage2/mode_final_briefing.md)(특칙 우선 적용 원칙 + `[1-C]`/`base::art33` 본문 반영 및 인용 필수), [stage1_fact_collection.md](file:///d:/PJ_IF/data/prompts/stage1_fact_collection.md), [stage1_analyzer.md](file:///d:/PJ_IF/data/prompts/stage1_analyzer.md)(명시적 특약 모름 수용).
4. **아키텍처 문서 최신화**: [architecture.md](file:///d:/PJ_IF/docs/architecture.md) 4.3절에 2단 복합 태깅·3버킷 슬롯·`ClauseContextProjector` 분리 구조 반영.

### 검증 및 결과
- **빌드·단위 테스트·배포**: [MultiVersionOverlayTests.cs](file:///d:/PJ_IF/runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs) 회귀 테스트 3종 추가 → `dotnet build` **경고 0 / 오류 0**, `InterFacer.Core.Tests` **`78 / 78 PASS`**, [InterFacer.Cli.exe](file:///d:/PJ_IF/runtime/dist/InterFacer.Cli.exe) 퍼블리시 완료.
- **Fresh Swarm 타겟 블라인드 재검증 3건 (`logs/testing log/v11_tiered_bucket/`, `3 / 3 PASS`)**:
  - **`hyb-recall-re2` (PASS)**: `[1-C]` 분리로 5중 복합 청구에서도 **`base::art13`(계약 후 알릴 의무) 본문 상세 안내 + DB 원문 전문 인용** 완결 (`AskQuestion` 23.7k vs `FinalBriefing` 33.1k 토큰, **-28.4% 경량화**).
  - **`m04-re` (PASS)**: 4세대 **3대비급여 주사료(`rider_nc::art3-three_major-1`, `art3-three_major-2`) 연 250만원·50회 한도 & 3만 vs 30% 공제** 정확 안내 (`AskQuestion` `31,478 → 22,867 토큰`, **-27.4% 절감**).
  - **`m06-re` (PASS)**: 가입시기 재질문 **0회**, **`base::art33`(다수보험 비례분담) 본문 안내 + 5세대/4세대 원문 인용** 모두 완결 (`AskQuestion` Turn 1 `42,319 → 31,271 토큰`, **-26.1% 절감**, `3,296ms → 2,449ms`).



---

## 2026-12-11 — 체크포인트 일괄 정리 (컴파일러 · `architecture.md` 동기화 및 1페이지 핵심 구조 지도 `quick_map.md` 신설)

### 작업 배경 및 목적
- 다중버전(`Flat Anchor + Delta`) · `OutOfCatalogRange` · 2단 복합 태깅 · 문자 예산 + 3버킷 슬롯 · `ClauseContextProjector`까지 누적된 런타임 고도화 구조를 **컨트랙트 컴파일러(`InterFacer.Normalizer`)와 설계 문서(`docs/architecture.md`)에 1:1 정렬**하고, 작업 공백 뒤에도 3분 안에 전체 구조를 복기할 수 있는 **1페이지 핵심 구조 지도(`docs/quick_map.md`)**를 신설하여 안정적인 중간 체크포인트 확립.

### 주요 변경 내역
1. **컨트랙트 컴파일러(`compiler/`) 런타임 최신 스키마 동기화**:
   - [NormalizerOptions.cs](../compiler/src/InterFacer.Normalizer/Options/NormalizerOptions.cs): `ScoringConfig`에 런타임 최신 4종 파라미터(`DefaultMaxActiveClausesCharBudget: 16000`, `UnmatchedLayer3ExclusionPenalty: 12`, `NotApplicableFieldPenalty: 6`, `DirectTermInClauseBoost: 6`, `Layer3Weight: 16`) 동기화.
   - [DomainModels.cs](../compiler/src/InterFacer.Normalizer/Models/DomainModels.cs), [Program.cs](../compiler/src/InterFacer.Normalizer/Program.cs), [PolicyPackageValidator.cs](../compiler/src/InterFacer.Normalizer/Validation/PolicyPackageValidator.cs): 8번째 도메인 공통 템플릿 `tag_routing_examples.json` 모델·선택 로더·`selectedTagIds` 마스터 태그 외래 참조 무결성 검증 추가.
   - [tag_routing_examples.json (스켈레톤)](../compiler/examples/_skeletons/templates/__domain_id__/tag_routing_examples.json) 신설 및 [normalization_rules.json (스켈레톤)](../compiler/examples/_skeletons/templates/__domain_id__/normalization_rules.json) 최신 필드(`requireAnyTagWhenFieldFilled`, `tagAxisPriority`, 신규 `scoring` 4종) 동기화.
   - [COMPILE_PROMPT.md](../compiler/COMPILE_PROMPT.md): 도메인 공통 템플릿 7종 → **8종**(`tag_routing_examples.json` 포함) 및 최신 도메인 제어 메타데이터 반영.
2. **아키텍처 명세서([architecture.md](architecture.md)) 최신화**:
   - 2.2절(실제 `runtime/` · `compiler/` 폴더 트리, `ClauseContextProjector.cs`, `out_of_catalog_range.txt`, `tag_routing_examples.json`, `docs/quick_map.md`), 3.1절(템플릿 8종 + Flat Anchor/Delta 트리), 3.5절(`ConsultationSheet` 신규 필드 4종), 5.1절(2단 하이브리드 부정·오인 발화, `OutOfCatalogRange`, `MaxVersionQuestionTurns`), 6.1절(`appsettings.json` 현행 `Engine`/`Diagnostics` 전체 키) 일괄 정렬.
3. **1페이지 핵심 구조 지도([quick_map.md](quick_map.md)) 신설**:
   - 5단계 한 턴 흐름도(Mermaid), 핵심 7개 C# 파일 역할표, `appsettings.json`·템플릿 8종·프롬프트·Flat Anchor+Delta 치트시트, 증상별 트러블슈팅 지도(8종), 복붙 실행 명령어 3종 수록.

### 검증 결과
- `dotnet build InterFacer.sln -m:1 --disable-build-servers`: 전 프로젝트(`InterFacer.Normalizer` 포함 6개 프로젝트) **경고 0개 / 오류 0개**.
- `dotnet test InterFacer.sln --no-build`: **`78 / 78 PASS (100%)`** (런타임 코드·배포 바이너리 변경 없음).



---

## 2026-12-13 — Round 10 (`v12_benchmark_40`) 40건 대규모 블라인드 벤치마크 완료 (Freeze 기준선 확립)

### 작업 배경 및 방법론
- `v11` 체크포인트 빌드(`runtime/dist/InterFacer.Cli.exe`, 단위 테스트 `78/78 PASS`, 코드 Freeze)를 대상으로 기존 회귀(G1 12건) · `v11` 신규 구조 스트레스(G2 8건) · 미탐험 약관 사각지대(G3 12건) · 극한 사용자 UX(G4 8건) 등 **비중복 40개 시나리오(`B01 ~ B40`)** 대규모 블라인드 검증을 수행.
- 코디네이터 `Gemini 4 Neon (High)` / Fresh 블라인드 워커 40기 `Gemini 4 Neon (Medium)` (8 Wave × 5건, 5초 시차 실행)로 전수 완주 후 자동 지표 집계 + Ground Truth 1:1 채점 완료.

### 산출물
- 케이스 스위트 및 정답지: [round10_v12_40case_suite.md](../testing/round10_v12_40case_suite.md)
- 종합 성적표 및 약점 히트맵: [round10_v12_40case_report.md](../testing/round10_v12_40case_report.md)
- 40건 × 4종 아카이브(`160 / 160` 파일): `logs/testing log/v12_benchmark_40/` (`b01` ~ `b40`)

### 핵심 결과 요약
- **L0 버전·세대 라우팅**: **`40 / 40 (100.0%)`** / **Guardrail 환각 차단**: **`0 / 40`** / **크래시·예외**: **`0건`**
- **Ground Truth 종합 판정**: **`34 PASS (85.0%)` / `4 WARN (10.0%)` / `2 FAIL (5.0%)`** — 핵심 보장·면책 방향 일치 **`38 / 40 (95.0%)`**
  - G1 회귀 `10P / 1W / 1F`, G2 v11 스트레스 `7P / 1W / 0F`, G3 미탐험 사각지대 `10P / 1W / 1F`, G4 극한 UX `7P / 1W / 0F`.
- **성능·토큰**: 평균 **`1.60 턴`**, 평균 응답 **`6.75초`**, Stage 2 입력 토큰 탐색 **`21,992 tok (2.00s)`** vs 최종 **`26,652 tok (2.68s)`** (**-17.5% 토큰 / -25.4% 지연**).
- **발굴된 4대 후속 개선 후보 (Freeze 유지, 별도 수정 판단 대기)**:
  1. **[P0 엔진 / `B11`]**: `U-Resume` 세대 전환 시 이전 5세대 `proviso::*` 및 직전 브리핑 이력 잔존으로 4세대 원문과 모순 오판(`B37` 대조로 원인 특정).
  2. **[P1 프롬프트 / `B28`]**: 5세대 특약2 비급여 주사료 면책(`art4-injury-3-15`) 원문 첨부 후 4세대식 기억으로 오판.
  3. **[P1 4세대 원문 / `B04`·`B32`·`B12`]**: 4세대 `art3-three_major-1` `<표1>` 깨짐, `<붙임1>` 6시간 입원 정의 미인용, `art4-disease-h3-7` 7호·8호 병합.
  4. **[P2 프롬프트 / `B17`·`B38`]**: '프롤로 주사' 증식치료/주사료 한도 혼용, 상급병실료 차액 산식 오계산.



---

## 2026-12-13 — Round 10 40건 벤치마크 발굴 결함 4묶음 일괄 교정 · 4세대 재컴파일 · 9건 블라인드 재검증 완료 (`9/9 PASS`)

### 수정 내역 (전 항목 원인별 최소·정공법 교정)
1. **[P0 엔진] `U-Resume` 버전/세대 전환 시 구버전 `proviso::*` 및 종속 마커 초기화 (`B11`)**:
   - [EngineModels.cs](../runtime/src/InterFacer.Core/Models/EngineModels.cs), [PromptBlockComposer.cs](../runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs), [TurnOrchestrator.cs](../runtime/src/InterFacer.Core/Engine/TurnOrchestrator.cs): `ResetVersionBoundSheetState()` 신설(버전 변경 시 구 `proviso::*` 제거, `TriggersExclusion`/`ShortCircuitExcluded`/`DetectedIssues`/`ActivatedClauseIds`/`RequestedClauseIds` 초기화, 신버전 평가용 `scopeLockedFieldIds` 개방, `[VERSION_SWITCH_RE_EVALUATE]` Recency 안내 주입).
   - [MultiVersionOverlayTests.cs](../runtime/tests/InterFacer.Core.Tests/MultiVersionOverlayTests.cs): `VersionSwitch_5thTo4th_ResetsStaleProvisoAndExclusionMarkers_PreventingB11CarryOver` 회귀 테스트 추가.
2. **[P1 4세대 원문] 4세대 3개 버전(`2021-07` · `2025-04` · `2026-01`) 원문 3종 대칭 교정 및 재컴파일 (`B04` · `B32` · `B12`)**:
   - `compiler/sources/kb_personal_silson_{202107,202504,202601}_source.json`: ① `rider_nc::art3-three_major-1` `<표1>` GFM 파이프 표(`V5b`) 정비, ② `base::appendix1-definitions`(2,838자 단일 덩어리) → 5세대와 동일한 7개 `base::att1-*` 블록(`base::att1-admission` 포함, `V5a`) 분리(`2026-01` `"노동절"` 원문 보존), ③ `rider_nc::art4-disease-h3-7`(HIV) / `h3-8`(외국 의료기관) 분리.
   - `InterFacer.Normalizer` 3버전 재컴파일 전원 `ExitCode: 0` (`195/195` 무변형, `2026-01` Flat Delta `modified:7` 100% 복원, `product_manifest.json` 4버전 스케줄 보존).
   - **단위 테스트 포착 보너스 교정**: [ClauseActivationEngine.cs](../runtime/src/InterFacer.Core/Engine/ClauseActivationEngine.cs) `SelectBucketedByCharBudget` Pass A 배정 순서를 `CoverageAndLimit → ProcedureAndSpecial → Exclusion`으로 교정하고 `ApplySafetyCap`에 3-버킷 선배정(`floorReservedIds`) 우선 보호 추가(짧은 면책 35+개가 `hardCap=48`을 선점해 `ProcedureAndSpecial` 버킷을 굶기는 숨은 결함 영구 차단).
3. **[P1·P2 템플릿 & Stage 2 프롬프트] 5세대 특약2 주사료 면책 · 프롤로 증식치료 분류 · 상급병실료 차액 산식 (`B28` · `B17` · `B38`)**:
   - [master_issue_template.json](../data/templates/insurance/master_issue_template.json), [sheet_field_template.json](../data/templates/insurance/sheet_field_template.json), [mode_final_briefing.md](../data/prompts/stage2/mode_final_briefing.md): 5세대 특약2 주사치료 독립 면책 호 대조(`triggersExclusion` 마킹 포함), 프롤로 주사=`field_rehab_musculoskeletal`(증식치료 연 350만/50회), 상급병실료 차액 `min(차액×50%, 총입원일수×10만원)` 규칙 반영.

### 검증 결과
- **빌드 · 자동 테스트 · 배포**: `dotnet build` **경고 0 / 오류 0**, `InterFacer.Core.Tests` **`79 / 79 PASS (100%)`**, `runtime/dist/InterFacer.Cli.exe` 퍼블리시 완료.
- **Fresh 블라인드 재검증 (`logs/testing log/v12_fix_verify/`)**: 타겟 7건(`v-b11`, `v-b28-r2`, `v-b04`, `v-b32`, `v-b12`, `v-b17-r2`, `v-b38`) + 부작용 대조군 2건(`v-b16-r2`, `v-b37`) = **`9 / 9 전원 PASS (100%)`** ([round10_v12_40case_report.md](../testing/round10_v12_40case_report.md) 섹션 3 반영).

---

## 2026-12-17 — 웹서비스화 1차 기반 구축 (`InterFacer.Api` 백엔드 호스트 + 디자인 교체 친화적 `web/` 프론트 뼈대)

### 작업 배경 및 목적
- [Orchestrate.md](../Orchestrate.md) 설계안을 기반으로 기존 코어 엔진·데이터(`InterFacer.Core`, `InterFacer.Infrastructure`, `data/`, `compiler/`)를 **1줄도 수정하지 않고(Zero Engine Regression)** ASP.NET Core Web API 호스트와 SPA 프론트엔드 뼈대를 구축.
- 프론트엔드 디자인 초안 피드백·수정 기간 동안에도 바로 동작 확인이 가능하고, 디자인 확정 시 **스타일 토큰(`tokens.css`)과 프레젠테이션 컴포넌트만 교체해 즉시 반영**할 수 있도록 로직/통신 계층과 뷰 계층을 완전히 분리.

### 주요 변경 내역
1. **백엔드 Web API 호스트 (`runtime/src/InterFacer.Api`, `net11.0` → 기존 `net8.0` 코어·인프라 참조)**:
   - [ApiBootstrapExtensions.cs](../runtime/src/InterFacer.Api/Bootstrap/ApiBootstrapExtensions.cs), [Program.cs](../runtime/src/InterFacer.Api/Program.cs): 무상태 인프라 Singleton 등록 + Per-Turn `TurnOrchestrator` 생성 구조, CORS 및 선택적 정적 파일(`WebApi:StaticFilesRoot`) 외부 설정 연동.
   - [SessionExecutionLock.cs](../runtime/src/InterFacer.Api/Services/SessionExecutionLock.cs): `ConcurrentDictionary<string, SemaphoreSlim>` 기반 동일 `sessionId` 동시 턴/삭제 직렬화 락.
   - [TurnDtoMapper.cs](../runtime/src/InterFacer.Api/Services/TurnDtoMapper.cs): CLI 문자열 파싱 없이 `ConsultationSheet` + `IPolicyRepository` + `CrossVersionClauseComparer`로부터 본문 마크다운, DB 무변형 `CitedClauses`, `Ambiguous` 세대 비교 `VersionDiffCaveat`, `Disclaimer`, `SheetSnapshot` 구조화 JSON 투영.
   - [HealthEndpoints.cs](../runtime/src/InterFacer.Api/Endpoints/HealthEndpoints.cs), [ContractEndpoints.cs](../runtime/src/InterFacer.Api/Endpoints/ContractEndpoints.cs), [SessionEndpoints.cs](../runtime/src/InterFacer.Api/Endpoints/SessionEndpoints.cs), [TurnEndpoints.cs](../runtime/src/InterFacer.Api/Endpoints/TurnEndpoints.cs): 7개 REST + Channel 기반 SSE(`/api/sessions/{id}/turns/stream`) 엔드포인트 구현.
   - [appsettings.json](../runtime/src/InterFacer.Api/appsettings.json): `BaseUrl`/`ModelName`/`ApiKey` 공란 기본값 원칙 + `appsettings.Local.json` 자동 딥 머지 + `WebApi` 옵션 외부화.
2. **백엔드 통합·단위 테스트 (`runtime/tests/InterFacer.Api.Tests`)**:
   - [WebApiEndpointsTests.cs](../runtime/tests/InterFacer.Api.Tests/WebApiEndpointsTests.cs): Kestrel 인프로세스 실 HTTP/SSE 통합 검증 (Health/Contracts 동적 메타, 세션 CRUD, 입력 검증/이력 복원, SSE `progress`/`result` 스트리밍, 동일 세션 동시 요청 직렬화 락).
   - [TurnDtoMapperTests.cs](../runtime/tests/InterFacer.Api.Tests/TurnDtoMapperTests.cs): `Ambiguous` `FinalBriefing` 시 DB 무변형 원문·`CrossVersionClauseComparer` 세대 비교·면책 고지 투영 검증.
3. **디자인 교체 친화적 프론트엔드 뼈대 (`web/`, React 19 + Vite 6 + TypeScript + Tailwind CSS v4)**:
   - **디자인 토큰 및 외부 설정**: [tokens.css](../web/src/styles/tokens.css), [index.css](../web/src/styles/index.css), [.env.example](../web/.env.example), [env.ts](../web/src/config/env.ts), [quickPrompts.ts](../web/src/config/quickPrompts.ts).
   - **로직·통신 계층 (디자인 독립)**: [consultation.ts](../web/src/types/consultation.ts), [consultationApi.ts](../web/src/api/consultationApi.ts), [httpConsultationApi.ts](../web/src/api/httpConsultationApi.ts) (`fetch` + `ReadableStream` POST SSE 파서), [mockConsultationApi.ts](../web/src/api/mockConsultationApi.ts) (백엔드/LLM 없이 전 상태를 미리 보는 Mock 프리뷰 어댑터), [useContracts.ts](../web/src/hooks/useContracts.ts), [useSessions.ts](../web/src/hooks/useSessions.ts), [useConsultation.ts](../web/src/hooks/useConsultation.ts).
   - **모듈형 기본 UI 컴포넌트**: `components/layout/` (`AppShell`, `TopBar`, `Sidebar`), `components/chat/` (`OpeningEmptyState`, `MessageList`, `ChatComposer`, `ProgressBanner`, `OutOfRangeBanner`), `components/briefing/` (`BriefingMarkdown`, `CitedClausesAccordion`, `VersionDiffCompareCard`, `DisclaimerFooter`), `components/sheet/` (`LiveSheetPanel`), [ConsultationPage.tsx](../web/src/pages/ConsultationPage.tsx).
4. **솔루션 및 저장소 정비**: [InterFacer.sln](../InterFacer.sln)에 `InterFacer.Api`, `InterFacer.Api.Tests` 편입 및 루트 [.gitignore](../.gitignore) 신설.

### 검증 결과
- `dotnet build d:\PJ_IF\InterFacer.sln -m:1 --disable-build-servers`: 전 8개 프로젝트 **경고 0 / 오류 0**.
- `dotnet test d:\PJ_IF\InterFacer.sln --no-build`: `InterFacer.Core.Tests` **`79 / 79 PASS`** 유지 + `InterFacer.Api.Tests` **`6 / 6 PASS`**.
- `web/`: `tsc --noEmit && vite build` **오류 0** (프로덕션 번들 빌드 성공).

---

## 2026-12-17 — 초기 화면 테스트용 빠른 시작 예시(Quick Prompts) 제거

### 변경 내역
- [OpeningEmptyState.tsx](../web/src/components/chat/OpeningEmptyState.tsx), [ConsultationPage.tsx](../web/src/pages/ConsultationPage.tsx): LLM 혼선 방지를 위해 테스트용 '빠른 시작 예시' 칩 UI 및 `onSelectPrompt` 연결 제거.
- `web/src/config/quickPrompts.ts` 삭제.
- 검증: `web/` `tsc --noEmit && vite build` 오류 0 확인.

---

## 2026-12-17 — 프론트엔드 시각디자인 시안 v1·v2 전면 반영 (웜 아이보리 단일 컬럼 + 항목별 `ⓘ` 인라인 근거 원문)

### 작업 배경 및 목적
- [design_draft_v1.md](../design_draft_v1.md) 및 [design_draft_v2.md](../design_draft_v2.md) 시안을 기존 로직(`api/`, `hooks/`, `types/`) 및 코어 엔진(`InterFacer.Core`) **무수정(Zero Engine Regression)** 상태로 프론트엔드 UI·토큰 계층에 전면 반영.

### 주요 변경 내역
1. **디자인 토큰 및 타이포 ([tokens.css](../web/src/styles/tokens.css), [index.css](../web/src/styles/index.css))**:
   - 따뜻한 아이보리(`#FAF8F4`) · 순백 카드(`#FFFFFF`, `24px` 라운드) · 샌드 베이지 사용자 말풍선(`#EFEBE1`) · 파스텔 세이지(`보상 대상 명시`) · 웜 허니(`조건 확인 필요`) · 소프트 스톤(`보상 제외 명시`) · 웜 차콜(`#2E2A27`) 팔레트 및 하단 원문 이동 하이라이트 애니메이션 적용.
2. **단일 컬럼 집중형 레이아웃 & 미니멀 헤더 ([AppShell.tsx](../web/src/components/layout/AppShell.tsx), [TopBar.tsx](../web/src/components/layout/TopBar.tsx), [Sidebar.tsx](../web/src/components/layout/Sidebar.tsx), [LiveSheetPanel.tsx](../web/src/components/sheet/LiveSheetPanel.tsx))**:
   - 상단 헤더를 `≡` + InterFacer 브리지 SVG 로고 / `● 매칭 상품명` 알약 배지 + `새 상담` 버튼으로 미니멀화.
   - 최근 상담 목록, 동적 지원 약관, 진단용 `라이브 상담 시트` 토글 및 `Live API / Mock 프리뷰` 전환은 좌측 `≡` 슬라이드 드로어 내부로 수납.
3. **최종 브리핑 v2 3축 카드 & 항목별 `ⓘ` 인라인 근거 원문**:
   - [briefingParser.ts](../web/src/utils/briefingParser.ts): 코어 무수정 상태로 `bodyMarkdown` + `citedClauses` + `sheetSnapshot`을 3축(요약 · 조건 분기 · 서류 체크포인트)과 항목별 최유사 원문 조항으로 구조화(세부 마크다운 폴백·전문 펼침 포함).
   - [InlineClauseInfoItem.tsx](../web/src/components/briefing/InlineClauseInfoItem.tsx): `ⓘ` 3상태(기본 웜 토프 `#B5ADA3` → 호버 크림 앰버 행 하이라이트 → 클릭 웜 차콜 솔리드 + 박스 내 세로 인용선 핵심 1줄 + `원문 전체 보기 ↓`).
   - [FinalBriefingReport.tsx](../web/src/components/briefing/FinalBriefingReport.tsx), [CitedClausesAccordion.tsx](../web/src/components/briefing/CitedClausesAccordion.tsx), [VersionDiffCompareCard.tsx](../web/src/components/briefing/VersionDiffCompareCard.tsx), [DisclaimerFooter.tsx](../web/src/components/briefing/DisclaimerFooter.tsx): `원문 전체 보기 ↓` 클릭 시 하단 접이식 원문 바 자동 오픈·스크롤·하이라이트 연동.
4. **상담 채팅 & 캡슐 입력창 ([OpeningEmptyState.tsx](../web/src/components/chat/OpeningEmptyState.tsx), [MessageList.tsx](../web/src/components/chat/MessageList.tsx), [ChatComposer.tsx](../web/src/components/chat/ChatComposer.tsx), [ConsultationPage.tsx](../web/src/pages/ConsultationPage.tsx), [mockConsultationApi.ts](../web/src/api/mockConsultationApi.ts))**:
   - 탐색 질문 카드 하단 `잘 모르겠어요 (건너뛰기)` 점선 아이보리 칩 배치, 하단 플로팅 캡슐 입력창 + 원형 `↑` 버튼 + 안심 문구 반영, 시안 v2 데모(비타민 수액·먹는 약) Mock 시나리오 보강.

### 검증 결과
- `web/`: `tsc --noEmit && vite build` **오류 0** (번들 빌드 성공, 코어/백엔드 무변경).

---

## 2026-12-17 — Mock 프리뷰 제거 · 실 LLM 백엔드 연동 구성 · 마크다운/브리핑 UI 버그 2건 수정

### 변경 내역
1. **로컬 실 LLM 연결 설정**:
   - `runtime/src/InterFacer.Api/appsettings.Local.json` (Git 비추적) 생성하여 CLI와 동일한 LLM 연결 설정 적용.
   - [InterFacer.Api.csproj](../runtime/src/InterFacer.Api/InterFacer.Api.csproj): `appsettings.Local.json`을 `Content Include` → `Content Update`로 교정하여 `Microsoft.NET.Sdk.Web` 중복 항목 오류(`NETSDK1022`) 방지 및 출력 폴더 자동 복사 보장.
2. **Mock 프리뷰 모드 완전 제거**:
   - `web/src/api/mockConsultationApi.ts` 삭제 및 [consultationApi.ts](../web/src/api/consultationApi.ts), [httpConsultationApi.ts](../web/src/api/httpConsultationApi.ts), [env.ts](../web/src/config/env.ts), [.env.example](../web/.env.example), [TopBar.tsx](../web/src/components/layout/TopBar.tsx), [Sidebar.tsx](../web/src/components/layout/Sidebar.tsx), [OpeningEmptyState.tsx](../web/src/components/chat/OpeningEmptyState.tsx), [ConsultationPage.tsx](../web/src/pages/ConsultationPage.tsx)에서 Mock 분기 전부 제거(항상 실 `HttpConsultationApi` 연동).
3. **UI 버그 2건 수정**:
   - [BriefingMarkdown.tsx](../web/src/components/briefing/BriefingMarkdown.tsx): CommonMark 규격상 `**통원(외래)**이었나요`처럼 문장부호·한글 조사가 `**`와 맞닿아 굵게가 깨지는 현상 전처리 보정.
   - [briefingParser.ts](../web/src/utils/briefingParser.ts): 축 1 도입 문장만 헤드라인으로 사용하여 첫 번째 항목과 문장이 중복되는 현상 제거 및 구분자 없는 문장의 40자 강제 말줄임·중복 출력 해소.

### 검증 결과
- `dotnet build d:\PJ_IF\InterFacer.sln -m:1 --disable-build-servers`: 전 8개 프로젝트 **경고 0 / 오류 0** 및 `appsettings.Local.json` 출력 복사 확인.
- `dotnet test d:\PJ_IF\InterFacer.sln --no-build`: `InterFacer.Core.Tests` **`79 / 79 PASS`** + `InterFacer.Api.Tests` **`6 / 6 PASS`**.
- `web/`: `tsc --noEmit && vite build` **오류 0**.

---

## 2026-12-17 — 웹 로컬 통합 실행 스크립트(`start_web.ps1`, `start_web.bat`) 추가

### 변경 내역
- [start_web.ps1](../start_web.ps1): `InterFacer.Api` 새 창 실행 → `/api/health` 응답 대기(초기 프록시 `ECONNREFUSED` 방지) → `web/` Vite 개발 서버 새 창 실행(브라우저 자동 열기 제외, UTF-8 BOM + 파라미터 외부화).
- [start_web.bat](../start_web.bat): 탐색기 더블클릭 실행용 래퍼 배치 파일.
- [docs/quick_map.md](quick_map.md): 원클릭 실행 명령어 추가 및 구 Mock 안내 문구 정비.
- 검증: PowerShell AST 파서 구문 오류 0건 확인.
