# [컨트랙트 컴파일러 세션 전달] 알파테스트 반영분 컴파일러·템플릿 변경 내역 및 최종 검증 지시서

> **작성 기준일**: 2026-12-02  
> **수신**: 컨트랙트 컴파일러(`compiler/`) 전담 세션  
> **목적**: 외부 알파테스트 5개 세션(`logs/AlphaTest log/`) 분석을 통해 도출·반영된 **컴파일러 C# 스키마·검증기·시뮬레이터·도메인 공통 템플릿·패키지 산출물 변경 사항**에 대해, 컴파일러 세션 관점에서 누락·부작용·경계 허점이 없는지 **최종 교차 감사 및 검증**을 수행한다.  
> *(주의: 별도 지시 전까지 `runtime/` 코드는 수정하지 않는다.)*

---

## 1. 이번 업데이트에서 컴파일러 및 도메인 템플릿에 반영된 5대 변경 사항

### ① 선택특약 복구형 전제조건 자동 추론 및 컴파일 (`scopePrerequisiteInference` → `product_manifest.json`)
- **배경**: 급여 단독 확정 건에도 비급여 특약을 묻거나, 일반 질환(목디스크·턱관절 등 비중증) 확정 건에도 산정특례 전용인 `rider_severe_non_covered` 확인을 강제하던 현상 해결(단, 이용자 번복이나 복합 영수증 추가 발화 시 즉시 복구되어야 함).
- **반영 위치**:
  - `compiler/src/InterFacer.Normalizer/Options/NormalizerOptions.cs` (`ScopePrerequisiteInferenceRule`)
  - `compiler/src/InterFacer.Normalizer/Models/PolicyPackageModels.cs` (`PolicyScopeDefinition.Prerequisites`, `ScopePrerequisiteRule`)
  - `compiler/src/InterFacer.Normalizer/Pipeline/ContractMenuCompiler.cs` (`AttachScopePrerequisites`)
  - `data/templates/insurance/normalization_rules.json` (v3.4.0 — `"비급여"`, `"(중증 비급여"`, `"국민건강보험 미가입자"` 3종 규칙 선언)
- **핵심 동작**: `source.json` 수동 입력 없이 Stage N5에서 스코프 `displayName` 매칭으로 `product_manifest.json`의 `scopes[].prerequisites`(`fieldId`, `suppressWhenFieldNotApplicable`, `suppressWhenFilledContainsAny`, `negatedPhrasesToStrip`, `keepActiveWhenFilledContainsAny`, `reopenWhenDirectTagIn`)를 자동 부착함.

### ② 범용 공유 시트 칸 핀 제외 마커(`excludeFromStickyPin`) 및 `RecallSimulator` 시트 조립 정합화
- **배경**: 수십 개 조항이 공통으로 매달리는 범용 공유 칸(`field_treatment_context`, `field_cost_category`, `field_contract_scope_or_special_exclusion`)이 모든 활성 조항을 영구 고정(`Sticky Pin`)해 48슬롯을 포화시키던 현상 및 `Layer 2` 공통 태그만으로 슬롯 끝에 걸린 변두리 조항이 미언급 시트 빈칸(수술·보조기 등)을 열던 현상 해결.
- **반영 위치**:
  - `compiler/src/InterFacer.Normalizer/Models/DomainModels.cs` (`SheetFieldTemplateEntry.ExcludeFromStickyPin`)
  - `compiler/src/InterFacer.Normalizer/Validation/RecallSimulator.cs` (`IsTopicGrounded` — 런타임 `SheetComposer`와 동일하게 `Layer 1 / Layer 3` 토픽 매칭 핵심 조항 및 `isAlwaysOn`/순수 정의 조항 기준으로 시트 조립 일치화)
  - `data/templates/insurance/sheet_field_template.json` (v1.2.0 — 공유 칸 3종 `excludeFromStickyPin: true` 부여 및 치과 면허 구분 질문 금지·일상어 `questionHint` 보강)

### ③ 실무 쟁점 플레이북 지배 시트 항목 연동 (`governingFieldId`)
- **배경**: 2시간 응급실 수액 귀가 등 통원 건(`field_admission_stay_details = NotApplicable`)에서도 다중 필드 조항(`base::art4-disease-1-4` 등) 때문에 `issue_voluntary_admission`(입원 적정성) 쟁점이 계속 살아남던 현상 해결.
- **반영 위치**:
  - `compiler/src/InterFacer.Normalizer/Models/DomainModels.cs` (`IssuePlaybookEntry.GoverningFieldId`)
  - `data/templates/insurance/master_issue_template.json` (v3.2.0 — 8종 전 플레이북에 `governingFieldId` 연결 및 `issue_dental_oriental_doctor_scope` 의료법 제2조 해석 명확화)

