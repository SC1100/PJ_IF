# Non-Insurance Domain Canary (`non_insurance_canary/`) — 2단계 활성화 명세

`InterFacer`는 [WhitePaper.md](../../../WhitePaper.md) 7.4절에 따라 보험에 국한되지 않는 **범용 계약-자연어 능동 인터페이스**를 지향합니다.

다만 현행 1차 컴파일러(`compiler/src/InterFacer.Normalizer`) 내부에 아래 3가지 보험 도메인 전제 코드([PATTERN_AND_BOUNDARY_SPEC.md](../PATTERN_AND_BOUNDARY_SPEC.md) `B06`)가 남아 있어, 편법 우회 태그를 억지로 넣는 잘못된 예시를 방지하기 위해 **컴파일러 설정 외부화 직후 본 폴더에 비보험 실작동 카나리아 세트를 활성화**합니다.

---

## 1. 활성화 선행 조건 (컴파일러 `B06` 외부화 3항목)

1. `DomainTagAndIssueMapper.cs:L216`: `Limit` 조항에 Layer 1 태그가 없을 때 강제 주입하는 `"계약특칙"` 문자열을 `normalization_rules.json`의 `limitFallbackTagId` 설정값(null/빈 값 허용)으로 외부화.
2. `RuleMarkerExtractor.cs:L14`: KCD 질병코드 추출 정규식을 `normalization_rules.json`의 도메인별 코드 추출 패턴 배열로 외부화.
3. `StatuteCitationExtractor.cs:L35`: 꺾쇠 없는 법령명(`민법|상법|의료법|약사법`) 정규식을 `normalization_rules.json`의 `statuteExtraction.unbracketedLawNames` 목록으로 외부화.

---

## 2. 2단계 구축 예정 카나리아 소재 (권장안)

- **대상 계약**: 공정거래위원회 표준약관(예: **체육시설업 이용 표준약관** 또는 **주택 임대차 수선·원상복구 표준계약 특약**).
- **검증 커버리지**:
  - `Definition`: 이용료·총계약금액·개시일 정의 (`V5a` 직렬화)
  - `Coverage` / `Limit`: 중도해지 환불 산정 기준표 (`V5b` 3열 파이프 표) 및 위약금 상한(`10%`) 한도
  - `Exclusion`: 사업자 귀책사유 vs 이용자 귀책사유 단서 분기 (`ConditionalWithException` vs `StrictShortCircuit`) 및 사물함·부대비용 세부항목 분리 (`ItemSpecific`)
  - `external_refs.json`: 「소비자기본법」, 「약관의 규제에 관한 법률」, 「민법」 자동 색인 검증
- 신규 도메인 초기 틀은 지금도 [`../_skeletons/templates/__domain_id__/`](../_skeletons/templates/__domain_id__/)에서 바로 확인·복사할 수 있습니다.
