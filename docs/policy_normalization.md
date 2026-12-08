# InterFacer — Policy Normalization & Contract Menu Compilation Design

> **문서 성격**: 프로젝트 `InterFacer` (`PJ_IF`)의 **약관 정규화, 조항별 시트 항목 단일 매핑 및 계약 전용 메뉴판 컴파일 프로세스(`InterFacer.Normalizer`)**를 정의하는 핵심 설계서
> **핵심 전제**: 개별 보험 데이터는 프로세스 검증을 위한 테스트 입력일 뿐이며, 본 설계의 본체는 **순수 약관 원문과 도메인 공통 템플릿(`data/templates/`)을 입력받아 `clauses.json`, `metadata.json`(`requiredFieldIds` 포함), `external_refs.json`, `active_menu.json`을 자동 생성·검증하는 프로세스 자체**에 있다.
> **상위 및 연관 문서**: [WhitePaper.md](../WhitePaper.md) | [architecture.md](architecture.md)
> **최종 개정일**: 2026-11-28

---

## 1. 설계 철학 및 핵심 원칙

1. **프로세스 중심 생성 원칙 (Process-Driven Compilation)**:
   - 사람이 결과 메타데이터나 계약별 메뉴판을 수작업으로 작성하지 않는다.
   - 순수 약관 원문(`RawPolicySource`)을 정규화 파이프라인에 통과시키면, 프로세스가 도메인 공통 템플릿 규칙(및 선택적 LLM 어노테이터)에 따라 **원문 분해 → 법령 색인 → 단서 안전 마커 판별 → 3-Layer 책갈피·시트항목(`requiredFieldIds`)·쟁점 매핑 → 계약 전용 메뉴판 컴파일 → 무결성·리콜 검증**을 일괄 수행한다.
2. **도메인 공통 템플릿(`data/templates/`)의 정규화 기준 및 런타임 공동 참조**:
   - **도메인 공통 템플릿 (`data/templates/<domain_id>/`)**: 계약 폴더의 원문을 정규화할 때 통일된 기준 틀을 제공하며, **실제 상담 실행(런타임) 시에도 업로드된 상태로 함께 로드·참조**된다. 런타임 엔진은 이곳의 상담 시트 항목 사전(`sheet_field_template.json`), 실무 쟁점 안내문(`master_issue_template.json`), 점수 가중치 규칙(`normalization_rules.json`)을 공통 참조하여 수백 개 계약 간의 데이터 중복을 방지한다.
   - **계약 하위 전용 메뉴판 (`data/policies/<insurer>/<product>/active_menu.json`)**: 정규화 프로세스가 **해당 계약의 조항들에 실제로 사용된 태그·키워드만 발췌(Pruning & Slicing)하여 컴파일한 계약 전용 태그 메뉴판**이다. 런타임 Stage 1에서는 타 상품의 불필요한 태그 혼선을 막고 프롬프트 토큰을 아끼기 위해 이 `active_menu.json`을 선택지로 사용한다.
3. **배타 강제 소거 배제 & 순수 책갈피 역할 집중 (Soft Bookmark Only)**:
   - 긍정·부정 발화를 태그 단계에서 인위적으로 나누지 않으며, 특정 태그가 매칭됐다는 이유로 반대 속성 조항(예: `'비급여'` 언급 시 `'급여'` 조항)을 코드에서 강제 탈락시키지 않는다.
   - 컴파일러 산출물(`metadata.json`)은 **약관 원문 스트링을 켜는 책갈피(`tagLayers`)**와 **최소 상담 시트 조립용 단일 매핑 포인터(`requiredFieldIds`)** 역할에만 집중한다. 함께 켜졌으나 문맥상 해당 없는 조항의 시트 항목은 런타임 AI가 질문 없이 `NotApplicable`(`해당없음`)로 닫는다.
4. **API AI의 자의적 키워드 생성 금지 — 메뉴판 내 선택 강제 (Closed-Set Enum Selection)**:
   - 자연어 분석 단계(런타임 Stage 1 및 정규화 보조 LLM 어노테이터)에서 AI가 임의 키워드를 작문해 사후 대조하는 방식을 배제한다.
   - 프롬프트에 대상 메뉴판(`active_menu.json` 또는 마스터 템플릿)을 명시적으로 주입해 **반드시 메뉴판 내 ID 중에서만 선택**하도록 강제하며, C# 화이트리스트 가드레일이 목록 외 문자열을 즉시 차단한다.
