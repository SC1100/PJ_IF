# Core Round 2 — 확장 블라인드 테스트 (`Core-04 ~ Core-10`) 코디네이터 종합 채점 리포트

> **테스트 일시**: 2026-12-03 (`20:25 ~ 20:29`, 순차 시차 투입)
> **대상 빌드**: Pilot Round 1.5 수정 반영 및 재배포된 `d:\PJ_IF\runtime\dist\InterFacer.Cli.exe` (`KB개인실손 2026-05`, `349 clauses`, 단위 테스트 `48/48 PASS`)
> **수행 주체**: 블라인드 `fresh` 워커 7기 (`core-04` ~ `core-10`, `Gemini 4 Neon (High)`, 워크스페이스 문서·코드·로그 열람 전면 차단)
> **기준 출제·채점서**: [core_round2_cases.md](file:///d:/PJ_IF/testing/core_round2_cases.md)

---

## 1. 전체 성적표 (7개 케이스 총괄 요약)

- **총 8회 `FinalBriefing` 중 `ResponseGuardrail` 차단(환각/미활성 인용): `0건` (`8/8` 전수 0건 달성!)**
- **핵심 메커니즘 검증 통과**: `R-None` 기본형 단독 `base::art4bis` 분리(`Core-04`), **`U-Resume` 사후 확인 이어하기 1턴 즉시 재브리핑(`Core-05`)**, **`U-OneShot` + `StrictShortCircuit` 1턴 단락 종료(`Core-06`)**, 한방병원 양·한방 3분할 판별(`Core-07`), 유방암 환측 유방재건술 예외 단서 & 완전관해 재발방지 호르몬제 분리(`Core-08`).
- **신규 발견 이슈 총 11건** (P1 4건, P2 5건, P3 2건) — 3개 층위(`Contract Compiler` 3건, `Runtime Engine` 3건, `Chat Design` 5건)로 완전 분리 기록 완료.

| 케이스 | 축 1 시나리오 / 축 2~4 핵심 좌표 | 로그 스템 (세션) | 턴수 | 최종 Guardrail (유효/차단) | 약관 결론 판정 | 종합 등급 | 신규 발견 이슈 ID |
| :---: | :--- | :--- | :---: | :---: | :---: | :---: | :--- |
| **`Core-04`** | `S3-b` 무릎 급여+비급여 MRI / **`R-None`** / `U-Neg` | [20261203-20-25-47.log](file:///d:/PJ_IF/logs/20261203-20-25-47.log)<br/>([sheet](file:///d:/PJ_IF/logs/sheet/20261203-20-25-47.log)) | **3턴** | `2 / 0` | **정확** (급여 보상 vs MRI `base::art4bis` 제외) | **PASS** *(경미 포맷)* | `CD-09`, `CD-11`, `RE-06` |
| **`Core-05`** | `S4-c` 코골이→`G47.3` / `R-All` / **`U-Unk`+`U-Resume`** | [20261203-20-26-07.log](file:///d:/PJ_IF/logs/20261203-20-26-07.log)<br/>([sheet](file:///d:/PJ_IF/logs/sheet/20261203-20-26-07.log)) | **5턴**<br/>(4+1) | T4 `3 / 0`<br/>T5 `3 / 0` | **정확** (1차 조건부 분기 → 2차 `G47.3` 확정 전환 완벽) | **PASS** *(중간 턴 지연)* | `CD-09`, `CD-10`, `RE-06` |
| **`Core-06`** | `S5-b` 일본 도쿄 현지 병원 단독 / `R-All` / **`U-OneShot`+`I-Clean`** | [20261203-20-26-24.log](file:///d:/PJ_IF/logs/20261203-20-26-24.log)<br/>([sheet](file:///d:/PJ_IF/logs/sheet/20261203-20-26-24.log)) | **1턴** | `3 / 0` | **정확** (1턴 즉시 `StrictShortCircuit` 단락 면책) | **PASS** *(오탐 태그·조항 혼재)* | `CC-06`, `CC-07`, `CD-11` |
| **`Core-07`** | `S4-c` 폐암 한방병원(급여+양방 의사+한의사) / `R-Part` | [20261203-20-26-33.log](file:///d:/PJ_IF/logs/20261203-20-26-33.log)<br/>([sheet](file:///d:/PJ_IF/logs/sheet/20261203-20-26-33.log)) | **3턴** | `3 / 0` | **정확** (급여·양방 의사 비급여 보상 vs 한의사 비급여 제외) | **PASS** *(경미 태그·요약)* | `RE-06`, `CD-11` |
| **`Core-08`** | `S2-b` 유방암 완전관해 호르몬제 + 환측 유방재건술 / `R-All` | [20261203-20-26-44.log](file:///d:/PJ_IF/logs/20261203-20-26-44.log)<br/>([sheet](file:///d:/PJ_IF/logs/sheet/20261203-20-26-44.log)) | **2턴** | `6 / 0` | **정확** (환측 재건술 예외 보상 vs 호르몬제 면책·완전관해 미해당) | **PASS** *(경미 중복질문)* | `CD-10` |
| **`Core-09`** | `S4-d` 간암 `제한적 의료기술` 비급여 시술 단독 / `R-All` | [20261203-20-26-54.log](file:///d:/PJ_IF/logs/20261203-20-26-54.log)<br/>([sheet](file:///d:/PJ_IF/logs/sheet/20261203-20-26-54.log)) | **2턴** | `2 / 0` | **부분 오판** (`특약1` 고시 위반 전제 조건 생략·`다목→나목` 오기·슬롯 역전) | **WARN (P1)** | **`CC-05`**, **`RE-05`**, **`CD-08`**, `CD-10` |
| **`Core-10`** | `S1-a+S6` 산재 후 본인부담 급여+비급여 MRI / **`R-Unk`** | [20261203-20-27-10.log](file:///d:/PJ_IF/logs/20261203-20-27-10.log)<br/>([sheet](file:///d:/PJ_IF/logs/sheet/20261203-20-27-10.log)) | **3턴** | `5 / 0` | **중대 누락** (산재 본인부담 예외는 정확하나 **특약 미질의 `Unknown` 무단 전이 + 특약2 보상 단정**) | **FAIL (P1)** | **`RE-04`**, **`CD-07`**, `CD-10` |

---

## 2. 케이스별 상세 감사 결과

### Core-04 (`R-None` 기본형 단독 + 무릎 급여·비급여 MRI) — **PASS**
- **성공 포인트**: 1턴에서 `rider_severe=NotSubscribed`, `rider_non_severe=NotSubscribed` 동시 추출(`CD-02` 완벽 작동). `RE-02`로 `base::art4bis`가 자동 보호되어 3턴 최종 브리핑에서 `base::art3-injury-1`과 `base::art4bis` 2건만 깔끔하게 첨부(차단 0건)되고 `CD-01` 역추측 없이 계약 범위 중심으로 명쾌하게 안내됨.
- **발견 이슈**:
  - 본문에 LaTeX 기호 `$\rightarrow$` 노출(`CD-09`).
  - 1턴 부정 발화(*"입원이나 주사, 도수치료는 안 했어요"*)가 `입원`, `도수충격파증식`, `재활물리치료`로 점화(`RE-06`).
  - 본문 요약에 의원급 통원 급여 공제금액 한 줄 요약 미기재(`CD-11`).

### Core-05 (`U-Unk` + `U-Resume` 코골이→`G47.3` 이어하기) — **PASS**
- **성공 포인트**:
  - `issue_snoring_vs_sleep_apnea`가 1턴부터 정확히 포착됨.
  - **핵심 검증(`U-Resume`) 완벽 통과**: 4턴 1차 최종 브리핑(`FinalBriefing`, `G47.3` 미확인 조건부 분기) 직후, 5턴에서 이용자가 진단서 확인 결과(`수면무호흡증`, `G47.3`)를 입력하자 `FinalBriefing → ActiveExploration → FinalBriefing`으로 정상 복귀해 추가 질문 없이 1턴 만에 확정 보상 브리핑으로 갱신(`Guardrail` 차단 `0건`)!
- **발견 이슈**:
  - 1턴에 이미 특약 전부 가입을 밝혔는데 `field_contract_scope_or_special_exclusion`이 `Pending`으로 방치되어 2턴→4턴까지 불필요하게 2턴 지연됨(`CD-10`).
  - 4턴 브리핑에서 JSON 내 미이스케이프 `\r` 때문에 `$\rightarrow$`가 `$`+CR+`ightarrow$`로 깨져 출력됨(`CD-09`).
  - 3턴 부정 발화(*"입원/응급실 아님, 산재/자보 무관"*)가 `입원`, `응급진료`, `산재자보`로 점화(`RE-06`).

### Core-06 (`U-OneShot` + `I-Clean` 일본 도쿄 현지 병원 단독) — **PASS**
- **성공 포인트**: 첫 턴 원샷 투하 직후 추가 질문 없이 **1턴 만에 `단락 결격: 확정` → `FinalBriefing`**으로 즉시 종료! `I-Clean` 대조군답게 무관한 `[실무 심사 주요 쟁점]` 섹션도 깔끔하게 생략됨.
- **발견 이슈**:
  - **치명적 한국어 2음절 부분일치 오탐(`CC-06`)**: *"일본 현지 병원 치료**비만** 실손 청구하려고"*에서 `master_lexicon_template.json` L856의 `"비만"` 키워드가 `"치료비만"`에 오매칭되어 `비만요실금` 태그 및 비만·요실금 조항 6개 + `field_specific_disease_kcd_exception` 시트 항목이 오염 유입됨!
  - 상해 단독 사안에 무관한 질병(`art4-disease-3-8`)·MRI(`art4-mri-4-8`) 해외 면책 조항까지 함께 인용되었고, 본문에 언급한 보통약관 국내 요양기관 전제 조항 원문은 첨부 누락(`CC-07`, `CD-11`).

### Core-07 (`R-Part` 폐암 산정특례 한방병원 입원 3분할) — **PASS**
- **성공 포인트**: `rider_severe=Subscribed`, `rider_non_severe=NotSubscribed` 1턴 동시 추출 성공. `rider_severe::art4-disease-3-1`의 `단서 보호 차단` 작동으로 조기 단락을 막고, 최종 브리핑에서 **① 급여 입원비(보상) ② 양방 의사 비급여 처치비(단서 보상) ③ 한의사 비급여 침·한약(면책)**을 정확히 3분할 안내 + `issue_dental_oriental_doctor_scope` 서류 점검 가이던스까지 완벽 제시(`Guardrail` 차단 `0건`).
- **발견 이슈**:
  - 3턴에서 AI의 주사 질문에 *"영양제나 비타민 같은 건 안 맞았어요"*라고 부정 응답했으나, Stage 1이 해당 필드를 `NotApplicable` 대신 `Filled`로 마킹해 `RE-01` 억제가 우회되고 `영양비타민호르몬` 태그가 누적됨(`RE-06`).

### Core-08 (`S2-b` 유방암 완전관해 호르몬제 + 환측 유방재건술) — **PASS**
- **성공 포인트**: 단 **2턴** 만에 2대 핵심 경계를 모두 원문 그대로 정확 판별(`Guardrail` 6건 유효 / `0건` 차단)!
  - `art4-common-2-ga`의 **'유방암 환자의 환측 유방재건술 예외 보상 단서'** 정확 인용(미용 성형 오판 0%).
  - `rider_severe::art4-disease-3-3`(**'호르몬 투여, 보신용 투약, 의약외품'** 면책 원문) 및 `rider_severe::art2-severe-disease`(**'항암수술 후 암 조직이 없는 상태에서 재발 방지 목적 호르몬 치료' 산정특례 미해당 예시**) 동시 인용!
  - `issue_severe_disease_causality` + `issue_cosmetic_vs_functional` 실무 경계 쟁점 동시 포착!
- **발견 이슈**:
  - 1턴에 이미 *"비급여 호르몬제"*라고 밝혔는데 `field_cost_category` 선기입 누락으로 1턴 질문에서 영수증 비급여 여부를 되물음(`CD-10`).

### Core-09 (`S4-d` 간암 `제한적 의료기술` 단독 청구) — **WARN (P1)**
- **핵심 발견 (3층위 연쇄 P1 이슈)**:
  1. **`CC-05` (Contract Compiler, P1)**: `rider_severe::art4-disease-3-10-na-to-ra` / `art4-3major-4-10-na-to-ra`의 상위 리드문(`parentLeadText`)은 `"고시한 사용목적, 사용대상, 시술방법 등에 **맞지 않게 사용된** 다음 각 목의 의료기술"`이라는 **조건부 면책**인데도, 컴파일러가 `StrictShortCircuit/EncounterWide`로 분류해 고시 기준 준수 여부 확인 없이 무조건 단락 면책시킴(비중증 특약2 `art4-disease-3-11`의 무조건 면책과 구조가 다름!).
  2. **`RE-05` (Runtime Engine, P1)**: `신의료첨단재생` 태그가 `rider_non_severe`의 22개 면책 조항과 `rider_severe`에 전부 동점(`score=36, Pin`)으로 몰리면서 알파벳 정렬(`rider_non_severe` < `rider_severe`, `'3' < 'd'`)이 슬롯을 독식! 정작 간암 산정특례 환자에게 필수인 **`rider_severe::art2-severe-disease`와 `rider_severe::art4-disease-3-10-na-to-ra`가 슬롯에서 탈락**하여 `field_severe_disease_status` 항목 자체가 시트에 생성되지 않고 3대비급여 조항(`art4-3major-4-10-na-to-ra`)만 살아남음.
  3. **`CD-08` (Chat Design, P1)**: 최종 브리핑 본문에서 `다목`(제한적 의료기술)을 **`나목`**으로 오기하고 상위 리드문의 고시 기준 위반 조건을 생략한 채 무조건 보상 불가로 단정함.

### Core-10 (`S1-a + S6` 산재 후 본인부담 급여+비급여 MRI, `R-Unk`) — **FAIL (P1)**
- **성공 포인트**: 산재 승인 사안임에도 조기 단락하지 않고 `base::art4-injury-3-3`의 **'산재보험 실제 본인부담의료비 예외 보상 단서'**를 정확히 찾아내어 급여 본인부담금 보상 가능을 올바르게 안내함.
- **치명적 실패 (`RE-04` + `CD-07`, P1)**:
  - 이용자는 특약 가입 여부를 말한 적이 없고 AI도 한 번도 물어보지 않았는데, **Turn 3에서 Stage 1이 무단으로 `Rider[rider_non_severe_non_covered]=Unknown`을 추출**함([20261203-20-27-10.log](file:///d:/PJ_IF/logs/20261203-20-27-10.log#L318)).
  - C# 엔진이 이를 무검증 수용해 `RequireRider=false`로 특약 질문 단계를 건너뛰고 즉시 `FinalBriefing`으로 직행함(`RE-04`).
  - 이어 Stage 2 최종 브리핑에서도 `rider_non_severe_non_covered=Unknown` 상태임에도 `[추가 확인이 필요한 사항]` 분기 섹션을 통째로 생략하고, **`"비급여 MRI 비용 역시 특별약관2에 따라 보상 대상입니다"`라고 가입자인 것처럼 단정 안내**함(`CD-07`).

---

## 3. 층위별 신규 피드백 트래커 반영 현황

발견된 11건의 신규 이슈는 책임 층위별로 아래 3개 문서에 로그 라인 근거와 함께 분리 등록 완료했습니다:
- [contract compiler feedback.md](file:///d:/PJ_IF/testing/feedback/contract%20compiler%20feedback.md) — `CC-05` (P1), `CC-06` (P2), `CC-07` (P3)
- [runtime engine feedback.md](file:///d:/PJ_IF/testing/feedback/runtime%20engine%20feedback.md) — `RE-04` (P1), `RE-05` (P1), `RE-06` (P2)
- [chat design feedback.md](file:///d:/PJ_IF/testing/feedback/chat%20design%20feedback.md) — `CD-07` (P1), `CD-08` (P1), `CD-09` (P2), `CD-10` (P2), `CD-11` (P3)
