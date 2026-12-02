# PJ_IF (`InterFacer`) — 전체 프로젝트 폴더 및 파일 구조 안내서

> **최종 기준일**: 2026-11-29  
> **용도**: 프로젝트 내 모든 폴더와 파일이 **무슨 내용을 담고 있고 어떤 역할을 하는지** 한눈에 찾기 위한 전체 지도(Map) 문서입니다.  
> *(빌드 캐시인 `bin/`, `obj/`와 누적 기록용 파일인 `logs/*`, `data/sessions/*` 내부 개별 기록 파일은 생략하고 폴더 역할만 표기했습니다.)*

---

## 1. 한눈에 보는 4대 핵심 축 (전체 흐름)

```text
[1. policy/] 원본 약관 보관함 (.pdf)
     │
     ▼  (COMPILE_PROMPT.md 절차에 따라 원문 정규화 & 컴파일)
[2. compiler/] 오프라인 컨트랙트 컴파일러 (원문 발췌본 · 정규화 C# 엔진 · 작성 가이드 · 미등록 후보함)
     │
     ▼  (정제 완료된 실행용 패키지 자동 출력)
[3. data/] 순수 런타임 구동 데이터 (도메인 공통 템플릿 · 법령 사전 · 컴파일된 보험 패키지 · 채팅 프롬프트)
     │
     ▼  (실시간 로드 & 대화형 상담 수행)
[4. runtime/] 실시간 상담 엔진 & 실행 파일 (CLI 채팅창 · 실시간 시트/로그 미러링 창 · 코어 규칙 엔진)
```

---

## 2. 전체 디렉토리 트리 및 파일별 역할 상세

