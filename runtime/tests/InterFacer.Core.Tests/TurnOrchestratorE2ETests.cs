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
        CreateTestRig(ILlmClient mockLlm, InterFacerSettings? customSettings = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"interfacer_e2e_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        var settings = customSettings ?? new InterFacerSettings
        {
            Engine = new EngineSettings
            {
                MaxActiveClauses = 8,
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
                    CitedClauseIds = new List<string> { "rider_severe::4-common-3-checkup" },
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

            Assert.Contains("rider_severe::4-common-3-checkup", orchestrator.CurrentSheet.ActivatedClauseIds);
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
                                FieldId = "field_institution_and_special_exclusion",
                                Status = "Filled",
                                RecordedContent = "입원 기간 간병인 비용 및 진단서 발급비 단독 청구 문의",
                                TriggersExclusion = true,
                                TriggeredExclusionClauseIds = new List<string> { "rider_severe::4-disease-3-5" }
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
                    CitedClauseIds = new List<string> { "rider_severe::4-disease-3-5", "fake::hallucinated-999" },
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
            Assert.Contains("rider_severe::4-disease-3-5", turn1.AssistantMessage, StringComparison.Ordinal);
            Assert.DoesNotContain("fake::hallucinated-999", turn1.AssistantMessage, StringComparison.Ordinal);
            Assert.Contains("간병비", turn1.AssistantMessage, StringComparison.Ordinal);
            Assert.Contains("[안내 및 면책 고지]", turn1.AssistantMessage, StringComparison.Ordinal);

            // 세션 파일에는 DB 원문 전문이 중복 저장되지 않고 CitedClauseIds만 저장되어야 함 (토큰 비대화 방지)
            var saved = await sessionRepo.LoadAsync(orchestrator.SessionId);
            Assert.NotNull(saved);
            var assistantMsg = saved!.Messages.Last(m => m.Role == "assistant");
            Assert.DoesNotContain("[근거 약관 원문", assistantMsg.Content, StringComparison.Ordinal);
            Assert.Equal(new[] { "rider_severe::4-disease-3-5" }, assistantMsg.CitedClauseIds);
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
                    CitedClauseIds = new List<string> { "rider_severe::3-disease-1" },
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

                // 2턴: 나머지 항목들에 대해 "모르겠어요" 및 기본 정보 입력 (느슨한 책갈피로 추가된 무관 항목은 NotApplicable 마감)
                return new Stage1AnalyzerResponseDto
                {
                    DetectedGoalSummary = "암 치료 중 영양수액 청구 여부",
                    SituationSummary = "영수증 급여구분과 식약처 허가 치료목적 처방 여부는 아직 미확인",
                    SelectedTagIds = new List<string> { "영양비타민호르몬" },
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
                        new() { FieldId = "field_institution_and_special_exclusion", Status = "NotApplicable", RecordedContent = "국내 일반 의료기관 진료" },
                        new() { FieldId = "field_rehab_musculoskeletal", Status = "NotApplicable", RecordedContent = "도수·재활치료 해당 없음" }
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
                                TriggeredExclusionClauseIds = new List<string> { "rider_severe::4-disease-3-2" }
                            }
                        },
                        ExcludesEntireGoal = true,
                        NextAction = Stage2NextActions.ReadyForBriefing,
                        CitedClauseIds = new List<string> { "rider_severe::4-disease-3-2" },
                        ResponseMessage = string.Empty
                    };
                }

                if (stage2CallNum == 2)
                {
                    // C# 가드 차단 후 보정 호출: 예외 요건 및 잔여 항목 질문 생성
                    return new Stage2ReasonerResponseDto
                    {
                        NextAction = Stage2NextActions.AskQuestion,
                        CitedClauseIds = new List<string> { "rider_severe::4-disease-3-2" },
                        ResponseMessage = "영수증상 비급여 항목인지, 그리고 산정특례 암 치료가 현재 진행 중이신지 알려주실 수 있을까요?"
                    };
                }

                // 2턴: 전 항목 종료(1개 Unknown 포함) -> FinalBriefing
                return new Stage2ReasonerResponseDto
                {
                    NextAction = Stage2NextActions.FinalBriefing,
                    CitedClauseIds = new List<string> { "rider_severe::4-disease-3-2", "rider_severe::3-disease-1" },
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
                    CitedClauseIds = new List<string> { "rider_severe::4-common-1-sleep", "rider_severe::3-disease-1" },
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
            initialSheet.ContractContext.RiderStates["rider_severe_non_covered"] = RiderSubscriptionState.Subscribed;
            initialSheet.ActivatedTags.AddRange(new[] { "수면무호흡코골이", "비급여" });
            initialSheet.Fields.Add(new SheetField
            {
                FieldId = "field_specific_disease_kcd_exception",
                Title = "세부 면책 대상 질환(질병코드) 및 약관 예외 요건 확인",
                SourceClauseIds = new List<string> { "rider_severe::4-common-1-sleep" },
                Status = SheetFieldStatus.Unknown,
                RecordedContent = "진단서 미확인"
            });
            initialSheet.Fields.Add(new SheetField
            {
                FieldId = "field_treatment_context",
                Title = "진단·증상 및 내원 치료 경위",
                SourceClauseIds = new List<string> { "rider_severe::3-disease-1" },
                Status = SheetFieldStatus.Filled,
                RecordedContent = "수면 검사 및 외래 진료"
            });
            initialSheet.Fields.Add(new SheetField
            {
                FieldId = "field_cost_category",
                Title = "진료비 급여/비급여 구분",
                SourceClauseIds = new List<string> { "rider_severe::3-disease-1" },
                Status = SheetFieldStatus.Filled,
                RecordedContent = "비급여"
            });
            initialSheet.Fields.Add(new SheetField
            {
                FieldId = "field_severe_disease_status",
                Title = "산정특례 중증질환 해당 여부",
                SourceClauseIds = new List<string> { "rider_severe::3-disease-1" },
                Status = SheetFieldStatus.Filled,
                RecordedContent = "해당 확인됨"
            });
            initialSheet.Fields.Add(new SheetField
            {
                FieldId = "field_admission_stay_details",
                Title = "입원 체류 시간",
                SourceClauseIds = new List<string> { "rider_severe::3-disease-1" },
                Status = SheetFieldStatus.NotApplicable,
                RecordedContent = "통원"
            });
            initialSheet.Fields.Add(new SheetField
            {
                FieldId = "field_outpatient_visit_prescription",
                Title = "외래 통원 내역",
                SourceClauseIds = new List<string> { "rider_severe::3-disease-1" },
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
            Assert.Contains("rider_severe::4-common-1-sleep", resumedTurn.AssistantMessage, StringComparison.Ordinal);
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
                    CitedClauseIds = new List<string> { "rider_severe::4-disease-3-2" },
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
            Assert.Contains("rider_severe::4-disease-3-2", logText, StringComparison.Ordinal);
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
                    CitedClauseIds = new List<string> { "rider_severe::4-disease-3-6" },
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
            Assert.Contains("rider_severe::4-disease-3-6", orchestrator.CurrentSheet.ActivatedClauseIds);
            Assert.Contains("산재보험", t4.AssistantMessage, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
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
