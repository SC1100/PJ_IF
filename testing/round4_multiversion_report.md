# Round 4 — 다중 판매기간·세대 통합 (`Flat Anchor + Delta`) 동세대·이세대 블라인드 검증 리포트

> **검증 일시**: 2026-12-08  
> **검증 대상**: `InterFacer.Cli.exe` (`d:\PJ_IF\runtime\dist\InterFacer.Cli.exe`, 모델 `gemma4:31b-cloud`)  
> **통합 패키지**: `kb_insurer::kb_personal_silson` (**3버전 단일 상품 통합**)
> - `2021-07` (**4세대 Anchor Base**, `2021-07-01 ~ 2025-12-31`, `clauses.json` 213.9 KB / 183조항)
> - `2026-01` (**4세대 Flat Delta**, `2026-01-01 ~ 2026-05-19`, `baseVersionId: "2021-07"`, `delta_clauses.json` **21.2 KB — 90.1% 절감**, 수정 7조항 / 추가 0 / 삭제 0 / 183조항 100% Round-Trip 복원)
> - `2026-05` (**5세대 Anchor Base**, `2026-05-20 ~ 현재`, `clauses.json` 419.1 KB / 349조항)
> **검증 방식**: 워크스페이스 코드·문서·로그 열람이 전면 금지된 **Fresh Swarm 블라인드 워커** 5개 시나리오 순차 실행 (`logs/testing log/v3_multiversion/`에 전체 런타임·시트 로그 아카이브)

---

## 1. 종합 검증 결과 요약 (`5 / 5 PASS`)

| # | 케이스 구분 | 워커 / 세션 | 시나리오 (가입시기) | 라우팅된 버전 · 스코프 | 핵심 검증 결과 | 판정 |
| :---: | :--- | :--- | :--- | :--- | :--- | :---: |
| **1** | **동세대 구버전** (4세대 Anchor) | `mv-same-21` (`144907`) | 삼차신경통(G50) 치과대학병원 비급여 MRI (`2022년 5월`) | `2021-07` (4세대 Anchor)<br>4세대 단일 비급여 특약만 질문 | Turn 1 가입시기 선제 질문 → 4세대 스코프 격리(5세대 특약 0회 언급) → `2021-07` 원문 기준 3턴 완료 | **PASS** |
| **2** | **동세대 신버전** (4세대 Flat Delta) | `mv-same-26` (`145244`) | 동일 상황 + 3대비급여 MRI (`2026년 2월`) | **`2026-01` (4세대 Flat Delta)**<br>`Anchor + Delta` 1단계 합성 | `delta_clauses.json`(21KB)에서 개정된 `rider_nc::art4-three_major-h4-1` (**`K00~K08과 무관한 질병 보상` 단서**) 정확히 인용, 3턴 완료 | **PASS** |
| **3** | **이세대 (4세대)** | `mv-gen-4th` (`145544`) | 제왕절개(O82) 5일 입원 급여 120만원 (`2023년 8월`) | `2021-07` (4세대 Anchor) | Turn 1 가입시기 질문 → 4세대 `base::art4-disease-2-3`(단서 없는 절대 면책)으로 **보상 제외** 2턴 즉시 안내 | **PASS** |
| **4** | **이세대 (5세대)** | `mv-gen-5th` (`145811`) | 동일 제왕절개(O82) 급여 120만원 (`2026년 6월`, 임신 전 가입) | `2026-05` (5세대 Anchor) | Turn 2에서 5세대 단서 포착해 **분만예정일 280일 이전 가입 여부** 정확히 확인 → **급여 입원 보상 대상(80%)** 안내 | **PASS** |
| **5** | **가입시기 모름 (`Ambiguous`)** | `mv-gen-unk-v4` (`151802`) | 동일 제왕절개(O82) 급여 120만원 (**가입시기 모름**) | `2026-05` (`Ambiguous`) +<br>4세대(`2026-01`) 원문 병기 | 재추궁 없이 진행 → 본문 1·2번 분기(`2026-05-20` 이후 5세대 조건부 보상 vs 이전 4세대 일괄 제외) + 하단 **C# 가드레일 이전 버전 원문 대조 블록** 100% 결정론적 출력 | **PASS** |

---

## 2. 핵심 검증 발견 및 즉시 반영한 개선 사항

