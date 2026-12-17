using System.Text.Json;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Engine;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;
using InterFacer.Infrastructure.Prompts;
using InterFacer.Infrastructure.Storage.Json;
using Xunit;

namespace InterFacer.Core.Tests;

public sealed class MultiVersionOverlayTests
{
    private readonly WorkspacePathResolver _resolver = new();

    [Fact]
    public void JsonPolicyRepository_LoadsFlatAnchorPlusDelta_AndIsolatesScopesByGeneration()
    {
        var tempRoot = CreateTempMultiVersionPolicyRepo(out var policiesDir);
        try
        {
            var repo = new JsonPolicyRepository(
                new StorageSettings
                {
                    TemplatesRootPath = "data/templates",
                    PoliciesRootPath = policiesDir,
                    SessionsRootPath = Path.Combine(tempRoot, "sessions")
                },
                _resolver);

            var contract = repo.GetContract("test_insurer::test_silson");
            Assert.NotNull(contract);
            Assert.Equal(3, contract!.VersionsById.Count);

            // 1) 4세대 Anchor (2021-07)
            var v21 = contract.VersionsById["2021-07"];
            Assert.Equal(3, v21.ClausesById.Count);
            Assert.Contains("5천만원", v21.ClausesById["base::art43-deposit"].Text);
            Assert.True(v21.ClausesById.ContainsKey("base::art-legacy-only"));
            Assert.False(v21.ClausesById.ContainsKey("base::art-new-2026"));

            // 2) 4세대 Flat Delta (2026-01, base=2021-07) -> modified/added/removed 정확 합성 검증
            var v26 = contract.VersionsById["2026-01"];
            Assert.Equal(3, v26.ClausesById.Count);
            Assert.Contains("1억원까지", v26.ClausesById["base::art43-deposit"].Text);
            Assert.Equal(v21.ClausesById["base::art3-common"].Text, v26.ClausesById["base::art3-common"].Text);
            Assert.False(v26.ClausesById.ContainsKey("base::art-legacy-only"));
            Assert.True(v26.ClausesById.ContainsKey("base::art-new-2026"));

            // 3) 세대별 스코프 격리 검증 (4세대 vs 5세대)
            var scopes4th = contract.GetActiveScopesForVersion("2026-01").Select(s => s.ScopeId).ToHashSet();
            Assert.Contains("base", scopes4th);
            Assert.Contains("rider_non_covered", scopes4th);
            Assert.DoesNotContain("rider_severe_non_covered", scopes4th);

            var scopes5th = contract.GetActiveScopesForVersion("2026-05").Select(s => s.ScopeId).ToHashSet();
            Assert.Contains("base", scopes5th);
            Assert.Contains("rider_severe_non_covered", scopes5th);
            Assert.DoesNotContain("rider_non_covered", scopes5th);

            // 4) SyncRiderStatesForVersion 검증 (5세대 -> 4세대 전환 시 5세대 특약 정리)
            var sheet = ConsultationSheet.CreateNew("sess_sync");
            ContractCatalogMatcher.InitializeContractContext(sheet, contract, "Latest");
            Assert.Equal("2026-05", sheet.ContractContext.ActiveBaseVersionId);
            Assert.True(sheet.ContractContext.RiderStates.ContainsKey("rider_severe_non_covered"));
            Assert.False(sheet.ContractContext.RiderStates.ContainsKey("rider_non_covered"));

            ContractCatalogMatcher.SyncRiderStatesForVersion(sheet, contract, "2026-01");
            Assert.True(sheet.ContractContext.RiderStates.ContainsKey("rider_non_covered"));
            Assert.False(sheet.ContractContext.RiderStates.ContainsKey("rider_severe_non_covered"));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void JsonPolicyRepository_RejectsDeltaChaining()
    {
        var tempRoot = CreateTempMultiVersionPolicyRepo(out var policiesDir);
        try
        {
            // 2026-03 버전이 Anchor(2021-07)가 아니라 Delta(2026-01)를 참조하도록 체이닝 구성 -> 예외 발생해야 함
            var badVerDir = Path.Combine(policiesDir, "test_insurer", "test_silson", "versions", "2026-03");
            Directory.CreateDirectory(badVerDir);
            File.WriteAllText(Path.Combine(badVerDir, "delta_clauses.json"), """
                {
                  "versionId": "2026-03",
                  "baseVersionId": "2026-01",
                  "addedClauses": [],
                  "modifiedClauses": [],
                  "removedClauseIds": []
                }
                """);
            File.WriteAllText(Path.Combine(badVerDir, "metadata.json"), """
                {
                  "versionId": "2026-03",
                  "clauseBookmarks": [],
                  "diffFromPrevious": []
                }
                """);

            var repo = new JsonPolicyRepository(
                new StorageSettings
                {
                    TemplatesRootPath = "data/templates",
                    PoliciesRootPath = policiesDir,
                    SessionsRootPath = Path.Combine(tempRoot, "sessions")
                },
                _resolver);

            var ex = Assert.Throws<InvalidOperationException>(() => repo.GetAllContracts());
            Assert.Contains("체이닝 불가", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void VersionAndRiderScanner_AmbiguousState_SurfacesDiffsWithoutReAsking_AndIgnoresCommonOnly()
    {
        var tempRoot = CreateTempMultiVersionPolicyRepo(out var policiesDir);
        try
        {
            var repo = new JsonPolicyRepository(
                new StorageSettings
                {
                    TemplatesRootPath = "data/templates",
                    PoliciesRootPath = policiesDir,
                    SessionsRootPath = Path.Combine(tempRoot, "sessions")
                },
                _resolver);

            var contract = repo.GetContract("test_insurer::test_silson")!;
            var v26 = contract.VersionsById["2026-01"];
            var scanner = new VersionAndRiderScanner();
            var settings = new EngineSettings
            {
                EnableLazyVersionResolution = true,
                EnableLazyRiderResolution = true
            };

            // Case 1: Ambiguous + Diff 해당 조항(예금자보호/임신출산) 활성화 -> 재질문 없이 MatchedDiffs만 전달
            var diffSheet = ConsultationSheet.CreateNew("sess_amb_diff");
            ContractCatalogMatcher.InitializeContractContext(diffSheet, contract, "Latest");
            diffSheet.ContractContext.VersionResolutionState = VersionResolutionState.Ambiguous;
            diffSheet.ActivatedTags = new List<string> { "임신출산" };

            var diffScan = scanner.Scan(
                contract,
                diffSheet,
                new[]
                {
                    new ActiveClauseContext
                    {
                        Clause = v26.ClausesById["base::art43-deposit"],
                        Bookmark = v26.BookmarksById["base::art43-deposit"],
                        ActivationScore = 10
                    }
                },
                settings);

            Assert.False(diffScan.RequireVersionResolution);
            Assert.NotEmpty(diffScan.MatchedDiffs);
            Assert.Contains("2026-01-01", diffScan.PendingBoundaryDates);

            // Case 2: Ambiguous + 전 기간 공통 조항만 활성화 -> MatchedDiffs 0건 (불필요한 경계 안내 없음)
            var commonSheet = ConsultationSheet.CreateNew("sess_amb_common");
            ContractCatalogMatcher.InitializeContractContext(commonSheet, contract, "Latest");
            commonSheet.ContractContext.VersionResolutionState = VersionResolutionState.Ambiguous;
            commonSheet.ActivatedTags = new List<string> { "상해" };

            var commonScan = scanner.Scan(
                contract,
                commonSheet,
                new[]
                {
                    new ActiveClauseContext
                    {
                        Clause = v26.ClausesById["base::art3-common"],
                        Bookmark = v26.BookmarksById["base::art3-common"],
                        ActivationScore = 10
                    }
                },
                settings);

            Assert.False(commonScan.RequireVersionResolution);
            Assert.Empty(commonScan.MatchedDiffs);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task TurnOrchestrator_MultiVersion_Phase1AsksSubscriptionDate_SwitchesToFlatDelta_AndHandlesAmbiguousCaveat()
    {
        var tempRoot = CreateTempMultiVersionPolicyRepo(out var policiesDir);
        try
        {
            var settings = new InterFacerSettings
            {
                Engine = new EngineSettings
                {
                    EnableFactFirstPhase = true,
                    FactCollectionPromptPath = "data/prompts/stage1_fact_collection.md",
                    Stage2PromptsDirectory = "data/prompts/stage2",
                    DisclaimerPath = "data/prompts/disclaimer.txt",
                    EnableLazyVersionResolution = true,
                    EnableLazyRiderResolution = true
                },
                Storage = new StorageSettings
                {
                    TemplatesRootPath = "data/templates",
                    PoliciesRootPath = policiesDir,
                    SessionsRootPath = Path.Combine(tempRoot, "sessions")
                }
            };

            var promptProvider = new FilePromptProvider(_resolver);
            var policyRepo = new JsonPolicyRepository(settings.Storage, _resolver);
            var sessionRepo = new JsonSessionRepository(settings.Storage, _resolver);

            // --- Scenario A: 1턴 가입시기 미언급 -> Phase 1 질문 -> 2턴 "26년 2월" -> 4세대 Flat Delta(2026-01) 자동 선택 ---
            var factCallCount = 0;
            string? capturedStage2PromptA = null;
            var llmA = new SimpleScriptedLlm(req =>
            {
                if (req.StageRole == LlmStageRole.Stage1FactCollection)
                {
                    factCallCount++;
                    if (factCallCount == 1)
                    {
                        // 3가지 기초 사실은 다 채워졌지만 가입시기를 아직 안 말한 상태
                        return new Stage1FactCollectionResponseDto
                        {
                            DetectedGoalSummary = "상해 통원 치료 실손 청구 확인",
                            SituationSummary = "테스트실손 가입자가 계단에서 넘어져 외래 진료 급여 치료",
                            CauseAxis = "상해",
                            CauseAndCondition = "계단 낙상 발목 염좌(상해)",
                            VisitType = "외래 통원",
                            TreatmentsAndCost = "급여 X-ray 및 물리치료",
                            PositiveFactTags = new List<string> { "상해", "급여" },
                            ReadyForPolicyLookup = true,
                            ResponseMessage = string.Empty
                        };
                    }

                    return new Stage1FactCollectionResponseDto
                    {
                        DetectedGoalSummary = "상해 통원 치료 실손 청구 확인",
                        SituationSummary = "26년 2월 가입 4세대 테스트실손 가입자 상해 통원",
                        CauseAxis = "상해",
                        CauseAndCondition = "계단 낙상 발목 염좌(상해)",
                        VisitType = "외래 통원",
                        TreatmentsAndCost = "급여 X-ray 및 물리치료",
                        PositiveFactTags = new List<string> { "상해", "급여" },
                        DetectedContractClues = new Stage1ContractCluesDto
                        {
                            MentionedSubscriptionDate = "26년 2월"
                        },
                        ReadyForPolicyLookup = true,
                        ResponseMessage = string.Empty
                    };
                }

                if (req.StageRole == LlmStageRole.Stage1Analyzer)
                {
                    return new Stage1AnalyzerResponseDto
                    {
                        SelectedTagIds = new List<string> { "상해", "급여", "외래" },
                        FieldUpdates = new List<Stage1FieldUpdateDto>
                        {
                            new()
                            {
                                FieldId = "field_cost_category",
                                Status = "Filled",
                                RecordedContent = "급여 X-ray 및 물리치료"
                            }
                        }
                    };
                }

                if (req.StageRole == LlmStageRole.Stage2Reasoner)
                {
                    capturedStage2PromptA = req.Messages.Last().Content;
                    return new Stage2ReasonerResponseDto
                    {
                        NextAction = Stage2NextActions.FinalBriefing,
                        CitedClauseIds = new List<string> { "base::art3-common" },
                        ResponseMessage = "### [약관 원문 기준 안내]\n2026-01 약관 기준으로 확인했습니다."
                    };
                }

                throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
            });

            var orchestratorA = new TurnOrchestrator(
                llmA,
                policyRepo,
                sessionRepo,
                new ContractCatalogMatcher(),
                new PromptBlockComposer(promptProvider, settings),
                new ResponseGuardrail(promptProvider, settings),
                settings);

            var turn1 = await orchestratorA.ProcessTurnAsync("테스트실손 들었는데 계단에서 넘어져서 외래로 급여 X-ray 찍었어요.");
            Assert.Equal("FactCollection", turn1.StateLabel);
            Assert.Contains("가입", turn1.AssistantMessage);
            Assert.True(orchestratorA.CurrentSheet.CollectedFacts.SubscriptionDateAsked);

            var turn2 = await orchestratorA.ProcessTurnAsync("26년 2월에 가입했어요.");
            Assert.Equal("FinalBriefing", turn2.StateLabel);
            Assert.Equal("2026-01", orchestratorA.CurrentSheet.ContractContext.ActiveBaseVersionId);
            Assert.Equal(VersionResolutionState.Resolved, orchestratorA.CurrentSheet.ContractContext.VersionResolutionState);
            Assert.True(orchestratorA.CurrentSheet.ContractContext.RiderStates.ContainsKey("rider_non_covered"));
            Assert.False(orchestratorA.CurrentSheet.ContractContext.RiderStates.ContainsKey("rider_severe_non_covered"));
            Assert.NotNull(capturedStage2PromptA);
            Assert.Contains("\"activeVersionGenerationLabel\": \"4세대\"", capturedStage2PromptA!);

            // --- Scenario B: 가입시기 "잘 모르겠어요" -> Ambiguous로 차단 없이 승격 + Diff 경계 Caveat 전달 ---
            var factCallCountB = 0;
            string? capturedStage2PromptB = null;
            var llmB = new SimpleScriptedLlm(req =>
            {
                if (req.StageRole == LlmStageRole.Stage1FactCollection)
                {
                    factCallCountB++;
                    if (factCallCountB == 1)
                    {
                        return new Stage1FactCollectionResponseDto
                        {
                            DetectedGoalSummary = "임신출산 급여 실손 청구 확인",
                            SituationSummary = "임신 출산 제왕절개 급여 입원",
                            CauseAxis = "질병",
                            CauseAndCondition = "임신·출산 제왕절개(O82)",
                            VisitType = "입원",
                            TreatmentsAndCost = "급여 입원 치료",
                            PositiveFactTags = new List<string> { "임신출산", "급여" },
                            ReadyForPolicyLookup = false,
                            ResponseMessage = "대략 언제쯤 가입하셨는지 알려주실 수 있을까요? 기억나지 않으시면 모른다고 말씀해 주세요."
                        };
                    }

                    return new Stage1FactCollectionResponseDto
                    {
                        DetectedGoalSummary = "임신출산 급여 실손 청구 확인",
                        SituationSummary = "임신 출산 제왕절개 급여 입원 (가입시기 모름)",
                        CauseAxis = "질병",
                        CauseAndCondition = "임신·출산 제왕절개(O82)",
                        VisitType = "입원",
                        TreatmentsAndCost = "급여 입원 치료",
                        PositiveFactTags = new List<string> { "임신출산", "급여" },
                        DetectedContractClues = new Stage1ContractCluesDto
                        {
                            IsSubscriptionDateUnknown = true
                        },
                        ReadyForPolicyLookup = true,
                        ResponseMessage = string.Empty
                    };
                }

                if (req.StageRole == LlmStageRole.Stage1Analyzer)
                {
                    return new Stage1AnalyzerResponseDto
                    {
                        SelectedTagIds = new List<string> { "임신출산", "급여" },
                        FieldUpdates = new List<Stage1FieldUpdateDto>
                        {
                            new()
                            {
                                FieldId = "field_cost_category",
                                Status = "Filled",
                                RecordedContent = "급여 입원 치료"
                            }
                        }
                    };
                }

                if (req.StageRole == LlmStageRole.Stage2Reasoner)
                {
                    capturedStage2PromptB = req.Messages.Last().Content;
                    return new Stage2ReasonerResponseDto
                    {
                        NextAction = Stage2NextActions.FinalBriefing,
                        CitedClauseIds = new List<string> { "base::art3-maternity" },
                        ResponseMessage = "### [약관 원문 기준 안내]\n5세대 기준 보장 대상입니다.\n\n### [추가 확인이 필요한 사항]\n2026-05-20 이전 가입(4세대)이면 보상 제외이므로 증권 확인이 필요합니다."
                    };
                }

                throw new InvalidOperationException($"Unexpected role: {req.StageRole}");
            });

            var orchestratorB = new TurnOrchestrator(
                llmB,
                policyRepo,
                sessionRepo,
                new ContractCatalogMatcher(),
                new PromptBlockComposer(promptProvider, settings),
                new ResponseGuardrail(promptProvider, settings),
                settings);

            var b1 = await orchestratorB.ProcessTurnAsync("테스트실손인데 제왕절개 급여 입원했어요.");
            Assert.Equal("FactCollection", b1.StateLabel);

            var b2 = await orchestratorB.ProcessTurnAsync("언제 가입했는지 기억이 안 나요.");
            Assert.Equal("FinalBriefing", b2.StateLabel);
            Assert.Equal(VersionResolutionState.Ambiguous, orchestratorB.CurrentSheet.ContractContext.VersionResolutionState);
            Assert.NotNull(capturedStage2PromptB);
            Assert.Contains("\"hasVersionDiffCaveat\": true", capturedStage2PromptB!);
            Assert.Contains("2026-05-20", capturedStage2PromptB!);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void RealKbMultiVersion_FiltersActiveMenuByVersion_AndActivates4thGenThreeMajorCoverageAndDiffExclusion()
    {
        var repo = new JsonPolicyRepository(new StorageSettings(), _resolver);
        var contract = repo.GetContract("kb_insurer::kb_personal_silson");
        Assert.NotNull(contract);
        var templates = repo.GetDomainTemplates("insurance");

        // 1) 버전 확정(Resolved) 시 4세대(2026-01) 메뉴판에서 5세대 전용 태그 3종 자동 제외, 4세대 유효 태그 유지
        var menu4th = contract!.GetActiveMenuForVersion("2026-01", VersionResolutionState.Resolved);
        var tags4th = menu4th.MenuItems.Select(m => m.TagId).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain("산정특례중증", tags4th);
        Assert.DoesNotContain("비중증", tags4th);
        Assert.DoesNotContain("신의료첨단재생", tags4th);
        Assert.Contains("항암항생희귀약제", tags4th);
        Assert.Contains("MRI영상", tags4th);
        Assert.Contains("도수충격파증식", tags4th);

        // 미확정(Unresolved) 또는 5세대(2026-05) 확정 시에는 5세대 태그 포함
        var menuUnresolved = contract.GetActiveMenuForVersion("2026-01", VersionResolutionState.Unresolved);
        Assert.Contains(menuUnresolved.MenuItems, m => m.TagId == "산정특례중증");

        var menu5th = contract.GetActiveMenuForVersion("2026-05", VersionResolutionState.Resolved);
        Assert.Contains(menu5th.MenuItems, m => m.TagId == "산정특례중증");

        // 2) 4세대(2026-01 Flat Delta)에서 비급여 MRI 치과대학병원 발화 시
        //    제3조 (3)3대비급여 보상 조항(rider_nc::art3-three_major-1) + 개정 치과 3대비급여 조항(rider_nc::art4-three_major-h4-1) 모두 활성화
        var v26 = contract.VersionsById["2026-01"];
        var sheet = ConsultationSheet.CreateNew("sess_4th_mri");
        ContractCatalogMatcher.InitializeContractContext(sheet, contract, "Latest");
        sheet.ContractContext.ActiveBaseVersionId = "2026-01";
        sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
        ContractCatalogMatcher.SyncRiderStatesForVersion(sheet, contract, "2026-01");
        sheet.ContractContext.RiderStates["rider_non_covered"] = RiderSubscriptionState.Subscribed;

        var matcher = new KeywordTagMatcher(menu4th);
        var lexTags = matcher.MatchUtterance("삼차신경통(G50) 때문에 치과대학병원 외래 가서 비급여 MRI 찍었어요.");
        Assert.Contains("MRI영상", lexTags);
        Assert.Contains("치과한방", lexTags);
        Assert.Contains("비급여", lexTags);

        var activation = new ClauseActivationEngine().Activate(
            contract,
            v26,
            sheet,
            templates.NormalizationRules.Scoring,
            new EngineSettings { MaxActiveClauses = 24, MaxActivatedClausesHardCap = 48 },
            lexTags,
            new[] { "질병", "통원" },
            templates);

        Assert.Contains(activation.ActiveClauses, c => c.Clause.ClauseId == "rider_nc::art3-three_major-1");
        Assert.Contains(activation.ActiveClauses, c => c.Clause.ClauseId == "rider_nc::art4-three_major-h4-1");
        var diffClause = activation.ActiveClauses.Single(c => c.Clause.ClauseId == "rider_nc::art4-three_major-h4-1");
        Assert.Contains("K00~K08과 무관한 질병", diffClause.Clause.Text);
    }

    [Fact]
    public void RealKbMultiVersion_CrossScopeAmbiguous_Matches4thGenThreeMajorCoverage_InPromptAndGuardrail()
    {
        var repo = new JsonPolicyRepository(new StorageSettings(), _resolver);
        var contract = repo.GetContract("kb_insurer::kb_personal_silson");
        Assert.NotNull(contract);
        var templates = repo.GetDomainTemplates("insurance");
        var v5th = contract!.VersionsById["2026-05"];
        var manualExclClause = v5th.ClausesById["rider_non_severe::art4-disease-3-17"];
        var manualExclBookmark = v5th.BookmarksById["rider_non_severe::art4-disease-3-17"];

        var activeContext = new ActiveClauseContext
        {
            Clause = manualExclClause,
            Bookmark = manualExclBookmark,
            ActivationScore = 30
        };

        // 1) CrossVersionClauseComparer가 5세대 도수치료 면책 <-> 4세대 3대비급여 보장을 자동 매칭
        var comparisons = CrossVersionClauseComparer.FindComparisonsForActiveClauses(
            contract,
            v5th,
            new[] { activeContext },
            new HashSet<string>(StringComparer.Ordinal) { "도수충격파증식", "비급여", "질병" });

        Assert.NotEmpty(comparisons);
        var first = comparisons[0];
        Assert.Equal(CrossVersionClauseComparer.MatchKindCrossScopeTag, first.MatchKind);
        Assert.Equal("2026-01", first.OtherVersionInfo.VersionId);
        Assert.Equal("rider_nc::art3-three_major-1", first.OtherClause.ClauseId);
        Assert.Contains("도수충격파증식", first.MatchedLayer3Tags);

        // 2) PromptBlockComposer가 [CROSS_VERSION_DIFF_WARNING]에 4세대 3대비급여 대응 조항 주입
        var settings = new InterFacerSettings
        {
            Engine = new EngineSettings
            {
                Stage2PromptsDirectory = "data/prompts/stage2",
                DisclaimerPath = "data/prompts/disclaimer.txt"
            }
        };
        var promptProvider = new FilePromptProvider(_resolver);
        var sheet = ConsultationSheet.CreateNew("sess_cross_scope_amb");
        ContractCatalogMatcher.InitializeContractContext(sheet, contract, "Latest");
        sheet.ContractContext.VersionResolutionState = VersionResolutionState.Ambiguous;
        sheet.ActivatedTags = new List<string> { "도수충격파증식", "비급여", "질병", "통원" };

        var diffEntry = v5th.MetadataDocument.DiffFromPrevious.First();
        var directive = new TurnDirective
        {
            ActionMode = TurnActionMode.FinalBriefing,
            ActiveClauses = new[] { activeContext },
            MatchedDiffs = new[] { diffEntry },
            PendingBoundaryDates = new[] { "2026-05-20" },
            ShortCircuitExcluded = true,
            ShortCircuitClauseIds = new[] { manualExclClause.ClauseId }
        };

        var composer = new PromptBlockComposer(promptProvider, settings);
        var messages = composer.BuildStage2Messages(
            sheet,
            contract,
            templates,
            directive,
            Array.Empty<string>(),
            "가입 시기를 잘 모르겠어요.");

        var userPrompt = messages.Last().Content;
        Assert.Contains("[CROSS_VERSION_DIFF_WARNING]", userPrompt);
        Assert.Contains("CrossScopeTagMatch", userPrompt);
        Assert.Contains("rider_nc::art3-three_major-1", userPrompt);

        // 3) ResponseGuardrail이 최종 브리핑 하단에 4세대 대응 조항 원문을 비파괴 병기
        var guardrail = new ResponseGuardrail(promptProvider, settings);
        var rendered = guardrail.Apply(
            new Stage2ReasonerResponseDto
            {
                NextAction = Stage2NextActions.FinalBriefing,
                CitedClauseIds = new List<string> { manualExclClause.ClauseId },
                ResponseMessage = "### [약관 원문 기준 안내]\n가입 시기가 확인되지 않아 최신 5세대 기준으로 먼저 안내드립니다."
            },
            directive,
            v5th,
            isFinalBriefing: true,
            contract: contract,
            versionResolutionState: VersionResolutionState.Ambiguous);

        Assert.Contains("[가입시기(판매기간)별 약관 원문 차이 주의", rendered.DisplayMessage);
        Assert.Contains("세대 교체 대응 조항", rendered.DisplayMessage);
        Assert.Contains("rider_nc::art3-three_major-1", rendered.DisplayMessage);
        Assert.Contains("350만원 이내에서 50회까지", rendered.DisplayMessage);
    }

    [Fact]
    public void RealKbMultiVersion_PureBenefitCopay_SuppressesNonCoveredRiders_WhileMixedClaimKeepsActive()
    {
        var repo = new JsonPolicyRepository(new StorageSettings(), _resolver);
        var contract = repo.GetContract("kb_insurer::kb_personal_silson");
        Assert.NotNull(contract);

        // 1) 순수 급여 본인부담금만 기재된 경우 -> 비급여 특약 일시 보류
        var pureBenefitSheet = ConsultationSheet.CreateNew("sess_pure_benefit");
        ContractCatalogMatcher.InitializeContractContext(pureBenefitSheet, contract!, "Latest");
        pureBenefitSheet.Fields.Add(new SheetField
        {
            FieldId = "field_cost_category",
            Title = "급여/비급여 구분",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "급여 본인부담금 110만원 발생"
        });

        var suppressedPure = ScopePrerequisiteEvaluator.GetTemporarilySuppressedScopes(contract!, pureBenefitSheet);
        Assert.Contains("rider_non_severe_non_covered", suppressedPure);
        Assert.Contains("rider_severe_non_covered", suppressedPure);
        Assert.Contains("rider_non_covered", suppressedPure);

        // 2) 급여 본인부담금 + 비급여 복합 청구인 경우 -> KeepActiveWhenFilledContainsAny("비급여")로 보류 해제 유지
        var mixedSheet = ConsultationSheet.CreateNew("sess_mixed_claim");
        ContractCatalogMatcher.InitializeContractContext(mixedSheet, contract!, "Latest");
        mixedSheet.Fields.Add(new SheetField
        {
            FieldId = "field_cost_category",
            Title = "급여/비급여 구분",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "급여 본인부담금 110만원 및 비급여 주사료 20만원 발생"
        });

        var suppressedMixed = ScopePrerequisiteEvaluator.GetTemporarilySuppressedScopes(contract!, mixedSheet);
        Assert.DoesNotContain("rider_non_severe_non_covered", suppressedMixed);
        Assert.DoesNotContain("rider_non_covered", suppressedMixed);
    }

    [Fact]
    public void RealKbMultiVersion_ComposeProvisoFields_OpensDynamicProvisoFor5thGenO82_AndSkipsFor4thGenStrictExclusion()
    {
        var repo = new JsonPolicyRepository(new StorageSettings(), _resolver);
        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var composer = new SheetComposer();

        // 1) 5세대(2026-05): base::art4-disease-2-3은 ConditionalWithException (O00-O99)
        var v5th = contract.VersionsById["2026-05"];
        var sheet5th = ConsultationSheet.CreateNew("sess_proviso_5th");
        sheet5th.Fields.Add(new SheetField
        {
            FieldId = "field_specific_disease_kcd_exception",
            Title = "세부 면책 대상 질환 확인",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "질병코드 O82(제왕절개술) 확인",
            TriggersExclusion = true,
            SourceClauseIds = new List<string> { "base::art4-disease-2-2", "base::art4-disease-2-3" }
        });

        var active5th = new[]
        {
            new ActiveClauseContext { Clause = v5th.ClausesById["base::art4-disease-2-2"], Bookmark = v5th.BookmarksById["base::art4-disease-2-2"], ActivationScore = 28 },
            new ActiveClauseContext { Clause = v5th.ClausesById["base::art4-disease-2-3"], Bookmark = v5th.BookmarksById["base::art4-disease-2-3"], ActivationScore = 24 }
        };

        var added5th = composer.ComposeProvisoFields(sheet5th, active5th);
        Assert.Single(added5th);
        Assert.Equal("proviso::base::art4-disease-2-3", added5th[0]);
        Assert.Contains(sheet5th.Fields, f => f.FieldId == "proviso::base::art4-disease-2-3" && f.Status == SheetFieldStatus.Pending);
        // N96-N98(불임·유산)은 O82와 무관하므로 오생성되면 안 됨
        Assert.DoesNotContain(sheet5th.Fields, f => f.FieldId == "proviso::base::art4-disease-2-2");
        // 재호출 시 중복 생성 금지
        Assert.Empty(composer.ComposeProvisoFields(sheet5th, active5th));

        // 2) 4세대(2026-01): base::art4-disease-2-3은 StrictShortCircuit -> 동적 단서 필드 미생성
        var v4th = contract.VersionsById["2026-01"];
        var sheet4th = ConsultationSheet.CreateNew("sess_proviso_4th");
        sheet4th.Fields.Add(new SheetField
        {
            FieldId = "field_specific_disease_kcd_exception",
            Title = "세부 면책 대상 질환 확인",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "질병코드 O82(제왕절개술) 확인",
            TriggersExclusion = true,
            TriggeredExclusionClauseIds = new List<string> { "base::art4-disease-2-3" },
            SourceClauseIds = new List<string> { "base::art4-disease-2-3" }
        });

        var active4th = new[]
        {
            new ActiveClauseContext { Clause = v4th.ClausesById["base::art4-disease-2-3"], Bookmark = v4th.BookmarksById["base::art4-disease-2-3"], ActivationScore = 24 }
        };

        var added4th = composer.ComposeProvisoFields(sheet4th, active4th);
        Assert.Empty(added4th);
    }

    [Fact]
    public void RealKbMultiVersion_RiderConfirmationUtterance_DoesNotFireContractRuleTag_AndKeeps202504DentalThreeMajorInSlots()
    {
        var repo = new JsonPolicyRepository(new StorageSettings(), _resolver);
        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var templates = repo.GetDomainTemplates("insurance");

        // 1) "비급여 실손의료비 특별약관 가입되어 있습니다" 발화가 계약특칙 태그를 오점화하지 않아야 함
        var menu2504 = contract.GetActiveMenuForVersion("2025-04", VersionResolutionState.Resolved);
        var matcher = new KeywordTagMatcher(menu2504);
        var matchedRiderReply = matcher.MatchUtterance("네, 증권 보니까 비급여 실손의료비 특별약관 가입되어 있습니다.");
        Assert.Contains("비급여", matchedRiderReply);
        Assert.DoesNotContain("계약특칙", matchedRiderReply);

        // 2) 2025-04 치과 G50 MRI에서 계약특칙이 함께 켜지더라도 3대비급여 친화도 보정으로 rider_nc::art4-three_major-h4-1이 슬롯에 안정 유지
        var v2504 = contract.VersionsById["2025-04"];
        var sheet = ConsultationSheet.CreateNew("sess_2504_slot");
        ContractCatalogMatcher.InitializeContractContext(sheet, contract, "Latest");
        sheet.ContractContext.ActiveBaseVersionId = "2025-04";
        sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
        ContractCatalogMatcher.SyncRiderStatesForVersion(sheet, contract, "2025-04");
        sheet.ContractContext.RiderStates["rider_non_covered"] = RiderSubscriptionState.Subscribed;
        sheet.ActivatedTags = new List<string> { "통원", "외과처치", "검사촬영", "치과한방", "비급여", "질병", "MRI영상", "계약특칙" };

        var activation = new ClauseActivationEngine().Activate(
            contract,
            v2504,
            sheet,
            templates.NormalizationRules.Scoring,
            new EngineSettings { MaxActiveClauses = 24, MaxActivatedClausesHardCap = 48 },
            new[] { "비급여" },
            new[] { "계약특칙" },
            templates);

        var dental3Major = activation.ActiveClauses.FirstOrDefault(c => c.Clause.ClauseId == "rider_nc::art4-three_major-h4-1");
        Assert.NotNull(dental3Major);
        Assert.Contains("K00~K08과 무관한 질병", dental3Major!.Clause.Text);
    }

    private static string CreateTempMultiVersionPolicyRepo(out string policiesDir)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"interfacer_mv_test_{Guid.NewGuid():N}");
        policiesDir = Path.Combine(tempRoot, "policies");
        var productDir = Path.Combine(policiesDir, "test_insurer", "test_silson");
        var v21Dir = Path.Combine(productDir, "versions", "2021-07");
        var v26Dir = Path.Combine(productDir, "versions", "2026-01");
        var v5thDir = Path.Combine(productDir, "versions", "2026-05");
        Directory.CreateDirectory(v21Dir);
        Directory.CreateDirectory(v26Dir);
        Directory.CreateDirectory(v5thDir);

        File.WriteAllText(Path.Combine(productDir, "product_manifest.json"), """
            {
              "contractGroupId": "test_insurer::test_silson",
              "domainId": "insurance",
              "displayName": "테스트개인실손의료비보험",
              "aliases": ["테스트실손"],
              "scopes": [
                { "scopeId": "base", "scopeType": "BasePolicy", "displayName": "보통약관(급여)", "isMandatory": true, "prerequisites": [] },
                { "scopeId": "rider_non_covered", "scopeType": "OptionalRider", "displayName": "4세대 비급여 특약", "isMandatory": false, "prerequisites": [] },
                { "scopeId": "rider_severe_non_covered", "scopeType": "OptionalRider", "displayName": "5세대 중증 비급여 특약1", "isMandatory": false, "prerequisites": [] }
              ],
              "versions": [
                {
                  "versionId": "2021-07",
                  "effectiveFrom": "2021-07-01",
                  "effectiveTo": "2025-12-31",
                  "previousVersionId": null,
                  "baseVersionId": null,
                  "generationLabel": "4세대",
                  "scopeIds": ["base", "rider_non_covered"]
                },
                {
                  "versionId": "2026-01",
                  "effectiveFrom": "2026-01-01",
                  "effectiveTo": "2026-05-19",
                  "previousVersionId": "2021-07",
                  "baseVersionId": "2021-07",
                  "generationLabel": "4세대",
                  "scopeIds": ["base", "rider_non_covered"]
                },
                {
                  "versionId": "2026-05",
                  "effectiveFrom": "2026-05-20",
                  "effectiveTo": null,
                  "previousVersionId": "2026-01",
                  "baseVersionId": null,
                  "generationLabel": "5세대",
                  "scopeIds": ["base", "rider_severe_non_covered"]
                }
              ]
            }
            """);

        File.WriteAllText(Path.Combine(productDir, "active_menu.json"), """
            {
              "contractGroupId": "test_insurer::test_silson",
              "domainId": "insurance",
              "compiledFromVersionIds": ["2021-07", "2026-01", "2026-05"],
              "menuItems": [
                { "tagId": "급여", "layer": 1, "implies": [], "description": "급여", "sampleKeywordsForAi": ["급여"], "matcherTerms": ["급여"], "codePatterns": [] },
                { "tagId": "상해", "layer": 2, "implies": [], "description": "상해", "sampleKeywordsForAi": ["상해", "넘어져"], "matcherTerms": ["상해", "넘어져"], "codePatterns": [] },
                { "tagId": "질병", "layer": 2, "implies": [], "description": "질병", "sampleKeywordsForAi": ["질병"], "matcherTerms": ["질병"], "codePatterns": [] },
                { "tagId": "외래", "layer": 2, "implies": [], "description": "외래", "sampleKeywordsForAi": ["외래", "통원"], "matcherTerms": ["외래", "통원"], "codePatterns": [] },
                { "tagId": "임신출산", "layer": 3, "implies": ["질병"], "description": "임신출산", "sampleKeywordsForAi": ["제왕절개", "임신", "출산"], "matcherTerms": ["제왕절개", "임신", "출산"], "codePatterns": ["O82"] }
              ]
            }
            """);

        // 4세대 Anchor (2021-07)
        File.WriteAllText(Path.Combine(v21Dir, "clauses.json"), """
            {
              "versionId": "2021-07",
              "clauses": [
                {
                  "clauseId": "base::art3-common",
                  "scopeId": "base",
                  "coverageItem": "상해급여",
                  "clauseRole": "Coverage",
                  "articleTitle": "제3조(보장종목별 보상내용)",
                  "breadcrumb": "보통약관 > 제3조",
                  "text": "회사는 상해로 인하여 급여 치료를 받은 경우 80%를 보상합니다.",
                  "sourcePage": 10
                },
                {
                  "clauseId": "base::art43-deposit",
                  "scopeId": "base",
                  "coverageItem": "공통",
                  "clauseRole": "General",
                  "articleTitle": "제43조(예금보험에 의한 지급보장)",
                  "breadcrumb": "보통약관 > 제43조",
                  "text": "예금자보호법에 따라 1인당 최고 5천만원까지 보호합니다.",
                  "sourcePage": 35
                },
                {
                  "clauseId": "base::art-legacy-only",
                  "scopeId": "base",
                  "coverageItem": "공통",
                  "clauseRole": "General",
                  "articleTitle": "제42조의2(구 설명의무)",
                  "breadcrumb": "보통약관 > 제42조의2",
                  "text": "2021년 구 버전 전용 조항입니다.",
                  "sourcePage": 34
                }
              ]
            }
            """);

        File.WriteAllText(Path.Combine(v21Dir, "metadata.json"), """
            {
              "versionId": "2021-07",
              "clauseBookmarks": [
                { "clauseId": "base::art3-common", "tagLayers": { "layer1": ["급여"], "layer2": ["상해", "외래"], "layer3": [] }, "requiredFieldIds": ["field_cost_category"], "exclusionMode": "None", "exclusionScope": "None" },
                { "clauseId": "base::art43-deposit", "tagLayers": { "layer1": ["급여"], "layer2": [], "layer3": [] }, "requiredFieldIds": [], "exclusionMode": "None", "exclusionScope": "None" },
                { "clauseId": "base::art-legacy-only", "tagLayers": { "layer1": ["급여"], "layer2": [], "layer3": [] }, "requiredFieldIds": [], "exclusionMode": "None", "exclusionScope": "None" }
              ],
              "diffFromPrevious": []
            }
            """);

        // 4세대 Flat Delta (2026-01, base=2021-07)
        File.WriteAllText(Path.Combine(v26Dir, "delta_clauses.json"), """
            {
              "versionId": "2026-01",
              "baseVersionId": "2021-07",
              "addedClauses": [
                {
                  "clauseId": "base::art-new-2026",
                  "scopeId": "base",
                  "coverageItem": "공통",
                  "clauseRole": "General",
                  "articleTitle": "제19조(설명의무)",
                  "breadcrumb": "보통약관 > 제19조",
                  "text": "2026년 신설 설명의무 조항입니다.",
                  "sourcePage": 20
                }
              ],
              "modifiedClauses": [
                {
                  "clauseId": "base::art43-deposit",
                  "scopeId": "base",
                  "coverageItem": "공통",
                  "clauseRole": "General",
                  "articleTitle": "제43조(예금보험에 의한 지급보장)",
                  "breadcrumb": "보통약관 > 제43조",
                  "text": "예금자보호법에 따라 1인당 1억원까지 보호됩니다.",
                  "sourcePage": 35
                }
              ],
              "removedClauseIds": ["base::art-legacy-only"]
            }
            """);

        File.WriteAllText(Path.Combine(v26Dir, "metadata.json"), """
            {
              "versionId": "2026-01",
              "clauseBookmarks": [
                { "clauseId": "base::art3-common", "tagLayers": { "layer1": ["급여"], "layer2": ["상해", "외래"], "layer3": [] }, "requiredFieldIds": ["field_cost_category"], "exclusionMode": "None", "exclusionScope": "None" },
                { "clauseId": "base::art43-deposit", "tagLayers": { "layer1": ["급여"], "layer2": [], "layer3": [] }, "requiredFieldIds": [], "exclusionMode": "None", "exclusionScope": "None" },
                { "clauseId": "base::art-new-2026", "tagLayers": { "layer1": ["급여"], "layer2": [], "layer3": [] }, "requiredFieldIds": [], "exclusionMode": "None", "exclusionScope": "None" }
              ],
              "diffFromPrevious": [
                {
                  "diffId": "diff_2021-07_to_2026-01_deposit",
                  "changedClauseIds": ["base::art43-deposit"],
                  "affectedTags": [],
                  "boundaryDate": "2026-01-01",
                  "previousVersionId": "2021-07",
                  "summary": "2026-01-01 개정: 예금자보호 한도 5천만원 -> 1억원 상향"
                }
              ]
            }
            """);

        // 5세대 Anchor (2026-05)
        File.WriteAllText(Path.Combine(v5thDir, "clauses.json"), """
            {
              "versionId": "2026-05",
              "clauses": [
                {
                  "clauseId": "base::art3-common",
                  "scopeId": "base",
                  "coverageItem": "상해급여",
                  "clauseRole": "Coverage",
                  "articleTitle": "제3조(보장종목별 보상내용)",
                  "breadcrumb": "보통약관 > 제3조",
                  "text": "회사는 상해로 인하여 급여 치료를 받은 경우 80%를 보상합니다.",
                  "sourcePage": 10
                },
                {
                  "clauseId": "base::art3-maternity",
                  "scopeId": "base",
                  "coverageItem": "질병급여",
                  "clauseRole": "Coverage",
                  "articleTitle": "제3조(보장종목별 보상내용)",
                  "breadcrumb": "보통약관 > 제3조 제10항",
                  "text": "피보험자가 임신, 출산(제왕절개를 포함합니다), 산후기(O00~O99) 급여 치료를 받은 경우 보상합니다.",
                  "sourcePage": 12
                }
              ]
            }
            """);

        File.WriteAllText(Path.Combine(v5thDir, "metadata.json"), """
            {
              "versionId": "2026-05",
              "clauseBookmarks": [
                { "clauseId": "base::art3-common", "tagLayers": { "layer1": ["급여"], "layer2": ["상해", "외래"], "layer3": [] }, "requiredFieldIds": ["field_cost_category"], "exclusionMode": "None", "exclusionScope": "None" },
                { "clauseId": "base::art3-maternity", "tagLayers": { "layer1": ["급여"], "layer2": ["질병"], "layer3": ["임신출산"] }, "requiredFieldIds": ["field_cost_category"], "exclusionMode": "None", "exclusionScope": "None" }
              ],
              "diffFromPrevious": [
                {
                  "diffId": "diff_4th_to_5th_maternity",
                  "changedClauseIds": ["base::art3-maternity"],
                  "affectedTags": ["임신출산"],
                  "boundaryDate": "2026-05-20",
                  "previousVersionId": "2026-01",
                  "summary": "2026-05-20 세대 전환(4세대 -> 5세대): 임신·출산(O00~O99) 급여 보장 편입 및 비급여 특약 중증/비중증 분리"
                }
              ]
            }
            """);

        return tempRoot;
    }

    [Fact]
    public void KeywordTagMatcher_MasksContractProductNames_PreventingBiBoHeomMisfire_WhilePreservingRealBiBoHeom()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson");
        Assert.NotNull(contract);

        var menu = contract!.GetActiveMenuForVersion("2026-05", VersionResolutionState.Resolved);
        var matcher = new KeywordTagMatcher(menu);

        // 1) 상품명('KB개인실손의료비보험') 내부 부분문자열 '비보험'이 비급여를 오발화하지 않아야 함
        var utterance = "2026년 5월 30일 가입한 KB개인실손의료비보험인데 제왕절개 입원 급여로 청구 가능할까요?";
        var masked = TurnOrchestrator.StripContractProductNames(utterance, contract);
        var tags = matcher.MatchUtterance(masked);
        Assert.Contains("급여", tags);
        Assert.Contains("입원", tags);
        Assert.Contains("임신출산불임", tags);
        Assert.DoesNotContain("비급여", tags);

        // 2) 공백이 섞인 상품명 표기('KB 개인실손 의료비 보험')도 동일하게 마스킹되어야 함
        var spacedUtterance = "KB 개인실손 의료비 보험으로 제왕절개 급여 입원 청구하려 합니다.";
        var spacedMasked = TurnOrchestrator.StripContractProductNames(spacedUtterance, contract);
        var spacedTags = matcher.MatchUtterance(spacedMasked);
        Assert.DoesNotContain("비급여", spacedTags);

        // 3) 실제 이용자가 '비보험' 진료비를 언급한 경우에는 여전히 '비급여'가 정상 매칭되어야 함
        var genuineBiBoHeom = "KB개인실손의료비보험 가입자인데 병원에서 비보험 진료를 받았어요.";
        var genuineMasked = TurnOrchestrator.StripContractProductNames(genuineBiBoHeom, contract);
        var genuineTags = matcher.MatchUtterance(genuineMasked);
        Assert.Contains("비급여", genuineTags);
    }

    [Fact]
    public void ScopePrerequisiteEvaluator_SuppressesNonCoveredRiders_ViaRequireAnyTagWhenFieldFilled_RegardlessOfPhrasing()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson");
        Assert.NotNull(contract);

        // 1) LLM이 사전에 등록되지 않은 표현("급여 항목 비용 발생")으로 기입해도 '비급여' 태그가 비활성이면 비급여 특약 자동 보류
        var pureBenefitSheet = ConsultationSheet.CreateNew("sess_pure_benefit_tag_axis");
        pureBenefitSheet.ActivatedTags.AddRange(new[] { "급여", "입원", "임신출산불임" });
        pureBenefitSheet.Fields.Add(new SheetField
        {
            FieldId = "field_cost_category",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "급여 항목 비용 발생"
        });

        var suppressed = ScopePrerequisiteEvaluator.GetTemporarilySuppressedScopes(contract!, pureBenefitSheet);
        Assert.Contains("rider_non_severe_non_covered", suppressed);
        Assert.Contains("rider_severe_non_covered", suppressed);
        Assert.Contains("rider_non_covered", suppressed);
        Assert.Contains("rider_nhis_non_subscriber", suppressed);

        // 2) '비급여' 태그가 활성화되면 즉시 보류 해제
        pureBenefitSheet.ActivatedTags.Add("비급여");
        var unsuppressedByTag = ScopePrerequisiteEvaluator.GetTemporarilySuppressedScopes(contract!, pureBenefitSheet);
        Assert.DoesNotContain("rider_non_severe_non_covered", unsuppressedByTag);
        Assert.DoesNotContain("rider_non_covered", unsuppressedByTag);

        // 3) r2-c06 회귀: LLM이 "(비급여 언급 없음)" 괄호 부연을 써도 tagAxisPriority=true + '비급여' 미점화면 비급여 특약 즉시 보류
        var parentheticalNegSheet = ConsultationSheet.CreateNew("sess_parenthetical_neg");
        parentheticalNegSheet.ActivatedTags.AddRange(new[] { "급여", "입원", "임신출산불임" });
        parentheticalNegSheet.Fields.Add(new SheetField
        {
            FieldId = "field_cost_category",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "급여 본인부담금 110만원 발생 (비급여 언급 없음)"
        });

        var parentheticalSuppressed = ScopePrerequisiteEvaluator.GetTemporarilySuppressedScopes(contract!, parentheticalNegSheet);
        Assert.Contains("rider_non_severe_non_covered", parentheticalSuppressed);
        Assert.Contains("rider_severe_non_covered", parentheticalSuppressed);
        Assert.Contains("rider_non_covered", parentheticalSuppressed);

        // 4) ActivatedTags가 비어 있는 폴백 경로에서는 복합 영수증("급여 항목과 비급여 항목이 함께 발생")이 keepActiveWhenFilledContainsAny로 보호됨
        var mixedFallbackSheet = ConsultationSheet.CreateNew("sess_mixed_benefit");
        mixedFallbackSheet.Fields.Add(new SheetField
        {
            FieldId = "field_cost_category",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "급여 항목과 비급여 항목이 함께 발생"
        });

        var mixedSuppressed = ScopePrerequisiteEvaluator.GetTemporarilySuppressedScopes(contract!, mixedFallbackSheet);
        Assert.DoesNotContain("rider_non_severe_non_covered", mixedSuppressed);
        Assert.DoesNotContain("rider_non_covered", mixedSuppressed);

        // 5) field_cost_category가 Unknown이면 보류하지 않음
        var unknownSheet = ConsultationSheet.CreateNew("sess_unknown_cost");
        unknownSheet.ActivatedTags.AddRange(new[] { "입원", "임신출산불임" });
        unknownSheet.Fields.Add(new SheetField
        {
            FieldId = "field_cost_category",
            Status = SheetFieldStatus.Unknown,
            RecordedContent = "영수증 미확인"
        });

        var unknownSuppressed = ScopePrerequisiteEvaluator.GetTemporarilySuppressedScopes(contract!, unknownSheet);
        Assert.DoesNotContain("rider_non_severe_non_covered", unknownSuppressed);
        Assert.DoesNotContain("rider_non_covered", unknownSuppressed);
    }

    [Fact]
    public void ContractCatalogMatcher_RealKbPersonalSilson_ResolvesMay6FifthGenBoundaryAccurately()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson");
        Assert.NotNull(contract);

        // 2026-05-05 (4세대 마지막 날) -> 2026-01
        var may5 = TurnOrchestrator.MatchVersionByDate(contract!, "2026년 5월 5일");
        Assert.NotNull(may5);
        Assert.Equal("2026-01", may5!.VersionId);
        Assert.Equal("4세대", may5.GenerationLabel);

        // 2026-05-06 (5세대 개시일) -> 2026-05
        var may6 = TurnOrchestrator.MatchVersionByDate(contract!, "2026년 5월 6일");
        Assert.NotNull(may6);
        Assert.Equal("2026-05", may6!.VersionId);
        Assert.Equal("5세대", may6.GenerationLabel);

        // 26년 5월 14일 (실제 로그 회귀 케이스) -> 2026-05 (5세대)
        var may14 = TurnOrchestrator.MatchVersionByDate(contract!, "26년 5월 14일");
        Assert.NotNull(may14);
        Assert.Equal("2026-05", may14!.VersionId);
        Assert.Equal("5세대", may14.GenerationLabel);
    }

    [Fact]
    public void SheetComposer_Pass1ProvisoKcdRange_OpensProvisoBeforeTriggersExclusion_WithoutOpeningSingleCodeException()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var composer = new SheetComposer();

        // 1) 5세대(2026-05): O82가 O00-O99 범위(ConditionalWithException)에 매칭되면 TriggersExclusion=false인 Pass 1에서도 proviso:: 즉시 개설
        var v5 = contract.VersionsById["2026-05"];
        var o82Clause5 = v5.ClausesById["base::art4-disease-2-3"];
        var o82Bm5 = v5.MetadataDocument.ClauseBookmarks.Single(b => b.ClauseId == "base::art4-disease-2-3");
        var sheet5 = ConsultationSheet.CreateNew("sess_pass1_proviso_5th");
        sheet5.Fields.Add(new SheetField
        {
            FieldId = "field_specific_disease_kcd_exception",
            Status = SheetFieldStatus.Filled,
            TriggersExclusion = false,
            RecordedContent = "질병코드 O82(제왕절개분만) 해당, 2026-05-06 신규 가입",
            SourceClauseIds = new List<string> { "base::art4-disease-2-3" }
        });

        var added5 = composer.ComposeProvisoFields(sheet5, new[]
        {
            new ActiveClauseContext { Clause = o82Clause5, Bookmark = o82Bm5, ActivationScore = 28 }
        });
        Assert.Contains("proviso::base::art4-disease-2-3", added5);
        Assert.Equal(SheetFieldStatus.Pending, sheet5.Fields.Single(f => f.FieldId == "proviso::base::art4-disease-2-3").Status);

        // 2) 4세대(2026-01): base::art4-disease-2-3은 StrictShortCircuit(예외 단서 없음)이므로 proviso:: 미개설
        var v4 = contract.VersionsById["2026-01"];
        var o82Clause4 = v4.ClausesById["base::art4-disease-2-3"];
        var o82Bm4 = v4.MetadataDocument.ClauseBookmarks.Single(b => b.ClauseId == "base::art4-disease-2-3");
        var sheet4 = ConsultationSheet.CreateNew("sess_pass1_proviso_4th");
        sheet4.Fields.Add(new SheetField
        {
            FieldId = "field_specific_disease_kcd_exception",
            Status = SheetFieldStatus.Filled,
            TriggersExclusion = false,
            RecordedContent = "질병코드 O82(제왕절개분만) 해당",
            SourceClauseIds = new List<string> { "base::art4-disease-2-3" }
        });

        var added4 = composer.ComposeProvisoFields(sheet4, new[]
        {
            new ActiveClauseContext { Clause = o82Clause4, Bookmark = o82Bm4, ActivationScore = 24 }
        });
        Assert.Empty(added4);

        // 3) 단일 예외코드(G47.3 수면무호흡증)는 TriggersExclusion=false인 Pass 1에서 오개설되지 않아야 함
        var g47Clause = v5.ClausesById["rider_severe::art4-common-1-ra"];
        var g47Bm = v5.MetadataDocument.ClauseBookmarks.Single(b => b.ClauseId == "rider_severe::art4-common-1-ra");
        var sheetG47 = ConsultationSheet.CreateNew("sess_pass1_g473");
        sheetG47.Fields.Add(new SheetField
        {
            FieldId = "field_specific_disease_kcd_exception",
            Status = SheetFieldStatus.Filled,
            TriggersExclusion = false,
            RecordedContent = "수면무호흡증(G47.3) 진단 확인",
            SourceClauseIds = new List<string> { "rider_severe::art4-common-1-ra" }
        });

        var addedG47 = composer.ComposeProvisoFields(sheetG47, new[]
        {
            new ActiveClauseContext { Clause = g47Clause, Bookmark = g47Bm, ActivationScore = 20 }
        });
        Assert.Empty(addedG47);
    }

    [Fact]
    public async Task TurnOrchestrator_FinalBriefingDowngradedByPass2Proviso_ReinvokesStage2InQuestionizeMode()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"if_downgrade_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var stage2Calls = new List<string>();
            var llm = new SimpleScriptedLlm(req =>
            {
                if (req.StageRole == LlmStageRole.Stage1Analyzer)
                {
                    return new Stage1AnalyzerResponseDto
                    {
                        DetectedGoalSummary = "영양제 투여 비급여 청구 가능 여부",
                        SituationSummary = "입원 중 비급여 영양제 투여",
                        SelectedTagIds = new List<string> { "입원", "비급여", "영양비타민호르몬", "질병", "산정특례중증" },
                        FieldUpdates = new List<Stage1FieldUpdateDto>
                        {
                            new()
                            {
                                FieldId = "field_medication_injection_purpose",
                                Status = "Filled",
                                RecordedContent = "비급여 영양제 주사 투여"
                            }
                        }
                    };
                }

                if (req.StageRole == LlmStageRole.Stage2Reasoner)
                {
                    var isBriefingPrompt = req.Messages.Any(m => m.Content.Contains("\"actionMode\": \"FinalBriefing\"", StringComparison.Ordinal));
                    stage2Calls.Add(isBriefingPrompt ? "FinalBriefing" : "AskQuestion");

                    if (stage2Calls.Count == 1)
                    {
                        // 1차 호출: Pass 1이 FinalBriefing으로 들어왔으나, Stage 2가 비-KCD ConditionalWithException 조항에 triggersExclusion=true 마킹
                        return new Stage2ReasonerResponseDto
                        {
                            NextAction = Stage2NextActions.FinalBriefing,
                            ResponseMessage = "### [약관 원문 기준 안내]\n영양제는 원칙적으로 보상 제외입니다.",
                            CitedClauseIds = new List<string> { "rider_severe::art4-disease-3-2" },
                            NewFieldUpdates = new List<Stage2FieldUpdateDto>
                            {
                                new()
                                {
                                    FieldId = "field_medication_injection_purpose",
                                    Status = "Filled",
                                    RecordedContent = "비급여 영양제 주사 투여",
                                    TriggersExclusion = true,
                                    TriggeredExclusionClauseIds = new List<string> { "rider_severe::art4-disease-3-2" }
                                }
                            }
                        };
                    }

                    // 2차 보정 호출: Pass 2에서 proviso::rider_severe::art4-disease-3-2가 개설되어 AskQuestion으로 강등 재호출됨
                    return new Stage2ReasonerResponseDto
                    {
                        NextAction = Stage2NextActions.AskQuestion,
                        ResponseMessage = "영양제가 식약처 허가 효능·효과 범위 내 질병 치료 목적으로 투여되었는지 확인해 주실 수 있을까요?",
                        CitedClauseIds = new List<string> { "rider_severe::art4-disease-3-2" }
                    };
                }

                throw new InvalidOperationException($"Unexpected StageRole: {req.StageRole}");
            });

            var settings = new InterFacerSettings
            {
                Storage = new StorageSettings
                {
                    TemplatesRootPath = "data/templates",
                    PoliciesRootPath = "data/policies",
                    SessionsRootPath = Path.Combine(tempDir, "sessions")
                },
                Engine = new EngineSettings
                {
                    MaxActiveClauses = 24,
                    MaxActivatedClausesHardCap = 48,
                    EnableLazyVersionResolution = false,
                    EnableLazyRiderResolution = false
                }
            };

            var policyRepo = new JsonPolicyRepository(settings.Storage, _resolver);
            var sessionRepo = new JsonSessionRepository(settings.Storage, _resolver);
            var promptProvider = new FilePromptProvider(_resolver);
            var orchestrator = new TurnOrchestrator(
                llm,
                policyRepo,
                sessionRepo,
                new ContractCatalogMatcher(),
                new PromptBlockComposer(promptProvider, settings),
                new ResponseGuardrail(promptProvider, settings),
                settings);

            var contract = policyRepo.GetContract("kb_insurer::kb_personal_silson")!;
            var sheet = ConsultationSheet.CreateNew("sess_downgrade_reinvoke");
            sheet.State = SessionPhase.ActiveExploration;
            ContractCatalogMatcher.InitializeContractContext(sheet, contract);
            sheet.ContractContext.ActiveBaseVersionId = "2026-05";
            sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
            sheet.ContractContext.RiderStates["rider_severe_non_covered"] = RiderSubscriptionState.Subscribed;
            sheet.ContractContext.RiderStates["rider_non_severe_non_covered"] = RiderSubscriptionState.NotSubscribed;
            sheet.ContractContext.RiderStates["rider_nhis_non_subscriber"] = RiderSubscriptionState.NotSubscribed;
            sheet.ActivatedTags.AddRange(new[] { "입원", "비급여", "영양비타민호르몬", "질병", "산정특례중증" });

            // 모든 기존 필드를 Filled/NotApplicable로 채워 Pass 1이 FinalBriefing으로 진입하게 구성
            // (ReopenWhenDirectTagIn 대상인 field_cost_category / field_severe_disease_status는 Filled로 유지)
            foreach (var def in policyRepo.GetDomainTemplates("insurance")!.SheetFieldTemplate.Fields)
            {
                var isFilledField = def.FieldId is "field_medication_injection_purpose"
                    or "field_cost_category"
                    or "field_severe_disease_status";
                sheet.Fields.Add(new SheetField
                {
                    FieldId = def.FieldId,
                    Title = def.Title,
                    Status = isFilledField
                        ? SheetFieldStatus.Filled
                        : SheetFieldStatus.NotApplicable,
                    RecordedContent = def.FieldId switch
                    {
                        "field_medication_injection_purpose" => "영양제 투여",
                        "field_cost_category" => "비급여 항목 발생",
                        "field_severe_disease_status" => "산정특례 대상 중증질환 해당",
                        _ => "해당없음"
                    },
                    SourceClauseIds = new List<string> { "rider_severe::art4-disease-3-2" }
                });
            }

            await sessionRepo.SaveAsync(sheet);
            Assert.True(await orchestrator.ResumeSessionAsync("sess_downgrade_reinvoke"));

            var turn = await orchestrator.ProcessTurnAsync("영양제 맞았는데 보상 되나요?");

            // 1차 FinalBriefing 초안이 폐기되고, Pass 2 강등으로 AskQuestion 보정 호출이 수행되어 질문이 반환되어야 함
            Assert.Equal(2, stage2Calls.Count);
            Assert.Equal("FinalBriefing", stage2Calls[0]);
            Assert.Equal("AskQuestion", stage2Calls[1]);
            Assert.Equal("ActiveExploration", turn.StateLabel);
            Assert.Contains("식약처 허가", turn.AssistantMessage, StringComparison.Ordinal);
            Assert.DoesNotContain("보상 제외입니다", turn.AssistantMessage, StringComparison.Ordinal);
            Assert.Contains(orchestrator.CurrentSheet.Fields, f => f.FieldId == "proviso::rider_severe::art4-disease-3-2" && f.Status == SheetFieldStatus.Pending);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SheetComposer_SuppressesProviso_WhenClauseOwnedBySilentFlaggingIssue_ButPreservesUserAnswerableProvisos()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var templates = repo.GetDomainTemplates("insurance")!;
        var composer = new SheetComposer();

        // 1) issue_dental_oriental_doctor_scope (suppressProvisoQuestion=true) 부착 조항은 proviso:: 미개설
        var v25 = contract.VersionsById["2025-04"];
        var orientalClause = v25.ClausesById["rider_nc::art4-three_major-h4-1"];
        var orientalBm = v25.MetadataDocument.ClauseBookmarks.Single(b => b.ClauseId == "rider_nc::art4-three_major-h4-1");
        Assert.Contains("issue_dental_oriental_doctor_scope", orientalBm.IssuePatternIds);

        var sheetOriental = ConsultationSheet.CreateNew("sess_silent_oriental");
        sheetOriental.Fields.Add(new SheetField
        {
            FieldId = "field_specific_disease_kcd_exception",
            Status = SheetFieldStatus.Filled,
            TriggersExclusion = true,
            RecordedContent = "한방병원 외래 도수치료 및 한약",
            SourceClauseIds = new List<string> { "rider_nc::art4-three_major-h4-1" },
            TriggeredExclusionClauseIds = new List<string> { "rider_nc::art4-three_major-h4-1" }
        });

        var addedOriental = composer.ComposeProvisoFields(
            sheetOriental,
            new[] { new ActiveClauseContext { Clause = orientalClause, Bookmark = orientalBm, ActivationScore = 20 } },
            templates);
        Assert.Empty(addedOriental);

        // 2) 이용자가 답할 수 있는 단서(5세대 O00-O99 280일 / 영양제 치료목적)는 기존대로 proviso:: 개설 유지
        var v5 = contract.VersionsById["2026-05"];
        var nutrientClause = v5.ClausesById["rider_severe::art4-disease-3-2"];
        var nutrientBm = v5.MetadataDocument.ClauseBookmarks.Single(b => b.ClauseId == "rider_severe::art4-disease-3-2");
        var sheetNutrient = ConsultationSheet.CreateNew("sess_answerable_nutrient");
        sheetNutrient.Fields.Add(new SheetField
        {
            FieldId = "field_medication_injection_purpose",
            Status = SheetFieldStatus.Filled,
            TriggersExclusion = true,
            RecordedContent = "비급여 영양 수액 링거 투여",
            SourceClauseIds = new List<string> { "rider_severe::art4-disease-3-2" },
            TriggeredExclusionClauseIds = new List<string> { "rider_severe::art4-disease-3-2" }
        });

        var addedNutrient = composer.ComposeProvisoFields(
            sheetNutrient,
            new[] { new ActiveClauseContext { Clause = nutrientClause, Bookmark = nutrientBm, ActivationScore = 20 } },
            templates);
        Assert.Contains("proviso::rider_severe::art4-disease-3-2", addedNutrient);
    }

    [Fact]
    public void SheetComposer_RequireActivatedFieldTag_SkipsIncidentalCostsWhenOnlyExamTagActive_AndOpensWhenIncidentalTagActive()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var templates = repo.GetDomainTemplates("insurance")!;
        var composer = new SheetComposer();

        var v25 = contract.VersionsById["2025-04"];
        var clause = v25.ClausesById["rider_nc::art4-injury-h3-5"];
        var bm = v25.MetadataDocument.ClauseBookmarks.Single(b => b.ClauseId == "rider_nc::art4-injury-h3-5");
        var active = new[] { new ActiveClauseContext { Clause = clause, Bookmark = bm, ActivationScore = 18 } };

        // 1) MRI/검사촬영만 언급하고 간병비·제증명료('부대비진료비용')를 언급하지 않은 경우 -> field_non_medical_incidental_costs 미개설
        var examOnlySheet = ConsultationSheet.CreateNew("sess_exam_only");
        examOnlySheet.ActivatedTags.AddRange(new[] { "상해", "비급여", "검사촬영", "MRI영상" });
        var examRes = composer.Compose(examOnlySheet, active, templates);
        Assert.DoesNotContain("field_non_medical_incidental_costs", examRes.NewlyAddedFieldIds);
        Assert.DoesNotContain(examOnlySheet.Fields, f => f.FieldId == "field_non_medical_incidental_costs");

        // 2) 이용자가 간병비·제증명료('부대비진료비용')를 실제 언급한 경우 -> 정상 개설
        var incidentalSheet = ConsultationSheet.CreateNew("sess_incidental_mentioned");
        incidentalSheet.ActivatedTags.AddRange(new[] { "상해", "비급여", "검사촬영", "부대비진료비용" });
        var incRes = composer.Compose(incidentalSheet, active, templates);
        Assert.Contains("field_non_medical_incidental_costs", incRes.NewlyAddedFieldIds);
        Assert.Contains(incidentalSheet.Fields, f => f.FieldId == "field_non_medical_incidental_costs");
    }

    [Fact]
    public async Task OutOfCatalogRange_ReturnsPublishedRangeGuidance_AndRecoversOnCorrectedDate()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"interfacer_oob_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var stage2Called = 0;
            var turnIdx = 0;
            var llm = new SimpleScriptedLlm(req =>
            {
                if (req.StageRole == LlmStageRole.Stage1FactCollection)
                {
                    turnIdx++;
                    if (turnIdx == 1)
                    {
                        return new Stage1FactCollectionResponseDto
                        {
                            DetectedGoalSummary = "목디스크 MRI 입원 보상 가능 여부",
                            SituationSummary = "목디스크 입원 비급여 MRI 촬영",
                            CauseAndCondition = "목디스크",
                            CauseAxis = "질병",
                            VisitType = "입원",
                            TreatmentsAndCost = "비급여 MRI 촬영",
                            PositiveFactTags = new List<string> { "질병", "입원", "비급여", "검사촬영", "MRI영상" },
                            DetectedContractClues = new Stage1ContractCluesDto
                            {
                                MentionedSubscriptionDate = "21년 3월"
                            },
                            ReadyForPolicyLookup = true,
                            ResponseMessage = string.Empty
                        };
                    }

                    // 2턴: 이용자가 2024년 3월로 날짜 정정 -> 2021-07(4세대) 정상 복귀
                    return new Stage1FactCollectionResponseDto
                    {
                        DetectedGoalSummary = "목디스크 MRI 입원 보상 가능 여부",
                        SituationSummary = "목디스크 입원 비급여 MRI 촬영 (2024년 3월 가입 정정)",
                        CauseAndCondition = "목디스크",
                        CauseAxis = "질병",
                        VisitType = "입원",
                        TreatmentsAndCost = "비급여 MRI 촬영",
                        PositiveFactTags = new List<string> { "질병", "입원", "비급여", "검사촬영", "MRI영상" },
                        DetectedContractClues = new Stage1ContractCluesDto
                        {
                            MentionedSubscriptionDate = "2024년 3월"
                        },
                        ReadyForPolicyLookup = true,
                        ResponseMessage = string.Empty
                    };
                }

                if (req.StageRole == LlmStageRole.Stage1Analyzer)
                {
                    return new Stage1AnalyzerResponseDto
                    {
                        DetectedGoalSummary = "이용자가 확인하고자 하는 목적 한 줄 요약 (변동 없으면 기존 유지)",
                        SituationSummary = "목디스크 입원 비급여 MRI 촬영",
                        SelectedTagIds = new List<string> { "질병", "입원", "비급여", "검사촬영", "MRI영상" },
                        DetectedContractClues = new Stage1ContractCluesDto
                        {
                            MentionedSubscriptionDate = "2024년 3월",
                            RiderUpdates = new List<Stage1RiderUpdateDto>
                            {
                                new() { ScopeId = "rider_non_covered", State = "Subscribed" }
                            }
                        }
                    };
                }

                if (req.StageRole == LlmStageRole.Stage2Reasoner)
                {
                    stage2Called++;
                    return new Stage2ReasonerResponseDto
                    {
                        NextAction = Stage2NextActions.AskQuestion,
                        ResponseMessage = "4세대 약관(2021-07) 기준으로 확인해 드리겠습니다. 병실 등급을 알려주시겠어요?",
                        CitedClauseIds = new List<string>()
                    };
                }

                throw new InvalidOperationException($"Unexpected StageRole: {req.StageRole}");
            });

            var settings = new InterFacerSettings
            {
                Storage = new StorageSettings
                {
                    TemplatesRootPath = "data/templates",
                    PoliciesRootPath = "data/policies",
                    SessionsRootPath = Path.Combine(tempDir, "sessions")
                },
                Engine = new EngineSettings
                {
                    EnableFactFirstPhase = true,
                    MaxActiveClauses = 24,
                    MaxActivatedClausesHardCap = 48
                }
            };

            var policyRepo = new JsonPolicyRepository(settings.Storage, _resolver);
            var sessionRepo = new JsonSessionRepository(settings.Storage, _resolver);
            var promptProvider = new FilePromptProvider(_resolver);
            var orchestrator = new TurnOrchestrator(
                llm,
                policyRepo,
                sessionRepo,
                new ContractCatalogMatcher(),
                new PromptBlockComposer(promptProvider, settings),
                new ResponseGuardrail(promptProvider, settings),
                settings);

            // 1턴: 공시 범위(2021-07-01 ~ 현재) 밖인 21년 3월 가입 -> 즉시 공시 범위 밖 안내 + Stage 2 미호출 + 세션 대기
            var res1 = await orchestrator.ProcessTurnAsync("KB개인실손의료비보험 21년 3월 가입이고 목디스크로 입원해서 비급여 MRI 찍었어요.");
            Assert.Equal(VersionResolutionState.OutOfCatalogRange, orchestrator.CurrentSheet.ContractContext.VersionResolutionState);
            Assert.Equal("21년 3월", orchestrator.CurrentSheet.ContractContext.UnregisteredSubscriptionDateText);
            Assert.Equal(0, stage2Called);
            Assert.Contains("공시된", res1.AssistantMessage);
            Assert.Contains("2021-07-01 ~ 현재", res1.AssistantMessage);

            // 2턴: 이용자가 2024년 3월로 정정 -> 2021-07 버전 Resolved로 즉시 복귀 & 정상 상담 재개 + 프롬프트 플레이스홀더 Goal 덮어쓰기 차단 확인
            var res2 = await orchestrator.ProcessTurnAsync("아 착각했어요, 2024년 3월 가입이에요.");
            Assert.Equal(VersionResolutionState.Resolved, orchestrator.CurrentSheet.ContractContext.VersionResolutionState);
            Assert.Equal("2021-07", orchestrator.CurrentSheet.ContractContext.ActiveBaseVersionId);
            Assert.Null(orchestrator.CurrentSheet.ContractContext.UnregisteredSubscriptionDateText);
            Assert.True(stage2Called >= 1);
            Assert.DoesNotContain("변동 없으면 기존 유지", orchestrator.CurrentSheet.UserGoal);
            Assert.Contains("목디스크", orchestrator.CurrentSheet.UserGoal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void LlmDrivenTagging_MatchKcdCodesOnly_PreventsFalseInjuryFromIsanghaeseo_AndMatchesKcdCodes()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var matcher = new KeywordTagMatcher(contract.ActiveMenu);

        // 1) "팔이 이[상해]서", "KB개인실손의료[비보험]" 등 일상 문장에서 부분문자열 오발화 0건
        var normalProseTags = matcher.MatchKcdCodesOnly("다친 게 아니라 어느 날 갑자기 팔이 이상해서 목디스크로 입원했어요. KB개인실손의료비보험 특약 확인해 주세요.");
        Assert.Empty(normalProseTags);

        // 2) KCD 질병분류코드(O82, G47.3)는 0-토큰 결정론적으로 정확히 선매칭
        var kcdO82Tags = matcher.MatchKcdCodesOnly("제왕절개 O82 진단으로 입원했습니다.");
        Assert.Contains("임신출산불임", kcdO82Tags);
        Assert.DoesNotContain("상해", kcdO82Tags);

        var kcdG473Tags = matcher.MatchKcdCodesOnly("수면무호흡증 G47.3 진단받았습니다.");
        Assert.Contains("수면무호흡코골이", kcdG473Tags);
    }

    [Fact]
    public void ActiveMenuWhitelistGuard_RescuesUniqueAlias_AndDropsUnknownTokens()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var (allowed, dropped) = ActiveMenuWhitelistGuard.FilterAllowedTags(
            new[] { "질병", "제왕절개", "간병비", "도수치료", "없는이상한태그" },
            contract.ActiveMenu);

        Assert.Contains("질병", allowed);
        Assert.Contains("임신출산불임", allowed);
        Assert.Contains("부대비진료비용", allowed);
        Assert.Contains("도수충격파증식", allowed);
        Assert.DoesNotContain("없는이상한태그", allowed);
        Assert.Contains("없는이상한태그", dropped);
    }