```text
d:\PJ_IF\
├── InterFacer.sln                              # 전체 C# 솔루션 파일 (compiler 1개 + runtime 5개 프로젝트 통합 관리)
├── PROJECT_STRUCTURE.md                        # [본 문서] 프로젝트 전체 폴더·파일 트리 및 역할 주석 안내서
├── WhitePaper.md                               # 프로젝트 개념 백서 (능동형 인터페이스 'Questionize' 철학 및 목표 정의)
├── Orchestrate.md                              # 멀티 세션/역할 간 작업 분담 및 협업 조율 기준 문서
├── implementation_roadmap.md                   # 런타임·컴파일러 단계별 구현 로드맵 및 체크리스트
├── InterFacer.Cli.exe - 바로 가기.lnk           # runtime/dist/InterFacer.Cli.exe 를 바로 실행하기 위한 윈도우 바로가기
│
├── policy/                                     # [원본 보관함] 가공 전 계약서·보험약관 PDF 원본 파일들을 두는 곳
│   └── 20260520_KB개인실손의료비보험 약관.pdf    # 2026년 5월 개정 KB개인실손의료비보험 원본 약관 (총 112페이지)
│
├── compiler/                                   # [컴파일러 전용 공간] 계약서 원문을 런타임용 데이터로 정제·변환하는 모든 도구와 자산
│   ├── COMPILATION_AUDIT_REPORT.md             # 클린룸(fresh 워커) 전수 컴파일 시뮬레이션 감사 결과 및 워커 질의응답 디버그 보고서
│   │
│   ├── examples/                               # 신규 계약서·타 도메인 컴파일 시 기준이 되는 작성 표준·시동 프롬프트·견본 세트
│   │   ├── COMPILE_PROMPT.md                   # [시동 모터 프롬프트] 새 세션에서 PDF와 함께 던져 컴파일 전 과정을 자동 수행시키는 지시서
│   │   ├── README.md                           # examples 폴더 온보딩 순서 및 원커맨드 테스트 실행 안내
│   │   ├── AUTHORING_GUIDE.md                  # 원문 직렬화 규칙(V1~V6), 영역/역할 분류, 동질성 분할, 가산형 책갈피 원칙 및 금지 반례 13종
│   │   ├── PATTERN_AND_BOUNDARY_SPEC.md        # 약관 실전 원문 패턴 25종(P01~P25) 처리법 및 현행 컴파일러 기술 경계 16종(B01~B16) 명세
│   │   │
│   │   ├── _skeletons/                         # 완전히 새로운 도메인이나 신규 계약을 처음 만들 때 복사해서 시작하는 빈 JSON 틀 모음
│   │   │   ├── normalizer.appsettings.skeleton.json   # 신규 계약 컴파일용 설정 파일 빈 틀
│   │   │   ├── source.skeleton.json                   # 신규 약관 원문 입력(source.json) 빈 틀
│   │   │   ├── golden_queries.skeleton.json           # 신규 계약 리콜 검증용 질문 세트(24슬롯 기준) 빈 틀
│   │   │   └── templates/__domain_id__/               # 신규 도메인 구축용 공통 템플릿 6종 + 외장 별표 빈 틀
│   │   │       ├── master_tag_template.json           # [빈 틀] 3-Layer 태그 정의
│   │   │       ├── master_lexicon_template.json       # [빈 틀] 약관 신호어 및 일상어 사전
│   │   │       ├── sheet_field_template.json          # [빈 틀] 상담 시트 확인 항목 정의
│   │   │       ├── master_issue_template.json         # [빈 틀] 실무 심사 쟁점 안내문 정의
│   │   │       ├── master_statute_template.json       # [빈 틀] 도메인 공통 법령·고시 사전
│   │   │       ├── normalization_rules.json           # [빈 틀] 조문 선별 정책(articleInclusionPolicy)·단서·링크·점수 규칙
│   │   │       └── statute_tables/
│   │   │           └── __table_id__.skeleton.json     # [빈 틀] 질환·시술 대량 나열형 외장 별표 파일
│   │   │
│   │   ├── insurance_mini_silson/              # 실운영 데이터를 건드리지 않고 컴파일러 기능을 1초 만에 검증하는 14조항 축소판 자급자족 예제
│   │   │   ├── README.md                       # 미니 예제 구성 및 검증 포인트 설명
│   │   │   ├── normalizer.appsettings.json     # 미니 예제 전용 격리 실행 설정 파일
│   │   │   ├── 0_raw_excerpt/                  # PDF에서 발췌한 원문 텍스트(raw_excerpt.txt) 및 줄 번호 추적표(trace_map.md)
│   │   │   ├── 1_templates_sample/insurance_mini/  # 미니 예제용 독립 도메인 템플릿 6종 + 별표6 외장 테이블 샘플
│   │   │   ├── 2_source_sample/                # 미니 예제용 정석 입력 원문(source.json) 및 검증 질문 10건(golden_queries.json)
│   │   │   └── 3_compiled_output_sample/       # 미니 예제 컴파일 결과 스냅샷 (policies/, 후보 큐 2종, 실행 로그 RUN_LOG.txt)
│   │   │
│   │   └── non_insurance_canary/               # 향후 비보험 도메인(임대차·통신 등) 확장 검증을 위한 안내 폴더
│   │       └── README.md                       # 비보험 도메인 확장 시 점검할 컴파일러 외부화 과제 정리
│   │
│   ├── prompts/                                # 컴파일 시점에만 선택적으로 쓰는 보조 AI 프롬프트 (런타임 미사용)
│   │   └── normalizer_tagger.md                # LLM 보조 태거 사용 시 마스터 태그 목록 안에서만 태그를 고르게 하는 프롬프트
│   │
│   ├── sources/                                # [컴파일 입력본] 계약서 PDF에서 무변형 발췌한 순수 원문과 검증용 골든 질문지
│   │   ├── kb_personal_silson_202605_source.json       # KB개인실손(2026-05) 정식 원문 입력본 (349개 규범·정의 블록 + 노이즈 7개 + 순화어 51쌍)
│   │   ├── golden_queries_kb_silson.json               # KB개인실손 컴파일 품질·리콜 100% 검증용 대표 질문 20건 세트 (24슬롯 기준)
│   │   └── kb_personal_silson_202605.appsettings.json  # KB개인실손 전용 컴파일 경로 지정 설정 파일
│   │
│   ├── candidates/                             # [미등록 후보함] 컴파일 중 템플릿/사전에 아직 없는 용어·법령만 자동으로 모아두는 대기 큐
│   │   └── insurance/
│   │       ├── lexicon_candidates.json         # 약관 의학용어 순화표 등에서 새로 추출된 미등록 일상어·순화어 후보 목록 (47건)
│   │       └── statute_candidates.json         # 약관 본문에 인용되었으나 아직 법령 사전에 설명이 안 적힌 법령·고시·별표 목록 (61건)
│   │
│   ├── _legacy_test_quarantine/                # [구버전 격리 보관소] 초기 40조항 테스트 시절 파일들을 삭제 않고 격리 백업해 둔 아카이브
│   │   ├── README.md                           # 격리 보관 배경 및 내부 백업 목록 설명
│   │   ├── compiler/                           # 구 40조항 source.json, 13건 golden_queries, 후보 큐, 구 appsettings 백업
│   │   └── data/                               # 구 40조항 컴파일 산출물 및 개편 전 도메인 템플릿 스냅샷 백업
│   │
│   └── src/InterFacer.Normalizer/              # [컨트랙트 컴파일러 본체] 원문 입력 + 도메인 템플릿으로 런타임 패키지를 찍어내는 C# 콘솔 앱
│       ├── InterFacer.Normalizer.csproj        # 컴파일러 프로젝트 빌드 정의 파일 (.NET 8.0)
│       ├── appsettings.json                    # 기본 실행 시 참조할 입출력 경로 설정 파일 (현재 KB개인실손 연결)
│       ├── Program.cs                          # 컴파일러 CLI 진입점 (파이프라인 실행 → 검증 리포트 저장 → 후보 큐 저장 → 종료코드 반환)
│       ├── Abstractions/
│       │   └── INormalizerComponents.cs        # 6단계 정규화 파이프라인 각 모듈의 인터페이스 정의
│       ├── Options/
│       │   └── NormalizerOptions.cs            # appsettings 및 normalization_rules.json(조문 선별 정책·24슬롯 점수 규칙 등) 설정 모델
│       ├── Models/
│       │   ├── RawSourceModels.cs              # 입력 파일(source.json, 용어순화표) 데이터 구조 모델
│       │   ├── DomainModels.cs                 # 도메인 공통 템플릿 6종·외장 별표·후보 큐 데이터 구조 모델
│       │   ├── PolicyPackageModels.cs          # 최종 출력 패키지(manifest, active_menu, clauses, metadata, external_refs) 모델
│       │   └── ValidationModels.cs             # 골든 쿼리 및 검증 리포트(validation_report.json) 데이터 구조 모델
│       ├── Pipeline/
│       │   ├── PolicyNormalizationPipeline.cs  # Stage N1~N5 전체 정규화 흐름을 순서대로 총괄 실행하는 메인 파이프라인
│       │   ├── JsonDocumentSourceExtractor.cs  # [Stage N1] 비규범 영역(요약서·보험료예시·법규부록 등)을 걸러내고 규범·정의 블록만 통과
│       │   ├── ClauseDecompositionService.cs   # [Stage N2] 원문을 1글자 변형 없이 보존하며 계층 경로(breadcrumb)·상위 리드문 조립
│       │   ├── StatuteCitationExtractor.cs     # [Stage N3a] 본문 내 인용 법률·시행령·고시·별표 번호를 자동 추출 및 미등록 법령 후보 수집
│       │   ├── RuleMarkerExtractor.cs          # [Stage N3b] 질병코드(KCD) 추출, 단서 유무(즉시종결 vs 예외확인), 면책 범위(전체 vs 세부비용) 판별
│       │   ├── DomainTagAndIssueMapper.cs      # [Stage N4] 신호어·스코프 추론으로 3-Layer 태그, 시트 항목(requiredFieldIds), 자동 링크, 쟁점 부착
│       │   ├── OptionalLlmClauseAnnotator.cs   # [Stage N4 보조] 선택적 LLM 기반 보조 태깅 모듈 (기본 비활성, 100% 결정론 컴파일 유지)
│       │   └── ContractMenuCompiler.cs         # [Stage N5] 이 계약에 실제 쓰인 태그만 추려 계약 전용 메뉴판(active_menu.json) 생성 및 불용 태그 소거
│       └── Validation/
│           ├── PolicyPackageValidator.cs       # [Stage N6a] 원문 100% 일치, 조문 선별 정책, 시트 매핑, 하위목 단서 혼재, 외장 별표 등 무결성 검증기
│           ├── RecallSimulator.cs              # [Stage N6b] 골든 쿼리 발화로 조항 리콜(24슬롯)·시트 조립·면책 모드를 사전 시뮬레이션
│           ├── KeywordTagMatcher.cs            # 컴파일 검증 시 이용자 발화에서 일상어·질병코드를 0토큰으로 선매칭하는 매처
│           └── ActiveMenuWhitelistGuard.cs     # 메뉴판에 없는 임의 생성 태그 및 소거된 타 상품 태그를 차단하는 화이트리스트 가드
│
├── data/                                       # [순수 런타임 데이터 공간] 실제 상담 프로그램 구동 시 로드되는 정제 완료 데이터만 보관
│   ├── templates/                              # 도메인별로 모든 계약이 함께 돌려쓰는 공통 기준 틀 (컴파일 시점 + 런타임 상담 시점 공동 참조)
│   │   └── insurance/                          # '보험(insurance)' 도메인 공통 템플릿 세트
│   │       ├── master_tag_template.json        # 보험 도메인 전체 표준 3-Layer 책갈피 태그 47종 정의 및 자동 함의(implies) 관계
│   │       ├── master_lexicon_template.json    # 태그별 약관 원문 매칭 신호어(policySignals), 소비자 일상어(everydayTerms), 질병코드 패턴
│   │       ├── sheet_field_template.json       # 실시간 상담 시트에 조립될 표준 확인 항목 12종(제목, 기입 가이드, 질문 힌트, 서류 힌트)
│   │       ├── master_issue_template.json      # 실무 분쟁·심사 경계 쟁점 8종 설명 및 구비서류 체크포인트 사전
│   │       ├── master_statute_template.json    # 여러 보험 약관이 공동 참조하는 법률·시행령·고시 해설 사전 (외장 별표 연결 지원)
│   │       ├── normalization_rules.json        # 조문 한정 도메인 선별 기준(articleInclusionPolicy), 단서/면책범위 마커, 자동 링크, 24슬롯 점수 규칙
│   │       └── statute_tables/                 # 질환명·코드가 길게 나열된 거대 법령 별표를 분리 저장하는 폴더
│   │           └── copay_special_tbl4_rare_sample.json  # 산정특례 고시 [별표4] 희귀질환 목록 외장 별표 연동 샘플
│   │
│   ├── policies/                               # 컴파일러가 계약서별로 자동 생성한 실행용 약관 패키지 보관소
│   │   └── kb_insurer/                         # 보험사 식별 폴더 (KB손해보험)
│   │       └── kb_personal_silson/             # 상품 식별 폴더 (KB개인실손의료비보험)
│   │           ├── product_manifest.json       # 상품명, 검색 별칭(KB실손 등), 구성 담보·특약(8개 스코프), 판매 버전 목록 정의
│   │           ├── active_menu.json            # 이 상품에서 실제 쓰이는 44개 태그만 남기고 불용 태그(치아보철·운전자 등)를 뺀 전용 메뉴판
│   │           └── versions/
│   │               └── 2026-05/                # 2026년 5월 약관 버전 패키지
│   │                   ├── clauses.json        # 349개 규범·정의 조항의 100% 무변형 원문, 조문 제목, 계층 경로, 상위 리드문
│   │                   ├── metadata.json       # 조항별 자동 부착된 3-Layer 태그, 연결 시트 항목 ID, 면책 모드/범위, 링크 조항, 쟁점·법령 포인터
│   │                   ├── external_refs.json  # 이 버전 약관이 인용한 30개 법령·고시(68개 세부 조항·별표) 색인 목록
│   │                   └── validation_report.json  # 이 버전 컴파일 당시의 무결성 검사 및 19건 골든 쿼리 100% 통과 검증 성적표
│   │
│   ├── prompts/                                # 실시간 채팅 상담(Stage 0 ~ Stage 2) 시 LLM에 주입되는 외부 프롬프트 템플릿
│   │   ├── chat_default.md                     # 기본 일반 대화 폴백 프롬프트
│   │   ├── json_selftest.md                    # LLM 연결 및 JSON 출력 정상 여부 자가진단용 프롬프트
│   │   ├── disclaimer.txt                      # 최종 상담 브리핑 하단에 자동 결합되는 법적 안내 및 면책 고지 문구
│   │   ├── stage0_context_gathering.md         # [Stage 0] 아직 어떤 보험인지 모를 때 상황을 듣고 가입 상품을 특정하는 프롬프트
│   │   ├── stage1_analyzer.md                  # [Stage 1] 이용자 발화에서 메뉴판 내 태그를 고르고 기존 상담 시트 칸을 갱신하는 분석 프롬프트
│   │   └── stage2/                             # [Stage 2] 활성화된 약관 원문을 근거로 질문하거나 최종 브리핑을 작성하는 프롬프트 묶음
│   │       ├── 00_common_rules.md              # 모든 Stage 2 모드 공통 절대 규칙 (약관 원문 유일 기준, 일상어 소통, 이중부정 금지, JSON 규격)
│   │       ├── mode_questionize.md             # 추가 확인 질문 모드 (1순위: 보장 가부·면책 핵심 사실 확인 → 2순위: 비율·액수·특약·가입시기 확인)
│   │       ├── mode_conflict.md                # 이전 답변과 상충되는 내용이 나왔을 때 부드럽게 사실관계를 재확인하는 모드
│   │       └── mode_final_briefing.md          # 모든 확인 완료 또는 면책 확정 시 두괄식 결론 + 약관 근거 + 필요 서류를 안내하는 최종 브리핑 모드
│   │
│   └── sessions/                               # [세션 기록 폴더] 이용자와 나눈 상담 시트 상태 및 대화 내역 JSON(sess_*.json) 자동 저장소 (/resume 이어하기용)
│
├── runtime/                                    # [실시간 상담 런타임 공간] 실제 이용자와 대화하며 약관을 대조·질문·브리핑하는 C# 애플리케이션
│   ├── publish.ps1                             # CLI 및 Inspector를 단일 실행 파일(.exe)로 빌드하여 runtime/dist/ 에 배포하는 스크립트
│   ├── dist/                                   # 빌드 완료된 즉시 실행용 배포 폴더
│   │   ├── InterFacer.Cli.exe                  # 사용자 대화용 메인 콘솔 채팅 실행 파일
│   │   ├── InterFacer.Inspector.exe            # 옆에 띄워 실시간 내부 파이프라인 로그 및 상담 시트 변동을 지켜보는 보조 모니터 실행 파일
│   │   └── appsettings.json                    # 배포본 실행 설정 (사용 LLM 주소·모델명, 활성 슬롯 24개, 실시간 시트/로그 창 자동 실행 여부 등)
│   │
│   ├── src/
│   │   ├── InterFacer.Core/                    # 외부 입출력에 의존하지 않는 순수 상담 규칙·조항 활성화·시트 평가 코어 엔진 라이브러리
│   │   │   ├── InterFacer.Core.csproj          # 코어 라이브러리 프로젝트 파일
│   │   │   ├── Abstractions/                   # 코어 엔진과 외부 인프라를 분리하는 인터페이스 모음
│   │   │   │   ├── IChatSessionService.cs      # 상담 턴 처리 및 세션 초기화/복원 서비스 인터페이스
│   │   │   │   ├── IContractCatalogMatcher.cs  # 상품명·별칭 매칭 인터페이스
│   │   │   │   ├── IDiagnosticSink.cs          # 실시간 디버그 로그·시트 스냅샷 이벤트 출력 인터페이스
│   │   │   │   ├── ILlmClient.cs               # LLM API 호출 추상 인터페이스
│   │   │   │   ├── IPolicyRepository.cs        # 컴파일된 약관 패키지 및 도메인 템플릿 로드 인터페이스
│   │   │   │   ├── IPromptProvider.cs          # 외부 마크다운 프롬프트 로더 인터페이스
│   │   │   │   └── ISessionRepository.cs       # 상담 세션 저장·불러오기 인터페이스
│   │   │   ├── Options/
│   │   │   │   └── AppSettingsOptions.cs       # LLM 프로필, 엔진 슬롯(MaxActiveClauses=24), 저장소, 진단 창 옵션 설정 클래스
│   │   │   ├── Models/
│   │   │   │   ├── ChatModels.cs               # 채팅 메시지 및 LLM 요청·응답 기본 모델
│   │   │   │   ├── ConsultationSheetModels.cs  # 실시간 상담 시트(필드 상태 Pending/Filled/Unknown/Conflict/NotApplicable, 특약 상태 등) 모델
│   │   │   │   ├── PolicyRuntimeModels.cs      # 런타임에 메모리에 올라가는 계약 패키지·조항·북마크·버전 Diff 색인 모델
│   │   │   │   ├── EngineModels.cs             # 조항 활성화 결과 및 턴 행동 지시서(TurnDirective) 모델
│   │   │   │   ├── PipelineDtoModels.cs        # Stage 0 / Stage 1 / Stage 2 LLM JSON 입출력 전송 객체(DTO)
│   │   │   │   └── DiagnosticEvent.cs          # 실시간 인스펙터·로그 기록용 진단 이벤트 모델
│   │   │   ├── Engine/
│   │   │   │   ├── TurnOrchestrator.cs         # ★ 매 턴 전체 상담 흐름(Stage 0 → 선매칭 → Stage 1 → C# 규칙엔진 → Stage 2 → 가드레일) 총괄 지휘자
│   │   │   │   ├── SessionStateMachine.cs      # 상담 단계 상태 전이 관리 (초반 파악 ContextGathering ↔ 탐색 ActiveExploration ↔ 최종 브리핑 FinalBriefing)
│   │   │   │   ├── ContractCatalogMatcher.cs   # 이용자 발화에서 보험 상품명 확정(ExactMatch) vs 일반 보험군 후보(Candidates) 2단계 판별기
│   │   │   │   ├── PolicyIndexBuilder.cs       # 로드된 약관 버전 간 개정 차이(Diff) 색인을 구성하는 빌더
│   │   │   │   ├── KeywordTagMatcher.cs        # 이용자 발화에서 일상어·질병코드를 찾아 즉시 태그를 켜주는 0토큰 선매칭기 (부정 접두사 방어 포함)
│   │   │   │   ├── ActiveMenuWhitelistGuard.cs # Stage 1 AI가 계약 메뉴판 밖의 엉뚱한 태그를 고르면 즉시 걸러내는 차단기
│   │   │   │   ├── ScopePrerequisiteEvaluator.cs # 선택특약 전제조건(급여 단독·비중증 등) 동적 일시 보류 및 번복·추가 시 자동 복구 평가기
│   │   │   │   ├── ClauseActivationEngine.cs   # 가산형 3-Layer 태그 점수 계산으로 상위 24개 조항 + 핵심 시트 고정 조항 + 링크 조항을 켜고 논리순 정렬
│   │   │   │   ├── SheetComposer.cs            # 현재 켜진 핵심 토픽 조항들이 요구하는 확인 항목(requiredFieldIds)만 합쳐 최소 상담 시트를 동적 조립
│   │   │   │   ├── VersionAndRiderScanner.cs   # 개정 경계일 충돌 시 가입시기 확인, 유효 선택특약 실질 조항 활성 시 특약 가입 여부 확인 신호 생성
│   │   │   │   ├── SheetRuleEvaluator.cs       # 시트 상태 갱신, 지배 항목 연동 쟁점 동기화, 단서 보호 브레이크 및 명백한 면책 단락 종료 판정
│   │   │   │   ├── PromptBlockComposer.cs      # Stage 0/1/2 시스템 프롬프트와 약관 원문·법령 사전 좌표([REFERENCED_STATUTES])·시트를 조립
│   │   │   │   ├── ResponseGuardrail.cs        # 환각 조항 ID 인용을 제거하고 최종 브리핑에 DB 무변형 약관 원문과 면책 고지문을 안전하게 결합
│   │   │   │   ├── LlmOutputSanitizer.cs       # LLM 응답에서 코드블록 껍데기나 깨진 JSON 형식을 정제·복구하는 파서 보조기
│   │   │   │   └── BasicChatSessionService.cs  # 초기 1단계 연결 테스트용 단순 채팅 서비스 구현체
│   │   │   └── Utilities/
│   │   │       ├── WorkspacePathResolver.cs    # 실행 위치와 무관하게 프로젝트 루트(d:\PJ_IF) 기준 상대 경로를 정확히 찾아주는 경로 해석기
│   │   │       ├── JsonDeepMerger.cs           # 기본 LLM 설정과 Stage별 오버라이드 설정을 깊이 병합하는 유틸리티
│   │   │       └── DiagnosticEventFormatter.cs # 진단 이벤트와 상담 시트 표를 사람이 읽기 좋은 텍스트 형태로 포맷팅하는 유틸리티
│   │   │
│   │   ├── InterFacer.Infrastructure/          # 파일 입출력, HTTP LLM 통신, 실시간 로그 파일 기록을 담당하는 인프라 계층
│   │   │   ├── InterFacer.Infrastructure.csproj
│   │   │   ├── Config/JsonAppSettingsLoader.cs             # appsettings.json 및 로컬 오버라이드 설정 로더
│   │   │   ├── Llm/ConfigurableLlmClient.cs                # OpenAI 호환 API(Ollama Cloud/로컬 등) 호출 클라이언트
│   │   │   ├── Prompts/FilePromptProvider.cs               # data/prompts/ 내 마크다운 프롬프트 파일 로더
│   │   │   ├── Storage/Json/JsonPolicyRepository.cs        # data/templates/ 및 data/policies/ JSON 패키지 로더
│   │   │   ├── Storage/Json/JsonSessionRepository.cs       # data/sessions/ 내 상담 세션 JSON 저장·복원기
│   │   │   └── Diagnostics/JsonlDiagnosticSink.cs          # logs/ 하위 3종 로그(일반/jsonl/sheet) 실시간 스트리밍 기록 및 오래된 파일 자동 정리
│   │   │
│   │   ├── InterFacer.Cli/                     # 사용자가 직접 명령어를 치고 상담 대화를 나누는 메인 터미널 프로그램
│   │   │   ├── InterFacer.Cli.csproj
│   │   │   ├── appsettings.json                # 개발 실행 시 참조하는 런타임 설정 원본
│   │   │   └── Program.cs                      # 대화 루프, 슬래시 명령(/sheet, /sessions, /resume, /new, /exit), 보조 모니터 창 자동 실행 처리
│   │   │
│   │   └── InterFacer.Inspector/               # 상담 중 내부 엔진 동작이나 상담 시트 변화를 별도 콘솔 창에 실시간 중계하는 뷰어 프로그램
│   │       ├── InterFacer.Inspector.csproj
│   │       └── Program.cs                      # 기본 파이프라인 컬러 로그 스트리밍 모드 및 실시간 상담 시트 미러링(--mode sheet) 모드 구현
│   │
│   └── tests/InterFacer.Core.Tests/            # 런타임 전체 규칙 엔진·저장소·E2E 시나리오 자동 검증 단위 테스트 (총 46개 테스트)
│       ├── InterFacer.Core.Tests.csproj
│       ├── AppSettingsAndLoaderTests.cs        # 설정 파일 병합 및 LLM 연결 유효성 검사 테스트
│       ├── ConfigurableLlmClientTests.cs       # HTTP LLM 클라이언트 요청·응답 및 타임아웃 처리 테스트
│       ├── LlmOutputSanitizerTests.cs          # 깨진 JSON 응답 정제·추출 복구 테스트
│       ├── BasicChatSessionServiceTests.cs     # 기본 세션 대화 연결 테스트
│       ├── PolicyRepositoryAndMatcherTests.cs  # 실운영 보험 템플릿·KB실손 패키지(349조항) 로드 및 2단계 상품 매칭 테스트
│       ├── DeterministicRuleEngineTests.cs     # 19개 골든 쿼리 리콜, Sticky 고정, 단서 보호 브레이크, 특약 지연 스캔, 충돌 우선순위 테스트
│       ├── DiagnosticSinkTests.cs              # 실시간 로그·시트 미러링 파일 생성 및 20개 롤링 정리 테스트
│       └── TurnOrchestratorE2ETests.cs         # 초반 보험 매칭부터 부정 발화 소거, 단서 보호, 단락 종료, 세션 이어하기까지 실전 대화 E2E 통합 테스트
│
├── docs/                                       # [시스템 문서 & 이력] 아키텍처 설계서, 컴파일 설계서, 입문자용 학습 가이드, 누적 작업 로그
│   ├── architecture.md                         # 런타임 전체 시스템 아키텍처 및 2-Stage 상담 엔진 상세 설계 문서 (에이전트 구현 기준서)
│   ├── policy_normalization.md                 # 컨트랙트 컴파일러(6-Stage 정규화·메뉴판·법령 사전·조문 선별 정책) 상세 설계 문서
│   ├── reminder.md                             # 완료된 굵직한 마일스톤(Did)과 앞으로 챙겨야 할 후속 과제(To Do) 체크리스트
│   ├── worklog.md                              # 모든 기능 구현·구조 변경·버그 수정·검증 결과를 시간순으로 누적 기록하는 작업 일지
│   └── guide/                                  # [입문자용 열람·사고 가이드] 휴식기 맥락 유지 및 설계 고민을 위한 친절한 해설 문서 세트
│       ├── 01_easy_architecture_and_runtime_flow.md  # 쉬운 비유와 도식으로 풀어쓴 전체 아키텍처 및 실시간 상담 1턴 로직 흐름 해설서
│       ├── 02_contract_compiler_deep_dive.md         # 112p PDF 계약서가 6단계 컴파일을 거쳐 정제 JSON 패키지로 변신하는 과정·결과물 해부서
│       ├── 03_recent_issues_and_thinking_notes.md    # 최근 실전 테스트(testlog) 유도 오류 원인 해부 및 휴식기 설계 고민 아젠다·복귀 체크리스트
│       └── 04_glossary_and_tuning_cheatsheet.md      # 프로젝트 전용 용어 우리말 사전 및 직접 만져보는 프롬프트·템플릿·설정 튜닝 치트시트
│
├── logs/                                       # [실행 로그 폴더] 상담 실행 시 생성되는 실시간 디버그 기록 저장소 (최신 20개 자동 유지)
│   ├── (루트 *.log)                            # 사람이 읽기 편한 시간순 전체 파이프라인 실행 텍스트 로그
│   ├── jsonl/                                  # 기계 파싱 및 인스펙터 연동용 구조화 이벤트 로그 (*.jsonl)
│   ├── sheet/                                  # 매 턴 상담 시트가 어떻게 채워지고 변했는지(< > 표시) 누적 기록한 시트 전용 로그 (*.log)
│   └── testlog/                                # 수동 테스트 시 별도 보관한 참고 로그 폴더
│
└── txt/                                        # [초기 구상 메모] 프로젝트 초기에 작성된 아이디어 노트 및 백서 초안 참고 텍스트
    ├── reference.txt                           # 초기 레퍼런스 메모
    └── whitepaper guide.txt                    # 백서 작성 가이드 초안 메모
```