### ④ 비급여 MRI 면책 조항군 구조 추론 보강 (`GQ-20`) 및 법령 사전 좌표(`statuteRefIds`) 해설 강화
- **배경**: 연세대 치과대학병원 턱관절 장애 비급여 MRI 케이스(`23-03-05`)에서 `rider_non_severe::art4-mri-4-1`이 `MRI영상`(`Coverage` 전용) 미부착으로 점수가 낮아 탈락하던 현상과, `의료법 제2조`의 `'한의사를 제외한 의사'` 단서에서 `'치과의사'`를 `'의사'`로 오독하던 현상 해결.
- **반영 위치**:
  - `data/templates/insurance/normalization_rules.json`: `matchInCoverageItem: "자기공명영상진단"`, `onlyForRoles: ["Exclusion"]`, `addTag: "검사촬영"`(`Layer 1`) 추가 (`Layer 3` 과잉 점수 오염 없이 치과+영상 복합 발화 시 24슬롯 리콜 확보)
  - `compiler/sources/golden_queries_kb_silson.json`: `GQ-20` (치과대학병원 턱관절 비급여 MRI → `rider_non_severe::art4-mri-4-1`, `art4-disease-3-1`, `issue_dental_oriental_doctor_scope`) 추가 (`20/20 PASS`)
  - `data/templates/insurance/master_statute_template.json`: `statute::medical_service_act::art2`에 의료인 5종 분리(`'치과의사'`는 `'의사'`에서 제외) 및 일반 이용자 대상 면허 추측 질문 금지 기준 명시 *(런타임 Stage 2 `[REFERENCED_STATUTES]` 블록에 자동 주입 연결 완료)*

### ⑤ 무결성 검증기(`PolicyPackageValidator`) · 스켈레톤 · 미니 예제 · 가이드 문서 동기화
- **반영 위치**:
  - `compiler/src/InterFacer.Normalizer/Validation/PolicyPackageValidator.cs`: `governingFieldId` 및 `scopePrerequisiteInference`(`fieldId`, `reopenWhenDirectTagIn`), `manifest.Scopes[].prerequisites` 외래 참조 무결성 검증 추가 및 `validation_report.json` 내 `ScopePrerequisiteRules` 요약 출력 추가
  - `compiler/examples/_skeletons/templates/__domain_id__/*`, `compiler/examples/insurance_mini_silson/*` (재컴파일 완료)
  - `compiler/examples/COMPILE_PROMPT.md`, `compiler/examples/AUTHORING_GUIDE.md`, `docs/policy_normalization.md`

---

## 2. 컨트랙트 컴파일러 세션 최종 검증 요청 사항 (Checklist)

컴파일러 세션에서는 사전 브리핑 원칙에 따라 아래 5가지 항목을 정밀 점검하고 결과를 보고해 주세요:

1. **원문 순수성 및 결정론 재현성 검증**:
   - `compiler/sources/kb_personal_silson_202605_source.json`에 수동 태그·시트·전제조건 혼입이 `0건`인지 확인하고, `InterFacer.Normalizer`로 실운영(`kb_personal_silson`, 20건 골든) 및 격리 미니 예제(`insurance_mini_silson`, 10건 골든) 재실행 시 모두 `ExitCode: 0` 및 원문 무변형 `100%`가 재현되는지 확인.
2. **구조 추론(`자기공명영상진단` → `검사촬영`) 교차 오염 감사**:
   - `normalization_rules.json`에 추가된 `matchInCoverageItem: "자기공명영상진단"` (`Exclusion` → `검사촬영`) 규칙이 `art4-mri-*` 25개 면책 조항의 태그 분포와 기존 골든 쿼리(`GQ-01 ~ GQ-20`) 슬롯 순위에 부작용(일반 검사 발화 시 MRI 무관 면책 과다 진입 등)을 일으키지 않는지 점수 분포 감사.
3. **`scopePrerequisiteInference` 경계 조건 및 타 보험 약관 일반화 적합성 점검**:
   - `product_manifest.json`에 컴파일된 3개 스코프(`rider_severe_non_covered`, `rider_non_severe_non_covered`, `rider_nhis_non_subscriber`)의 `prerequisites` 문구 패턴(`suppressWhenFilledContainsAny` vs `negatedPhrasesToStrip` vs `keepActiveWhenFilledContainsAny`)에 부정 접두사 부분문자열 누수(예: `"국민건강보험 적용"`이 `"국민건강보험 적용 제외/미적용"` 문장에 오작동할 가능성 등)가 없는지 꼼꼼히 대조 및 필요 시 패턴 정교화 제안.
4. **검증기(`PolicyPackageValidator`) 네거티브 차단 동작 검증**:
   - 존재하지 않는 `governingFieldId` 또는 잘못된 `scopePrerequisiteInference`의 `fieldId` / `reopenWhenDirectTagIn`이 들어왔을 때 검증기가 무음 통과 없이 정확히 오류 메시지(`ExitCode: 2`)로 차단하는지 임시 격리 입력 또는 테스트로 확인.
