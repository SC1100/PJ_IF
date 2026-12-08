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
