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

---

## To Do

- [ ] `external_refs.json`에 기록된 외부 인용 법조문·시행령·고시 원문을 필요 시 참조하는 후속 프로세스 설계 및 연동
- [ ] KB개인실손 나머지 담보 범위(상해비급여, 특별약관2 비중증 비급여, 보통약관 급여) 점진적 정규화 확장
- [ ] 런타임 백엔드 엔진(`InterFacer.Core` / `Cli` / `Inspector`) Phase 1~3 본 구현 착수
