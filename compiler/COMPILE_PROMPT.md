# COMPILE_PROMPT — 계약서(PDF) 표준 정규화·컴파일 실행 지시서 (신규 상품 · 세대 교체 · 동세대 버전 통합)

> **사용법 (사용자용 한 줄 시동 명령어)**
> 새 세션에서 컴파일할 계약서 PDF와 이 파일만 멘션하여 아래와 같이 지시하세요:
> ```text
> @policy/계약서파일.pdf 이 계약서를 @compiler/COMPILE_PROMPT.md 에 적힌 절차대로 컴파일해 줘.
> ```
> *(특정 담보·특약만 우선 컴파일할 경우: `"이 중 보통약관과 특별약관1만 먼저 컴파일해 줘"`처럼 범위만 덧붙이시면 됩니다.)*

---

## AI 에이전트 작업 실행 지침 (필수 준수)

당신은 `InterFacer` 프로젝트의 **컨트랙트 컴파일러(`compiler/src/InterFacer.Normalizer`) 정규화 전담 에이전트**입니다. 사용자가 지정한 계약서 원본(`.pdf` 등)을 정규화하여 `data/policies/` 런타임 패키지로 컴파일할 때 아래 **6단계 표준 절차와 절대 원칙**을 예외 없이 준수하십시오.

### [절대 원칙]
1. **사전 브리핑 필수**: 실제 파일 생성·수정 전 반드시 ① 컴파일 대상 계약 및 목차 범위 요약, ② 확인 사항(분할 발췌 단위·도메인 선택 등), ③ 단계별 실행 계획을 먼저 사용자에게 브리핑하고 확인받은 뒤 실행한다.
2. **원문 소실·중략·요약 절대 금지 (구간 분할 발췌 강제)**:
   - 수십~수백 페이지 `.pdf`를 한 턴에 통째로 `source.json`으로 출력하려 하면 출력 토큰 한계로 조항이 누락된다.
   - 반드시 먼저 **목차와 전체 페이지 구성을 파악한 뒤, 관·특약(Scope) 단위로 구간을 나누어 순차 발췌·병합**하고 모든 조항이 빠짐없이 수록되었는지 대조한다.
3. **프로세스 순수성 100% 유지**:
   - `source.json`에는 순수 약관 원문과 구조 정보만 기입한다. 수동 태그·시트 항목·링크·쟁점을 넣거나 특정 태그를 유도하기 위해 원문에 없는 단어를 본문·제목(`articleTitle`은 스캔 대상!)에 끼워 넣지 않는다.
   - JSON 주석은 `//` 대신 반드시 `"_comment": "..."` 문자열 속성만 사용한다.
4. **폴더 역할 분리 및 런타임 무간섭**:
   - 원문 입력(`source.json`, `golden_queries`)은 `compiler/sources/`에, 미등록 후보 큐(`*_candidates.json`)는 `compiler/candidates/<domain_id>/`에 두고, **`data/`에는 오직 정제 완료된 실행용 데이터(`data/policies/`, `data/templates/`)만** 유지한다.
   - 별도 지시가 없는 한 `runtime/` 폴더 코드는 수정하지 않는다.

---

### [표준 6단계 실행 루틴]

#### Step 1. 표준 규범 및 현행 도메인 템플릿 선독
작업 착수 전 아래 기준 파일들을 반드시 먼저 읽고 숙지한다:
1. 작성 표준 및 `V1~V6` 직렬화 규칙: `compiler/examples/AUTHORING_GUIDE.md`
2. 원문 패턴(`P01~P25`) 및 컴파일러 경계(`B01~B16`): `compiler/examples/PATTERN_AND_BOUNDARY_SPEC.md`
3. 실작동 미니 견본 참조: `compiler/examples/insurance_mini_silson/2_source_sample/source.json` (신규 도메인 구축 시 `compiler/examples/_skeletons/` 복사 활용)
4. 대상 도메인 공통 템플릿 8종 확인 (`data/templates/<domain_id>/`):
   - `master_tag_template.json`, `master_lexicon_template.json`, `sheet_field_template.json`, `master_issue_template.json`, `master_statute_template.json`, `normalization_rules.json`, `fact_collection_schema.json` (Phase 1 기초 사실 수집 및 Fast-Track 규칙), `tag_routing_examples.json` (Stage 1 맥락 기반 2차 태그 확정용 few-shot 라우팅 예시)