5. **외부 인용 법령·시행령·고시의 분리 색인 (`external_refs.json`)**:
   - 약관 내 인용된 법률·시행령·시행규칙·고시 조문은 외부 원문을 임의 추측하지 않고, 인용 법규명·구분·조항·별표 번호와 인용 `clauseId`만 별도 색인하여 추후 법조문 참조 프로세스 확장에 대비한다.

---

## 2. 공통 템플릿 및 계약 정규화 패키지 아키텍처

```mermaid
flowchart TB
    subgraph TPL_BOX["도메인 공통 템플릿 (data/templates/insurance/ — 정규화 기준 & 런타임 공동 참조)"]
        TPL_TAG["master_tag_template.json / master_lexicon_template.json"]
        TPL_RUNTIME["sheet_field_template.json / master_issue_template.json / normalization_rules.json"]
    end

    subgraph COMPILE["정규화 컴파일 시점 (InterFacer.Normalizer)"]
        RAW["순수 약관 원문 입력 (PDF / RawPolicySource)"]
        PIPE["6-Stage 정규화 & 메뉴판 컴파일 프로세스"]
        RAW --> PIPE
        TPL_TAG & TPL_RUNTIME -->|3-Layer 틀 · 시트항목 매핑 · 신호 규칙| PIPE
    end

    subgraph PACKAGE["생성된 계약별 정규화 패키지 (data/policies/<insurer>/<product>/)"]
        MAN["product_manifest.json (계약·특약·판매기간 정의)"]
        MENU["active_menu.json (이 계약 전용 태그 메뉴판 — 미사용 타 상품 태그 자동 소거)"]
        CLS["versions/<ver>/clauses.json (100% 무변형 원문 + 계층 경로)"]
        META["versions/<ver>/metadata.json (3-Layer 책갈피 · requiredFieldIds · 단서 마커 · 쟁점/법령 포인터)"]
        STAT["versions/<ver>/external_refs.json (인용 법령·시행령·고시 조문 색인)"]
        PIPE -->|자동 생성| MAN & MENU & CLS & META & STAT
    end

    subgraph RUNTIME["실제 이용자 상담 실행 시점 (업로드된 템플릿 + 계약 패키지 공동 참조)"]
        MATCHER["C# KeywordTagMatcher + Stage 1 AI (active_menu.json 닫힌 집합 선택)"]
        ENGINE["C# ClauseActivationEngine (배타 강제 소거 없음) + SheetComposer (requiredFieldIds 합집합 조립)"]
        STAGE2["Stage 2 AI Sheet Writer & Reasoner (원문 대조 · 시트 서술 기입 · NotApplicable 처리)"]
        MENU --> MATCHER
        MATCHER --> ENGINE
        META & CLS & TPL_RUNTIME --> ENGINE
        ENGINE --> STAGE2
    end
```

### 2.1 디렉토리 구조 (`compiler/` · `runtime/` · 순수 구동용 `data/` 분리)

```text
compiler/                                   # [오프라인 컨트랙트 컴파일러 전용 공간]
├── COMPILE_PROMPT.md                       # [시동 모터 프롬프트] 새 세션에서 PDF 1개와 함께 던져 전 과정을 수행시키는 실행 지시서
├── src/InterFacer.Normalizer/              # 6-Stage 약관 정규화 · 시트 매핑 · 메뉴판 컴파일러 C# 본체
├── prompts/normalizer_tagger.md            # 정규화 보조 태거 프롬프트 (마스터 템플릿 내 닫힌 집합 선택 강제)
├── sources/                                # 순수 약관 원문 입력(source.json) 및 리콜 테스트셋(golden_queries)
├── candidates/<domain_id>/                 # 컴파일 시 자동 수집된 미등록 후보 큐 (lexicon_candidates / statute_candidates)
└── examples/                               # 신규 계약·도메인 작성 정본(SSOT) 가이드 · 스켈레톤 · 미니 검증 세트

data/                                       # [실제 런타임 구동에 필요한 100% 정제 완료 데이터 전용 공간]
├── prompts/                                # 런타임 상담 전용 프롬프트 (stage0, stage1, stage2/*, disclaimer.txt)
├── sessions/                               # 런타임 상담 세션 기록
├── templates/                              # [정규화 기준 틀 + 실제 상담 런타임 공동 참조 템플릿]
│   └── insurance/
│       ├── master_tag_template.json        # 도메인 표준 3-Layer 태그 풀 (실손·치아·운전자·화재 등 포괄)
│       ├── master_lexicon_template.json    # 원문 신호어(policySignals) + 단일명사 일상어 + KCD 코드 풀
│       ├── sheet_field_template.json       # ★ 정규화된 개별 상담 시트 항목 풀 및 자동 매핑 규칙
│       ├── master_issue_template.json      # 실무 심사 쟁점 본문·서류 체크포인트 템플릿
│       ├── master_statute_template.json    # ★ 도메인 공통 법령·시행령·고시 사전 (거대 명단 별표는 statute_tables/ 외장 연결)
│       ├── statute_tables/                 # 수백 개 질환·시술 나열형 거대 별표 외장 데이터 (tableFilePath 연결)
│       └── normalization_rules.json        # ★ 조문 한정 도메인 선별 정책(articleInclusionPolicy), 단서·법령·자동링크·24슬롯 점수 규칙
│
└── policies/                               # 프로세스가 계약 원문으로부터 자동 생성한 정규화 패키지
    └── <insurer_id>/
        └── <product_id>/
            ├── product_manifest.json       # 계약·특약 Scope·판매기간 목록
            ├── active_menu.json            # 계약 전용 태그 메뉴판 (전 버전 활성 태그 합집합)
            └── versions/
                └── <version_id>/
                    ├── clauses.json        # 100% 무변형 원문 + breadcrumb + parentLeadText
                    ├── metadata.json       # 조항별 3-Layer 태그·requiredFieldIds·exclusionMode·연관조항·쟁점·법령 포인터
                    ├── external_refs.json  # 약관 내 인용된 법령·시행령·시행규칙·고시 조문 목록
                    └── validation_report.json # 해당 버전 컴파일 무결성·조문 선별 정책·리콜(24슬롯) 검증 증적
```

