using System.Text.Json;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Engine;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;
using InterFacer.Infrastructure.Diagnostics;
using InterFacer.Infrastructure.Prompts;
using InterFacer.Infrastructure.Storage.Json;
using Xunit;

namespace InterFacer.Core.Tests;

/// <summary>
/// 3단계 5대 핵심 E2E 시나리오 통합 검증 (Mock ILlmClient + 실제 kb_personal_silson 패키지 & 외부 프롬프트 사용).
/// </summary>
public sealed class TurnOrchestratorE2ETests
{
    private readonly WorkspacePathResolver _resolver = new();

    private (TurnOrchestrator Orchestrator, JsonPolicyRepository PolicyRepo, JsonSessionRepository SessionRepo, string TempDir)
        CreateTestRig(ILlmClient mockLlm, InterFacerSettings? customSettings = null, bool enableFactFirstPhase = false)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"interfacer_e2e_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        var settings = customSettings ?? new InterFacerSettings
        {
            Engine = new EngineSettings
            {
                EnableFactFirstPhase = enableFactFirstPhase,
                FactCollectionPromptPath = "data/prompts/stage1_fact_collection.md",
                MaxActiveClauses = 24,
                MaxActivatedClausesHardCap = 48,
                EnableLazyVersionResolution = true,
                EnableLazyRiderResolution = true,
                EnableShortCircuitExclusion = true,
                Stage2PromptsDirectory = "data/prompts/stage2",
                DisclaimerPath = "data/prompts/disclaimer.txt"
            },
            Storage = new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = Path.Combine(tempDir, "sessions")
            }
        };

        var promptProvider = new FilePromptProvider(_resolver);
        var policyRepo = new JsonPolicyRepository(settings.Storage, _resolver);
        var sessionRepo = new JsonSessionRepository(settings.Storage, _resolver);
        var catalogMatcher = new ContractCatalogMatcher();
        var promptComposer = new PromptBlockComposer(promptProvider, settings);
        var guardrail = new ResponseGuardrail(promptProvider, settings);

        var orchestrator = new TurnOrchestrator(
            mockLlm,
            policyRepo,
            sessionRepo,
            catalogMatcher,
            promptComposer,
            guardrail,
            settings);

        return (orchestrator, policyRepo, sessionRepo, tempDir);
    }

    /// <summary>
    /// 시나리오 ①: 1턴에 의료 상황만 말하고 2턴에 보험명만 짧게 답했을 때,
    /// 최초 계약 매칭 턴에서 앞선 ContextGathering 누적 발화를 합산해 초기 단서를 유실하지 않는지 검증.
    /// </summary>
    [Fact]
    public async Task Scenario1_SecondTurnContractMatch_AccumulatesFirstTurnMedicalUtterance()
    {
        var recordedRequests = new List<LlmCompletionRequest>();
        var mockLlm = new ScriptedLlmClient(req =>
        {
            recordedRequests.Add(req);
            return req.StageRole switch
            {
                LlmStageRole.Stage0Context => new Stage0ContextResponseDto
                {
                    DetectedGoalSummary = "건강검진 이상소견 용종 절제 비용 청구 여부 확인",
                    SituationSummary = "건강검진 중 대장에 작은 혹이 발견되어 조직검사 비급여 비용 발생",
                    MentionedProductName = null,
                    ResponseMessage = "건강검진 중 이상소견으로 추가 검사를 받으셨군요. 가입하신 보험 상품명을 알려주시겠어요?"
                },
                LlmStageRole.Stage1Analyzer => new Stage1AnalyzerResponseDto
                {
                    DetectedGoalSummary = "건강검진 이상소견 추가 조직검사 비급여 청구 가능 여부",
                    SituationSummary = "건강검진 중 이상소견으로 대장 혹 조직검사 비급여 발생",
                    SelectedTagIds = new List<string> { "예방검진목적", "비급여" }
                },
                LlmStageRole.Stage2Reasoner => new Stage2ReasonerResponseDto
                {
                    NewFieldUpdates = new List<Stage2FieldUpdateDto>
                    {
                        new()
                        {
                            FieldId = "field_exam_imaging_checkup",
                            Status = "Filled",
                            RecordedContent = "건강검진 중 의사 이상소견으로 추가 조직검사 시행"
                        }
                    },
                    ExcludesEntireGoal = false,
                    NextAction = Stage2NextActions.AskQuestion,
                    CitedClauseIds = new List<string> { "rider_severe::art4-common-3-ga" },
                    ResponseMessage = "중증 비급여 실손의료비 특약에 가입되어 계신지 아실까요?"
                },
                _ => throw new InvalidOperationException($"Unexpected role: {req.StageRole}")
            };
        });

        var (orchestrator, _, _, tempDir) = CreateTestRig(mockLlm);
        try
        {
            // 1턴: 보험명 없이 상황만 발화 -> ContextGathering(Stage 0)
            var turn1 = await orchestrator.ProcessTurnAsync("건강검진 갔다가 대장에 작은 혹이 있어서 추가 조직검사 비급여 비용이 나왔어요.");
            Assert.Equal("ContextGathering", turn1.StateLabel);
            Assert.Contains("보험 상품명", turn1.AssistantMessage, StringComparison.Ordinal);

            // 2턴: 짧은 보험명만 답변 -> ExactMatch + 1턴 발화 합산해 2-Stage 즉시 진입!
            var turn2 = await orchestrator.ProcessTurnAsync("KB실손이요");
            Assert.Equal("ActiveExploration", turn2.StateLabel);
            Assert.Equal("kb_insurer::kb_personal_silson", orchestrator.CurrentSheet.ContractContext.ContractGroupId);

            // 1턴 발화의 '검진', '혹', '조직' 단서가 유실되지 않고 Stage 1 입력과 조항 활성화에 모두 반영되어야 함
            var stage1Req = recordedRequests.Single(r => r.StageRole == LlmStageRole.Stage1Analyzer);
            Assert.Contains("대장에 작은 혹", stage1Req.Messages.Last().Content, StringComparison.Ordinal);
            Assert.Contains("KB실손이요", stage1Req.Messages.Last().Content, StringComparison.Ordinal);

            Assert.Contains("rider_severe::art4-common-3-ga", orchestrator.CurrentSheet.ActivatedClauseIds);
            Assert.Contains(orchestrator.CurrentSheet.DetectedIssues, i => i.IssueId == "issue_checkup_abnormal_followup");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 시나리오 ②: 단번에 절대 면책 사유(간병비 단독 문의) 입력 시
    /// ReadyForBriefing -> 동일 턴 내 mode_final_briefing 즉시 전환 + ResponseGuardrail DB 무변형 원문/면책 고지 결합 & 환각 ClauseId 차단 검증.
    /// </summary>
    [Fact]
    public async Task Scenario2_SingleTurnStrictExclusion_TransitionsImmediatelyToFinalBriefingWithGuardrail()
    {
        var stage2CallCount = 0;
        var stage2SystemPrompts = new List<string>();

        var mockLlm = new ScriptedLlmClient(req =>
        {
            if (req.StageRole == LlmStageRole.Stage1Analyzer)
            {
                return new Stage1AnalyzerResponseDto
                {
                    DetectedGoalSummary = "간병인 비용 및 진단서 발급비 단독 청구 가능 여부",
                    SituationSummary = "암 입원 중 발생한 간병인 비용과 진단서 발급비만 청구 문의",
                    SelectedTagIds = new List<string> { "부대비진료비용", "비급여" }
                };
            }

            if (req.StageRole == LlmStageRole.Stage2Reasoner)
            {
                stage2CallCount++;
                stage2SystemPrompts.Add(req.Messages[0].Content);

                if (stage2CallCount == 1)
                {
                    // 1차 mode_questionize 호출: 신규 항목 채우고 절대 면책 + 전체 결격 확정 -> ReadyForBriefing 반환
                    return new Stage2ReasonerResponseDto
                    {
                        NewFieldUpdates = new List<Stage2FieldUpdateDto>
                        {
                            new()
                            {
                                FieldId = "field_non_medical_incidental_costs",
                                Status = "Filled",
                                RecordedContent = "입원 기간 간병인 비용 및 진단서 발급비 단독 청구 문의",
                                TriggersExclusion = true,
                                TriggeredExclusionClauseIds = new List<string> { "rider_severe::art4-disease-3-5" }
                            }
                        },
                        ExcludesEntireGoal = true,
                        NextAction = Stage2NextActions.ReadyForBriefing,
                        CitedClauseIds = new List<string>(),
                        ResponseMessage = string.Empty
                    };
                }

                // 2차 같은 턴 mode_final_briefing 호출: 환각 ClauseId("fake::999")를 섞어 가드레일 차단도 동시 검증
                return new Stage2ReasonerResponseDto
                {
                    NextAction = Stage2NextActions.FinalBriefing,
                    CitedClauseIds = new List<string> { "rider_severe::art4-disease-3-5", "fake::hallucinated-999" },
                    ResponseMessage = "### [1. 약관 원문 기준 안내]\n말씀하신 간병비와 진단서 등 제증명료는 약관 제4조(보상하지 않는 사항)상 보상 제외 사유로 명시되어 있습니다."
                };
            }

            throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
        });

        var (orchestrator, _, sessionRepo, tempDir) = CreateTestRig(mockLlm);
        try
        {
            var turn1 = await orchestrator.ProcessTurnAsync("KB실손 가입자인데 암 입원하면서 쓴 간병인 비용이랑 진단서 발급비만 청구 되나요?");

            // 동일 턴 내 2회 호출: mode_questionize -> mode_final_briefing
            Assert.Equal(2, stage2CallCount);
            Assert.Contains("mode_questionize", stage2SystemPrompts[0], StringComparison.Ordinal);
            Assert.Contains("mode_final_briefing", stage2SystemPrompts[1], StringComparison.Ordinal);

            Assert.Equal("FinalBriefing", turn1.StateLabel);
            Assert.True(orchestrator.CurrentSheet.ShortCircuitExcluded);

            // ResponseGuardrail: DB 원문 스트링 직접 결합 + 면책 고지 결합 + 이어하기 안내 + 환각 ID 제거 검증
            Assert.Contains("[근거 약관 원문", turn1.AssistantMessage, StringComparison.Ordinal);
            Assert.Contains("rider_severe::art4-disease-3-5", turn1.AssistantMessage, StringComparison.Ordinal);
            Assert.DoesNotContain("fake::hallucinated-999", turn1.AssistantMessage, StringComparison.Ordinal);
            Assert.Contains("간병비", turn1.AssistantMessage, StringComparison.Ordinal);
            Assert.Contains("[안내 및 면책 고지]", turn1.AssistantMessage, StringComparison.Ordinal);

            // 세션 파일에는 DB 원문 전문이 중복 저장되지 않고 CitedClauseIds만 저장되어야 함 (토큰 비대화 방지)
            var saved = await sessionRepo.LoadAsync(orchestrator.SessionId);
            Assert.NotNull(saved);
            var assistantMsg = saved!.Messages.Last(m => m.Role == "assistant");
            Assert.DoesNotContain("[근거 약관 원문", assistantMsg.Content, StringComparison.Ordinal);
            Assert.Equal(new[] { "rider_severe::art4-disease-3-5" }, assistantMsg.CitedClauseIds);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 시나리오 ③: 부정 표현 발화("주사는 안 맞고 약만 탔어요") 시
    /// 책갈피 조항을 강제 탈락시키지 않고 ON한 뒤, Stage 2가 무관 항목을 NotApplicable로 닫는지 검증.
    /// </summary>
    [Fact]
    public async Task Scenario3_NegativeUtterance_KeepsBookmarksAndClosesIrrelevantFieldAsNotApplicable()
    {
        var mockLlm = new ScriptedLlmClient(req =>
        {
            if (req.StageRole == LlmStageRole.Stage1Analyzer)
            {
                return new Stage1AnalyzerResponseDto
                {
                    DetectedGoalSummary = "외래 약 처방 비급여 청구 여부",
                    SituationSummary = "주사 처치 없이 외래 내복약만 비급여로 처방조제",
                    SelectedTagIds = new List<string> { "약제투여", "비급여", "통원" },
                    DetectedContractClues = new Stage1ContractCluesDto
                    {
                        RiderUpdates = new List<Stage1RiderUpdateDto>
                        {
                            new() { ScopeId = "rider_severe_non_covered", State = "Subscribed" }
                        }
                    }
                };
            }

            if (req.StageRole == LlmStageRole.Stage2Reasoner)
            {
                return new Stage2ReasonerResponseDto
                {
                    NewFieldUpdates = new List<Stage2FieldUpdateDto>
                    {
                        new()
                        {
                            FieldId = "field_medication_injection_purpose",
                            Status = "NotApplicable",
                            RecordedContent = "주사 투여 없이 일반 내복약만 처방받아 주사료 특칙 해당 없음"
                        },
                        new()
                        {
                            FieldId = "field_outpatient_visit_prescription",
                            Status = "Filled",
                            RecordedContent = "외래 진료 후 처방전으로 약국 조제"
                        },
                        new()
                        {
                            FieldId = "field_cost_category",
                            Status = "Filled",
                            RecordedContent = "비급여 항목으로 결제"
                        }
                    },
                    ExcludesEntireGoal = false,
                    NextAction = Stage2NextActions.AskQuestion,
                    CitedClauseIds = new List<string> { "rider_severe::art3-disease-1" },
                    ResponseMessage = "이번에 진료를 받으신 증상이나 진단명이 무엇이었는지 말씀해 주시겠어요?"
                };
            }

            throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
        });

        var (orchestrator, _, _, tempDir) = CreateTestRig(mockLlm);
        try
        {
            var res = await orchestrator.ProcessTurnAsync("KB실손 중증 비급여 특약 들어있고요, 주사는 안 맞고 약만 비급여로 타왔어요.");

            Assert.Equal("ActiveExploration", res.StateLabel);
            Assert.Contains("약제투여", orchestrator.CurrentSheet.ActivatedTags);

            var injectionField = orchestrator.CurrentSheet.Fields.Single(f => f.FieldId == "field_medication_injection_purpose");
            Assert.Equal(SheetFieldStatus.NotApplicable, injectionField.Status);
            Assert.Contains("주사 투여 없이", injectionField.RecordedContent!, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 시나리오 ④: ConditionalWithException 단서 조항(영양수액 4-disease-3-2)에서
    /// Stage 2가 성급히 ReadyForBriefing을 반환해도 C# 단서 보호 가드가 조기 단락을 차단해 질문으로 보정하며,
    /// 이용자의 "모르겠어요" 응답은 Unknown으로 즉시 패스해 DecisiveUnknown으로 전달되는지 검증.
    /// </summary>
    [Fact]
    public async Task Scenario4_ProvisoGuardBlocksPrematureBriefing_AndUnknownPassesToDecisiveBriefing()
    {
        var stage2CallNum = 0;
        var capturedStage2Payloads = new List<string>();

        var mockLlm = new ScriptedLlmClient(req =>
        {
            if (req.StageRole == LlmStageRole.Stage1Analyzer)
            {
                if (stage2CallNum == 0)
                {
                    return new Stage1AnalyzerResponseDto
                    {
                        DetectedGoalSummary = "암 치료 중 영양수액 청구 여부",
                        SituationSummary = "암 환자가 병원에서 비급여 영양수액 투여",
                        SelectedTagIds = new List<string> { "영양비타민호르몬", "산정특례중증", "비급여", "질병" },
                        DetectedContractClues = new Stage1ContractCluesDto
                        {
                            RiderUpdates = new List<Stage1RiderUpdateDto>
                            {
                                new() { ScopeId = "rider_severe_non_covered", State = "Subscribed" }
                            }
                        }
                    };
                }

                // 2턴: 나머지 항목들에 대해 "모르겠어요" 및 기본 정보 입력 (느슨한 책갈피로 추가된 무관 항목·타 선택특약 마감)
                return new Stage1AnalyzerResponseDto
                {
                    DetectedGoalSummary = "암 치료 중 영양수액 청구 여부",
                    SituationSummary = "영수증 급여구분과 식약처 허가 치료목적 처방 여부는 아직 미확인",
                    SelectedTagIds = new List<string> { "영양비타민호르몬" },
                    DetectedContractClues = new Stage1ContractCluesDto
                    {
                        MentionedSubscriptionDate = "2026년 6월",
                        RiderUpdates = new List<Stage1RiderUpdateDto>
                        {
                            new() { ScopeId = "rider_non_severe_non_covered", State = "NotSubscribed" },
                            new() { ScopeId = "rider_nhis_non_subscriber", State = "NotSubscribed" }
                        }
                    },
                    FieldUpdates = new List<Stage1FieldUpdateDto>
                    {
                        new() { FieldId = "field_treatment_context", Status = "Filled", RecordedContent = "암 치료 중 내원" },
                        new() { FieldId = "field_cost_category", Status = "Unknown", RecordedContent = "영수증 미소지로 급여/비급여 세부 미확인" },
                        new() { FieldId = "field_severe_disease_status", Status = "Filled", RecordedContent = "산정특례 암 치료 진행 중" },
                        new() { FieldId = "field_admission_stay_details", Status = "NotApplicable", RecordedContent = "입원 아님" },
                        new() { FieldId = "field_outpatient_visit_prescription", Status = "Filled", RecordedContent = "외래 통원 주사" },
                        new() { FieldId = "field_exam_imaging_checkup", Status = "NotApplicable", RecordedContent = "검사·검진 해당 없음" },
                        new() { FieldId = "field_surgical_functional_purpose", Status = "NotApplicable", RecordedContent = "수술·성형 해당 없음" },
                        new() { FieldId = "field_specific_disease_kcd_exception", Status = "NotApplicable", RecordedContent = "특정 면책 질환 해당 없음" },
                        new() { FieldId = "field_emergency_room_status", Status = "NotApplicable", RecordedContent = "응급실 방문 해당 없음" },
                        new() { FieldId = "field_non_medical_incidental_costs", Status = "NotApplicable", RecordedContent = "간병비·제증명료 해당 없음" },
                        new() { FieldId = "field_other_insurance_and_overseas", Status = "NotApplicable", RecordedContent = "국내 일반 의료기관 진료" },
                        new() { FieldId = "field_rehab_musculoskeletal", Status = "NotApplicable", RecordedContent = "도수·재활치료 해당 없음" },
                        new() { FieldId = "field_contract_scope_or_special_exclusion", Status = "NotApplicable", RecordedContent = "특수 면책 해당 없음" },
                        new() { FieldId = "proviso::rider_severe::art4-disease-3-2", Status = "Unknown", RecordedContent = "식약처 허가 치료목적 처방 여부 미확인" }
                    }
                };
            }

            if (req.StageRole == LlmStageRole.Stage2Reasoner)
            {
                stage2CallNum++;
                capturedStage2Payloads.Add(req.Messages.Last().Content);

                if (stage2CallNum == 1)
                {
                    // 1턴 1차: ConditionalWithException 조항인데 성급하게 ReadyForBriefing 시도 -> C# 가드가 차단해야 함!
                    return new Stage2ReasonerResponseDto
                    {
                        NewFieldUpdates = new List<Stage2FieldUpdateDto>
                        {
                            new()
                            {
                                FieldId = "field_medication_injection_purpose",
                                Status = "Filled",
                                RecordedContent = "비타민 영양수액 투여",
                                TriggersExclusion = true,
                                TriggeredExclusionClauseIds = new List<string> { "rider_severe::art4-disease-3-2" }
                            }
                        },
                        ExcludesEntireGoal = true,
                        NextAction = Stage2NextActions.ReadyForBriefing,
                        CitedClauseIds = new List<string> { "rider_severe::art4-disease-3-2" },
                        ResponseMessage = string.Empty
                    };
                }

                if (stage2CallNum == 2)
                {
                    // C# 가드 차단 후 보정 호출: 예외 요건 및 잔여 항목 질문 생성
                    return new Stage2ReasonerResponseDto
                    {
                        NextAction = Stage2NextActions.AskQuestion,
                        CitedClauseIds = new List<string> { "rider_severe::art4-disease-3-2" },
                        ResponseMessage = "영수증상 비급여 항목인지, 그리고 산정특례 암 치료가 현재 진행 중이신지 알려주실 수 있을까요?"
                    };
                }

                // 2턴: 전 항목 종료(1개 Unknown 포함) -> FinalBriefing
                return new Stage2ReasonerResponseDto
                {
                    NextAction = Stage2NextActions.FinalBriefing,
                    CitedClauseIds = new List<string> { "rider_severe::art4-disease-3-2", "rider_severe::art3-disease-1" },
                    ResponseMessage = "### [1. 약관 원문 기준 안내]\n약관상 영양수액은 원칙적 제외이나 질병 치료 목적의 허가사항 투여 예외가 명시되어 있습니다.\n### [2. 추가 확인이 필요한 사항]\n미확인된 급여/비급여 구분을 영수증에서 확인해 주세요."
                };
            }

            throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
        });

        var (orchestrator, _, _, tempDir) = CreateTestRig(mockLlm);
        try
        {
            // 1턴: C# 단서 보호 가드가 조기 브리핑을 차단하고 질문으로 보정해야 함
            var turn1 = await orchestrator.ProcessTurnAsync("KB실손 중증 비급여 특약 있고요, 암 치료 중 비타민 영양수액 맞았는데 청구 되나요?");
            Assert.Equal("ActiveExploration", turn1.StateLabel);
            Assert.True(orchestrator.CurrentSheet.ShortCircuitBlockedByProviso);
            Assert.False(orchestrator.CurrentSheet.ShortCircuitExcluded);
            Assert.Equal(2, stage2CallNum); // 차단 후 보정 1회 재호출
            Assert.Contains("ConditionalWithException", capturedStage2Payloads[1], StringComparison.Ordinal);

            // 2턴: "모르겠어요" 포함 답변 -> Unknown 즉시 패스 후 FinalBriefing 전환 + DecisiveUnknown 전달
            var turn2 = await orchestrator.ProcessTurnAsync("외래 통원으로 암 치료 중 맞았고, 영수증 세부 급여 구분은 모르겠어요.");
            Assert.Equal("FinalBriefing", turn2.StateLabel);
            Assert.Contains("field_cost_category", capturedStage2Payloads[2], StringComparison.Ordinal);
            Assert.Contains("[근거 약관 원문", turn2.AssistantMessage, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 시나리오 ⑤: FinalBriefing 이후 저장 세션을 새 TurnOrchestrator로 복원(이어하기)하여
    /// 미확인 서류 사실을 추가 입력했을 때 FinalBriefing -> ActiveExploration 복귀 후 즉시 재계산 브리핑되는지 검증.
    /// </summary>
    [Fact]
    public async Task Scenario5_ResumeAfterFinalBriefing_ReopensExplorationAndRecalculatesIncrementally()
    {
        var stage2ResumedCalls = 0;
        var mockLlm = new ScriptedLlmClient(req =>
        {
            if (req.StageRole == LlmStageRole.Stage1Analyzer)
            {
                return new Stage1AnalyzerResponseDto
                {
                    DetectedGoalSummary = "수면무호흡증 진료 비급여 청구 가능 여부",
                    SituationSummary = "진단서 확인 결과 수면무호흡증(G47.3) 진단 확정",
                    SelectedTagIds = new List<string> { "수면무호흡코골이", "비급여" },
                    FieldUpdates = new List<Stage1FieldUpdateDto>
                    {
                        new()
                        {
                            FieldId = "field_specific_disease_kcd_exception",
                            Status = "Filled",
                            RecordedContent = "진단서에 G47.3 수면무호흡증 코드 기재 확인"
                        }
                    }
                };
            }

            if (req.StageRole == LlmStageRole.Stage2Reasoner)
            {
                stage2ResumedCalls++;
                // '진단서' 등 느슨한 책갈피로 조립된 무관 신규 항목들을 실제 Stage 2처럼 모두 NotApplicable 마감 후 즉시 브리핑 전환
                if (req.Messages[0].Content.Contains("mode_questionize", StringComparison.Ordinal))
                {
                    var updates = new List<Stage2FieldUpdateDto>();
                    var userPayload = req.Messages.Last().Content;
                    var marker = "\"pendingFieldIds\":";
                    var idx = userPayload.IndexOf(marker, StringComparison.Ordinal);
                    if (idx >= 0)
                    {
                        var startArr = userPayload.IndexOf('[', idx);
                        var endArr = userPayload.IndexOf(']', startArr);
                        if (startArr >= 0 && endArr > startArr)
                        {
                            var arrJson = userPayload.Substring(startArr, endArr - startArr + 1);
                            var pendingIds = JsonSerializer.Deserialize<List<string>>(arrJson) ?? new List<string>();
                            foreach (var pid in pendingIds)
                            {
                                updates.Add(new Stage2FieldUpdateDto
                                {
                                    FieldId = pid,
                                    Status = "NotApplicable",
                                    RecordedContent = "진단서 G47.3 코드 확인 문맥으로 추가 항목 해당 없음"
                                });
                            }
                        }
                    }

                    return new Stage2ReasonerResponseDto
                    {
                        NewFieldUpdates = updates,
                        ExcludesEntireGoal = false,
                        NextAction = Stage2NextActions.ReadyForBriefing,
                        CitedClauseIds = new List<string>(),
                        ResponseMessage = string.Empty
                    };
                }

                return new Stage2ReasonerResponseDto
                {
                    NextAction = Stage2NextActions.FinalBriefing,
                    CitedClauseIds = new List<string> { "rider_severe::art4-common-1-ra", "rider_severe::art3-disease-1" },
                    ResponseMessage = "### [1. 약관 원문 기준 안내]\n확인해 주신 수면무호흡증(G47.3)은 약관 제4조 단서상 보상 대상으로 명시되어 있습니다."
                };
            }

            throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
        });

        var (orchestrator1, policyRepo, sessionRepo, tempDir) = CreateTestRig(mockLlm);
        try
        {
            // 사전에 FinalBriefing 상태의 세션 저장 (진단코드가 Unknown이었던 상태)
            var initialSheet = ConsultationSheet.CreateNew("sess_resume_e2e");
            initialSheet.State = SessionPhase.FinalBriefing;
            initialSheet.UserGoal = "코골이/수면무호흡 진료 청구 가능 여부";
            initialSheet.SituationSummary = "코골이로 병원 진료 받음 (진단서 미확인)";
            var kbContract = policyRepo.GetContract("kb_insurer::kb_personal_silson")!;
            ContractCatalogMatcher.InitializeContractContext(initialSheet, kbContract);
            initialSheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
            initialSheet.ContractContext.RiderStates["rider_severe_non_covered"] = RiderSubscriptionState.Subscribed;
            initialSheet.ContractContext.RiderStates["rider_non_severe_non_covered"] = RiderSubscriptionState.NotSubscribed;
            initialSheet.ContractContext.RiderStates["rider_nhis_non_subscriber"] = RiderSubscriptionState.NotSubscribed;
            initialSheet.ActivatedTags.AddRange(new[] { "수면무호흡코골이", "비급여" });
            initialSheet.Fields.Add(new SheetField
            {
                FieldId = "field_specific_disease_kcd_exception",
                Title = "세부 면책 대상 질환(질병코드) 및 약관 예외 요건 확인",
                SourceClauseIds = new List<string> { "rider_severe::art4-common-1-ra" },
                Status = SheetFieldStatus.Unknown,
                RecordedContent = "진단서 미확인"
            });
            initialSheet.Fields.Add(new SheetField
            {
                FieldId = "field_treatment_context",
                Title = "진단·증상 및 내원 치료 경위",
                SourceClauseIds = new List<string> { "rider_severe::art3-disease-1" },
                Status = SheetFieldStatus.Filled,
                RecordedContent = "수면 검사 및 외래 진료"
            });
            initialSheet.Fields.Add(new SheetField
            {
                FieldId = "field_cost_category",
                Title = "진료비 급여/비급여 구분",
                SourceClauseIds = new List<string> { "rider_severe::art3-disease-1" },
                Status = SheetFieldStatus.Filled,
                RecordedContent = "비급여"
            });
            initialSheet.Fields.Add(new SheetField
            {
                FieldId = "field_severe_disease_status",
                Title = "산정특례 중증질환 해당 여부",
                SourceClauseIds = new List<string> { "rider_severe::art3-disease-1" },
                Status = SheetFieldStatus.Filled,
                RecordedContent = "해당 확인됨"
            });
            initialSheet.Fields.Add(new SheetField
            {
                FieldId = "field_admission_stay_details",
                Title = "입원 체류 시간",
                SourceClauseIds = new List<string> { "rider_severe::art3-disease-1" },
                Status = SheetFieldStatus.NotApplicable,
                RecordedContent = "통원"
            });
            initialSheet.Fields.Add(new SheetField
            {
                FieldId = "field_outpatient_visit_prescription",
                Title = "외래 통원 내역",
                SourceClauseIds = new List<string> { "rider_severe::art3-disease-1" },
                Status = SheetFieldStatus.Filled,
                RecordedContent = "외래 방문"
            });

            await sessionRepo.SaveAsync(initialSheet);

            // 새 TurnOrchestrator에서 세션 복원 후 추가 확인 사실 입력
            Assert.True(await orchestrator1.ResumeSessionAsync("sess_resume_e2e"));
            Assert.Equal("FinalBriefing", orchestrator1.StateLabel);

            var resumedTurn = await orchestrator1.ProcessTurnAsync("진단서 떼어보니까 G47.3 수면무호흡증으로 적혀 있어요!");

            Assert.True(stage2ResumedCalls >= 1);
            Assert.Equal("FinalBriefing", resumedTurn.StateLabel);
            var kcdField = orchestrator1.CurrentSheet.Fields.Single(f => f.FieldId == "field_specific_disease_kcd_exception");
            Assert.Equal(SheetFieldStatus.Filled, kcdField.Status);
            Assert.Contains("G47.3", kcdField.RecordedContent!, StringComparison.Ordinal);
            Assert.Contains("보상 대상으로 명시되어 있습니다", resumedTurn.AssistantMessage, StringComparison.Ordinal);
            Assert.Contains("rider_severe::art4-common-1-ra", resumedTurn.AssistantMessage, StringComparison.Ordinal);
            Assert.Contains("[안내 및 면책 고지]", resumedTurn.AssistantMessage, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 4단계 통합 진단 검증: TurnOrchestrator 1턴 실행 시 JsonlDiagnosticSink를 통해
    /// logs/yyyyMMdd-HH-mm-ss.log(상담 시트 스냅샷 표 포함)와 logs/jsonl/*.jsonl이 실시간 기록되는지 검증.
    /// </summary>
    [Fact]
    public async Task Stage4_TurnOrchestrator_StreamsCompletePipelineAndSheetSnapshotToRealTimeLogs()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"interfacer_stage4_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var settings = new InterFacerSettings
            {
                Engine = new EngineSettings
                {
                    MaxActiveClauses = 8,
                    Stage2PromptsDirectory = "data/prompts/stage2",
                    DisclaimerPath = "data/prompts/disclaimer.txt"
                },
                Storage = new StorageSettings
                {
                    TemplatesRootPath = "data/templates",
                    PoliciesRootPath = "data/policies",
                    SessionsRootPath = Path.Combine(tempDir, "sessions")
                },
                Diagnostics = new DiagnosticsSettings
                {
                    Enabled = true,
                    LaunchInspectorWindow = false,
                    LogDirectory = Path.Combine(tempDir, "logs"),
                    JsonlSubDirectory = "jsonl",
                    MaxRetainedLogFiles = 20,
                    LogFullLlmPayloads = true
                }
            };

            var mockLlm = new ScriptedLlmClient(req => req.StageRole switch
            {
                LlmStageRole.Stage1Analyzer => new Stage1AnalyzerResponseDto
                {
                    DetectedGoalSummary = "영양수액 실손 청구 여부",
                    SituationSummary = "암 환자가 비급여 영양수액 투여",
                    SelectedTagIds = new List<string> { "영양비타민호르몬", "비급여", "산정특례중증" }
                },
                LlmStageRole.Stage2Reasoner => new Stage2ReasonerResponseDto
                {
                    NewFieldUpdates = new List<Stage2FieldUpdateDto>
                    {
                        new()
                        {
                            FieldId = "field_medication_injection_purpose",
                            Status = "Filled",
                            RecordedContent = "암 치료 보조 비타민 영양수액 투여"
                        }
                    },
                    ExcludesEntireGoal = false,
                    NextAction = Stage2NextActions.AskQuestion,
                    CitedClauseIds = new List<string> { "rider_severe::art4-disease-3-2" },
                    ResponseMessage = "중증 비급여 실손의료비 특약에 가입되어 계신가요?"
                },
                _ => throw new InvalidOperationException($"Unexpected role: {req.StageRole}")
            });

            var fixedTime = new DateTimeOffset(2026, 11, 27, 3, 15, 0, TimeSpan.FromHours(9));
            using var sink = new JsonlDiagnosticSink(settings.Diagnostics, _resolver, fixedTime);

            var promptProvider = new FilePromptProvider(_resolver);
            var policyRepo = new JsonPolicyRepository(settings.Storage, _resolver);
            var sessionRepo = new JsonSessionRepository(settings.Storage, _resolver);
            var orchestrator = new TurnOrchestrator(
                mockLlm,
                policyRepo,
                sessionRepo,
                new ContractCatalogMatcher(),
                new PromptBlockComposer(promptProvider, settings),
                new ResponseGuardrail(promptProvider, settings),
                settings,
                sink);

            await orchestrator.ProcessTurnAsync("KB실손 가입자인데 암 치료 중 비급여 영양수액 맞았어요.");

            string logText;
            using (var fs = new FileStream(sink.ReadableLogFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs))
            {
                logText = await sr.ReadToEndAsync();
            }

            string jsonlText;
            using (var fs = new FileStream(sink.JsonlFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs))
            {
                jsonlText = await sr.ReadToEndAsync();
            }

            Assert.Equal("20261127-03-15-00.log", Path.GetFileName(sink.ReadableLogFilePath));
            Assert.Equal("20261127-03-15-00.jsonl", Path.GetFileName(sink.JsonlFilePath));

            // 전체 파이프라인 이벤트 및 SheetSnapshot 표 렌더링 검증
            Assert.Contains("UserInputReceived", jsonlText, StringComparison.Ordinal);
            Assert.Contains("ContractMatchEvaluated", jsonlText, StringComparison.Ordinal);
            Assert.Contains("LexicalTagsMatched", jsonlText, StringComparison.Ordinal);
            Assert.Contains("Stage1Analyzed", jsonlText, StringComparison.Ordinal);
            Assert.Contains("DeterministicEngineEvaluated", jsonlText, StringComparison.Ordinal);
            Assert.Contains("GuardrailApplied", jsonlText, StringComparison.Ordinal);
            Assert.Contains("SheetSnapshot", jsonlText, StringComparison.Ordinal);
            Assert.Contains("TurnCompleted", jsonlText, StringComparison.Ordinal);

            Assert.Contains("[Filled]", logText, StringComparison.Ordinal);
            Assert.Contains("field_medication_injection_purpose", logText, StringComparison.Ordinal);
            Assert.Contains("암 치료 보조 비타민 영양수액 투여", logText, StringComparison.Ordinal);
            Assert.Contains("rider_severe::art4-disease-3-2", logText, StringComparison.Ordinal);
            Assert.Contains("issue_nutrient_offlabel_purpose", logText, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 회귀 테스트 (실제 로그 20261127-03-16-52 재현):
    /// 1) "나 병원갔어" -> "kb 실비보험이었나" -> "아 그거 맞을거야" 시 Stage 0 confirmedContractGroupId로 즉시 ActiveExploration 전환
    /// 2) 아직 구체적 증상이 없어 활성 조항·시트가 0개일 때 FinalBriefing으로 오진입하지 않고 AskQuestion 유지
    /// </summary>
    [Fact]
    public async Task Regression_Stage0UserConsentLocksContract_AndEmptySheetStaysInAskQuestion()
    {
        var stage0Calls = 0;
        var mockLlm = new ScriptedLlmClient(req =>
        {
            if (req.StageRole == LlmStageRole.Stage0Context)
            {
                stage0Calls++;
                return stage0Calls switch
                {
                    1 => new Stage0ContextResponseDto
                    {
                        DetectedGoalSummary = "병원 방문 보험금 청구 확인",
                        SituationSummary = "이용자가 병원 방문",
                        MentionedProductName = null,
                        ConfirmedContractGroupId = null,
                        ResponseMessage = "가입하신 보험 상품명을 알려주시겠어요?"
                    },
                    2 => new Stage0ContextResponseDto
                    {
                        DetectedGoalSummary = "병원 방문 보험금 청구 확인",
                        SituationSummary = "이용자가 KB 실비보험으로 기억함",
                        MentionedProductName = "kb 실비보험",
                        ConfirmedContractGroupId = null,
                        ResponseMessage = "가입하신 상품이 'KB개인실손의료비보험'이 맞으실까요?"
                    },
                    _ => new Stage0ContextResponseDto
                    {
                        DetectedGoalSummary = "병원 방문 보험금 청구 확인",
                        SituationSummary = "이용자가 KB개인실손의료비보험 가입을 확인함",
                        MentionedProductName = "KB개인실손의료비보험",
                        ConfirmedContractGroupId = "kb_insurer::kb_personal_silson",
                        ResponseMessage = string.Empty
                    }
                };
            }

            if (req.StageRole == LlmStageRole.Stage1Analyzer)
            {
                // 아직 증상 없음 -> 태그 0개 (활성 조항 0개, 시트 0개 상황 재현)
                if (req.Messages.Last().Content.Contains("아 그거 맞을거야", StringComparison.Ordinal))
                {
                    return new Stage1AnalyzerResponseDto
                    {
                        DetectedGoalSummary = "병원 방문 보험금 청구 확인",
                        SituationSummary = "KB개인실손 가입 확인, 구체적 진료 내용 미파악",
                        SelectedTagIds = new List<string>()
                    };
                }

                // 4턴: 증상·산재 정황 입력
                return new Stage1AnalyzerResponseDto
                {
                    DetectedGoalSummary = "업무 중 가스 흡입 진료 실손 청구 여부",
                    SituationSummary = "업무 중 가스 흡입으로 어지러움·구역감 발생해 병원 방문",
                    SelectedTagIds = new List<string> { "산재자보", "질병", "비급여" }
                };
            }

            if (req.StageRole == LlmStageRole.Stage2Reasoner)
            {
                if (req.Messages.Last().Content.Contains("아 그거 맞을거야", StringComparison.Ordinal))
                {
                    return new Stage2ReasonerResponseDto
                    {
                        NextAction = Stage2NextActions.AskQuestion,
                        ResponseMessage = "KB개인실손의료비보험으로 확인했습니다! 병원에서 어떤 증상으로 어떤 진료나 검사를 받으셨는지 편하게 말씀해 주세요."
                    };
                }

                return new Stage2ReasonerResponseDto
                {
                    NextAction = Stage2NextActions.AskQuestion,
                    CitedClauseIds = new List<string> { "rider_severe::art4-disease-3-6" },
                    ResponseMessage = "업무 중 발생한 사고로 산재보험 처리를 받으셨거나 받을 예정이신가요?"
                };
            }

            throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
        });

        var (orchestrator, _, _, tempDir) = CreateTestRig(mockLlm);
        try
        {
            var t1 = await orchestrator.ProcessTurnAsync("나 병원갔어");
            Assert.Equal("ContextGathering", t1.StateLabel);

            var t2 = await orchestrator.ProcessTurnAsync("kb 실비보험이었나");
            Assert.Equal("ContextGathering", t2.StateLabel);

            // Turn 3: "아 그거 맞을거야" -> confirmedContractGroupId로 즉시 ActiveExploration 전환 & 빈 시트라도 AskQuestion 유지!
            var t3 = await orchestrator.ProcessTurnAsync("아 그거 맞을거야");
            Assert.Equal("ActiveExploration", t3.StateLabel);
            Assert.Equal("kb_insurer::kb_personal_silson", orchestrator.CurrentSheet.ContractContext.ContractGroupId);
            Assert.Contains("어떤 증상", t3.AssistantMessage, StringComparison.Ordinal);

            // Turn 4: 업무 중 가스 흡입 -> 더 이상 Stage 0에 갇히지 않고 본 2-Stage로 산재/보장 조항 ON + 질문 생성
            var t4 = await orchestrator.ProcessTurnAsync("일하다가 어떤 가스를 들이마셨나봐 어지럽고 구역감에 병원에 갔어");
            Assert.Equal("ActiveExploration", t4.StateLabel);
            Assert.Contains("rider_severe::art4-disease-3-6", orchestrator.CurrentSheet.ActivatedClauseIds);
            Assert.Contains("산재보험", t4.AssistantMessage, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// Diagnostics.TurnSummaryMaxChars 설정 검증:
    /// - 0(기본값): 280자를 초과하는 여러 줄 응답도 줄바꿈을 보존한 전문 그대로 TurnCompleted 및 .log에 기록
    /// - 양수(예: 40): 지정된 길이로 미리보기 요약("...") 처리
    /// </summary>
    [Fact]
    public async Task TurnCompletedDiagnostic_RespectsTurnSummaryMaxChars_ZeroPreservesFullTextAndPositiveTruncates()
    {
        var longMultiLineResponse =
            "### [1. 약관 원문 기준 안내]\n" +
            "이번 진료비를 본인이 직접 결제하셨기 때문에 산재보험 중복 제한 규정에는 걸리지 않습니다.\n" +
            new string('가', 260) + "\n" +
            "TAIL_MARKER_PRESERVED_IN_FULL_LOG";

        async Task<(string LogText, string? TurnCompletedDetail)> RunWithMaxCharsAsync(int maxChars)
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"interfacer_logmax_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                var settings = new InterFacerSettings
                {
                    Engine = new EngineSettings
                    {
                        Stage2PromptsDirectory = "data/prompts/stage2",
                        DisclaimerPath = "data/prompts/disclaimer.txt"
                    },
                    Storage = new StorageSettings
                    {
                        TemplatesRootPath = "data/templates",
                        PoliciesRootPath = "data/policies",
                        SessionsRootPath = Path.Combine(tempDir, "sessions")
                    },
                    Diagnostics = new DiagnosticsSettings
                    {
                        Enabled = true,
                        LaunchInspectorWindow = false,
                        LogDirectory = Path.Combine(tempDir, "logs"),
                        JsonlSubDirectory = "jsonl",
                        MaxRetainedLogFiles = 20,
                        LogFullLlmPayloads = true,
                        TurnSummaryMaxChars = maxChars
                    }
                };

                var mockLlm = new ScriptedLlmClient(req => new Stage0ContextResponseDto
                {
                    DetectedGoalSummary = "로그 전문 보존 검증",
                    SituationSummary = "테스트 상황",
                    ResponseMessage = longMultiLineResponse
                });

                using var sink = new JsonlDiagnosticSink(settings.Diagnostics, _resolver);
                var promptProvider = new FilePromptProvider(_resolver);
                var orchestrator = new TurnOrchestrator(
                    mockLlm,
                    new JsonPolicyRepository(settings.Storage, _resolver),
                    new JsonSessionRepository(settings.Storage, _resolver),
                    new ContractCatalogMatcher(),
                    new PromptBlockComposer(promptProvider, settings),
                    new ResponseGuardrail(promptProvider, settings),
                    settings,
                    sink);

                await orchestrator.ProcessTurnAsync("병원 다녀왔어요");

                string logText;
                using (var fs = new FileStream(sink.ReadableLogFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs))
                {
                    logText = await sr.ReadToEndAsync();
                }

                string jsonlText;
                using (var fs = new FileStream(sink.JsonlFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs))
                {
                    jsonlText = await sr.ReadToEndAsync();
                }

                var turnCompletedLine = jsonlText
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Last(line => line.Contains("\"EventType\":\"TurnCompleted\"", StringComparison.Ordinal));
                using var doc = JsonDocument.Parse(turnCompletedLine);
                var detailText = doc.RootElement.TryGetProperty("DetailText", out var prop) ? prop.GetString() : null;

                return (logText, detailText);
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        // 1) TurnSummaryMaxChars = 0 -> 줄바꿈 포함 전문 보존
        var (fullLog, fullDetail) = await RunWithMaxCharsAsync(0);
        Assert.NotNull(fullDetail);
        Assert.Contains("TAIL_MARKER_PRESERVED_IN_FULL_LOG", fullDetail!, StringComparison.Ordinal);
        Assert.Contains('\n', fullDetail!);
        Assert.Contains("| TAIL_MARKER_PRESERVED_IN_FULL_LOG", fullLog, StringComparison.Ordinal);

        // 2) TurnSummaryMaxChars = 40 -> 40자 + "..." 요약
        var (truncatedLog, truncatedDetail) = await RunWithMaxCharsAsync(40);
        Assert.NotNull(truncatedDetail);
        Assert.EndsWith("...", truncatedDetail!, StringComparison.Ordinal);
        Assert.Equal(43, truncatedDetail!.Length);
        Assert.DoesNotContain("TAIL_MARKER_PRESERVED_IN_FULL_LOG", truncatedLog, StringComparison.Ordinal);
    }

    /// <summary>
    /// 단일 소스 시트 미러링 + 턴별 &lt; &gt; 변동 표시 + logs/sheet/*.log 실시간 누적 기록 검증:
    /// - 초기 시트는 &lt; &gt; 표시 없이 기록
    /// - 턴 1(Stage 0): 변동된 상태/목적/상황만 &lt; &gt;로 표시되며 RenderSheetSummary() 원문이 logs/sheet/*.log에 그대로 기록
    /// - 턴 2(계약 확정 + 시트 조립): 신규 태그·신규 항목·신규 내용에 &lt; &gt; 표시
    /// - 턴 3(기존 항목 갱신): 직전 턴에 이미 있던 항목/태그에는 &lt; &gt;가 사라지고, 이번 턴에 바뀐 특약·상태·내용만 &lt; &gt; 표시
    /// - ResetSession(/new): &lt; &gt; 표시 초기화 및 새 시트 기록
    /// </summary>
    [Fact]
    public async Task SheetMirror_UsesRenderSheetSummary_HighlightsPerTurnChangesWithAngleBrackets_AndAppendsToSheetLog()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"interfacer_sheet_mirror_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var settings = new InterFacerSettings
            {
                Engine = new EngineSettings
                {
                    MaxActiveClauses = 8,
                    Stage2PromptsDirectory = "data/prompts/stage2",
                    DisclaimerPath = "data/prompts/disclaimer.txt"
                },
                Storage = new StorageSettings
                {
                    TemplatesRootPath = "data/templates",
                    PoliciesRootPath = "data/policies",
                    SessionsRootPath = Path.Combine(tempDir, "sessions")
                },
                Diagnostics = new DiagnosticsSettings
                {
                    Enabled = true,
                    LaunchInspectorWindow = false,
                    LaunchSheetWindow = false,
                    LogDirectory = Path.Combine(tempDir, "logs"),
                    JsonlSubDirectory = "jsonl",
                    SheetLogSubDirectory = "sheet",
                    MaxRetainedLogFiles = 20,
                    LogFullLlmPayloads = true
                }
            };

            var stage1Calls = 0;
            var mockLlm = new ScriptedLlmClient(req =>
            {
                if (req.StageRole == LlmStageRole.Stage0Context)
                {
                    return new Stage0ContextResponseDto
                    {
                        DetectedGoalSummary = "병원 방문 청구 가능 여부 확인",
                        SituationSummary = "이용자가 병원에 다녀옴",
                        ResponseMessage = "가입하신 보험 상품명을 알려주시겠어요?"
                    };
                }

                if (req.StageRole == LlmStageRole.Stage1Analyzer)
                {
                    stage1Calls++;
                    if (stage1Calls == 1)
                    {
                        return new Stage1AnalyzerResponseDto
                        {
                            DetectedGoalSummary = "병원 방문 청구 가능 여부 확인",
                            SituationSummary = "KB실손 가입, 암 치료 중 비급여 영양수액 투여",
                            SelectedTagIds = new List<string> { "영양비타민호르몬", "비급여" }
                        };
                    }

                    return new Stage1AnalyzerResponseDto
                    {
                        DetectedGoalSummary = "병원 방문 청구 가능 여부 확인",
                        SituationSummary = "KB실손 가입, 암 치료 중 비급여 영양수액 투여, 중증 비급여 특약 가입 확인",
                        SelectedTagIds = new List<string> { "산정특례중증" },
                        DetectedContractClues = new Stage1ContractCluesDto
                        {
                            RiderUpdates = new List<Stage1RiderUpdateDto>
                            {
                                new() { ScopeId = "rider_severe_non_covered", State = "Subscribed" }
                            }
                        },
                        FieldUpdates = new List<Stage1FieldUpdateDto>
                        {
                            new()
                            {
                                FieldId = "field_cost_category",
                                Status = "Filled",
                                RecordedContent = "비급여 항목으로 본인 직접 결제"
                            }
                        }
                    };
                }

                if (req.StageRole == LlmStageRole.Stage2Reasoner)
                {
                    return new Stage2ReasonerResponseDto
                    {
                        NewFieldUpdates = stage1Calls == 1
                            ? new List<Stage2FieldUpdateDto>
                            {
                                new()
                                {
                                    FieldId = "field_medication_injection_purpose",
                                    Status = "Filled",
                                    RecordedContent = "암 치료 보조 비타민 수액"
                                }
                            }
                            : new List<Stage2FieldUpdateDto>(),
                        NextAction = Stage2NextActions.AskQuestion,
                        ResponseMessage = "추가로 확인이 필요합니다."
                    };
                }

                throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
            });

            var fixedTime = new DateTimeOffset(2026, 11, 27, 20, 15, 0, TimeSpan.FromHours(9));
            using var sink = new JsonlDiagnosticSink(settings.Diagnostics, _resolver, fixedTime);

            var promptProvider = new FilePromptProvider(_resolver);
            var orchestrator = new TurnOrchestrator(
                mockLlm,
                new JsonPolicyRepository(settings.Storage, _resolver),
                new JsonSessionRepository(settings.Storage, _resolver),
                new ContractCatalogMatcher(),
                new PromptBlockComposer(promptProvider, settings),
                new ResponseGuardrail(promptProvider, settings),
                settings,
                sink);

            // 0) 초기 미러
            orchestrator.EmitInitialSheetMirror();
            var initialSummary = orchestrator.RenderSheetSummary();
            Assert.Contains("현재 상태 : Opening", initialSummary, StringComparison.Ordinal);
            Assert.DoesNotContain("<Opening>", initialSummary, StringComparison.Ordinal);

            // 1) Turn 1 (Stage 0)
            await orchestrator.ProcessTurnAsync("병원 다녀왔어");
            var turn1Summary = orchestrator.RenderSheetSummary();
            Assert.Contains("현재 상태 : <ContextGathering>", turn1Summary, StringComparison.Ordinal);
            Assert.Contains("상담 목적 : <병원 방문 청구 가능 여부 확인>", turn1Summary, StringComparison.Ordinal);
            Assert.Contains("상황 요약 : <이용자가 병원에 다녀옴>", turn1Summary, StringComparison.Ordinal);

            // 2) Turn 2 (계약 확정 + 신규 시트 조립)
            await orchestrator.ProcessTurnAsync("KB실손이고 비급여 영양수액 맞았어");
            var turn2Summary = orchestrator.RenderSheetSummary();
            Assert.Contains("현재 상태 : <ActiveExploration>", turn2Summary, StringComparison.Ordinal);
            Assert.Contains("상담 목적 : 병원 방문 청구 가능 여부 확인", turn2Summary, StringComparison.Ordinal); // 턴 1과 동일하므로 < > 없음
            Assert.Contains("<영양비타민호르몬>", turn2Summary, StringComparison.Ordinal);
            Assert.Contains("<[Filled] 약제·주사 투여 종류 및 식약처 허가 치료목적 경위 (field_medication_injection_purpose)>", turn2Summary, StringComparison.Ordinal);
            Assert.Contains("내용: <암 치료 보조 비타민 수액>", turn2Summary, StringComparison.Ordinal);

            // 3) Turn 3 (기존 항목 상태/내용 갱신 + 특약 갱신)
            await orchestrator.ProcessTurnAsync("중증 비급여 특약 가입돼 있고 비급여 직접 결제했어");
            var turn3Summary = orchestrator.RenderSheetSummary();
            Assert.Contains("현재 상태 : ActiveExploration", turn3Summary, StringComparison.Ordinal); // 변동 없음
            Assert.Contains("<rider_severe_non_covered=Subscribed>", turn3Summary, StringComparison.Ordinal);
            Assert.Contains("영양비타민호르몬", turn3Summary, StringComparison.Ordinal);
            Assert.DoesNotContain("<영양비타민호르몬>", turn3Summary, StringComparison.Ordinal); // 이전 턴 태그는 < > 해제
            Assert.Contains("<산정특례중증>", turn3Summary, StringComparison.Ordinal); // 이번 턴 신규 태그만 < >
            Assert.Contains("- <[Filled]> 진료비 급여/비급여 및 건강보험 적용·감면 구분 (field_cost_category)", turn3Summary, StringComparison.Ordinal);
            Assert.Contains("내용: <비급여 항목으로 본인 직접 결제>", turn3Summary, StringComparison.Ordinal);
            Assert.Contains("내용: 암 치료 보조 비타민 수액", turn3Summary, StringComparison.Ordinal); // 변동 없는 기존 내용은 < > 해제

            // 4) /new 초기화
            orchestrator.ResetSession();
            var resetSummary = orchestrator.RenderSheetSummary();
            Assert.Contains("현재 상태 : Opening", resetSummary, StringComparison.Ordinal);
            Assert.DoesNotContain("<Opening>", resetSummary, StringComparison.Ordinal);

            // logs/sheet/20261127-20-15-00.log 에 모든 스냅샷이 RenderSheetSummary() 원문 그대로 실시간 누적 기록되었는지 검증
            Assert.Equal("20261127-20-15-00.log", Path.GetFileName(sink.SheetLogFilePath));
            Assert.Equal("sheet", Path.GetFileName(Path.GetDirectoryName(sink.SheetLogFilePath)));

            string sheetLogText;
            using (var fs = new FileStream(sink.SheetLogFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, System.Text.Encoding.UTF8))
            {
                sheetLogText = await sr.ReadToEndAsync();
            }

            Assert.Contains("세션 시작 (초기 상태)", sheetLogText, StringComparison.Ordinal);
            Assert.Contains("[Turn 1] 사용자 입력: 병원 다녀왔어", sheetLogText, StringComparison.Ordinal);
            Assert.Contains("[Turn 2] 사용자 입력: KB실손이고 비급여 영양수액 맞았어", sheetLogText, StringComparison.Ordinal);
            Assert.Contains("[Turn 3] 사용자 입력: 중증 비급여 특약 가입돼 있고 비급여 직접 결제했어", sheetLogText, StringComparison.Ordinal);
            Assert.Contains("새 상담 세션 초기화 (/new)", sheetLogText, StringComparison.Ordinal);
            Assert.Contains(turn1Summary, sheetLogText, StringComparison.Ordinal);
            Assert.Contains(turn2Summary, sheetLogText, StringComparison.Ordinal);
            Assert.Contains(turn3Summary, sheetLogText, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 알파테스트 통합 회귀 검증:
    /// 1) 2턴 이후 기존 Pending 항목을 Stage 1이 Filled로 채워도 Stage 2가 triggersExclusion을 정상 마킹하여 단락 평가(ShortCircuit) 작동 (5세대 도수·충격파 면책)
    /// 2) 조기 브리핑 차단(retryGuidance) 시 Stage 2가 ReadyForBriefing + 빈 문자열("")을 반환하려 하면 검증기가 차단해 무응답 데드락 원천 방지
    /// 3) 활성 조항의 법령 좌표(statuteRefIds: statute::medical_service_act::art2)가 Stage 2 프롬프트 [REFERENCED_STATUTES]에 자동 주입
    /// 4) 상대 가입연도("작년") 해석 및 묻지 않은 자격 특약(EligibilityRider) Unknown 오염 차단 + 동반 질문 특약 동기화
    /// </summary>
    [Fact]
    public async Task AlphaTestRegressions_Stage2ExclusionOnStage1FilledField_StatuteCoordinateInjection_AndEmptyReplyGuard()
    {
        // Case A: 치과대학병원 턱관절 비급여 MRI -> [REFERENCED_STATUTES](의료법 제2조 치과의사 제외) 주입 + 조기 브리핑 차단 시 빈 문자열 거부 검증
        var capturedStage2Prompts = new List<string>();
        var stage2Attempt = 0;

        var dentalMockLlm = new ScriptedLlmClient(req =>
        {
            if (req.StageRole == LlmStageRole.Stage1Analyzer)
            {
                return new Stage1AnalyzerResponseDto
                {
                    DetectedGoalSummary = "턱관절 MRI 실손 청구 가능 여부",
                    SituationSummary = "작년 가입 KB실손, 치과대학병원에서 턱관절 장애로 비급여 MRI 촬영",
                    SelectedTagIds = new List<string> { "치과한방", "MRI영상", "비급여", "비중증", "질병" },
                    DetectedContractClues = new Stage1ContractCluesDto
                    {
                        MentionedSubscriptionDate = "2026년 6월",
                        RiderUpdates = new List<Stage1RiderUpdateDto>
                        {
                            // 묻지도 않은 부부/가족 자격 특약을 LLM이 잘못 Unknown으로 넣어도 C#이 방어해야 함
                            new() { ScopeId = "rider_couple", State = "Unknown" },
                            new() { ScopeId = "rider_family", State = "Unknown" }
                        }
                    }
                };
            }

            if (req.StageRole == LlmStageRole.Stage2Reasoner)
            {
                stage2Attempt++;
                var promptText = req.Messages.Last().Content;
                capturedStage2Prompts.Add(promptText);

                if (stage2Attempt == 1)
                {
                    // 모든 시트 항목을 채웠으나 rider_non_severe_non_covered가 Unasked이므로 C#이 ReadyForBriefing을 차단해야 함
                    return new Stage2ReasonerResponseDto
                    {
                        NewFieldUpdates = new List<Stage2FieldUpdateDto>
                        {
                            new() { FieldId = "field_severe_disease_status", Status = "NotApplicable", RecordedContent = "턱관절 장애로 산정특례 아님" },
                            new() { FieldId = "field_treatment_context", Status = "Filled", RecordedContent = "치과대학병원 턱관절 장애 진료" },
                            new() { FieldId = "field_cost_category", Status = "Filled", RecordedContent = "비급여 MRI 비용" },
                            new() { FieldId = "field_exam_imaging_checkup", Status = "Filled", RecordedContent = "턱관절 MRI 촬영" },
                            new() { FieldId = "field_specific_disease_kcd_exception", Status = "Filled", RecordedContent = "턱관절 장애(K07.6)" },
                            new() { FieldId = "field_admission_stay_details", Status = "NotApplicable", RecordedContent = "입원 아님" },
                            new() { FieldId = "field_outpatient_visit_prescription", Status = "Filled", RecordedContent = "통원 검사" },
                            new() { FieldId = "field_contract_scope_or_special_exclusion", Status = "Filled", RecordedContent = "일반 진료" }
                        },
                        NextAction = Stage2NextActions.ReadyForBriefing,
                        ResponseMessage = string.Empty
                    };
                }

                // 2차 재호출(retryGuidance 존재): 이제 ReadyForBriefing + ""는 customValidator가 거부하며, 정상 질문 응답만 통과됨
                return new Stage2ReasonerResponseDto
                {
                    NextAction = Stage2NextActions.AskQuestion,
                    CitedClauseIds = new List<string> { "rider_non_severe::art4-mri-4-1" },
                    ResponseMessage = "가입하신 KB개인실손 보험에 '비중증 비급여 실손의료비(특별약관2)'가 포함되어 있는지 알고 계신가요?"
                };
            }

            throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
        });

        var (dentalOrch, _, _, tempDirA) = CreateTestRig(dentalMockLlm);
        try
        {
            var turnRes = await dentalOrch.ProcessTurnAsync("2026년 6월에 가입한 KB개인실손이고 연세대 치과대학병원에서 턱관절 장애로 비급여 MRI 찍었어");
            Assert.False(string.IsNullOrWhiteSpace(turnRes.AssistantMessage));
            Assert.Contains("특별약관2", turnRes.AssistantMessage, StringComparison.Ordinal);

            // 1) 법령 사전 좌표(statute::medical_service_act::art2)가 Stage 2 프롬프트에 자동 주입되었는지 검증
            Assert.Contains("[REFERENCED_STATUTES]", capturedStage2Prompts[0], StringComparison.Ordinal);
            Assert.Contains("statute::medical_service_act::art2", capturedStage2Prompts[0], StringComparison.Ordinal);
            Assert.Contains("'치과의사'는 의료법 제2조의 '의사'에 포함되지 않는다", capturedStage2Prompts[0], StringComparison.Ordinal);

            // 2) 비급여 MRI 치과 면책 조항(art4-mri-4-1) 활성화 검증
            Assert.Contains("rider_non_severe::art4-mri-4-1", dentalOrch.CurrentSheet.ActivatedClauseIds);

            // 3) 묻지 않은 자격 특약(rider_couple, rider_family)이 Unknown으로 오염되지 않았는지 검증
            Assert.Equal(RiderSubscriptionState.Unasked, dentalOrch.CurrentSheet.ContractContext.RiderStates["rider_couple"]);
            Assert.Equal(RiderSubscriptionState.Unasked, dentalOrch.CurrentSheet.ContractContext.RiderStates["rider_family"]);

            // 4) retryGuidance 상태에서 LLM이 또 ReadyForBriefing + ""를 내놓으면 customValidator가 정확히 차단하는지 검증
            var badRetryLlm = new ScriptedLlmClient(req =>
            {
                if (req.StageRole == LlmStageRole.Stage1Analyzer)
                {
                    return new Stage1AnalyzerResponseDto
                    {
                        SelectedTagIds = new List<string> { "질병", "비급여" }
                    };
                }

                return new Stage2ReasonerResponseDto
                {
                    NextAction = Stage2NextActions.ReadyForBriefing,
                    ResponseMessage = string.Empty
                };
            });
            var (guardOrch, _, _, tempDirGuard) = CreateTestRig(badRetryLlm);
            try
            {
                await Assert.ThrowsAsync<LlmStructuredOutputException>(() =>
                    guardOrch.ProcessTurnAsync("KB개인실손인데 병원에서 비급여 치료 받았어"));
            }
            finally
            {
                Directory.Delete(tempDirGuard, recursive: true);
            }
        }
        finally
        {
            Directory.Delete(tempDirA, recursive: true);
        }

        // Case B: 2턴 이후 Stage 1이 Filled로 채운 기존 항목(field_rehab_musculoskeletal)에 대해
        //         Stage 2가 triggersExclusion=true(5세대 특약2 도수·체외충격파 면책)를 마킹하여 즉시 단락 종료되는지 검증
        var turnCount = 0;
        var rehabMockLlm = new ScriptedLlmClient(req =>
        {
            if (req.StageRole == LlmStageRole.Stage1Analyzer)
            {
                turnCount++;
                if (turnCount == 1)
                {
                    return new Stage1AnalyzerResponseDto
                    {
                        DetectedGoalSummary = "교통사고 자비 도수치료·체외충격파 실손 청구 가능 여부",
                        SituationSummary = "교통사고 입원 기본 병원비는 상대 자보 처리, 도수·체외충격파만 자비 지불 예정",
                        SelectedTagIds = new List<string> { "상해", "입원", "산재자보", "도수충격파증식", "비급여" }
                    };
                }

                // 2턴: 기존에 열려 있던 field_rehab_musculoskeletal을 Stage 1이 먼저 Filled로 기록!
                return new Stage1AnalyzerResponseDto
                {
                    DetectedGoalSummary = "교통사고 자비 비급여 도수·체외충격파 30만원 단독 청구 여부",
                    SituationSummary = "기본 치료비는 자동차보험 지불보증 완료, 비급여 도수·체외충격파 30만원만 본인 부담",
                    SelectedTagIds = new List<string> { "도수충격파증식", "비급여" },
                    FieldUpdates = new List<Stage1FieldUpdateDto>
                    {
                        new()
                        {
                            FieldId = "field_rehab_musculoskeletal",
                            Status = "Filled",
                            RecordedContent = "도수치료 및 체외충격파 치료 비급여 30만원 본인 결제"
                        },
                        new()
                        {
                            FieldId = "field_severe_disease_status",
                            Status = "NotApplicable",
                            RecordedContent = "일반 교통사고 상해로 산정특례 아님"
                        }
                    }
                };
            }

            if (req.StageRole == LlmStageRole.Stage2Reasoner)
            {
                if (turnCount == 1)
                {
                    return new Stage2ReasonerResponseDto
                    {
                        NextAction = Stage2NextActions.AskQuestion,
                        ResponseMessage = "본인이 직접 부담하신 치료 항목과 영수증상 급여/비급여 구분을 알려주시겠어요?"
                    };
                }

                if (req.Messages[0].Content.Contains("mode_questionize", StringComparison.Ordinal))
                {
                    // Stage 1이 방금 Filled로 바꾼 field_rehab_musculoskeletal에 Stage 2가 면책 마커를 기입!
                    return new Stage2ReasonerResponseDto
                    {
                        NewFieldUpdates = new List<Stage2FieldUpdateDto>
                        {
                            new()
                            {
                                FieldId = "field_rehab_musculoskeletal",
                                Status = "Filled",
                                RecordedContent = "비급여 도수치료·체외충격파 단독 본인부담 (특별약관2 제4조 제16·17호 면책)",
                                TriggersExclusion = true,
                                TriggeredExclusionClauseIds = new List<string>
                                {
                                    "rider_non_severe::art4-injury-3-16",
                                    "rider_non_severe::art4-injury-3-17"
                                }
                            }
                        },
                        ExcludesEntireGoal = true,
                        NextAction = Stage2NextActions.ReadyForBriefing,
                        ResponseMessage = string.Empty
                    };
                }

                return new Stage2ReasonerResponseDto
                {
                    NextAction = Stage2NextActions.FinalBriefing,
                    CitedClauseIds = new List<string>
                    {
                        "rider_non_severe::art4-injury-3-16",
                        "rider_non_severe::art4-injury-3-17"
                    },
                    ResponseMessage = "### [1. 약관 원문 기준 안내]\n말씀하신 비급여 도수치료(근골격계 이학요법)와 체외충격파 비용은 비중증 비급여(특별약관2) 제4조 제3항 제16호·제17호상 보상 제외 사유로 명시되어 있습니다."
                };
            }

            throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
        });

        var (rehabOrch, _, _, tempDirB) = CreateTestRig(rehabMockLlm);
        try
        {
            var t1 = await rehabOrch.ProcessTurnAsync("KB개인실손 가입자인데 교통사고로 입원해서 자보 처리 중이고 도수치료랑 체외충격파만 내 돈 냈어");
            Assert.Equal("ActiveExploration", t1.StateLabel);
            Assert.Contains(rehabOrch.CurrentSheet.Fields, f => f.FieldId == "field_rehab_musculoskeletal");

            var t2 = await rehabOrch.ProcessTurnAsync("기본 병원비는 다 상대 보험사가 냈고 비급여 도수치료랑 체외충격파 30만원만 청구하려 해");
            Assert.Equal("FinalBriefing", t2.StateLabel);
            Assert.True(rehabOrch.CurrentSheet.ShortCircuitExcluded);

            var rehabField = rehabOrch.CurrentSheet.Fields.Single(f => f.FieldId == "field_rehab_musculoskeletal");
            Assert.True(rehabField.TriggersExclusion);
            Assert.Contains("rider_non_severe::art4-injury-3-16", rehabField.TriggeredExclusionClauseIds);
            Assert.Contains("보상 제외 사유로 명시", t2.AssistantMessage, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDirB, recursive: true);
        }
    }

    /// <summary>
    /// RE-01 회귀 검증: 2턴 이후 AI 확인 질문에 대해 이용자가 단순 부정("영양제나 비타민 주사 안 맞았어요")으로 답해
    /// Stage 1이 해당 항목을 NotApplicable로 닫을 때, 신규 Layer 3 태그(영양비타민호르몬)가 ActivatedTags에 역점화되지 않는지 검증.
    /// </summary>
    [Fact]
    public async Task Scenario_PilotRE01_SecondTurnNegativeAnswerToAiQuestion_SuppressesNewLayer3TagIgnition()
    {
        var turnNum = 0;
        var mockLlm = new ScriptedLlmClient(req =>
        {
            if (req.StageRole == LlmStageRole.Stage1Analyzer)
            {
                turnNum++;
                if (turnNum == 1)
                {
                    return new Stage1AnalyzerResponseDto
                    {
                        DetectedGoalSummary = "심장 MRI 및 응급실 진료비 청구 확인",
                        SituationSummary = "협심증 산정특례로 대학병원 응급실 방문 및 심장 MRI 촬영",
                        SelectedTagIds = new List<string> { "응급진료", "MRI영상", "산정특례중증", "비급여", "질병" },
                        DetectedContractClues = new Stage1ContractCluesDto
                        {
                            RiderUpdates = new List<Stage1RiderUpdateDto>
                            {
                                new() { ScopeId = "rider_severe_non_covered", State = "Subscribed" },
                                new() { ScopeId = "rider_non_severe_non_covered", State = "Subscribed" }
                            }
                        }
                    };
                }

                return new Stage1AnalyzerResponseDto
                {
                    DetectedGoalSummary = "심장 MRI 및 응급실 진료비 청구 확인",
                    SituationSummary = "영양제·비타민 주사 투여 없음 확인",
                    SelectedTagIds = new List<string> { "영양비타민호르몬", "약제투여" },
                    FieldUpdates = new List<Stage1FieldUpdateDto>
                    {
                        new()
                        {
                            FieldId = "field_medication_injection_purpose",
                            Status = "NotApplicable",
                            RecordedContent = "영양제 및 비타민 주사 투여 없음"
                        }
                    }
                };
            }

            if (req.StageRole == LlmStageRole.Stage2Reasoner)
            {
                return new Stage2ReasonerResponseDto
                {
                    NextAction = Stage2NextActions.AskQuestion,
                    CitedClauseIds = new List<string>(),
                    ResponseMessage = "추가 확인 질문입니다."
                };
            }

            throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
        });

        var (orchestrator, _, _, tempDir) = CreateTestRig(mockLlm);
        try
        {
            await orchestrator.ProcessTurnAsync("KB실손 특약 다 있고 협심증 산정특례로 대학병원 응급실 가서 심장 MRI 찍었어요.");
            // 테스트 목적으로 주사 항목이 Pending으로 열려 있는 상태 구성
            if (!orchestrator.CurrentSheet.Fields.Any(f => f.FieldId == "field_medication_injection_purpose"))
            {
                orchestrator.CurrentSheet.Fields.Add(new SheetField
                {
                    FieldId = "field_medication_injection_purpose",
                    Title = "약제·주사 투여 종류",
                    Status = SheetFieldStatus.Pending
                });
            }

            await orchestrator.ProcessTurnAsync("아니요, 영양제나 비타민 주사 같은 건 전혀 맞은 적 없어요.");

            Assert.DoesNotContain("영양비타민호르몬", orchestrator.CurrentSheet.ActivatedTags);
            Assert.Contains("응급진료", orchestrator.CurrentSheet.ActivatedTags);
            Assert.Contains("rider_severe::art4-disease-3-9", orchestrator.CurrentSheet.ActivatedClauseIds);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 3-Phase Fact-First + Fast-Track + RE-04 통합 E2E 검증:
    /// 1) 단답형("병원 다녀왔어" -> "kb실손이야") 진입 시 Phase 1(FactCollection)에 머물며 활성 조항 0개·시트 항목 0개로 가볍게 질문
    /// 2) 3가지 기초 사실 완료 시 동일 턴에 Phase 2로 승격하며 중복 Stage 1 호출 없이 정제된 사실 기반 원문 조회
    /// 3) 절대 면책 Fast-Track(해외병원 단독) 감지 시 추가 질문 0회로 동일 턴 즉시 FinalBriefing 출력
    /// 4) RE-04: 묻지도 언급하지도 않은 OptionalRider에 대한 선제적 Unknown 오염 차단
    /// </summary>
    [Fact]
    public async Task Scenario_FactFirst_ShortAnswerZeroClauses_FastTrackImmediateBriefing_AndRE04UnknownGuard()
    {
        // Case A: 단답형 Phase 1 (0 clauses) -> Phase 2 동일 턴 승격 + RE-04 선제 Unknown 차단
        var factCallCount = 0;
        var stage1AnalyzerCalls = 0;
        var shortMockLlm = new ScriptedLlmClient(req =>
        {
            if (req.StageRole == LlmStageRole.Stage0Context)
            {
                return new Stage0ContextResponseDto
                {
                    DetectedGoalSummary = "병원 방문 실손 청구 문의",
                    SituationSummary = "이용자가 병원에 다녀옴",
                    ResponseMessage = "어떤 보험 상품에 가입되어 있으신가요?"
                };
            }

            if (req.StageRole == LlmStageRole.Stage1FactCollection)
            {
                factCallCount++;
                if (factCallCount == 1)
                {
                    return new Stage1FactCollectionResponseDto
                    {
                        DetectedGoalSummary = "병원 방문 실손 청구 문의",
                        SituationSummary = "KB개인실손 가입자, 구체적 진료 상황 확인 전",
                        CauseAxis = "미상",
                        ReadyForPolicyLookup = false,
                        DetectedContractClues = new Stage1ContractCluesDto
                        {
                            // RE-04: 이용자가 특약 언급도 안 했는데 LLM이 임의로 Unknown을 넣어도 C#이 차단해야 함
                            RiderUpdates = new List<Stage1RiderUpdateDto>
                            {
                                new() { ScopeId = "rider_non_severe_non_covered", State = "Unknown" }
                            }
                        },
                        ResponseMessage = "KB개인실손으로 확인했습니다! 어디가 불편하시거나 다쳐서 병원에 가셨는지, 입원인지 외래인지와 받으신 검사·치료를 편하게 말씀해 주시겠어요?"
                    };
                }

                return new Stage1FactCollectionResponseDto
                {
                    DetectedGoalSummary = "목디스크 외래 비급여 MRI 실손 청구 여부",
                    SituationSummary = "손 저림으로 외래 방문, 목디스크 진단 후 비급여 MRI 촬영",
                    CauseAxis = "질병",
                    CauseAndCondition = "손 저림 증상으로 목디스크 진단(질병)",
                    VisitType = "외래 통원",
                    TreatmentsAndCost = "비급여 MRI 촬영",
                    PositiveFactTags = new List<string> { "질병", "외래", "MRI영상", "비급여" },
                    ReadyForPolicyLookup = true,
                    ResponseMessage = string.Empty
                };
            }

            if (req.StageRole == LlmStageRole.Stage1Analyzer)
            {
                stage1AnalyzerCalls++;
                return new Stage1AnalyzerResponseDto
                {
                    DetectedGoalSummary = "목디스크 외래 비급여 MRI 실손 청구 여부",
                    SituationSummary = "손 저림으로 외래 방문, 목디스크 진단 후 비급여 MRI 촬영",
                    FieldUpdates = new List<Stage1FieldUpdateDto>
                    {
                        new() { FieldId = "field_cost_category", Status = "Filled", RecordedContent = "비급여 MRI 촬영" },
                        new() { FieldId = "field_severe_disease_status", Status = "NotApplicable", RecordedContent = "목디스크 일반 질환으로 산정특례 아님" }
                    }
                };
            }

            if (req.StageRole == LlmStageRole.Stage2Reasoner)
            {
                // Phase 2 스윕이 이미 field_cost_category를 Filled로 채우고 rider_severe를 보류시켰는지 Stage 2 입력 시점에서 검증
                var promptContent = req.Messages.Last().Content;
                Assert.DoesNotContain("rider_severe_non_covered\",\n      \"displayName\": \"실손의료보험 특별약관1", promptContent, StringComparison.Ordinal);
                return new Stage2ReasonerResponseDto
                {
                    NextAction = Stage2NextActions.AskQuestion,
                    CitedClauseIds = new List<string>(),
                    ResponseMessage = "가입하신 KB개인실손에 '비중증 비급여 실손의료비(특별약관2)'가 포함되어 있는지 아시나요?"
                };
            }

            throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
        });

        var (shortOrch, _, _, tempDirA) = CreateTestRig(shortMockLlm, enableFactFirstPhase: true);
        try
        {
            var t1 = await shortOrch.ProcessTurnAsync("병원 다녀왔어");
            Assert.Equal("ContextGathering", t1.StateLabel);

            var t2 = await shortOrch.ProcessTurnAsync("kb실손이야");
            Assert.Equal("FactCollection", t2.StateLabel);
            Assert.Empty(shortOrch.CurrentSheet.ActivatedClauseIds);
            Assert.Empty(shortOrch.CurrentSheet.Fields);
            // RE-04 검증: 묻지 않은 OptionalRider가 Unknown으로 오염되지 않고 Unasked 유지
            Assert.Equal(RiderSubscriptionState.Unasked, shortOrch.CurrentSheet.ContractContext.RiderStates["rider_non_severe_non_covered"]);

            var t3 = await shortOrch.ProcessTurnAsync("손이 저려서 외래로 목디스크 진단받고 비급여 MRI 찍었어요");
            Assert.Equal("ActiveExploration", t3.StateLabel);
            Assert.True(shortOrch.CurrentSheet.CollectedFacts.IsComplete);
            Assert.Equal(1, stage1AnalyzerCalls); // Phase 2 시트 조립 직후 사전 스윕 1회 실행
            Assert.Equal(SheetFieldStatus.Filled, shortOrch.CurrentSheet.Fields.Single(f => f.FieldId == "field_cost_category").Status);
            Assert.Equal(SheetFieldStatus.NotApplicable, shortOrch.CurrentSheet.Fields.Single(f => f.FieldId == "field_severe_disease_status").Status);
            Assert.NotEmpty(shortOrch.CurrentSheet.ActivatedClauseIds);
            Assert.DoesNotContain(shortOrch.CurrentSheet.ActivatedClauseIds, id => id.Contains("injury", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(tempDirA, recursive: true);
        }

        // Case B: 절대 면책 Fast-Track (Core-06 해외병원 단독 -> 1턴 즉시 FinalBriefing, 추가 질문 0회)
        var fastTrackStage2Modes = new List<string>();
        var fastMockLlm = new ScriptedLlmClient(req =>
        {
            if (req.StageRole == LlmStageRole.Stage1FactCollection)
            {
                return new Stage1FactCollectionResponseDto
                {
                    DetectedGoalSummary = "도쿄 현지 병원 손목 상해 치료비 80만원 청구 가능 여부",
                    SituationSummary = "도쿄 여행 중 넘어져 손목 골절로 해외 현지 병원에서 치료비 80만원 단독 발생",
                    CauseAxis = "상해",
                    CauseAndCondition = "도쿄 여행 중 낙상으로 손목 골절(상해)",
                    VisitType = "해외 현지 병원 진료",
                    TreatmentsAndCost = "해외 병원 치료비 80만원 단독 청구",
                    FastTrackExclusionRuleId = "overseas_hospital_only",
                    PositiveFactTags = new List<string> { "상해", "외래", "해외병원" },
                    ReadyForPolicyLookup = true,
                    ResponseMessage = string.Empty
                };
            }

            if (req.StageRole == LlmStageRole.Stage2Reasoner)
            {
                var isFinalMode = req.Messages[0].Content.Contains("mode_final_briefing", StringComparison.Ordinal);
                fastTrackStage2Modes.Add(isFinalMode ? "FinalBriefing" : "Other");
                return new Stage2ReasonerResponseDto
                {
                    NextAction = Stage2NextActions.FinalBriefing,
                    CitedClauseIds = new List<string> { "rider_non_severe::art4-injury-3-7" },
                    ResponseMessage = "### [약관 원문 기준 안내]\n해외(외국) 소재 의료기관에서 발생한 의료비는 약관 [비중증 비급여 제4조 제3항 제7호]상 보상 제외 사유로 명시되어 있습니다."
                };
            }

            throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
        });

        var (fastOrch, _, _, tempDirB) = CreateTestRig(fastMockLlm, enableFactFirstPhase: true);
        try
        {
            var t1 = await fastOrch.ProcessTurnAsync("KB개인실손인데 도쿄 여행 중에 넘어져서 손목이 부러져 현지 병원에서 치료비만 80만원 냈어요.");
            Assert.Equal("FinalBriefing", t1.StateLabel);
            Assert.True(fastOrch.CurrentSheet.ShortCircuitExcluded);
            Assert.Equal(new[] { "FinalBriefing" }, fastTrackStage2Modes); // 질문 모드 거치지 않고 즉시 최종 브리핑!
            Assert.Contains("rider_non_severe::art4-injury-3-7", fastOrch.CurrentSheet.ActivatedClauseIds);
            Assert.Contains("보상 제외 사유로 명시", t1.AssistantMessage, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDirB, recursive: true);
        }
    }

    private sealed class ScriptedLlmClient(Func<LlmCompletionRequest, object> responder) : ILlmClient
    {
        public Task<LlmCompletionResult> CompleteAsync(LlmCompletionRequest request, CancellationToken ct = default)
            => throw new NotSupportedException("Structured calls only in E2E pipeline tests.");

        public Task<(T Parsed, LlmCompletionResult Raw)> CompleteStructuredAsync<T>(
            LlmCompletionRequest request,
            Func<T, string?>? customValidator = null,
            CancellationToken ct = default)
        {
            var responseObj = responder(request);
            var json = JsonSerializer.Serialize(responseObj);
            var parsed = JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

            var validationError = customValidator?.Invoke(parsed);
            if (!string.IsNullOrWhiteSpace(validationError))
            {
                throw new LlmStructuredOutputException("Mock validation failed", json, validationError, 1);
            }

            return Task.FromResult((
                parsed,
                new LlmCompletionResult
                {
                    RawContent = json,
                    CleanedContent = json,
                    ElapsedMs = 25,
                    PromptTokens = 200,
                    CompletionTokens = 60
                }));
        }
    }
}
