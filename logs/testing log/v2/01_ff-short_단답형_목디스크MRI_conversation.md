# 실제 테스트 대화 로그 (v2): 단답형 초반 진입 → 목디스크 비급여 MRI (v2)

- **세션 ID**: `sess_20261207_030353_387454`
- **최종 상태**: `FinalBriefing`
- **매칭 계약**: `kb_insurer::kb_personal_silson` (버전: `2026-05`)
- **상담 목적**: 목디스크 진단 및 비급여 MRI 촬영에 대한 보험금 청구 가능 여부 확인
- **상황 요약**: 손 저림 증상으로 정형외과 외래 방문하여 목디스크 진단을 받았으며, 비급여 MRI 검사를 시행함. 약 처방 내역은 없으며, 비중증 비급여 특약(특별약관2)은 가입, 중증 비급여 특약(특별약관1)은 미가입 상태임.
- **단락 결격**: `shortCircuitExcluded=False`, `excludesEntireGoal=False`
- **Phase 1 수집 사실**: 축=`질병` | 원인=`손 저림 증상으로 인한 목디스크 진단` | 진료형태=`외래 통원` | 처치/비용=`비급여 MRI` | FastTrack=``
- **선택특약 상태**: rider_severe_non_covered=NotSubscribed, rider_non_severe_non_covered=Subscribed, rider_couple=Unasked, rider_family=Unasked, rider_family_ext=Unasked, rider_nhis_non_subscriber=Unasked
- **활성 태그**: 통원, 외과처치, 검사촬영, 비급여, 질병, MRI영상, 약제투여, 비중증, 계약특칙, 산정특례중증
- **활성 조항 수**: 27개
- **원본 런타임 로그**: `20261207-03-03-53.log` → `v2/01_ff-short_단답형_목디스크MRI_runtime.log`
- **원본 시트 미러 로그**: `20261207-03-03-53.log` → `v2/01_ff-short_단답형_목디스크MRI_sheet.log`

---

## 실제 대화 전문

### 👤 사용자 (Turn 1)

병원 다녀왔어

### 🤖 InterFacer AI (Turn 1)

병원에 다녀오셨군요. 고생 많으셨습니다. 정확한 보장 내용과 청구 가능 여부를 확인해 드리기 위해, 현재 가입하고 계신 보험 상품명을 알려주시겠어요? (예: KB개인실손의료비보험 등)

### 👤 사용자 (Turn 2)

kb실손이야

### 🤖 InterFacer AI (Turn 2)

네, KB실손보험 확인했습니다. 어디가 불편하시거나 어떤 사고로 병원에 다녀오셨는지, 그리고 입원을 하셨는지 아니면 통원 진료만 받으셨는지 말씀해 주시겠어요?

### 👤 사용자 (Turn 3)

손이 저려서 동네 정형외과 외래로 갔는데 목디스크 진단받고 비급여 MRI 찍었어요

### 🤖 InterFacer AI (Turn 3)

상세한 상황 설명 감사합니다. 목디스크 진단을 위해 비급여 MRI 검사를 받으셨군요.

정확한 보장 금액을 확인하기 위해 한 가지만 더 여쭤볼게요. 혹시 이번 진료와 관련해서 처방전을 받아 약국에서 약을 지으신 내역도 있으신가요?

### 👤 사용자 (Turn 4)

아니요, 약은 따로 처방받지 않고 MRI 검사랑 진료비만 결제했어요.

### 🤖 InterFacer AI (Turn 4)

확인 감사합니다. 약 처방 없이 MRI 검사와 진료비만 발생하신 상황이군요.

마지막으로 정확한 보장 한도를 확인하기 위해, 가입하신 보험의 '비중증 비급여 실손의료비' 특약에 가입되어 있으신지 확인이 필요합니다. 혹시 가입 설계서나 증권을 통해 해당 특약 가입 여부를 알고 계신가요? 잘 모르시더라도 괜찮으니 편하게 말씀해 주세요.

### 👤 사용자 (Turn 5)

네, 증권 확인해 보니 비중증 비급여 특약(특별약관2)은 가입돼 있고, 중증 비급여 특약(특별약관1)은 미가입 상태예요.

### 🤖 InterFacer AI (Turn 5)