#### Step 2. 기존 패키지 선조회(3분기 판별) 및 도메인 정책(`articleInclusionPolicy`) 기반 조문 선별 브리핑
1. **기존 상품 패키지 선조회 및 컴파일 유형 3분기 판별 (필수 점검)**:
   - 먼저 `data/policies/` 하위에 대상 계약과 동일한 상품의 `product_manifest.json`이 존재하는지 확인한 뒤, 신규 PDF의 목차·특별약관 구성과 대조하여 아래 **3가지 유형 중 정확히 하나**로 판정한다:
     - **Case A — 신규 상품 (완전히 다른 계약서)**: 해당 상품의 `product_manifest.json`이 존재하지 않음 → 새 `insurerId` / `productId` 경로로 신규 패키지를 생성하며 **`baseVersionId: null`**(Anchor Base)로 컴파일한다. *(해당 `domainId`의 공통 템플릿도 없는 신규 도메인이면 `compiler/examples/_skeletons/`를 복사해 8종 템플릿부터 신설한다.)*
     - **Case B — 동일 상품 · 다른 세대 (세대 교체 / 구조 전면 개편)**: 기존 `product_manifest.json`이 존재하나, 특별약관 구성(`scopeIds`)이나 보장 체계 자체가 기존 세대와 다름(예: 4세대 단일 비급여 특약 ↔ 5세대 중증/비중증 2개 특약, 또는 2·3세대 최초 편입) → 억지 Delta를 만들지 않고 기존 매니페스트에 병합하되 **`baseVersionId: null`**로 해당 세대의 첫 Anchor Base(`clauses.json`)를 생성하고, `generationLabel`과 해당 세대 유효 `scopeIds`를 정확히 구분 기록한다.
     - **Case C — 동일 상품 · 동세대 다른 판매기간 (Flat Delta)**: 기존 `product_manifest.json`에 동일 세대의 Anchor 버전이 이미 존재하고 보통약관·주요 특별약관(`scopeIds`) 구조가 동일함 → **`baseVersionId`에 해당 세대의 첫 번째 Anchor 버전 ID를 직접 지정**하고(체이닝 금지!), `generationLabel`을 동일하게 유지하여 변경 조항만 `delta_clauses.json`으로 분리한다.
2. **도메인 컴파일 목적 및 조문 선별 기준 로드 (하드코딩 금지)**:
   - 반드시 먼저 `data/templates/<domain_id>/normalization_rules.json` 내 **`articleInclusionPolicy`** 섹션(`domainCompilationPurpose`, `applyOnlyTo`, `includeArticleCategories`, `skipArticleCategories`)을 확인하여 이 도메인이 어떤 상담·판별 목적을 위해 데이터를 컴파일하는지 숙지한다.
3. **조문(`제N조`) 한정 도메인 선별 적용**:
   - 계약서의 표지, 목차, 보통약관, 특별약관, `<붙임>`/`<부표>`, 말미 부록 구성을 파악한다.
   - **본문·특약의 '조문(`제N조`)'에 한해서만(`applyOnlyTo == "ArticleClausesOnly"`)** `includeArticleCategories`에 부합하는 조문만 수록 대상으로 삼고, `skipArticleCategories`에 해당하는 불필요한 일반 행정·보험료 납입·조직·법무·단순 공시안내 조문 및 순수 행정 특약은 억지로 컴파일하지 않고 그대로 패스(미수록)한다.
   - **주의 (다른 영역 확대 적용 금지)**: 이 선별 배제 기준을 조문 외 다른 영역으로 넓혀 적용하지 않는다. 앞부분 `의학용어 순화표`(`purifiedTermPairs`)나 `<붙임1> 용어의 정의` 등 비조문 어휘·정의 영역은 임의 가감 없이 전수 수록 원칙을 유지하며, 요약서·예시·말미 법규 부록은 비규범 영역(`ReferenceContext`, `ExcludedBoilerplate`, `StatuteAppendix`) 기준을 그대로 따른다.
4. 수록할 조문/특약 범위, **판정된 컴파일 유형(Case A 신규 상품 / Case B 동일 상품·다른 세대 신규 Anchor / Case C 동세대 Flat Delta + `baseVersionId` · `effectiveFrom ~ effectiveTo` · `generationLabel`)**, `articleInclusionPolicy` 기준으로 패스(미수록)할 불필요 조문 목록, 구간별 분할 발췌 순서 및 생성 파일 경로(`compiler/sources/<계약식별자>_source.json`, 필요 시 `golden_queries_<계약식별자>.json`)를 사용자에게 브리핑하고 승인을 받는다.