    [Fact]
    public async Task VersionQuestionCap_PreventsInfiniteRequireVersionLoop_AndTagRoutingExamplesInjected()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"interfacer_vcap_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var stage1PromptSawExamples = false;
            var stage2Modes = new List<string>();
            var llm = new SimpleScriptedLlm(req =>
            {
                if (req.StageRole == LlmStageRole.Stage1Analyzer)
                {
                    if (req.Messages.Any(m => m.Content.Contains("[TAG_ROUTING_EXAMPLES]", StringComparison.Ordinal) &&
                                              m.Content.Contains("통 안에 들어가서", StringComparison.Ordinal)))
                    {
                        stage1PromptSawExamples = true;
                    }

                    return new Stage1AnalyzerResponseDto
                    {
                        DetectedGoalSummary = "도수치료 비급여 보상 가능 여부",
                        SituationSummary = "허리디스크 외래 비급여 도수치료 (가입연도 2026년만 언급)",
                        SelectedTagIds = new List<string> { "질병", "통원", "비급여", "도수충격파증식" },
                        DetectedContractClues = new Stage1ContractCluesDto
                        {
                            MentionedSubscriptionDate = "2026년",
                            IsSubscriptionDateUnknown = false,
                            RiderUpdates = new List<Stage1RiderUpdateDto>
                            {
                                new() { ScopeId = "rider_non_severe_non_covered", State = "Subscribed" }
                            }
                        },
                        FieldUpdates = new List<Stage1FieldUpdateDto>
                        {
                            new() { FieldId = "field_treatment_context", Status = "Filled", RecordedContent = "허리디스크 통원" },
                            new() { FieldId = "field_cost_category", Status = "Filled", RecordedContent = "비급여 도수치료" },
                            new() { FieldId = "field_outpatient_visit_prescription", Status = "Filled", RecordedContent = "외래 통원" },
                            new() { FieldId = "field_rehab_musculoskeletal", Status = "Filled", RecordedContent = "비급여 도수치료" },
                            new() { FieldId = "field_severe_disease_status", Status = "NotApplicable", RecordedContent = "일반 질환" },
                            new() { FieldId = "field_admission_stay_details", Status = "NotApplicable", RecordedContent = "입원 없음" },
                            new() { FieldId = "field_medication_injection_purpose", Status = "NotApplicable", RecordedContent = "약제·주사 없음" },
                            new() { FieldId = "field_exam_imaging_checkup", Status = "NotApplicable", RecordedContent = "검사·촬영 없음" },
                            new() { FieldId = "field_surgical_functional_purpose", Status = "NotApplicable", RecordedContent = "수술 없음" },
                            new() { FieldId = "field_specific_disease_kcd_exception", Status = "NotApplicable", RecordedContent = "해당 없음" },
                            new() { FieldId = "field_emergency_room_status", Status = "NotApplicable", RecordedContent = "응급실 없음" },
                            new() { FieldId = "field_other_insurance_and_overseas", Status = "NotApplicable", RecordedContent = "국내 본인 결제" },
                            new() { FieldId = "field_contract_scope_or_special_exclusion", Status = "Filled", RecordedContent = "비급여 특약 가입" }
                        }
                    };
                }

                if (req.StageRole == LlmStageRole.Stage2Reasoner)
                {
                    var isBriefing = req.Messages.Any(m => m.Content.Contains("\"actionMode\": \"FinalBriefing\"", StringComparison.Ordinal));
                    stage2Modes.Add(isBriefing ? "FinalBriefing" : "AskQuestion");
                    return new Stage2ReasonerResponseDto
                    {
                        NextAction = isBriefing ? Stage2NextActions.FinalBriefing : Stage2NextActions.AskQuestion,
                        ResponseMessage = isBriefing
                            ? "### [약관 원문 기준 안내]\n가입일이 확인되지 않아 2026-05-06 경계 전후 기준으로 분기 안내드립니다."
                            : "2026년 5월 6일 이전 가입인지 이후 가입인지 알려주시겠어요?",
                        CitedClauseIds = new List<string>()
                    };
                }

                throw new InvalidOperationException($"Unexpected StageRole: {req.StageRole}");
            });

