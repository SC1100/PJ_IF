# `insurance_mini_silson` — 112p 실전 약관 발췌 자급자족 미니 예시 세트

이 폴더는 실제 112페이지 **KB개인실손의료비보험 약관** 원문에서 가장 까다로운 구조적 패턴들만 정예 발췌(규범 14블록 + 비규범 노이즈 3블록 + 순화어 3쌍)하여, **`0_raw_excerpt` → `1_templates_sample` + `2_source_sample` → `3_compiled_output_sample`** 의 전 과정을 외부 실데이터 접촉 없이 100% 독립 재현하는 표준 참조 세트입니다.

---

## 1. 실행 방법

저장소 루트(`d:\PJ_IF`)에서 실행:

```powershell
dotnet run --project compiler/src/InterFacer.Normalizer/InterFacer.Normalizer.csproj -- compiler/examples/insurance_mini_silson/normalizer.appsettings.json
```

> `3_compiled_output_sample/` 하위의 모든 JSON 파일은 위 명령으로 자동 생성된 스냅샷입니다(**수동 편집 절대 금지**).

---

## 2. 블록 × 원문 패턴(`P01~P25`) 커버리지 매트릭스

| # | `clauseId` | 스코프 | `zone` / `clauseRole` | 물리 페이지 | 시연 패턴 및 검증 포인트 |
| :---: | :--- | :--- | :--- | :---: | :--- |
| 1 | `base::att1-admission` | `base` | Glossary / Definition | p.35~36 | **P08, P10, P15**: 페이지 걸침 용어 정의 결합 + `[입원]` 자동링크 앵커 + `의료법` 인용 |
| 2 | `base::art3-injury-1` | `base` | Normative / Coverage | p.10~12 | **P01~P03, P05, P06, P08**: 2단 래퍼표 + `V5a` 긴 조건 `<표1>` + 분수 산식 `\n` 보존 + 다음 쪽 밀림 각주 결합 |
| 3 | `base::art4-disease-3-6` | `base` | Normative / Exclusion | p.18 | **P08, P13, P24**: 제5조 아래 밀린 표 말미 복원 + 1단어 면책 `"6. 간병비"` (`Strict` + `ItemSpecific`) |
| 4 | `base::art4bis-1` | `base` | Normative / Exclusion | p.18 | **P17**: 제4조의2 비급여 기본형 미보상 특약 라우팅 (`Strict` + `EncounterWide`) |
| 5 | `base::art5-1to3` | `base` | Normative / Limit | p.18 | **P15**: 보통약관 연간 가입금액 한도 (`Limit` 역할) |
| 6 | `addendum_y2k::art1to2` | `addendum_y2k` | Normative / Exclusion | p.38 | **P18**: 전역 필수 추가약관 (`Addendum`, `isMandatory: true`) |
| 7 | `rider_severe::art2-musculo` | `rider_severe` | Glossary / Definition | p.39 | **P05, P09**: 세로쓰기 셀(`근\n골\n격...`) 복원 + `주)` 각주 부착 |
| 8 | `rider_severe::art2-injection` | `rider_severe` | Glossary / Definition | p.40 | **P05, P09, P10**: 세로 병합(`V5a-rowspan`) 평탄화 `[주사료]`·`[항암제]` + ATC `*` 각주 |
| 9 | `rider_severe::art2-2-junyong` | `rider_severe` | Glossary / Definition | p.41 | **P11**: 보통약관 제2조 용어 준용 규정(합성 리드문 없는 정석) |
| 10 | `rider_severe::art3-3major-1` | `rider_severe` | Normative / Coverage | p.45~46 | **P04, P05, P20**: 3열 병합 표(`V5b` + `V5b-colspan`) 파이프 직렬화 + 10회 호전 기준 각주 |
| 11 | `rider_severe::art4-disease-3-2` | `rider_severe` | Normative / Exclusion | p.51 | **P12, P13**: 영양제·비타민제 (`ConditionalWithException` + `ItemSpecific` + 동일 스코프 `[주사료]` 링크) |
| 12 | `rider_severe::art4-common-1-sleep` | `rider_severe` | Normative / Exclusion | p.53~54 | **P12, P14, P23, P24**: 코골음·수면무호흡증 `G47.3` (`Conditional` + `EncounterWide` + `(4)공통 주)` 리드) |
| 13 | `rider_severe::art4-common-3-vaccine` | `rider_severe` | Normative / Exclusion | p.53~54 | **P12, B08**: 예방접종 `(... 예방주사 제외)` 괄호 역단서 정밀 마스킹 보호 (`Conditional` + `EncounterWide`) |
| 14 | `rider_non_severe::art4-disease-3-17` | `rider_non_severe` | Normative / Exclusion | p.68 | **P13, P20, B05, V3**: 특약2 질병비급여 17호 근골격계 면책 (`Strict` + `ItemSpecific`, 원문 중복 어절 보존, `비중증` 무오염) |
| 15 | `noise::p08-summary-glossary` | `base` | `ReferenceContext` | p.08 | **P21**: 앞부분 비규범 보험용어 해설 Stage N1 자동 필터링 |
| 16 | `noise::p55-premium-table` | `rider_severe` | `ExcludedBoilerplate` | p.55 | **P21**: 갱신 보험료 단순 예시표 자동 필터링 |
| 17 | `noise::p103-statute-appendix` | `base` | `StatuteAppendix` | p.103 | **P21, B11**: 부록 `【법규7】 상법` 전재 자동 필터링 (법령 색인 오염 차단) |

- **불용 태그 자동 소거 검증**: `master_tag_template.json`의 총 18개 태그 중 원문에 등장하지 않는 더미 태그 2종(`치아보철임플란트`, `운전자형사합의`)이 `active_menu.json` 컴파일 시 자동 제거되고 `ActiveMenuWhitelistGuard`에서 차단됨을 실증합니다.
- 실운영 `data/templates/insurance/`와의 세부 규칙 차이는 상위 [`../PATTERN_AND_BOUNDARY_SPEC.md`](../PATTERN_AND_BOUNDARY_SPEC.md) 3장을 참고하십시오.