### 2.2 표준 작성 예시 및 스켈레톤 세트 (`compiler/examples/`)

실운영 데이터(`data/`)와 물리적으로 분리된 `compiler/examples/` 디렉토리에 신규 계약·도메인 작성의 단일 정본(SSOT) 가이드와 시동 프롬프트, 자급자족 미니 검증 세트를 유지한다.

- [compiler/COMPILE_PROMPT.md](../compiler/COMPILE_PROMPT.md): 신규 계약서 PDF를 한 줄 지시로 구간 분할 발췌·컴파일·후보 보고까지 수행시키는 시동 모터 실행 지시서
- [compiler/examples/README.md](../compiler/examples/README.md): 온보딩 순서, 런타임·실데이터 격리 원칙 및 원커맨드 검증 실행법
- [compiler/examples/AUTHORING_GUIDE.md](../compiler/examples/AUTHORING_GUIDE.md): 원문 허용 변환 규칙(`V1~V6`), `zone`/`clauseRole` 결정 트리, 블록 동질성 분할 규칙, 제출 체크리스트 및 오답 반례 10종
- [compiler/examples/PATTERN_AND_BOUNDARY_SPEC.md](../compiler/examples/PATTERN_AND_BOUNDARY_SPEC.md): 실제 112p 약관 원문 패턴(`P01~P25`) 및 현행 컴파일러 기술 경계(`B01~B16`) 대응 명세
- `compiler/examples/_skeletons/` & `compiler/examples/insurance_mini_silson/`: 신규 도메인·계약 시작용 빈 골격(`__UPPER_SNAKE__`) 및 17블록 자급자족 실작동 미니 세트 (`0_raw_excerpt` → `1_templates_sample` → `2_source_sample` → `3_compiled_output_sample`)

---

## 3. 6-Stage 약관 정규화 및 메뉴판 컴파일 프로세스