            var settings = new InterFacerSettings
            {
                Storage = new StorageSettings
                {
                    TemplatesRootPath = "data/templates",
                    PoliciesRootPath = "data/policies",
                    SessionsRootPath = Path.Combine(tempDir, "sessions")
                },
                Engine = new EngineSettings
                {
                    EnableFactFirstPhase = false,
                    EnableLazyVersionResolution = true,
                    EnableLazyRiderResolution = false,
                    MaxVersionQuestionTurns = 1,
                    MaxActiveClauses = 24,
                    MaxActivatedClausesHardCap = 48
                }
            };

            var policyRepo = new JsonPolicyRepository(settings.Storage, _resolver);
            var sessionRepo = new JsonSessionRepository(settings.Storage, _resolver);
            var promptProvider = new FilePromptProvider(_resolver);
            var orchestrator = new TurnOrchestrator(
                llm,
                policyRepo,
                sessionRepo,
                new ContractCatalogMatcher(),
                new PromptBlockComposer(promptProvider, settings),
                new ResponseGuardrail(promptProvider, settings),
                settings);

            // 1턴: "2026년" 경계 연도 -> RequireVersion으로 1회 질문 (VersionQuestionAskedCount = 1)
            await orchestrator.ProcessTurnAsync("KB개인실손의료비보험 2026년 가입이고 허리디스크 외래 비급여 도수치료 받았어요.");
            Assert.True(stage1PromptSawExamples);
            Assert.Equal(VersionResolutionState.Unresolved, orchestrator.CurrentSheet.ContractContext.VersionResolutionState);
            Assert.Equal(1, orchestrator.CurrentSheet.ContractContext.VersionQuestionAskedCount);