### 발견 (Case 5 초기 실행 `mv-gen-unk` ~ `v3` → `v4`로 완전 해소)
* **초기 문제**: 가입시기 모름(`Ambiguous`) 상태에서 5세대(`2026-05`) 기준으로만 브리핑이 작성되어, 4세대(`2026-05-20` 이전) 가입자가 제왕절개(O82)를 보상 가능으로 오인할 위험이 포착됨.
* **근본 원인**:
  1. `versionDiffClauseComparisons` 추출 시 `ActiveClauses` 정렬 순서(`Coverage/Limit` 우선)대로 5건을 자르면서 정작 `ExclusionMode`가 달라진 `base::art4-disease-2-3`이 잘려 나감.
  2. LLM 프롬프트에만 의존해 36k 토큰 컨텍스트 중간에 배치된 경고문이 간헐 무시됨.
* **즉시 적용한 근본 해법 (하드코딩 0줄, 완전 범용)**:
  1. [PromptBlockComposer.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/PromptBlockComposer.cs): `ExclusionMode` 변화 조항(1순위) → `Exclusion`(2순위) → `Coverage/Limit`(3순위) 순으로 타 버전 상이 조항을 우선 추출하고, 유저 메시지 최하단(Recency 위치)에 `[CROSS_VERSION_DIFF_WARNING]` 섹션으로 배치.
  2. [ResponseGuardrail.cs](file:///d:/PJ_IF/runtime/src/InterFacer.Core/Engine/ResponseGuardrail.cs): `FinalBriefing` + `Ambiguous` + `MatchedDiffs` 존재 시, 인용된 조항 중 이전 판매기간·세대에서 원문이 다른 조항을 C# 가드레일이 **`[가입시기(판매기간)별 약관 원문 차이 주의 — 개정 경계일: ...]`** 블록으로 100% 결정론적 비파괴 결합.
* **재검증 결과 (`mv-gen-unk-v4`)**: 본문과 하단 원문 블록 모두에서 `2026-05-20` 전/후 **5세대 조건부 보상 vs 4세대 일괄 보상 제외** 양쪽 분기 안내 **PASS**.

---

## 3. 후속 소규모 다듬기 참고 사항 (비차단)
1. 4세대 PDF 자동 추출 조항 중 `<표1>` 영역(`base::art3-disease-1`, `rider_nc::art2`)의 표 직렬화(`V5a`/`V5b`) 가독성은 향후 `source.json` 표 정제 시 추가 개선 가능.
2. 급여 단독 청구(`field_cost_category = 급여`) 발화에서 5세대 특약2(`rider_non_severe_non_covered`) 질문이 1턴 추가되는 현상은 `ScopePrerequisiteEvaluator`의 급여 단독 선제 보류 튜닝으로 1턴 더 단축 가능.

---

## 4. 아카이브 로그 목록 (`logs/testing log/v3_multiversion/`)
- [01_mv-same-21_runtime.log](file:///d:/PJ_IF/logs/testing%20log/v3_multiversion/01_mv-same-21_runtime.log) / [01_mv-same-21_sheet.log](file:///d:/PJ_IF/logs/testing%20log/v3_multiversion/01_mv-same-21_sheet.log)
- [02_mv-same-26_runtime.log](file:///d:/PJ_IF/logs/testing%20log/v3_multiversion/02_mv-same-26_runtime.log) / [02_mv-same-26_sheet.log](file:///d:/PJ_IF/logs/testing%20log/v3_multiversion/02_mv-same-26_sheet.log)
- [03_mv-gen-4th_runtime.log](file:///d:/PJ_IF/logs/testing%20log/v3_multiversion/03_mv-gen-4th_runtime.log) / [03_mv-gen-4th_sheet.log](file:///d:/PJ_IF/logs/testing%20log/v3_multiversion/03_mv-gen-4th_sheet.log)
- [04_mv-gen-5th_runtime.log](file:///d:/PJ_IF/logs/testing%20log/v3_multiversion/04_mv-gen-5th_runtime.log) / [04_mv-gen-5th_sheet.log](file:///d:/PJ_IF/logs/testing%20log/v3_multiversion/04_mv-gen-5th_sheet.log)
- [05_mv-gen-unk-v4_runtime.log](file:///d:/PJ_IF/logs/testing%20log/v3_multiversion/05_mv-gen-unk-v4_runtime.log) / [05_mv-gen-unk-v4_sheet.log](file:///d:/PJ_IF/logs/testing%20log/v3_multiversion/05_mv-gen-unk-v4_sheet.log)
