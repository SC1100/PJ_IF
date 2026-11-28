# InterFacer Contract Compiler — Standard Examples & Authoring Blueprint (`compiler/examples/`)

> **경고 (런타임·실데이터 격리 필수)**
> - 이 폴더(`compiler/examples/`) 내부의 파일을 실운영 구동 폴더인 **`data/templates/`** 또는 **`data/policies/`** 아래로 복사하지 마십시오. 런타임 `JsonPolicyRepository`는 해당 두 루트 하위를 전수 자동 스캔하므로 예시 계약이 실운영 상담 카탈로그에 노출됩니다.
> - 예시 컴파일 시에는 반드시 기본 `appsettings.json` 대신 **예시 전용 설정 파일(`normalizer.appsettings.json`)을 CLI 첫 번째 인자로 전달**하십시오.
> - **기존 초기 파일 주의**: `compiler/sources/kb_personal_silson_202605_source.json`은 초기 PoC 단계에서 발췌된 레거시 파일로 일부 약식 표기(`=>`, 합성 리드문 등)가 남아 있습니다. **향후 모든 신규 계약·도메인 작성 및 리팩토링의 단일 정본 기준(SSOT)은 본 `compiler/examples/`입니다.**

---

## 1. 이 폴더의 목적

`InterFacer`의 컨트랙트 컴파일러(`compiler/src/InterFacer.Normalizer`)는 **수동 태그·수동 시트 매핑·수동 조항 링크가 전혀 없는 순수 원문(`source.json`)** 과 **도메인 공통 템플릿(`data/templates/<domain_id>/`)** 만을 입력받아 `data/policies/`의 런타임 패키지를 자동 컴파일합니다.

본 `compiler/examples/` 세트는 신규 작업자 또는 다른 AI 세션이 별도의 구두 설명 없이도 다음 두 작업을 100% 일관된 품질로 수행할 수 있도록 설계된 **표준 교보재 겸 실행 가능한 참조 구현체**입니다:
1. **신규 계약 원문 정규화**: 100페이지 이상의 복잡한 약관(다단 표, 병합 표, `<별표>`·`<붙임>`, 단서 조항, 복수 특약 등)을 오차 없이 `compiler/sources/*.json`으로 변환해 `data/policies/` 패키지로 컴파일.
2. **도메인 템플릿 확장 및 신규 도메인 구축**: 보험 외 타 도메인이나 신규 특약 등장 시 6종 도메인 템플릿을 정합성 있게 설계·보강.

---

## 2. 5분 온보딩 열람 순서 및 원클릭 컴파일 시작법

> **원클릭 새 계약서 컴파일 (시동 모터 프롬프트)**:
> 새 세션에서 계약서 PDF를 첨부하고 **`"@compiler/examples/COMPILE_PROMPT.md 에 적힌 절차대로 컴파일해 줘"`** 라고 지시하면, 아래 규범 열람부터 구간 분할 발췌·컴파일·미등록 법령 후보 보고까지 전 과정이 자동으로 진행됩니다. ([COMPILE_PROMPT.md](COMPILE_PROMPT.md))

1. **[AUTHORING_GUIDE.md](AUTHORING_GUIDE.md)**: 원문 텍스트를 `source.json`으로 옮기는 허용 변환 규칙(`V1~V6`), 영역(`zone`)·역할(`clauseRole`) 결정 트리, 도메인 공통 템플릿 6종(`master_statute_template.json` 및 거대 별표 `statute_tables/` 포함), 제출 전 체크리스트 및 **오답 반례 10종**을 확인합니다.
2. **[PATTERN_AND_BOUNDARY_SPEC.md](PATTERN_AND_BOUNDARY_SPEC.md)**: 실제 112페이지 KB 약관에서 추출한 25개 복합 원문 패턴(`P01~P25`) 처리법과 현행 컴파일러 코드의 경계 지점(`B01~B16`) 대응 지침을 확인합니다.
3. **[insurance_mini_silson/](insurance_mini_silson/README.md)**: `0_raw_excerpt/`(날것의 추출 원문) → `1_templates_sample/`(압축 템플릿 6종) + `2_source_sample/`(정예 17블록 입력) → `3_compiled_output_sample/`(컴파일러 자동 생성 결과물)의 1:1 인과관계를 대조합니다.
4. **[_skeletons/](_skeletons/)**: 새 계약이나 새 도메인을 시작할 때 빈 골격 파일을 복사해 `__UPPER_SNAKE__` 플레이스홀더를 채웁니다.

---

## 3. 원커맨드 실행 및 검증 방법

저장소 루트(`d:\PJ_IF`)에서 아래 명령 한 줄로 미니 예시 전체 컴파일·무결성 검사·골든 쿼리 시뮬레이션을 재현할 수 있습니다(실운영 `data/` 무접촉):

```powershell
dotnet run --project compiler/src/InterFacer.Normalizer/InterFacer.Normalizer.csproj -- compiler/examples/insurance_mini_silson/normalizer.appsettings.json
```

### 종료 코드(Exit Code) 기준
- `0`: 무결성 검사 전 항목 PASS + 골든 쿼리 리콜 `100%` 통과 (정상)
- `1`: 설정 파일 또는 필수 입력 파일 경로 누락
- `2`: 패키지 무결성 검증 실패 (`VerbatimExactMatch`, 태그/시트필드 누락, 단서 `StrictShortCircuit` 오지정, 불용 태그 잔류, 외장 별표 오류 등)
- `3`: 골든 쿼리 리콜 시뮬레이션 실패 (`RecallSimulator`)
