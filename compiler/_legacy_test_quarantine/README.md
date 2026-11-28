# 구버전(v3 프로토타입) 40조항 부분 테스트 컴파일 산출물 격리 보관소

이 폴더는 `2026-11-28` 클린룸(`fresh` 워커) 정식 전수 컴파일 시뮬레이션 착수 직전, **기존 40조항 프로토타입 테스트 컴파일 당시 생성·사용되었던 파일들을 삭제 없이 100% 원형 보존·격리**한 아카이브입니다.

- 런타임 데이터 폴더(`data/policies/`)나 현행 컴파일 소스 폴더(`compiler/sources/`)에서는 완전히 분리되어 런타임 로더(`JsonPolicyRepository`) 및 신규 컴파일에 일절 간섭하지 않습니다.

## 보관 목록
- `compiler/sources/`
  - `kb_personal_silson_202605_source.json` (구 40조항 부분 발췌본)
  - `golden_queries_kb_silson.json` (구 13건 골든 쿼리)
- `compiler/candidates/insurance/`
  - `lexicon_candidates.json`, `statute_candidates.json` (구 40조항 기준 후보 큐)
- `compiler/appsettings_backup/appsettings.json` (시뮬레이션 전 Normalizer 설정 백업)
- `data/policies/kb_insurer/kb_personal_silson/` (구 40조항 컴파일 패키지 전체 + `validation_report.json`)
- `data/templates_pre_run_snapshot/insurance/` (`fresh` 워커 보강 전 도메인 템플릿 6종 + 외장 별표 스냅샷)