            // 2턴: 이용자가 여전히 월·일을 밝히지 않아도 MaxVersionQuestionTurns(1) 도달 -> Ambiguous 자동 전환 + FinalBriefing 완료 (무한루프 차단)
            await orchestrator.ProcessTurnAsync("그냥 2026년이라고만 알고 있어요.");
            Assert.Equal(VersionResolutionState.Ambiguous, orchestrator.CurrentSheet.ContractContext.VersionResolutionState);
            Assert.Contains("FinalBriefing", stage2Modes);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void HybridLexicalHint_MatchUtteranceHints_ExtractsMatchedTerms_AndPromptComposerInjectsDynamicBlock()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var templates = repo.GetDomainTemplates("insurance")!;
        var matcher = new KeywordTagMatcher(contract.ActiveMenu);

        var utterance = "다친 게 아니라 팔이 이상해서 병원 갔고 전동킥보드 타다 넘어진 건 아니며 O82 진단으로 입원했어요.";
        var hints = matcher.MatchUtteranceHints(utterance);

        // 1차 기계 후보는 '이상해서'->상해[상해], 전동킥보드->계약특칙[전동킥보드], O82->임신출산불임[O82, IsKcdCode=true]를 모두 추출
        Assert.Contains(hints, h => h.TagId == "상해" && h.MatchedTerm == "상해" && !h.IsKcdCode);
        Assert.Contains(hints, h => h.TagId == "계약특칙" && h.MatchedTerm == "전동킥보드" && !h.IsKcdCode);
        Assert.Contains(hints, h => h.TagId == "임신출산불임" && h.MatchedTerm == "O82" && h.IsKcdCode);

