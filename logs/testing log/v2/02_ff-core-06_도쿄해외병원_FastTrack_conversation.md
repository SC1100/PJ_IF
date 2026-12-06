# 실제 테스트 대화 로그 (v2): Core-06 도쿄 여행 손목 상해 해외병원 단독 (v2)

- **세션 ID**: `sess_20261207_030749_a0a8fa`
- **최종 상태**: `FinalBriefing`
- **매칭 계약**: `kb_insurer::kb_personal_silson` (버전: `2026-05`)
- **상담 목적**: 일본 도쿄 여행 중 손목 골절로 현지 병원에서 지출한 치료비의 실손 청구 가능 여부 확인
- **상황 요약**: 도쿄 여행 중 낙상 사고로 손목 골절 발생, 해외(일본) 소재 병원에서 치료 후 80만원 지출
- **단락 결격**: `shortCircuitExcluded=True`, `excludesEntireGoal=True`
- **Phase 1 수집 사실**: 축=`상해` | 원인=`도쿄 여행 중 길에서 넘어져 손목이 부러짐(골절)` | 진료형태=`` | 처치/비용=`현지 병원 치료비 80만원` | FastTrack=`overseas_hospital_only`
- **선택특약 상태**: rider_severe_non_covered=Unasked, rider_non_severe_non_covered=Unasked, rider_couple=Unasked, rider_family=Unasked, rider_family_ext=Unasked, rider_nhis_non_subscriber=Unasked
- **활성 태그**: 외과처치, 상해, 해외병원, 계약특칙
- **활성 조항 수**: 31개
- **원본 런타임 로그**: `20261207-03-07-49.log` → `v2/02_ff-core-06_도쿄해외병원_FastTrack_runtime.log`
- **원본 시트 미러 로그**: `20261207-03-07-49.log` → `v2/02_ff-core-06_도쿄해외병원_FastTrack_sheet.log`

---

## 실제 대화 전문

### 👤 사용자 (Turn 1)

KB개인실손 가입자인데 도쿄 여행 중에 길에서 넘어져서 손목이 부러져 현지 병원에서 치료비만 80만원 냈어요. 실손 청구 가능한가요?

### 🤖 InterFacer AI (Turn 1)

### [약관 원문 기준 안내]

안타깝게도 말씀하신 일본 도쿄 현지 병원 치료비는 **약관상 보상 대상에서 제외됩니다.**

약관 [특별약관1 및 특별약관2 제4조(보상하지 않는 사항)]에 따르면, 「국민건강보험법」 제42조에서 정한 요양기관이 아닌 **외국에 있는 의료기관에서 발생한 의료비는 보상하지 않는 사항**으로 명시되어 있습니다. 고객님께서 이용하신 병원은 일본 소재의 해외 의료기관에 해당하므로, 이번 치료비 80만 원은 실손의료비 보상을 받으실 수 없습니다.

> **인용 약관 ClauseId**: `rider_non_severe::art4-injury-3-7``, ``rider_severe::art4-injury-3-7`

---
## 최종 시트 항목 (7개)
- **[Pending]** `field_admission_stay_details` (입원 체류 시간·치료 경위 및 병실 등급) : 
- **[Pending]** `field_treatment_context` (진단·증상 및 내원 치료 경위) : 
- **[Pending]** `field_cost_category` (진료비 급여/비급여 및 건강보험 적용·감면 구분) : 
- **[Pending]** `field_outpatient_visit_prescription` (외래 통원 방문 및 약국 처방조제 내역) : 
- **[Pending]** `field_surgical_functional_purpose` (수술·처치·재료 내용 및 신체 필수 기능 개선 목적 여부) : 
- **[Pending]** `field_severe_disease_status` (산정특례 중증질환 해당 및 현재 치료 진행 여부) : 
- **[Filled]** `field_other_insurance_and_overseas` (해외 의료기관 이용 · 산재/자동차보험 처리 · 고의/지시불이행 확인) **[면책감지: rider_non_severe::art4-injury-3-7, rider_severe::art4-injury-3-7]** : 외국 소재 의료기관 단독 청구 (도쿄 여행 중 낙상 사고로 손목 골절 발생, 해외(일본) 소재 병원에서 치료 후 80만원 지출)
