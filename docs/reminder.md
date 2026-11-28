# Reminder

> **문서 목적**: 이 문서는 **직접 확인하며 놓치지 말아야 할 과거 주요 작업(Did)과 앞으로 진행·챙겨야 할 예정 사항(To Do)**을 기록하는 개인 리마인더 문서입니다.

---

## Did

- [x] 키워드·태그·제어 마커 3-Tier 모듈형 분리 구조화 및 `InterFacer.Normalizer` 구축 완료 (2026-11-26)
- [x] 약관 내 인용 법령·시행령·시행규칙·고시 별도 색인(`external_refs.json`) 자동 추출기 반영 (2026-11-26)
- [x] 태그 체계를 3-Layer 느슨한 표지(`L1 대분류` / `L2 분기축` / `L3 세부특칙` + C# `implies` 자동함의) 및 단일 명사 구어체 사전(1글자 어절 경계 인식)으로 고도화 완료 (2026-11-26)
- [x] 오프라인 마스터 템플릿(`data/templates/`) vs 계약 전용 런타임 메뉴판(`active_menu.json`) 분리, 닫힌 집합 선택 강제 프롬프트·가드레일 구축 및 수동 태그 없는 100% 프로세스 자동 생성·검증 완료 (2026-11-26)
- [x] 개정 `architecture.md` 기준 `InterFacer.Normalizer` 동기화 완료 — 런타임 `data/templates/` 공동 참조 명시, `exclusiveGroup`·`factSeeds` 잔재 0건 완전 제거, `sheet_field_template.json` 및 조항별 `requiredFieldIds` 단일 매핑 자동 생성·검증 반영 (2026-11-26)
- [x] 면책 조항 적용 범위 마커(`exclusionScope`: `EncounterWide` 전체 면책 vs `ItemSpecific` 세부 비용 항목 한정 면책) 외부 규칙 기반 자동 컴파일 및 골든 쿼리 검증 반영 완료 (2026-11-27)
- [x] Swarm 다중 검증 기반 `compiler/examples/` 표준 예시·스켈레톤 세트(규범 문서 3종 + `_skeletons/` + 112p 발췌 자급자족 `insurance_mini_silson/`) 구축 및 컴파일러 경계(`B01~B16`) 명세화 완료 (2026-11-28)
- [x] 시동 모터 컴파일 프롬프트(`compiler/examples/COMPILE_PROMPT.md`), 도메인 공통 법령·외장 별표 사전(`master_statute_template.json` + `statute_tables/` + `statute_candidates.json`) 및 `compiler/` · `runtime/` · 순수 `data/` 3축 디렉토리 재정렬 완료 (2026-11-28)
- [x] 클린룸(`Gemini 4 Neon XHigh`, `fresh`) 블라인드 시뮬레이션을 통한 `KB개인실손의료비보험(112p)` 381개 전 규범 조항 1차 컴파일, 구버전 산출물 격리(`compiler/_legacy_test_quarantine/`), 워커 사유 질의 및 심층 감사 보고서(`compiler/COMPILATION_AUDIT_REPORT.md`) 작성 완료 (2026-11-28)

---

## To Do

- [ ] `compiler/COMPILATION_AUDIT_REPORT.md` 도출 이슈(381조항 규모 `MaxActiveClauses` 슬롯 경합, `항암항생희귀약제.implies` 교차 오염, `issue_severe_disease_causality` 과잉 부착, `Procedure` 조항 범위·오태깅, `제33조` 자동 링크 등) 사용자와 협의 후 순차 개선 및 E2E `44/44` 완결
- [ ] `compiler/candidates/insurance/statute_candidates.json`(70건) 및 `lexicon_candidates.json`(47건) 중 핵심 고시·별표·순화어를 도메인 공통 템플릿(`master_statute_template.json`, `statute_tables/`, `master_lexicon_template.json`)에 선별 편입하고 런타임에 연동
- [ ] Swarm 검증에서 발굴된 컨트랙트 컴파일러(`InterFacer.Normalizer`) 잔여 고도화 백로그 반영 (`B05` 컴파일 시점 부정 접두사 방어, `B06` 비보험 도메인 하드코딩 외부화, `B10` 한글 조사 인접 KCD 정규식, `B11` 꺾쇠 내 조문 추출, `B13` 다중 버전 매니페스트 병합)