5. **법령 사전(`master_statute_template.json`) 후속 일괄 확충 대비 좌표 정합성 확인**:
   - `compiler/candidates/insurance/statute_candidates.json`(61건 대기 큐)의 `statuteRefId` 슬러그·조항 포맷이 `external_refs.json` 및 `metadata.json`의 `statuteRefIds`와 1:1 정확히 맞물리는지 확인하여, 다음 단계에서 사용자가 법령 사전을 일괄 채워 넣을 때 문제될 지점이 없는지 최종 점검.


---

## 3. [검증 완료 회신] 컨트랙트 컴파일러 세션 교차 감사 및 정밀 보완 결과 (2026-12-02)

컴파일러 세션에서 위 5개 체크리스트를 전수 시뮬레이션·감사하여 발견된 경계 허점 4건을 컴파일러 C# 코어 및 도메인 템플릿·산출물에 모두 반영·검증 완료했습니다 (`runtime/` 코드는 무수정, `InterFacer.Core.Tests` `46/46 PASS` 확인):

1. **체크리스트 1 (원문 순수성 & 수동 전제조건 차단 — PASS & 강화 완료)**:
   - `source.json` 수동 데이터 혼입 `0건` 및 결정론적 재현성 `100%` 확인.
   - `PolicyNormalizationPipeline`에서 `rawSource.Scopes` 참조 공유를 분리하고, `PolicyPackageValidator`에 `source.json` 내 수동 `prerequisites` 유입 시 `[수동 전제조건 혼입 금지]`(`ExitCode: 2`) 차단 규칙을 추가해 네거티브 테스트 통과 확인.
2. **체크리스트 2 (MRI 면책 슬롯 과점 해소 & `art3-mri-1` 시트/링크 보강 — 보완 완료)**:
   - `ScopeInferenceRule`에 `onlyWhenLayer3Empty: true` 게이팅을 도입하여 자체 세부 L3(`정신질환`, `비만요실금`, `영양비타민호르몬` 등)가 없는 `art4-mri-4-1`(`치과·한방 MRI` 등 7개)에만 `검사촬영`을 부여함으로써, 일반 `"검사"` 발화 시 무관 질병 MRI 면책 15개가 슬롯을 잠식하던 부작용을 제거하고 `GQ-20` 상위 리콜도 유지(`20/20 PASS`).
   - `자기공명영상진단` 보장(`Coverage`) 조항에 `상해`·`질병` 추론, `link_to_scope_mri_definition`(`-> art2-mri`) 자동 링크, `field_exam_imaging_checkup`(`Coverage` 역할 + `"자기공명영상진단"` 키워드) 매핑을 보강하여 일반 비급여 검사 발화에서도 `rider_non_severe::art3-mri-1`이 상위 진입하며 검사 종류 시트 칸을 즉시 열도록 개선(`310`개 조항 시트 매핑).
3. **체크리스트 3 (`scopePrerequisiteInference` 경계 누수 3종 정밀 교정 — 수정 완료, `15/15` 경계 케이스 PASS)**:
   - `국민건강보험 미가입자`: 긍정 전제어(`"건강보험 미적용"` 등)를 스스로 지우던 역방향 `negatedPhrasesToStrip` 버그 및 `"비급여 대상"`에 오매칭되던 `"급여 대상"` 부분문자열을 제거하고, 실제 부정 어구(`"미적용 없음"`, `"미적용 아님"`, `"미가입 아님"` 등) 및 `"적용 제외"` 유지 조건으로 재설계.
   - `(중증 비급여`: 일반 질환 서술(`"목디스크로 현재 치료 진행 중"`)에서 억제를 풀어버리던 범용 `"치료 진행 중"`·`"합병증 치료"` 단독 조건을 `"산정특례 등록"`, `"산정특례 치료"` 등 산정특례 결합 어구로 한정.
   - `비급여`: `"비급여 해당 없음"`, `"비급여는 아니"`, `"비급여 발생 없음"`, `"비급여 제외"` 등 부정 변형을 `negatedPhrasesToStrip`에 확충하고 `"급여 대상"` 부분문자열을 `"요양급여 대상"`, `"건강보험 급여"`로 치환.
4. **체크리스트 4 (검증기 네거티브 차단 — `ExitCode: 2` 전수 확인 완료)**.
5. **체크리스트 5 (법령 인용 좌표 `statuteRefIds` 개별 조·별표 원자화 — 고아 항목 해소 & 다중 계약 재사용 규격 확립)**:
   - `StatuteCitationExtractor`에서 괄호 내 타 하위법령(`시행령 별표2` 등) 혼입을 제거하고, 복수 조문 연속 인용을 개별 조문·별표 단위 원자 좌표(`statute::{slug}::{single_prov}`, 예: `art9-1` + `tbl2`, `art3-4` + `art3-3`, `art5` + `tbl4`)로 분리 추출하도록 고도화.
   - `master_statute_template.json`(v1.1.0, `15종`) 및 외장 별표(`statute::copay_special_criteria::tbl4`)를 원자 좌표로 정렬하여 고아 항목 `0건`(`15/15` 전원 매칭) 및 대기 큐 `statute_candidates.json`(`62건`, 고유 법령 `29종` / 원자 인용 `77건`) 1:1 무결성 확보 완료.