        // PromptBlockComposer는 시스템 프롬프트(KV 캐시)를 오염시키지 않고 하단 User 메시지에만 [LEXICAL_CANDIDATE_HINTS] 첨부
        var settings = new InterFacerSettings();
        var promptProvider = new FilePromptProvider(_resolver);
        var composer = new PromptBlockComposer(promptProvider, settings);
        var sheet = ConsultationSheet.CreateNew("sess_hint_prompt");
        ContractCatalogMatcher.InitializeContractContext(sheet, contract, "Latest");

        var stage1Messages = composer.BuildStage1Messages(sheet, contract, utterance, isMergedContextGatheringTurn: false, templates, hints);
        Assert.DoesNotContain("\"matchedTerm\": \"전동킥보드\"", stage1Messages[0].Content);
        Assert.Contains("[LEXICAL_CANDIDATE_HINTS]", stage1Messages[^1].Content);
        Assert.Contains("\"matchedTerm\": \"전동킥보드\"", stage1Messages[^1].Content);
    }

    [Fact]
    public async Task HybridLexicalHint_LlmRejectsFalsePositiveInjury_AndAcceptsContextVerifiedHint()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"interfacer_hyb_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var stage1SawInjuryHint = false;
            var stage1SawScooterHint = false;
            var llm = new SimpleScriptedLlm(req =>
            {
                if (req.StageRole == LlmStageRole.Stage1Analyzer)
                {
                    var userMsg = req.Messages[^1].Content;
                    if (userMsg.Contains("\"tagId\": \"상해\"", StringComparison.Ordinal))
                    {
                        stage1SawInjuryHint = true;
                    }
                    if (userMsg.Contains("\"tagId\": \"계약특칙\"", StringComparison.Ordinal))
                    {
                        stage1SawScooterHint = true;
                    }

                    // 2차 LLM 검수: '이상해서'의 상해 힌트는 기각하고, 실제 전동킥보드 사고에 해당하는 계약특칙·입원·질병만 채택
                    return new Stage1AnalyzerResponseDto
                    {
                        DetectedGoalSummary = "전동킥보드 관련 입원 보장 확인",
                        SituationSummary = "전동킥보드 운전 중 증상으로 입원",
                        SelectedTagIds = new List<string> { "질병", "입원", "계약특칙" },
                        DetectedContractClues = new Stage1ContractCluesDto
                        {
                            MentionedSubscriptionDate = "2025년 7월"
                        }
                    };
                }

                if (req.StageRole == LlmStageRole.Stage2Reasoner)
                {
                    return new Stage2ReasonerResponseDto
                    {
                        NextAction = Stage2NextActions.AskQuestion,
                        ResponseMessage = "급여/비급여 구분을 알려주시겠어요?",
                        CitedClauseIds = new List<string>()
                    };
                }

                throw new InvalidOperationException($"Unexpected StageRole: {req.StageRole}");
            });

            var settings = new InterFacerSettings
            {
                Storage = new StorageSettings
                {
                    TemplatesRootPath = "data/templates",
                    PoliciesRootPath = "data/policies",
                    SessionsRootPath = Path.Combine(tempDir, "sessions")
                },
                Engine = new EngineSettings
                {
                    EnableFactFirstPhase = false,
                    EnableLazyVersionResolution = false,
                    EnableLazyRiderResolution = false,
                    MaxActiveClauses = 24,
                    MaxActivatedClausesHardCap = 48
                }
            };

            var policyRepo = new JsonPolicyRepository(settings.Storage, _resolver);
            var sessionRepo = new JsonSessionRepository(settings.Storage, _resolver);
            var promptProvider = new FilePromptProvider(_resolver);
            var orchestrator = new TurnOrchestrator(
                llm,
                policyRepo,
                sessionRepo,
                new ContractCatalogMatcher(),
                new PromptBlockComposer(promptProvider, settings),
                new ResponseGuardrail(promptProvider, settings),
                settings);

            await orchestrator.ProcessTurnAsync("KB개인실손의료비보험 2025년 7월 가입이고 팔이 이상해서 전동킥보드 관련 입원했어요.");

            Assert.True(stage1SawInjuryHint);
            Assert.True(stage1SawScooterHint);
            Assert.DoesNotContain("상해", orchestrator.CurrentSheet.ActivatedTags);
            Assert.Contains("계약특칙", orchestrator.CurrentSheet.ActivatedTags);
            Assert.Contains("질병", orchestrator.CurrentSheet.ActivatedTags);
            Assert.Contains("입원", orchestrator.CurrentSheet.ActivatedTags);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void CharBudgetSlotSelection_IncludesBaseArt13InMultiIssueScooterClaim()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var templates = repo.GetDomainTemplates("insurance")!;
        var v25 = contract.VersionsById["2025-04"];
        var engine = new ClauseActivationEngine();

        var sheet = ConsultationSheet.CreateNew("sess_char_budget_art13");
        ContractCatalogMatcher.InitializeContractContext(sheet, contract, "Latest");
        sheet.ContractContext.ActiveBaseVersionId = "2025-04";
        sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
        sheet.ContractContext.RiderStates["rider_non_covered"] = RiderSubscriptionState.Subscribed;
        sheet.ContractContext.RiderStates["rider_couple"] = RiderSubscriptionState.NotSubscribed;
        sheet.ContractContext.RiderStates["rider_family"] = RiderSubscriptionState.NotSubscribed;
        sheet.ContractContext.RiderStates["rider_family_ext"] = RiderSubscriptionState.NotSubscribed;
        sheet.ContractContext.RiderStates["rider_nhis_non_subscriber"] = RiderSubscriptionState.NotSubscribed;

        var tags = new[] { "입원", "부대비진료비용", "계약특칙", "급여", "비급여", "상해", "상급병실" };
        var result = engine.Activate(
            contract,
            v25,
            sheet,
            templates.NormalizationRules.Scoring,
            new EngineSettings
            {
                MaxActiveClauses = 24,
                MaxActiveClausesCharBudget = 16000,
                MaxActivatedClausesHardCap = 48
            },
            tags,
            tags,
            templates,
            confirmedMatchedTerms: new[] { "전동킥보드", "제증명료", "1인실", "입원" });

        // 5중 복합 청구에서도 짧은 art4 면책들에 밀리지 않고 base::art13(계약 후 알릴 의무)이 활성화되어야 함
        Assert.Contains(result.ActiveClauses, c => c.Clause.ClauseId == "base::art13");
        Assert.Contains(result.ActiveClauses, c => c.Clause.ClauseId == "rider_nc::art4-injury-h3-5");
        Assert.Contains(result.ActiveClauses, c => c.Clause.ClauseId == "rider_nc::art3-injury-1");
        Assert.Contains("전동킥보드", sheet.ConfirmedMatchedTerms);
    }

    [Fact]
    public void ScoreCalibration_UnmatchedLayer3Penalty_AndDirectTermInClauseBoost_PrioritizesBaseArt13()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var templates = repo.GetDomainTemplates("insurance")!;
        var v25 = contract.VersionsById["2025-04"];
        var engine = new ClauseActivationEngine();

        var sheet = ConsultationSheet.CreateNew("sess_score_calib");
        ContractCatalogMatcher.InitializeContractContext(sheet, contract, "Latest");
        sheet.ContractContext.ActiveBaseVersionId = "2025-04";
        sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
        sheet.ContractContext.RiderStates["rider_non_covered"] = RiderSubscriptionState.Subscribed;
        sheet.ContractContext.RiderStates["rider_couple"] = RiderSubscriptionState.NotSubscribed;
        sheet.ContractContext.RiderStates["rider_family"] = RiderSubscriptionState.NotSubscribed;
        sheet.ContractContext.RiderStates["rider_family_ext"] = RiderSubscriptionState.NotSubscribed;
        sheet.ContractContext.RiderStates["rider_nhis_non_subscriber"] = RiderSubscriptionState.NotSubscribed;

        var tags = new[] { "입원", "계약특칙", "급여", "상해" };
        var result = engine.Activate(
            contract,
            v25,
            sheet,
            templates.NormalizationRules.Scoring,
            new EngineSettings
            {
                MaxActiveClauses = 24,
                MaxActiveClausesCharBudget = 16000,
                MaxActivatedClausesHardCap = 48
            },
            tags,
            tags,
            templates,
            confirmedMatchedTerms: new[] { "전동킥보드" });

        var art13 = result.ActiveClauses.FirstOrDefault(c => c.Clause.ClauseId == "base::art13");
        Assert.NotNull(art13);
        // base::art13 (Layer1 6 + Lexical 3 + DirectTermInClauseBoost 6 = 15)가 미점화 Layer3 면책(base::art4-injury-1-1: 23 - 12 = 11)보다 높아야 함
        var art4SelfHarm = result.ActiveClauses.FirstOrDefault(c => c.Clause.ClauseId == "base::art4-injury-1-1");
        if (art4SelfHarm is not null)
        {
            Assert.True(art13!.ActivationScore > art4SelfHarm.ActivationScore,
                $"Expected base::art13({art13.ActivationScore}) > base::art4-injury-1-1({art4SelfHarm.ActivationScore})");
        }
        else
        {
            Assert.True(art13!.ActivationScore >= 15);
        }
    }

    [Fact]
    public void ScoreCalibration_NotApplicableFieldPenalty_DemotesClosedOutpatient_WithoutDemotingFilled()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var templates = repo.GetDomainTemplates("insurance")!;
        var v25 = contract.VersionsById["2025-04"];
        var engine = new ClauseActivationEngine();

        // 1) 기준 시트(통원/입원 필드 미마감)
        var openSheet = ConsultationSheet.CreateNew("sess_na_open");
        ContractCatalogMatcher.InitializeContractContext(openSheet, contract, "Latest");
        openSheet.ContractContext.ActiveBaseVersionId = "2025-04";
        openSheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;

        var tags = new[] { "입원", "통원", "급여", "상해" };
        var openRes = engine.Activate(
            contract,
            v25,
            openSheet,
            templates.NormalizationRules.Scoring,
            new EngineSettings { MaxActiveClauses = 24, MaxActiveClausesCharBudget = 16000, MaxActivatedClausesHardCap = 48 },
            tags,
            tags,
            templates);

        // 2) 외래 통원 필드가 NotApplicable, 입원 필드가 Filled인 시트
        var closedSheet = ConsultationSheet.CreateNew("sess_na_closed");
        ContractCatalogMatcher.InitializeContractContext(closedSheet, contract, "Latest");
        closedSheet.ContractContext.ActiveBaseVersionId = "2025-04";
        closedSheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
        closedSheet.Fields.Add(new SheetField
        {
            FieldId = "field_outpatient_visit_prescription",
            Status = SheetFieldStatus.NotApplicable,
            RecordedContent = "입원 진료만 진행"
        });
        closedSheet.Fields.Add(new SheetField
        {
            FieldId = "field_admission_stay_details",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "일반병실 3일 입원"
        });
        closedSheet.Fields.Add(new SheetField
        {
            FieldId = "field_treatment_context",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "팔 골절"
        });
        closedSheet.Fields.Add(new SheetField
        {
            FieldId = "field_cost_category",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "급여"
        });

        var closedRes = engine.Activate(
            contract,
            v25,
            closedSheet,
            templates.NormalizationRules.Scoring,
            new EngineSettings { MaxActiveClauses = 24, MaxActiveClausesCharBudget = 16000, MaxActivatedClausesHardCap = 48 },
            tags,
            tags,
            templates);

        // Filled 입원 조항(base::art3-injury-4)은 감점 없이 점수 유지
        var openAdmit = openRes.ActiveClauses.First(c => c.Clause.ClauseId == "base::art3-injury-4");
        var closedAdmit = closedRes.ActiveClauses.First(c => c.Clause.ClauseId == "base::art3-injury-4");
        Assert.Equal(openAdmit.ActivationScore, closedAdmit.ActivationScore);

        // NotApplicable 전용 항목이 있는 조항은 감점 대상임을 확인 (외래 전용 requiredFieldIds만 갖는 조항이 있다면 점수 감소)
        var openOutOnly = openRes.ActiveClauses.FirstOrDefault(c =>
            c.Bookmark.RequiredFieldIds.Count == 1 &&
            c.Bookmark.RequiredFieldIds[0] == "field_outpatient_visit_prescription");
        if (openOutOnly is not null)
        {
            var closedOutOnly = closedRes.ActiveClauses.FirstOrDefault(c => c.Clause.ClauseId == openOutOnly.Clause.ClauseId);
            Assert.True(closedOutOnly is null || closedOutOnly.ActivationScore < openOutOnly.ActivationScore);
        }
    }

    [Fact]
    public void BucketedSlotSelection_PreservesExclusionAndProcedureFloors_UnderHeavyCoverageLoad()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var templates = repo.GetDomainTemplates("insurance")!;
        var v25 = contract.VersionsById["2025-04"];
        var engine = new ClauseActivationEngine();

        var sheet = ConsultationSheet.CreateNew("sess_bucket_3floor");
        ContractCatalogMatcher.InitializeContractContext(sheet, contract, "Latest");
        sheet.ContractContext.ActiveBaseVersionId = "2025-04";
        sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
        sheet.ContractContext.RiderStates["rider_non_covered"] = RiderSubscriptionState.Subscribed;
        sheet.ContractContext.RiderStates["rider_couple"] = RiderSubscriptionState.NotSubscribed;
        sheet.ContractContext.RiderStates["rider_family"] = RiderSubscriptionState.NotSubscribed;
        sheet.ContractContext.RiderStates["rider_family_ext"] = RiderSubscriptionState.NotSubscribed;
        sheet.ContractContext.RiderStates["rider_nhis_non_subscriber"] = RiderSubscriptionState.NotSubscribed;

        // 타이트한 10,000자 예산에서도 3버킷 최소 보장(보장 4500 / 면책 3500 / 절차 2000)으로
        // Coverage, Exclusion(제증명료), Procedure(base::art13) 3개 영역이 모두 독립 보존되어야 함
        var tags = new[] { "입원", "부대비진료비용", "계약특칙", "급여", "비급여", "상해", "상급병실" };
        var result = engine.Activate(
            contract,
            v25,
            sheet,
            templates.NormalizationRules.Scoring,
            new EngineSettings
            {
                MaxActiveClauses = 24,
                MaxActiveClausesCharBudget = 10000,
                EnableBucketedSlotSelection = true,
                SlotBucketBudgets = new SlotBucketBudgetsSettings
                {
                    CoverageAndLimitMinChars = 4500,
                    ExclusionMinChars = 3500,
                    ProcedureAndSpecialMinChars = 2000
                },
                MaxActivatedClausesHardCap = 48
            },
            tags,
            tags,
            templates,
            confirmedMatchedTerms: new[] { "전동킥보드", "제증명료", "1인실" });

        Assert.Contains(result.ActiveClauses, c => ClauseActivationEngine.GetSlotBucket(c.Clause.ClauseRole) == ClauseActivationEngine.ClauseSlotBucket.CoverageAndLimit);
        Assert.Contains(result.ActiveClauses, c => ClauseActivationEngine.GetSlotBucket(c.Clause.ClauseRole) == ClauseActivationEngine.ClauseSlotBucket.Exclusion);
        Assert.Contains(result.ActiveClauses, c => c.Clause.ClauseId == "base::art13");
        Assert.Contains(result.ActiveClauses, c => c.Clause.ClauseId == "rider_nc::art4-injury-h3-5");
    }

    [Fact]
    public void ClauseContextProjector_SeparatesExplorationOutlineFromFinalBriefingThreeSections()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var templates = repo.GetDomainTemplates("insurance")!;
        var v25 = contract.VersionsById["2025-04"];
        var engine = new ClauseActivationEngine();

        var sheet = ConsultationSheet.CreateNew("sess_projector_test");
        ContractCatalogMatcher.InitializeContractContext(sheet, contract, "Latest");
        sheet.ContractContext.ActiveBaseVersionId = "2025-04";
        sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
        sheet.ContractContext.RiderStates["rider_non_covered"] = RiderSubscriptionState.Subscribed;
        sheet.ContractContext.RiderStates["rider_couple"] = RiderSubscriptionState.NotSubscribed;
        sheet.ContractContext.RiderStates["rider_family"] = RiderSubscriptionState.NotSubscribed;
        sheet.ContractContext.RiderStates["rider_family_ext"] = RiderSubscriptionState.NotSubscribed;
        sheet.ContractContext.RiderStates["rider_nhis_non_subscriber"] = RiderSubscriptionState.NotSubscribed;

        var tags = new[] { "입원", "부대비진료비용", "계약특칙", "급여", "비급여", "상해", "상급병실" };
        var activation = engine.Activate(
            contract,
            v25,
            sheet,
            templates.NormalizationRules.Scoring,
            new EngineSettings
            {
                MaxActiveClauses = 24,
                MaxActiveClausesCharBudget = 16000,
                EnableBucketedSlotSelection = true,
                MaxActivatedClausesHardCap = 48
            },
            tags,
            tags,
            templates,
            confirmedMatchedTerms: new[] { "전동킥보드", "제증명료", "1인실" });

        var settings = new InterFacerSettings
        {
            Engine = new EngineSettings
            {
                EnableExplorationOutlineMode = true,
                ExplorationOutlinePreviewChars = 100
            }
        };
        var promptProvider = new FilePromptProvider(_resolver);
        var composer = new PromptBlockComposer(promptProvider, settings);

        // 1) AskQuestion(탐색 턴): FocusClauses + 경량 목차([EXPLORATION_CLAUSE_INDEX])로 분리되어 브리핑보다 훨씬 짧음
        var askDirective = new TurnDirective
        {
            ActionMode = TurnActionMode.AskQuestion,
            ActiveClauses = activation.ActiveClauses
        };
        var askMessages = composer.BuildStage2Messages(sheet, contract, templates, askDirective, Array.Empty<string>(), "전동킥보드 사고 1인실 입원");
        var askUserPrompt = askMessages[^1].Content;
        Assert.Contains("[EXPLORATION_FOCUS_CLAUSES]", askUserPrompt);
        Assert.Contains("[EXPLORATION_CLAUSE_INDEX]", askUserPrompt);
        Assert.DoesNotContain("[SOURCE_CLAUSES: COVERAGE_AND_LIMIT]", askUserPrompt);

        // 2) FinalBriefing(최종 브리핑 턴): 3개 원문 섹션([1-A], [1-B], [1-C])으로 물리적 분리 + 전문 포함
        var briefDirective = new TurnDirective
        {
            ActionMode = TurnActionMode.FinalBriefing,
            ActiveClauses = activation.ActiveClauses
        };
        var briefMessages = composer.BuildStage2Messages(sheet, contract, templates, briefDirective, Array.Empty<string>(), "전동킥보드 사고 1인실 입원");
        var briefUserPrompt = briefMessages[^1].Content;
        Assert.Contains("[SOURCE_CLAUSES: COVERAGE_AND_LIMIT]", briefUserPrompt);
        Assert.Contains("[SOURCE_CLAUSES: EXCLUSION_AND_PROVISO]", briefUserPrompt);
        Assert.Contains("[SOURCE_CLAUSES: PROCEDURE_AND_SPECIAL]", briefUserPrompt);
        Assert.Contains("base::art13", briefUserPrompt);
        Assert.True(askUserPrompt.Length < briefUserPrompt.Length,
            $"Expected AskQuestion prompt ({askUserPrompt.Length}) to be shorter than FinalBriefing prompt ({briefUserPrompt.Length})");
    }

    [Fact]
    public void RequestedClauseIds_ProtectedByClauseActivationEngine_AndPromotedToFocusClauses()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var templates = repo.GetDomainTemplates("insurance")!;
        var v25 = contract.VersionsById["2025-04"];
        var engine = new ClauseActivationEngine();

        var sheet = ConsultationSheet.CreateNew("sess_req_clause");
        ContractCatalogMatcher.InitializeContractContext(sheet, contract, "Latest");
        sheet.ContractContext.ActiveBaseVersionId = "2025-04";
        sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;
        sheet.RequestedClauseIds.Add("base::art33");

        // 태그에 계약특칙/한도공제연장이 없더라도 Stage 2가 목차에서 명시 요청한 base::art33은 최우선 보호 + FocusClauses 승격
        var activation = engine.Activate(
            contract,
            v25,
            sheet,
            templates.NormalizationRules.Scoring,
            new EngineSettings { MaxActiveClauses = 6, MaxActivatedClausesHardCap = 12 },
            new[] { "상해", "급여" },
            new[] { "상해", "급여" },
            templates);

        Assert.Contains(activation.ActiveClauses, c => c.Clause.ClauseId == "base::art33" && c.IsStickyPinned);

        var proj = ClauseContextProjector.BuildExplorationProjection(
            sheet,
            new TurnDirective { ActionMode = TurnActionMode.AskQuestion, ActiveClauses = activation.ActiveClauses },
            Array.Empty<string>(),
            100);
        Assert.Contains(proj.FocusClauses, c => c.Clause.ClauseId == "base::art33");
    }

    [Fact]
    public void VersionSwitch_5thTo4th_ResetsStaleProvisoAndExclusionMarkers_PreventingB11CarryOver()
    {
        var repo = new JsonPolicyRepository(
            new StorageSettings
            {
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            _resolver);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var templates = repo.GetDomainTemplates("insurance")!;
        var v21 = contract.VersionsById["2021-07"];
        var engine = new ClauseActivationEngine();
        var composer = new SheetComposer();

        var sheet = ConsultationSheet.CreateNew("sess_b11_switch");
        ContractCatalogMatcher.InitializeContractContext(sheet, contract, "Latest");
        sheet.ContractContext.ActiveBaseVersionId = "2026-05";
        sheet.ContractContext.VersionResolutionState = VersionResolutionState.Ambiguous;
        sheet.ActivatedTags.AddRange(new[] { "임신출산불임", "입원", "급여", "질병" });
        sheet.Fields.Add(new SheetField
        {
            FieldId = "field_specific_disease_kcd_exception",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "진단코드 O82 (제왕절개분만)",
            TriggersExclusion = true,
            TriggeredExclusionClauseIds = new List<string> { "base::art4-disease-2-3" }
        });
        // 5세대에서 생성되었던 280일 예외 단서 항목
        sheet.Fields.Add(new SheetField
        {
            FieldId = "proviso::base::art4-disease-2-3",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "분만예정일 2027-04-20, 280일 경과 충족"
        });
        sheet.ShortCircuitBlockedByProviso = true;

        // 4세대(2021-07)로 버전 전환 시 구버전 proviso::* 제거 및 버전 종속 마커 초기화
        var removedCount = TurnOrchestrator.ResetVersionBoundSheetState(sheet);
        sheet.ContractContext.ActiveBaseVersionId = "2021-07";
        sheet.ContractContext.VersionResolutionState = VersionResolutionState.Resolved;

        Assert.Equal(1, removedCount);
        Assert.DoesNotContain(sheet.Fields, f => f.FieldId.StartsWith("proviso::", StringComparison.Ordinal));
        Assert.False(sheet.Fields.Single(f => f.FieldId == "field_specific_disease_kcd_exception").TriggersExclusion);
        Assert.False(sheet.ShortCircuitBlockedByProviso);

        // 4세대(2021-07)에서는 base::art4-disease-2-3에 280일 예외 단서가 없으므로 proviso::*가 재생성되지 않아야 함
        var activation = engine.Activate(
            contract,
            v21,
            sheet,
            templates.NormalizationRules.Scoring,
            new EngineSettings { MaxActiveClauses = 24, MaxActiveClausesCharBudget = 16000 },
            new[] { "임신출산불임", "입원", "급여", "질병" },
            new[] { "임신출산불임", "입원", "급여", "질병" },
            templates);

        var newProvisos = composer.ComposeProvisoFields(sheet, activation.ActiveClauses, templates);
        Assert.DoesNotContain("proviso::base::art4-disease-2-3", newProvisos);
        Assert.DoesNotContain(sheet.Fields, f => f.FieldId == "proviso::base::art4-disease-2-3");
    }

    private sealed class SimpleScriptedLlm : ILlmClient
    {
        private readonly Func<LlmCompletionRequest, object> _handler;

        public SimpleScriptedLlm(Func<LlmCompletionRequest, object> handler) => _handler = handler;

        public Task<LlmCompletionResult> CompleteAsync(LlmCompletionRequest request, CancellationToken ct = default)
        {
            var payload = _handler(request);
            var json = JsonSerializer.Serialize(payload);
            return Task.FromResult(new LlmCompletionResult { RawContent = json, CleanedContent = json });
        }

        public Task<(TResponse Parsed, LlmCompletionResult Raw)> CompleteStructuredAsync<TResponse>(
            LlmCompletionRequest request,
            Func<TResponse, string?>? customValidator = null,
            CancellationToken ct = default)
        {
            var payload = _handler(request);
            var json = JsonSerializer.Serialize(payload);
            var typed = (TResponse)payload;
            return Task.FromResult((typed, new LlmCompletionResult { RawContent = json, CleanedContent = json }));
        }
    }
}