#### Step 3. 구간별 무변형(`V1~V6`) 원문 발췌 및 `source.json` 병합 (동세대 Anchor 1:1 정렬 필수)
승인된 구간 순서대로 한 구간씩 정밀 발췌하여 `compiler/sources/<계약식별자>_source.json`을 완성한다:
- **동세대 Flat Delta 버전의 Anchor `clauseId` 1:1 정렬 (절대 규칙)**:
  - `baseVersionId`가 지정된 동세대 후속/중간 버전은 **반드시 세대 Anchor의 `compiler/sources/<anchor>_source.json`(또는 `versions/<anchor>/clauses.json`)을 기준 틀로 삼아 동일한 `clauseId` · `scopeId` · 블록 분할 단위를 그대로 정렬**한다.
  - Anchor와 원문이 동일한 조항에 임의로 다른 `clauseId`를 붙이면 `delta_clauses.json`이 대량 `added/removed`로 폭발하므로 엄격히 금지한다. 실제 원문이 변경된 조항은 동일 `clauseId`에 신원문을 넣고, 신설 조항만 새 `clauseId`를 부여하며, 삭제된 조항은 블록에서 제외한다.
- **표 직렬화 엄수**: 2열 표(긴 조건 `<표1>` 포함)는 `[좌측열 원문] 우측열 원문`(`V5a`), 3열 이상 표는 `| --- |` 구분선을 포함한 GFM 파이프 표(`V5b`, 병합 열은 `항목명: 세부설명` 결합)로 일관 작성한다.
- **분수 산식·세로쓰기·밀림 각주**: 분수 산식은 `/` 임의 삽입 없이 `\n` 개행 보존(`V2`), 세로쓰기 셀은 어절 결합(`V4`), 페이지 경계로 밀린 각주·표 말미는 원래 논리 조항으로 복원(`V6`).
- **동질성 분할**: 한 블록 내 서로 다른 `clauseRole` · 단서 유무 · `ExclusionScope`를 혼합하지 않는다. 상위 호 본문에만 단서(`다만`)나 비용한정어가 있을 때는 하위 목 분리를 금지하며(`B07`), 반대로 **상위 호 본문에 단서·비용한정어가 없고 하위 목 중 일부(`가.`)에만 단서가 있고 나머지(`나.~라.`)에는 단서가 없을 때는 상위 호 문장을 `parentLeadText`로 내리고 단서 유무별로 반드시 블록을 분리**한다(컴파일러 `[하위 목 단서 혼재 오류]` 검증 대상).
- **용어순화표**: `originalTerm` + `purifiedTerm` + `sourcePage` 3필드로 `purifiedTermPairs`에 수록한다.

#### Step 4. 1차 컴파일 실행 및 도메인 템플릿 정공법 보강
1. 대상 계약용 `appsettings` 경로(`ValidationReportOutputPath`는 반드시 해당 컴파일 버전 결과물 폴더 내부인 `data/policies/<insurer_id>/<product_id>/versions/<version_id>/validation_report.json`으로 지정)를 구성하여 `InterFacer.Normalizer`를 실행한다:
   ```powershell
   dotnet run --project compiler/src/InterFacer.Normalizer/InterFacer.Normalizer.csproj -- <대상_appsettings_경로>
   ```
   - **다중 판매기간 · 세대 통합 컴파일 (Flat Anchor + Delta 지원)**:
     - 동일 상품의 여러 판매기간 약관을 추가할 때는 `source.json` 헤더(또는 CLI 플래그 `--source`, `--version-id`, `--effective-from`, `--effective-to`, `--base-version`, `--previous-version`, `--generation`, `--skip-golden`)로 적용 기간과 세대를 명시한다.
     - **세대별 첫 번째 약관 (Anchor Base)**: `baseVersionId: null` → `versions/<ver>/clauses.json` 전체 저장.
     - **같은 세대 후속·중간 약관 (Flat Delta)**: `baseVersionId: "<세대 Anchor 버전ID>"` → 체이닝 없이 단일 Anchor 대비 변경 조항만 `versions/<ver>/delta_clauses.json`으로 저장하고, `product_manifest.json`의 기존 버전·스코프 병합, 앞 버전 `effectiveTo` 자동 마감/단축(중간 삽입 포함), `previousVersionId` 체인 정합, `diffFromPrevious` 자동 산출, `versions/<ver>/validation_report.json` 자동 분리 저장 및 Round-trip 무결성 검증을 일괄 수행한다.
     - **세대 교체 약관 (특약 스코프 구조 변경)**: 억지 Delta 대신 `baseVersionId: null`로 새 Anchor Base를 생성하며, 각 버전의 유효 `scopeIds`가 `product_manifest.json`에 분리 기록된다.