| 단계 | 프로세스 모듈 | 입력 → 처리 로직 → 자동 산출물 |
| :--- | :--- | :--- |
| **Stage N1** | `JsonDocumentSourceExtractor` (`IDocumentSourceExtractor`) | 원본 블록에서 비규범 영역(`ReferenceContext` 민원사례, `ExcludedBoilerplate` 보험료예시 등)을 자동 배제하고 규범 조항·용어정의만 통과 |
| **Stage N2** | `ClauseDecompositionService` (`IClauseDecomposer`) | 원문(`text`)을 한 글자도 변형하지 않고 보존하면서 상위 계층 경로(`breadcrumb`)와 상위 리드문(`parentLeadText`)을 자동 상속 |
| **Stage N3a** | `StatuteCitationExtractor` (`IStatuteCitationExtractor`) | `normalization_rules.json`의 법령 패턴으로 `「...」` 법규명, 직후 조·항·별표 체인(괄호 내 타 하위법령 표기 분리), `"동법 제26조"` / `"동법 시행규칙"` 대용어를 해석해 다중 계약 간 재사용 가능한 **개별 조문·별표 단위 원자 좌표(`statute::{slug}::{prov}`)** 로 `external_refs.json` 및 `statute_candidates.json` 자동 생성 |
| **Stage N3b** | `RuleMarkerExtractor` | ① KCD 질병코드 범위 추출, ② `"다만,"` 등 예외 단서 감지 시 `ConditionalWithException`(단락 평가 보호) / 없으면 `StrictShortCircuit` 자동 분류, ③ `exclusionScopeDetection` 규칙으로 방문·질환 전체 면책(`EncounterWide`)과 특정 세부 비용·약제·재료·부대비 한정 면책(`ItemSpecific`) 자동 구분 |
| **Stage N4** | `DomainTagAndIssueMapper` (+ 선택적 `ISemanticClauseAnnotator`) | 공통 템플릿의 약관 신호어(`policySignals`, 비교·제외 괄호 마스킹 적용), KCD 코드, 담보 Scope 추론(`onlyWhenLayer3Empty` 게이팅 지원) 및 `implies` 규칙을 결합해 조항별 **① 3-Layer 책갈피 태그(`tagLayers`), ② 최소 상담 시트 항목 단일 매핑(`requiredFieldIds`), ③ 자동 조항 링크(`linkedClauseIds`), ④ 실무 쟁점 포인터(`issuePatternIds`)**를 자동 생성 |
| **Stage N5** | `ContractMenuCompiler` (`IContractMenuCompiler`) | ① 계약의 전 버전 `metadata.json`에 실제로 등장한 태그 집합만 추려내어 미사용 마스터 태그를 자동 소거하고 **계약 전용 `active_menu.json`**을 컴파일, ② `normalization_rules.json`의 `scopePrerequisiteInference` 규칙을 매칭해 `product_manifest.json`의 선택특약별 복구형 전제조건(`scopes[].prerequisites`)을 자동 부착 |
| **Stage N6** | `PolicyPackageValidator` & `RecallSimulator` | ① 원문 100% 일치 검사, ② 3-Layer 층위 및 `requiredFieldIds`·`issuePatternIds`·`governingFieldId`·`scopePrerequisiteInference`·`statuteRefIds` 외래 참조 무결성 검사, ③ 단서 조항의 `StrictShortCircuit` 오지정 및 하위 목 단서 혼재 차단, ④ 미사용 마스터 태그 제거 확인, ⑤ 화이트리스트 가드레일 검증, ⑥ **배타 강제 소거 없이** `active_menu.json` + 공통 템플릿 조합으로 골든 발화 리콜 및 핵심 토픽(`Layer 1/3`) 기준 최소 시트 조립 시뮬레이션 수행 |

---

## 4. 핵심 산출물 스키마 규격

### 4.1 계약 전용 태그 메뉴판 (`active_menu.json`)
판매시기에 따라 달라지는 세부 차이는 지연 확인(`VersionDiffIndex`)으로 처리하므로, 계약 폴더 바로 아래에 전 판매기간의 활성 태그 합집합을 담은 단일 `active_menu.json`을 배치한다. 모든 태그는 배타 탈락 그룹 없이 순수 가산점 책갈피로 작동한다.

```json
{
  "contractGroupId": "kb_insurer::kb_personal_silson",
  "domainId": "insurance",
  "compiledAt": "2026-11-26T22:00:00+09:00",
  "totalMasterTagCount": 47,
  "totalActiveTagCount": 41,
  "prunedMasterTagCount": 6,
  "prunedTagIds": ["급여", "상해", "비중증", "치아보철임플란트", "운전자형사합의", "화재누수배상"],
  "singleCharKoreanParticles": ["이", "가", "을", "를", "은", "는", "도", "만", "에", "에서", "으로", "로"],
  "menuItems": [
    {
      "tagId": "검사촬영",
      "layer": 1,
      "implies": [],
      "description": "영상·사진 촬영(엑스레이·초음파·CT·MRI), 내시경, 조직검사, 피검사 등 몸 상태를 확인하는 검사 전반",
      "sampleKeywordsForAi": ["검사", "영상", "사진", "촬영", "스캔", "엑스레이", "초음파", "내시경"],
      "matcherTerms": ["검사", "영상", "사진", "촬영", "스캔", "엑스레이", "초음파", "내시경", "조직검사", "피검사", "혈액검사", "소변검사", "조직", "CT", "씨티"],
      "codePatterns": []
    }
  ]
}
```

### 4.2 조항별 경량 책갈피 및 시트 항목 단일 매핑 (`versions/<ver>/metadata.json`)
고정 질문 문장 중복을 배제하고, `data/templates/<domain_id>/sheet_field_template.json`에 정의된 표준 시트 항목 ID(`requiredFieldIds`)와 `master_issue_template.json`의 `issuePatternIds` 포인터만 간결하게 보유한다.