### [약관 원문 기준 안내]

**결론부터 말씀드리면, 이번에 받으신 비급여 MRI 검사 비용은 약관상 보상 대상에 포함됩니다.**

말씀하신 상황은 약관 [특별약관2 제1조] 및 [제3조 (3) 제1항]에 따라, 산정특례 대상 질환이 아닌 질병(목디스크)의 치료 목적으로 통원하여 자기공명영상진단(MRI)을 받은 경우에 해당하여 보상 대상으로 명시되어 있습니다.

다만, 보상 금액은 전체 비용에서 일정 금액을 뺀 나머지 금액이 지급됩니다. 약관 [특별약관2 제3조 (3) 제1항 <표1>]에 따라 **'1회당 5만원과 보장대상 의료비의 50% 중 더 큰 금액'**을 공제(차감)한 후 지급됩니다.

참고로, 고객님께서 가입하지 않으신 '중증 비급여(특별약관1)'는 암·뇌혈관·심장질환 등 나라에서 지정한 중증질환(산정특례 대상 질환) 치료 시에만 적용되는 특약입니다. 이번 목디스크 진료는 일반 질병에 해당하므로, 가입하신 '비중증 비급여(특별약관2)' 기준에 따라 정상적으로 보상 절차가 진행됩니다.

> **인용 약관 ClauseId**: `rider_non_severe::art1``, ``rider_non_severe::art2-mri``, ``rider_non_severe::art3-mri-1``, ``rider_non_severe::art2-severe-disease`

---
## 최종 시트 항목 (12개)
- **[Filled]** `field_exam_imaging_checkup` (검사·영상촬영 세부 종류 및 건강검진 이상소견 경위) : 비급여 MRI 촬영 시행
- **[NotApplicable]** `field_admission_stay_details` (입원 체류 시간·치료 경위 및 병실 등급) : 외래 통원 진료로 입원 사실 없음
- **[Filled]** `field_treatment_context` (진단·증상 및 내원 치료 경위) : 손 저림 증상으로 정형외과 내원하여 목디스크 진단 받음
- **[Filled]** `field_cost_category` (진료비 급여/비급여 및 건강보험 적용·감면 구분) : MRI 검사 비용 비급여 발생
- **[NotApplicable]** `field_surgical_functional_purpose` (수술·처치·재료 내용 및 신체 필수 기능 개선 목적 여부) : 검사 위주 진료로 수술 및 처치 내역 없음
- **[NotApplicable]** `field_severe_disease_status` (산정특례 중증질환 해당 및 현재 치료 진행 여부) : 선택특약 미가입 확정으로 확인 불필요
- **[NotApplicable]** `field_rehab_musculoskeletal` (도수·체외충격파·증식치료 등 근골격계 이학요법 내역) : MRI 검사 위주의 진료로 도수치료, 체외충격파 등 근골격계 이학요법 시행 사실 없음
- **[Filled]** `field_outpatient_visit_prescription` (외래 통원 방문 및 약국 처방조제 내역) : 정형외과 외래 통원 진료 받았으나, 약 처방 및 조제 내역은 없음
- **[NotApplicable]** `field_non_medical_incidental_costs` (간병비·제증명료 등 직접 진료 외 부대비용 내역) : 외래 통원 검사 진료로 간병비 등 부대비용 발생 가능성 없음
- **[NotApplicable]** `field_other_insurance_and_overseas` (해외 의료기관 이용 · 산재/자동차보험 처리 · 고의/지시불이행 확인) : 국내 동네 정형외과 이용 및 일반 질병 진료로 해외병원, 산재, 자보 처리 해당 없음
- **[NotApplicable]** `field_medication_injection_purpose` (약제·주사 투여 종류 및 식약처 허가 치료목적 경위) : 약 처방 및 주사 치료 내역 없음
- **[Filled]** `field_contract_scope_or_special_exclusion` (담보 가입 구성 및 특수 면책·위험활동·포괄 비급여 확인) : 비중증 비급여 실손의료비(특별약관2) 가입, 중증 비급여 실손의료비(특별약관1) 미가입 확인됨. 직무·동호회 위험활동이나 전쟁 등 특수 면책 사유 없음.