2. `[태그 누락]` 또는 `[시트 항목 매핑 누락]`(`ExitCode: 2`) 발생 시 **절대 `source.json` 원문을 왜곡하지 말고**, 도메인 공통 템플릿(`master_tag_template`, `master_lexicon_template`, `sheet_field_template`, `normalization_rules`의 `lawSlugMap` 등)에 정식 신호어·태그·필드를 보강한다.
   - **억지 범용 신호어 남발 금지**: 도메인 목적과 무관한 일반 행정 조문을 잘못 수록한 뒤 통과시키기 위해 `계약특칙.policySignals`에 `"보험금을 지급합니다"`, `"개인정보를"` 같은 범용 문장 조각을 채워 넣지 않는다(불필요 조문은 Step 2 `articleInclusionPolicy`에 따라 미수록 패스).
   - **가산형 느슨한 책갈피 & 깔때기 수렴 원칙 준수 (과잉 포착 > 누락)**:
     - 부정 접두사(`비`/`미`) 부분문자열 충돌(`급여`↔`비급여`, `중증`↔`비중증`)만 원천 차단하되,
     - 수록 대상 조문 내 서류명·예시 병명에 의한 연관 태그 발동(예: 청구서류의 `처방조제비`→`약제투여`, 사기계약의 `HIV`→`감염혈액HIV`), 가산형 다중 태그(`상해`+`질병` 동시 부착), 넓은 실무 쟁점(`issuePatternIds`) 포착 및 초반 다수 스코프 동시 활성화는 **초반에 넓게 켜고 런타임 대화로 좁혀가는 의도된 설계이므로 오류로 간주해 인위적으로 마스킹·제거하지 않는다.**
     - 런타임 깔때기 수렴·2단계 하이브리드 태깅 및 3-Phase Fact-First 연동을 위한 도메인 제어 메타데이터(`normalization_rules.json`의 `scopePrerequisiteInference` · `slotFocusRules` · `requireAnyTagWhenFieldFilled` · `tagAxisPriority` · `scoring` 감점/가산 파라미터, `fact_collection_schema.json`의 `requiredFacts` · `fastTrackExclusions`, `sheet_field_template.json`의 `excludeFromStickyPin` · `requireActivatedFieldTag` · `suppressProvisoQuestion`, `master_issue_template.json`의 `governingFieldId`, `tag_routing_examples.json`의 `selectedTagIds`) 역시 `source.json`에 수동 기재하지 않고 도메인 템플릿에서만 관리하며, 컴파일 시 `PolicyPackageValidator`가 마스터 태그·필드 외래 참조 무결성을 자동 검증한다.

#### Step 5. 골든 쿼리 검증 (`maxActiveClauses: 24`, `ExitCode: 0` & 리콜 `100%`) 및 런타임 테스트
1. **컴파일 유형별 골든 쿼리 검증**:
   - **Case A (신규 상품) / Case B (신규 세대 Anchor)**: 해당 계약·세대의 핵심 담보·단서 면책·세부항목 면책·부정 접두사·질병코드를 검증하는 `compiler/sources/golden_queries_<계약식별자>.json`(`"maxActiveClauses": 24` 기본 기준)을 작성하고 `ExitCode: 0` 및 리콜 `100%` 통과를 확인한다.
   - **Case C (동세대 Flat Delta)**: 해당 세대의 기존 골든 쿼리(`--golden <세대_골든_경로>`)가 있으면 재사용하고(신규 개정 조항이 있으면 검증 케이스를 추가), 타 세대 전용 골든 파일과 충돌할 때만 `--skip-golden`으로 무결성·Round-Trip 검증(`ExitCode: 0`)을 확인한다.
2. `dotnet test runtime/tests/InterFacer.Core.Tests/InterFacer.Core.Tests.csproj --no-build` (또는 전체 테스트)로 기존 런타임 및 타 계약·타 버전 패키지에 이상이 없는지 확인한다.

#### Step 6. 후보 큐(`lexicon_candidates` & `statute_candidates`) 및 작업 로그 보고
컴파일 완료 후 `docs/worklog.md`에 이력을 기록하고, 사용자에게 아래 3가지를 요약 보고한다:
1. 컴파일된 조항 수, 활성 메뉴판 태그 수(불용 소거 수), 골든 리콜 결과 요약.
2. `compiler/candidates/<domain_id>/lexicon_candidates.json`에 새로 수집된 일상어/순화어 후보 목록.
3. **`compiler/candidates/<domain_id>/statute_candidates.json`에 새로 수집된 미등록 법률·시행령·고시·별표 목록** (`data/templates/<domain_id>/master_statute_template.json` 및 `statute_tables/`에 추가 등록할 후보 안내).