```json
{
  "versionId": "2026-05",
  "clauseBookmarks": [
    {
      "clauseId": "rider_severe::4-disease-3-2",
      "tagLayers": {
        "layer1": ["약제투여"],
        "layer2": ["비급여", "질병", "치료목적경계"],
        "layer3": ["영양비타민호르몬"]
      },
      "requiredFieldIds": [
        "field_medication_injection_purpose"
      ],
      "exclusionMode": "ConditionalWithException",
      "exclusionScope": "ItemSpecific",
      "extractedKcdCodes": [],
      "isAlwaysOn": false,
      "linkedClauseIds": [
        "rider_severe::3-disease-1",
        "rider_severe::2-def-3major-injection",
        "rider_severe::3-3major-2"
      ],
      "issuePatternIds": [
        "issue_nutrient_offlabel_purpose"
      ],
      "statuteRefIds": [],
      "clauseSpecificNote": null
    }
  ],
  "diffFromPrevious": []
}
```

### 4.3 자연어 분석 · 3-Phase Fact-First · `SlotFocusRules` 연동 요약
1. **도메인 공통 템플릿 7종 검증 (`PolicyPackageValidator`)**: 기존 6종(`master_tag`, `master_lexicon`, `sheet_field`, `master_issue`, `master_statute`, `normalization_rules`)에 더해 **`fact_collection_schema.json`**(Phase 1 기초 사실 3축 + 절대 면책 Fast-Track)과 `normalization_rules.json`의 **`slotFocusRules`**(상호배타 축·특화 면책 게이트)를 컴파일 단계에서 자동 로드하고 마스터 태그 외래 참조 무결성을 검증한다. 또한 `RuleMarkerExtractor`와 `PolicyPackageValidator` 모두 원문(`text`)뿐 아니라 상위 리드문(`parentLeadText`)의 조건부 전제(`"맞지 않게 사용된"` 등)까지 함께 검사한다.
2. **C# `KeywordTagMatcher` (토큰 0원)**: `active_menu.json`의 `matcherTerms`(단일 명사 + 1글자 어절 경계 검사 + 부정 접두사 `'비'/'미'` 구분)와 `codePatterns`를 선매칭한다.
3. **런타임·시뮬레이터 1:1 정합 (`ClauseActivationEngine` ↔ `RecallSimulator`)**: `ActiveMenuWhitelistGuard` 화이트리스트 검증과 `implies` 확장 후, `slotFocusRules`(단일 확정 상호배타 축 배제·미언급 특화 면책 게이트) 및 `ScopeId` 라운드로빈 동점 분배(`RE-05`)를 거쳐 상위 책갈피 조항들을 ON 하고 `requiredFieldIds` 합집합으로 최소 상담 시트를 조립한다.
4. **다중 판매기간 · 세대 통합 (`Flat Anchor + Delta` & 버전별 `scopeIds`)**:
   - **세대별 Anchor Base + 세대 내 Flat Delta**: `PolicyVersionDiffGenerator`가 세대 첫 약관(`baseVersionId: null`, `clauses.json`)을 기준 Anchor로 두고, 같은 세대 후속 버전은 체이닝(`A→B→C`) 없이 항상 단일 Anchor 대비 차이 조항(`added` / `modified` / `removed`)만 `delta_clauses.json`에 저장한다. `PolicyPackageValidator`는 `ApplyDelta` Round-Trip 100% 원문 일치, 체이닝 금지, 날짜 구간 겹침·역전 및 버전별 `scopeIds` 외래 참조를 자동 검증한다.
   - **세대 교체 분리**: 특약 스코프 체계 자체가 달라지는 세대 전환(예: 4세대 단일 비급여 특약 → 5세대 중증/비중증 2개 특약)은 새 Anchor Base로 독립시키고 `product_manifest.json`의 각 버전 엔트리에 `generationLabel`과 유효 `scopeIds`를 기록하여, 런타임이 가입시기 전환 시 타 세대 특약을 자동 격리(`ContractCatalogMatcher.SyncRiderStatesForVersion`)하도록 지원한다.
   - **CLI 플래그 & `effectiveTo` 자동 마감**: `--source`, `--version-id`, `--effective-from`, `--effective-to`, `--base-version`, `--previous-version`, `--generation`, `--skip-golden` 플래그를 지원하며, 기존 `product_manifest.json`과 병합 시 직전 버전의 빈 `effectiveTo`를 자동으로 `(후속 버전 effectiveFrom - 1일)`로 마감하고 `diffFromPrevious`를 자동 산출한다.
