# InterFacer Fact-First v1 vs v2 블라인드 검증 비교 보고서

> **비교 대상**:
> - **v1** (2026-12-07 00:27~00:44): 초기 3-Phase Fact-First + Fast-Track + `SlotFocusRules` → [logs/testing log/](file:///d:/PJ_IF/logs/testing%20log/)
> - **v2** (2026-12-07 03:03~03:16): ① `ResponseGuardrail` LaTeX 결정론적 치환(`CD-09`) + ② `art4-*-3-10-na-to-ra` 조건부 면책 전환(`CC-05`) + ③ **Phase 2 시트 조립 직후 `Stage 1` 사전 스윕(Pre-fill)** + Phase 1 스키마 보강 → [logs/testing log/v2/](file:///d:/PJ_IF/logs/testing%20log/v2/)
> - **자동 검증**: `InterFacer.Normalizer` (`KB 20/20`, `Mini 10/10`, `ConditionalWithException: 79→82개`) / `InterFacer.Core.Tests` **`50/50 PASS`** (0 경고 · 0 오류)

---

## 1. 5종 전체 정량 비교 요약 (v1 → v2)

| 지표 (5개 케이스 합계) | v1 | v2 | 변화 |
| :--- | :---: | :---: | :---: |
| **총 대화 턴 수** | 16턴 | **11턴** | **-5턴 (-31.3%)** |
| **총 LLM API 호출 수** | 33회 | **26회** | **-7회 (-21.2%)** |
| **총 입력 토큰 (Prompt Tokens)** | 633,169 | **434,827** | **-198,342 (-31.3%)** |
| **총 출력 토큰 (Completion Tokens)** | 14,492 | **11,114** | **-3,378 (-23.3%)** |
| **총 누적 처리 시간 (`TotalTurnMs`)** | 72.7초 | **51.6초** | **-21.1초 (-29.0%)** |
| **기언급 항목(`급여/비급여`·`특약`) 중복 재질문** | 4 / 5 케이스 | **0 / 5 케이스** | **100% 해소** |
| **LaTeX 수식 / `\r` 깨짐 노출** | 6건 | **0건** | **100% 해소** |
| **`Core-09` 제한적 의료기술 무조건 면책 오판** | 발생 (`StrictShortCircuit`) | **해소 (`ConditionalWithException`)** | **P1 오판 해소** |

> **핵심 인사이트**: Phase 2 승격 시점에 경량 `Stage 1` 사전 스윕을 1회 추가했음에도, 불필요한 중복 질문 턴(Stage 2 ~30k 토큰/턴)이 사라지면서 **총 LLM 호출(-21%) · 총 입력 토큰(-31%) · 총 소요 시간(-29%)이 모두 대폭 감소**했습니다.

---

## 2. 케이스별 v1 vs v2 상세 비교표

| 케이스 | 버전 | 턴 수 | LLM 호출 | 입력 토큰 | 소요 시간 | 중복 질문 | LaTeX 누출 | 핵심 동작 변화 및 로그 |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| **01. `ff-short`**<br>단답형 → 목디스크 MRI | v1 | 5 | 9 | 155,407 | 18.8s | **있음** (`비급여` 재질문) | 0 | [v1 대화](file:///d:/PJ_IF/logs/testing%20log/01_ff-short_%EB%8B%A8%EB%8B%B5%ED%98%95_%EB%AA%A9%EB%94%94%EC%8A%A4%ED%81%ACMRI_conversation.md) · [v1 런타임](file:///d:/PJ_IF/logs/testing%20log/01_ff-short_%EB%8B%A8%EB%8B%B5%ED%98%95_%EB%AA%A9%EB%94%94%EC%8A%A4%ED%81%ACMRI_runtime.log) |
| | **v2** | **5** | 10 | 159,830 | **17.8s** | **0건** (스윕 7건 기입) | **0** | Turn 3 `field_cost_category` 즉시 `Filled` — 중복 질문 0건 · [v2 대화](file:///d:/PJ_IF/logs/testing%20log/v2/01_ff-short_%EB%8B%A8%EB%8B%B5%ED%98%95_%EB%AA%A9%EB%94%94%EC%8A%A4%ED%81%ACMRI_conversation.md) · [v2 런타임](file:///d:/PJ_IF/logs/testing%20log/v2/01_ff-short_%EB%8B%A8%EB%8B%B5%ED%98%95_%EB%AA%A9%EB%94%94%EC%8A%A4%ED%81%ACMRI_runtime.log) |
| **02. `ff-core-06`**<br>도쿄 손목 해외병원 | v1 | 1 | 2 | 37,194 | 4.9s | 0건 | 0 | [v1 대화](file:///d:/PJ_IF/logs/testing%20log/02_ff-core-06_%EB%8F%84%EC%BF%84%ED%95%B4%EC%99%B8%EB%B3%91%EC%9B%90_FastTrack_conversation.md) · [v1 런타임](file:///d:/PJ_IF/logs/testing%20log/02_ff-core-06_%EB%8F%84%EC%BF%84%ED%95%B4%EC%99%B8%EB%B3%91%EC%9B%90_FastTrack_runtime.log) |
| | **v2** | **1** | **2** | 37,427 | **4.4s** | **0건** (Fast-Track 유지) | **0** | Fast-Track 스윕 생략 · 1턴 무질문 즉시 면책 동일 유지 · [v2 대화](file:///d:/PJ_IF/logs/testing%20log/v2/02_ff-core-06_%EB%8F%84%EC%BF%84%ED%95%B4%EC%99%B8%EB%B3%91%EC%9B%90_FastTrack_conversation.md) · [v2 런타임](file:///d:/PJ_IF/logs/testing%20log/v2/02_ff-core-06_%EB%8F%84%EC%BF%84%ED%95%B4%EC%99%B8%EB%B3%91%EC%9B%90_FastTrack_runtime.log) |
| **03. `ff-core-09`**<br>간암 제한적 의료기술 | v1 | 2 | 5 | 105,238 | 10.5s | **있음** (`비급여` 재질문 + 특약 `Unasked`) | 0 | **무조건 면책 오판** · [v1 대화](file:///d:/PJ_IF/logs/testing%20log/03_ff-core-09_%EA%B0%84%EC%95%94_%EC%A0%9C%ED%95%9C%EC%A0%81%EC%9D%98%EB%A3%8C%EA%B8%B0%EC%88%A0_conversation.md) · [v1 런타임](file:///d:/PJ_IF/logs/testing%20log/03_ff-core-09_%EA%B0%84%EC%95%94_%EC%A0%9C%ED%95%9C%EC%A0%81%EC%9D%98%EB%A3%8C%EA%B8%B0%EC%88%A0_runtime.log) |
| | **v2** | **1** | **3** | **44,967** | **6.4s** | **0건** (특약1/2 즉시 반영 + 스윕 7건) | **0** | **무조건 면책 오판 해소** (고시 기준 위반 시에만 면책) · *(관찰: 아래 3절 참조)* · [v2 대화](file:///d:/PJ_IF/logs/testing%20log/v2/03_ff-core-09_%EA%B0%84%EC%95%94_%EC%A0%9C%ED%95%9C%EC%A0%81%EC%9D%98%EB%A3%8C%EA%B8%B0%EC%88%A0_conversation.md) · [v2 런타임](file:///d:/PJ_IF/logs/testing%20log/v2/03_ff-core-09_%EA%B0%84%EC%95%94_%EC%A0%9C%ED%95%9C%EC%A0%81%EC%9D%98%EB%A3%8C%EA%B8%B0%EC%88%A0_runtime.log) |
| **04. `ff-core-10`**<br>산재 어깨 MRI (`R-Unk`) | v1 | 3 | 7 | 143,349 | 15.2s | **있음** (`급여/비급여` 재질문) | **4건** (`$\rightarrow$`) | [v1 대화](file:///d:/PJ_IF/logs/testing%20log/04_ff-core-10_%EC%82%B0%EC%9E%AC%EC%96%B4%EA%B9%A8MRI_%ED%8A%B9%EC%95%BD%EB%AA%A8%EB%A6%84_conversation.md) · [v1 런타임](file:///d:/PJ_IF/logs/testing%20log/04_ff-core-10_%EC%82%B0%EC%9E%AC%EC%96%B4%EA%B9%A8MRI_%ED%8A%B9%EC%95%BD%EB%AA%A8%EB%A6%84_runtime.log) |
| | **v2** | **2** | **5** | **83,426** | **10.9s** | **0건** (스윕 9건 기입) | **0건** | **3턴→2턴 단축 · 토큰 -42% · LaTeX 0건 · `base::art4bis` 양쪽 분기 완비** · [v2 대화](file:///d:/PJ_IF/logs/testing%20log/v2/04_ff-core-10_%EC%82%B0%EC%9E%AC%EC%96%B4%EA%B9%A8MRI_%ED%8A%B9%EC%95%BD%EB%AA%A8%EB%A6%84_conversation.md) · [v2 런타임](file:///d:/PJ_IF/logs/testing%20log/v2/04_ff-core-10_%EC%82%B0%EC%9E%AC%EC%96%B4%EA%B9%A8MRI_%ED%8A%B9%EC%95%BD%EB%AA%A8%EB%A6%84_runtime.log) |
| **05. `ff-core-05`**<br>코골이 → `G47.3` 이어하기 | v1 | 5 | 10 | 191,981 | 23.2s | **있음** (특약1/2 3턴까지 `Unasked`) | **2건** (`\r` 깨짐) | [v1 대화](file:///d:/PJ_IF/logs/testing%20log/05_ff-core-05_%EC%BD%94%EA%B3%A8%EC%9D%B4G473_%EC%9D%B4%EC%96%B4%ED%95%98%EA%B8%B0_conversation.md) · [v1 런타임](file:///d:/PJ_IF/logs/testing%20log/05_ff-core-05_%EC%BD%94%EA%B3%A8%EC%9D%B4G473_%EC%9D%B4%EC%96%B4%ED%95%98%EA%B8%B0_runtime.log) |
| | **v2** | **2** | **6** | **109,177** | **12.1s** | **0건** (특약1/2 즉시 반영 + 스윕 8건) | **0건** | **5턴→2턴 단축 · 토큰 -43% · LaTeX `\r` 깨짐 0건 · `U-Resume` 결론 전환 완벽** · [v2 대화](file:///d:/PJ_IF/logs/testing%20log/v2/05_ff-core-05_%EC%BD%94%EA%B3%A8%EC%9D%B4G473_%EC%9D%B4%EC%96%B4%ED%95%98%EA%B8%B0_conversation.md) · [v2 런타임](file:///d:/PJ_IF/logs/testing%20log/v2/05_ff-core-05_%EC%BD%94%EA%B3%A8%EC%9D%B4G473_%EC%9D%B4%EC%96%B4%ED%95%98%EA%B8%B0_runtime.log) |

---

## 3. 정직한 잔여 관찰 포인트 (v2에서 확인된 미세 부작용 2건)

v2의 **Phase 2 사전 스윕**이 중복 질문과 불필요한 턴을 극적으로 없애 주었지만, 반대로 **"사전 스윕이 너무 적극적으로 항목을 닫아버리는"** 경계 사례 2건이 함께 관찰되었습니다.

1. **사전 스윕의 조기 마감 (`ff2-core-09`, `ff2-core-05`)**:
   - `ff2-core-09`: 스윕이 `field_surgical_functional_purpose`를 *"제한적 의료기술 비급여 시술"*만으로 곧바로 `Filled` 처리하면서, **"보건복지부 고시 기준(사용목적·대상·시술방법) 충족 여부"**를 되물을 `Pending` 칸이 0개가 되어 1턴 만에 `FinalBriefing`으로 직행했습니다. (무조건 면책 오판은 해소되었으나, 본문에서 `다목`을 `나목`으로 1글자 오기한 점도 함께 관찰됨.)
   - `ff2-core-05`: 스윕이 `field_specific_disease_kcd_exception`(수면무호흡증 `G47.3` 코드 확인)을 이용자에게 묻기 전에 바로 `Unknown`으로 닫아버려 1턴에 조건부 브리핑으로 직행했습니다. (다행히 조건부 분기 안내 후 `U-Resume` 2턴으로 매끄럽게 보상 확정 전환됨.)
   - **원인 & 선택적 튜닝 포인트**: `stage1_analyzer.md`에 *"사용자가 말하지 않은 예외 조건(고시 기준 충족 여부, 진단코드 G47.3 등)이 남아 있는 항목은 미리 `Filled`/`Unknown`으로 닫지 말고 `Pending`으로 유지하라"*는 1줄 가드만 추가하면, 기언급 사실 중복 질문 0건의 장점은 유지하면서 핵심 예외 질문은 정확히 던지도록 균형을 맞출 수 있습니다.
2. **내부 영문 enum 노출 (`ff2-core-10`)**:
   - 브리핑 본문에 `가입됨(Subscribed)`, `미가입(NotSubscribed)`처럼 영문 상태명이 괄호로 1회 노출됨 (프롬프트에 영문 enum 표기 금지 1줄 추가 시 즉시 해소 가능).
