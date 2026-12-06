using System.Text.Json;
using System.Text.Json.Serialization;
using InterFacer.Core.Engine;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;
using InterFacer.Infrastructure.Storage.Json;
using Xunit;

namespace InterFacer.Core.Tests;

public sealed class DeterministicRuleEngineTests
{
    private readonly WorkspacePathResolver _resolver = new();
    private readonly JsonPolicyRepository _repo;
    private readonly ContractPolicyPackage _kbContract;
    private readonly PolicyVersionPackage _kbVersion;
    private readonly DomainMasterTemplates _insuranceTemplates;

    public DeterministicRuleEngineTests()
    {
        _repo = new JsonPolicyRepository(new StorageSettings(), _resolver);
        _kbContract = _repo.GetContract("kb_insurer::kb_personal_silson")!;
        _kbVersion = _repo.ResolveVersion("kb_insurer::kb_personal_silson")!;
        _insuranceTemplates = _repo.GetDomainTemplates("insurance");
    }

    [Fact]
    public void RealGoldenQueries_All13Cases_PassRecallSheetCompositionIssueFlaggingAndLogicalOrdering()
    {
        var goldenPath = _resolver.ResolvePath("compiler/sources/golden_queries_kb_silson.json");
        var suite = JsonSerializer.Deserialize<GoldenSuiteDto>(
            File.ReadAllText(goldenPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        Assert.Equal(20, suite.Queries.Count);

        var matcher = new KeywordTagMatcher(_kbContract.ActiveMenu);
        var activationEngine = new ClauseActivationEngine();
        var sheetComposer = new SheetComposer();
        var scanner = new VersionAndRiderScanner();
        var evaluator = new SheetRuleEvaluator();
        var engineSettings = new EngineSettings
        {
            MaxActiveClauses = suite.MaxActiveClauses > 0 ? suite.MaxActiveClauses : 8,
            MaxActivatedClausesHardCap = 0 // 순수 합집합 검증
        };

        foreach (var query in suite.Queries)
        {
            var sheet = ConsultationSheet.CreateNew($"sess_{query.CaseId}");
            ContractCatalogMatcher.InitializeContractContext(sheet, _kbContract);

            var lexicalTags = matcher.MatchUtterance(query.UserUtterance);
            var activation = activationEngine.Activate(
                _kbContract,
                _kbVersion,
                sheet,
                _insuranceTemplates.NormalizationRules.Scoring,
                engineSettings,
                lexicalTags,
                query.SimulatedStage1SemanticTags);

            var composeResult = sheetComposer.Compose(sheet, activation.ActiveClauses, _insuranceTemplates);
            var scanResult = scanner.Scan(_kbContract, sheet, activation.ActiveClauses, engineSettings);
            var directive = evaluator.Evaluate(sheet, activation.ActiveClauses, scanResult, _insuranceTemplates, engineSettings);

            // 1) 금지 태그 오작동 없음
            foreach (var forbidden in query.ExpectedForbiddenTags)
            {
                Assert.DoesNotContain(forbidden, activation.CumulativeTags);
            }

            // 2) 기대 조항 100% 활성화
            var activeIds = activation.ActiveClauses.Select(c => c.Clause.ClauseId).ToHashSet(StringComparer.Ordinal);
            foreach (var expectedClauseId in query.ExpectedClauseIds)
            {
                Assert.True(
                    activeIds.Contains(expectedClauseId),
                    $"[{query.CaseId}] 기대 조항 미활성화: {expectedClauseId} (활성: {string.Join(", ", activeIds)})");
            }

            // 3) 논리 순서 정렬 확인 (Definition(0) <= Coverage(1) <= Limit(2) <= Exclusion(3))
            for (var i = 1; i < activation.ActiveClauses.Count; i++)
            {
                Assert.True(
                    activation.ActiveClauses[i - 1].LogicalOrderRank <= activation.ActiveClauses[i].LogicalOrderRank,
                    $"[{query.CaseId}] 논리 순서 위반");
            }

            // 4) 최소 상담 시트 항목 정상 조립
            Assert.NotEmpty(composeResult.TotalRequiredFieldIds);
            Assert.NotEmpty(sheet.Fields);

            // 5) 기대 실무 쟁점 무질문 자동 포착 확인
            var flaggedIssueIds = sheet.DetectedIssues.Select(i => i.IssueId).ToHashSet(StringComparer.Ordinal);
            foreach (var expectedIssue in query.ExpectedIssuePatternIds)
            {
                Assert.Contains(expectedIssue, flaggedIssueIds);
            }

            Assert.Equal(TurnActionMode.AskQuestion, directive.ActionMode);
        }
    }

    [Fact]
    public void ActiveMenuWhitelistGuard_DropsFabricatedAndPrunedTags_AndRendersCompactPromptMenu()
    {
        var (allowed, dropped) = ActiveMenuWhitelistGuard.FilterAllowedTags(
            new[] { "약제투여", "치아보철임플란트", "자의적신규태그", "비급여", "약제투여" },
            _kbContract.ActiveMenu);

        Assert.Equal(new[] { "약제투여", "비급여" }, allowed);
        Assert.Equal(new[] { "치아보철임플란트", "자의적신규태그" }, dropped);

        var renderedMenu = ActiveMenuWhitelistGuard.RenderCompactPromptMenuJson(_kbContract.ActiveMenu);
        Assert.Contains("약제투여", renderedMenu, StringComparison.Ordinal);
        Assert.DoesNotContain("matcherTerms", renderedMenu, StringComparison.Ordinal);
        Assert.DoesNotContain("codePatterns", renderedMenu, StringComparison.Ordinal);
    }

    [Fact]
    public void ClauseActivationEngine_Q1_RetainsStickyPinnedFilledClauses_AndAutoClosesNotSubscribedRiderFields()
    {
        var matcher = new KeywordTagMatcher(_kbContract.ActiveMenu);
        var activationEngine = new ClauseActivationEngine();
        var sheetComposer = new SheetComposer();
        var engineSettings = new EngineSettings { MaxActiveClauses = 8, MaxActivatedClausesHardCap = 16 };

        var sheet = ConsultationSheet.CreateNew("sess_q1");
        ContractCatalogMatcher.InitializeContractContext(sheet, _kbContract);

        // Turn 1: 암 환자 영양수액 비급여 발화
        var turn1Lex = matcher.MatchUtterance("암 환자이고 병원에서 치료 중 비급여로 영양수액을 맞았어요.");
        var turn1Act = activationEngine.Activate(
            _kbContract, _kbVersion, sheet, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings, turn1Lex, new[] { "질병" });
        sheetComposer.Compose(sheet, turn1Act.ActiveClauses, _insuranceTemplates);

        // 영양수액 항목을 Filled로 마감 (FinalBriefing 시점까지 원문 Sticky 보호되어야 함)
        var medField = sheet.Fields.Single(f => f.FieldId == "field_medication_injection_purpose");
        medField.Status = SheetFieldStatus.Filled;
        medField.RecordedContent = "암 치료 보조 목적 비타민 영양수액";

        // Turn 2: 짧은 응답("네") — 신규 태그가 없어도 누적 태그 + Filled 항목 Sticky Pin으로 조항 유지
        var turn2Act = activationEngine.Activate(
            _kbContract, _kbVersion, sheet, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings, Array.Empty<string>(), Array.Empty<string>());

        var nutrientClause = turn2Act.ActiveClauses.FirstOrDefault(c => c.Clause.ClauseId == "rider_severe::art4-disease-3-2");
        Assert.NotNull(nutrientClause);
        Assert.True(nutrientClause!.IsStickyPinned);

        // Turn 3: 사용자가 'rider_severe_non_covered' 특약 미가입(NotSubscribed) 확정
        sheet.ContractContext.RiderStates["rider_severe_non_covered"] = RiderSubscriptionState.NotSubscribed;

        // base 조항과 공유되는 Pending 항목(field_admission_stay_details)에 base 출처를 연결
        var existingAdmissionField = sheet.Fields.FirstOrDefault(f => f.FieldId == "field_admission_stay_details");
        if (existingAdmissionField is not null)
        {
            existingAdmissionField.SourceClauseIds.Add("base::att1-admission");
        }
        else
        {
            sheet.Fields.Add(new SheetField
            {
                FieldId = "field_admission_stay_details",
                Title = "입원 체류 시간·치료 경위 및 병실 등급",
                SourceClauseIds = new List<string> { "base::att1-admission" },
                Status = SheetFieldStatus.Pending
            });
        }

        var turn3Act = activationEngine.Activate(
            _kbContract, _kbVersion, sheet, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings, new[] { "입원" }, Array.Empty<string>());

        // NotSubscribed 특약 조항은 Sticky Pin/Linked보다 최우선 제외
        Assert.DoesNotContain(turn3Act.ActiveClauses, c => c.Clause.ScopeId == "rider_severe_non_covered");
        Assert.NotEmpty(turn3Act.ExcludedByNotSubscribedClauseIds);

        // rider_severe에만 독점 연결된 Pending 항목(field_severe_disease_status)은 자동 NotApplicable 마감
        var severeField = sheet.Fields.Single(f => f.FieldId == "field_severe_disease_status");
        Assert.Equal(SheetFieldStatus.NotApplicable, severeField.Status);
        Assert.Contains("field_severe_disease_status", turn3Act.AutoClosedPendingFieldIds);

        // base와 연결된 Pending 항목은 그대로 유지
        var admissionField = sheet.Fields.Single(f => f.FieldId == "field_admission_stay_details");
        Assert.Equal(SheetFieldStatus.Pending, admissionField.Status);
    }

    [Fact]
    public void SheetRuleEvaluator_Q2_GuardsProviso_AndDifferentiatesEncounterWideVsItemSpecificCompositeClaims()
    {
        var matcher = new KeywordTagMatcher(_kbContract.ActiveMenu);
        var activationEngine = new ClauseActivationEngine();
        var sheetComposer = new SheetComposer();
        var scanner = new VersionAndRiderScanner();
        var evaluator = new SheetRuleEvaluator();
        var engineSettings = new EngineSettings { MaxActiveClauses = 8, EnableLazyRiderResolution = false };

        // Case A: ConditionalWithException 단서 보호 (GQ-01 영양수액 4-disease-3-2)
        var sheetProviso = ConsultationSheet.CreateNew("sess_proviso");
        ContractCatalogMatcher.InitializeContractContext(sheetProviso, _kbContract);
        var actProviso = activationEngine.Activate(
            _kbContract, _kbVersion, sheetProviso, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings, matcher.MatchUtterance("암 환자인데 비급여 영양수액을 맞았어요"), new[] { "질병" });
        sheetComposer.Compose(sheetProviso, actProviso.ActiveClauses, _insuranceTemplates);

        var dirProviso = evaluator.Evaluate(
            sheetProviso,
            actProviso.ActiveClauses,
            scanner.Scan(_kbContract, sheetProviso, actProviso.ActiveClauses, engineSettings),
            _insuranceTemplates,
            engineSettings,
            new SheetEvaluationInput
            {
                ExcludesEntireGoal = true,
                FieldUpdates = new[]
                {
                    new SheetFieldUpdateInput
                    {
                        FieldId = "field_medication_injection_purpose",
                        Status = SheetFieldStatus.Filled,
                        RecordedContent = "영양수액 투여",
                        TriggersExclusion = true,
                        TriggeredExclusionClauseIds = new[] { "rider_severe::art4-disease-3-2" }
                    }
                }
            });

        Assert.False(dirProviso.ShortCircuitExcluded);
        Assert.True(dirProviso.ShortCircuitBlockedByProviso);
        Assert.Equal(TurnActionMode.AskQuestion, dirProviso.ActionMode);

        // Case B: StrictShortCircuit + EncounterWide (GQ-10 해외병원 4-disease-3-8) + Unknown 헛수고 방지
        var sheetEncounter = ConsultationSheet.CreateNew("sess_encounter");
        ContractCatalogMatcher.InitializeContractContext(sheetEncounter, _kbContract);
        var actEncounter = activationEngine.Activate(
            _kbContract, _kbVersion, sheetEncounter, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings, matcher.MatchUtterance("해외병원에서 암 치료 비급여 받았는데 청구 되나요?"), Array.Empty<string>());
        sheetComposer.Compose(sheetEncounter, actEncounter.ActiveClauses, _insuranceTemplates);

        var dirEncounter = evaluator.Evaluate(
            sheetEncounter,
            actEncounter.ActiveClauses,
            scanner.Scan(_kbContract, sheetEncounter, actEncounter.ActiveClauses, engineSettings),
            _insuranceTemplates,
            engineSettings,
            new SheetEvaluationInput
            {
                ExcludesEntireGoal = true,
                FieldUpdates = new[]
                {
                    new SheetFieldUpdateInput
                    {
                        FieldId = "field_other_insurance_and_overseas",
                        Status = SheetFieldStatus.Filled,
                        RecordedContent = "미국 현지 해외병원에서 진료받음",
                        TriggersExclusion = true,
                        TriggeredExclusionClauseIds = new[] { "rider_severe::art4-disease-3-8" }
                    },
                    new SheetFieldUpdateInput
                    {
                        FieldId = "field_cost_category",
                        Status = SheetFieldStatus.Unknown,
                        RecordedContent = "영수증 미소지"
                    }
                }
            });

        Assert.True(dirEncounter.ShortCircuitExcluded);
        Assert.Equal(TurnActionMode.FinalBriefing, dirEncounter.ActionMode);
        Assert.Empty(dirEncounter.DecisiveUnknownFieldIds); // 확정 결격 시 Unknown 헛수고 확인 요청 생략
        Assert.Contains("rider_severe::art4-disease-3-8", dirEncounter.ShortCircuitClauseIds);

        // Case C: StrictShortCircuit + ItemSpecific (간병비 4-disease-3-5)
        // C-1) 복합 청구(입원 치료비 + 간병비, ExcludesEntireGoal == false) -> 단락 종료 차단!
        var sheetComposite = ConsultationSheet.CreateNew("sess_composite");
        ContractCatalogMatcher.InitializeContractContext(sheetComposite, _kbContract);
        var actComposite = activationEngine.Activate(
            _kbContract, _kbVersion, sheetComposite, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings, matcher.MatchUtterance("암 입원 치료비랑 간병인 비용 둘 다 청구 되나요?"), new[] { "비급여" });
        sheetComposer.Compose(sheetComposite, actComposite.ActiveClauses, _insuranceTemplates);

        var dirComposite = evaluator.Evaluate(
            sheetComposite,
            actComposite.ActiveClauses,
            scanner.Scan(_kbContract, sheetComposite, actComposite.ActiveClauses, engineSettings),
            _insuranceTemplates,
            engineSettings,
            new SheetEvaluationInput
            {
                ExcludesEntireGoal = false,
                FieldUpdates = new[]
                {
                    new SheetFieldUpdateInput
                    {
                        FieldId = "field_non_medical_incidental_costs",
                        Status = SheetFieldStatus.Filled,
                        RecordedContent = "입원 기간 간병인 비용 발생",
                        TriggersExclusion = true,
                        TriggeredExclusionClauseIds = new[] { "rider_severe::art4-disease-3-5" }
                    }
                }
            });

        Assert.False(dirComposite.ShortCircuitExcluded);
        Assert.Equal(TurnActionMode.AskQuestion, dirComposite.ActionMode);

        // C-2) 단독 청구(간병비·서류비만 문의, ExcludesEntireGoal == true) -> 즉시 단락 종료 허용!
        var dirSolo = evaluator.Evaluate(
            sheetComposite,
            actComposite.ActiveClauses,
            scanner.Scan(_kbContract, sheetComposite, actComposite.ActiveClauses, engineSettings),
            _insuranceTemplates,
            engineSettings,
            new SheetEvaluationInput
            {
                ExcludesEntireGoal = true
            });

        Assert.True(dirSolo.ShortCircuitExcluded);
        Assert.Equal(TurnActionMode.FinalBriefing, dirSolo.ActionMode);
    }

    [Fact]
    public void VersionAndRiderScanner_Q3_TriggersLazilyOnlyOnDiffOverlapOrSubstantiveRiderClauses()
    {
        var scanner = new VersionAndRiderScanner();
        var engineSettings = new EngineSettings
        {
            EnableLazyVersionResolution = true,
            EnableLazyRiderResolution = true
        };

        // 1) 다중 버전 가상 상품에 Diff 인덱스 구성
        var diffVersion = new PolicyVersionPackage
        {
            VersionInfo = new PolicyVersionEntry { VersionId = "2026-05", EffectiveFrom = "2026-05-20", PreviousVersionId = "2021-07" },
            ClausesDocument = _kbVersion.ClausesDocument,
            MetadataDocument = new PolicyMetadataDocument
            {
                VersionId = "2026-05",
                ClauseBookmarks = _kbVersion.MetadataDocument.ClauseBookmarks,
                DiffFromPrevious = new List<VersionDiffEntry>
                {
                    new()
                    {
                        DiffId = "diff_202605_manual_therapy",
                        ChangedClauseIds = new List<string> { "rider_severe::art2-musculo" },
                        AffectedTags = new List<string> { "도수충격파증식" },
                        BoundaryDate = "2026-05-20",
                        PreviousVersionId = "2021-07",
                        Summary = "도수치료 비급여 한도 개정"
                    }
                }
            },
            ClausesById = _kbVersion.ClausesById,
            BookmarksById = _kbVersion.BookmarksById
        };

        var multiVersionContract = new ContractPolicyPackage
        {
            ContractGroupId = _kbContract.ContractGroupId,
            DomainId = _kbContract.DomainId,
            PackageDirectory = _kbContract.PackageDirectory,
            Manifest = new ProductManifestDocument
            {
                ContractGroupId = _kbContract.ContractGroupId,
                DomainId = _kbContract.DomainId,
                DisplayName = _kbContract.Manifest.DisplayName,
                Scopes = _kbContract.Manifest.Scopes,
                Versions = new List<PolicyVersionEntry>
                {
                    new() { VersionId = "2021-07", EffectiveFrom = "2021-07-01", EffectiveTo = "2026-05-19" },
                    new() { VersionId = "2026-05", EffectiveFrom = "2026-05-20", PreviousVersionId = "2021-07" }
                }
            },
            ActiveMenu = _kbContract.ActiveMenu,
            ScopesById = _kbContract.ScopesById,
            VersionsById = new Dictionary<string, PolicyVersionPackage> { ["2026-05"] = diffVersion },
            VersionDiffIndex = PolicyIndexBuilder.BuildVersionDiffIndex(new[] { diffVersion })
        };

        var sheet = ConsultationSheet.CreateNew("sess_lazy");
        ContractCatalogMatcher.InitializeContractContext(sheet, multiVersionContract);
        Assert.Equal(VersionResolutionState.Unresolved, sheet.ContractContext.VersionResolutionState);

        // 2) 선택특약의 단순 Definition 조항만 ON + Diff 무관 태그 -> 둘 다 false (묻지 않음!)
        sheet.ActivatedTags = new List<string> { "입원" };
        var defOnlyClause = new ActiveClauseContext
        {
            Clause = _kbVersion.ClausesById["rider_severe::art2-severe-disease"],
            Bookmark = _kbVersion.BookmarksById["rider_severe::art2-severe-disease"]
        };

        var scanDefOnly = scanner.Scan(multiVersionContract, sheet, new[] { defOnlyClause }, engineSettings);
        Assert.False(scanDefOnly.RequireVersionResolution);
        Assert.False(scanDefOnly.RequireRiderResolution);

        // 3) Diff 충돌 태그 + 선택특약 실질 Coverage 조항 ON -> 둘 다 true (시트 가상 필드 오염 0)
        sheet.ActivatedTags = new List<string> { "도수충격파증식" };
        var covClause = new ActiveClauseContext
        {
            Clause = _kbVersion.ClausesById["rider_severe::art3-disease-1"],
            Bookmark = _kbVersion.BookmarksById["rider_severe::art3-disease-1"]
        };

        var scanConflict = scanner.Scan(multiVersionContract, sheet, new[] { covClause }, engineSettings);
        Assert.True(scanConflict.RequireVersionResolution);
        Assert.Equal(new[] { "2026-05-20" }, scanConflict.PendingBoundaryDates);
        Assert.True(scanConflict.RequireRiderResolution);
        Assert.Equal(new[] { "rider_severe_non_covered" }, scanConflict.PendingRiderScopeIds);
        Assert.Empty(sheet.Fields); // Q3 안 A: 가상 시스템 필드 삽입 없음
    }

    [Fact]
    public void SheetRuleEvaluator_Q5_ConflictTakesPriorityOverShortCircuit_AndPreservesOriginalContentUntilResolved()
    {
        var evaluator = new SheetRuleEvaluator();
        var engineSettings = new EngineSettings { EnableShortCircuitExclusion = true };
        var emptyScan = new VersionAndRiderScanResult();

        var foreignClause = new ActiveClauseContext
        {
            Clause = _kbVersion.ClausesById["rider_severe::art4-disease-3-8"],
            Bookmark = _kbVersion.BookmarksById["rider_severe::art4-disease-3-8"]
        };

        var sheet = ConsultationSheet.CreateNew("sess_conflict");
        sheet.Fields.Add(new SheetField
        {
            FieldId = "field_other_insurance_and_overseas",
            Title = "방문 의료기관 성격",
            SourceClauseIds = new List<string> { "rider_severe::art4-disease-3-8" },
            Status = SheetFieldStatus.Filled,
            RecordedContent = "국내 대학병원에서 진료받음"
        });
        sheet.Fields.Add(new SheetField
        {
            FieldId = "field_cost_category",
            Title = "급여/비급여 구분",
            SourceClauseIds = new List<string> { "rider_severe::art3-disease-1" },
            Status = SheetFieldStatus.Unknown,
            RecordedContent = "영수증 미확인"
        });

        // 1) 기존 Filled에 대한 보충 갱신(Filled)은 수용
        evaluator.Evaluate(
            sheet,
            new[] { foreignClause },
            emptyScan,
            _insuranceTemplates,
            engineSettings,
            new SheetEvaluationInput
            {
                FieldUpdates = new[]
                {
                    new SheetFieldUpdateInput
                    {
                        FieldId = "field_other_insurance_and_overseas",
                        Status = SheetFieldStatus.Filled,
                        RecordedContent = "국내 서울 소재 대학병원 외래 진료"
                    }
                }
            });
        Assert.Equal("국내 서울 소재 대학병원 외래 진료", sheet.Fields[0].RecordedContent);

        // 2) Conflict 발생 + 동시에 ShortCircuit 시그널이 와도 Conflict가 최우선 (기존 RecordedContent 보존)
        var conflictDir = evaluator.Evaluate(
            sheet,
            new[] { foreignClause },
            emptyScan,
            _insuranceTemplates,
            engineSettings,
            new SheetEvaluationInput
            {
                ExcludesEntireGoal = true,
                FieldUpdates = new[]
                {
                    new SheetFieldUpdateInput
                    {
                        FieldId = "field_other_insurance_and_overseas",
                        Status = SheetFieldStatus.Conflict,
                        ConflictingContent = "사실 해외 출장 중 일본 병원에서 진료받음",
                        TriggersExclusion = true,
                        TriggeredExclusionClauseIds = new[] { "rider_severe::art4-disease-3-8" }
                    }
                }
            });

        Assert.Equal(TurnActionMode.ResolveConflict, conflictDir.ActionMode);
        Assert.False(conflictDir.ShortCircuitExcluded);
        Assert.Equal("국내 서울 소재 대학병원 외래 진료", sheet.Fields[0].RecordedContent);
        Assert.Equal("사실 해외 출장 중 일본 병원에서 진료받음", sheet.Fields[0].ConflictingContent);

        // 3) Conflict 해소 -> Filled 전환 시 ConflictingContent 초기화 + 전 항목 종료 상태로 FinalBriefing(DecisiveUnknown 포함)
        var resolvedDir = evaluator.Evaluate(
            sheet,
            new[] { foreignClause },
            emptyScan,
            _insuranceTemplates,
            engineSettings,
            new SheetEvaluationInput
            {
                ExcludesEntireGoal = false,
                FieldUpdates = new[]
                {
                    new SheetFieldUpdateInput
                    {
                        FieldId = "field_other_insurance_and_overseas",
                        Status = SheetFieldStatus.Filled,
                        RecordedContent = "국내 서울 소재 대학병원 외래 진료 확정",
                        TriggersExclusion = false
                    }
                }
            });

        Assert.Equal(TurnActionMode.FinalBriefing, resolvedDir.ActionMode);
        Assert.Null(sheet.Fields[0].ConflictingContent);
        Assert.False(resolvedDir.ShortCircuitExcluded);
        Assert.Equal(new[] { "field_cost_category" }, resolvedDir.DecisiveUnknownFieldIds);
    }

    [Fact]
    public void AlphaTestRegressions_ReversibleRiderPrerequisites_FunnelStickyPin_AndClosedFieldIssueCleanup()
    {
        var matcher = new KeywordTagMatcher(_kbContract.ActiveMenu);
        var activationEngine = new ClauseActivationEngine();
        var sheetComposer = new SheetComposer();
        var scanner = new VersionAndRiderScanner();
        var evaluator = new SheetRuleEvaluator();
        var engineSettings = new EngineSettings
        {
            MaxActiveClauses = 24,
            MaxActivatedClausesHardCap = 48,
            EnableLazyRiderResolution = true
        };

        var sheet = ConsultationSheet.CreateNew("sess_alpha_reversible");
        ContractCatalogMatcher.InitializeContractContext(sheet, _kbContract);

        // 1) 목디스크 입원 + 온열 물리치료 초반 진입: 수술/보조기 같은 미언급 Layer 1 항목(field_surgical_functional_purpose)이 열리지 않아야 함
        var turn1Lex = matcher.MatchUtterance("목디스크 진단을 받고 입원해서 찜질 물리치료를 받았어");
        var turn1Act = activationEngine.Activate(
            _kbContract, _kbVersion, sheet, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings, turn1Lex, new[] { "질병", "입원", "재활물리치료", "비급여", "비중증" }, _insuranceTemplates);
        sheetComposer.Compose(sheet, turn1Act.ActiveClauses, _insuranceTemplates);

        Assert.DoesNotContain(sheet.Fields, f => f.FieldId == "field_surgical_functional_purpose");

        // 2) 일반 질환(목디스크) 확정 -> field_severe_disease_status = NotApplicable 마감 시
        //    rider_severe_non_covered는 일시 보류되되 RiderStates 원본(Unasked)은 보존되고, rider_non_severe_non_covered만 질문 대상이 됨
        SheetRuleEvaluator.ApplyFieldUpdates(sheet, new SheetEvaluationInput
        {
            FieldUpdates = new[]
            {
                new SheetFieldUpdateInput
                {
                    FieldId = "field_severe_disease_status",
                    Status = SheetFieldStatus.NotApplicable,
                    RecordedContent = "목디스크 일반 질환으로 산정특례 대상 아님"
                },
                new SheetFieldUpdateInput
                {
                    FieldId = "field_cost_category",
                    Status = SheetFieldStatus.Filled,
                    RecordedContent = "비급여 항목 발생"
                }
            }
        });

        var turn2Act = activationEngine.Activate(
            _kbContract, _kbVersion, sheet, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings, Array.Empty<string>(), Array.Empty<string>(), _insuranceTemplates);
        var turn2Scan = scanner.Scan(_kbContract, sheet, turn2Act.ActiveClauses, engineSettings);
        evaluator.Evaluate(sheet, turn2Act.ActiveClauses, turn2Scan, _insuranceTemplates, engineSettings);

        Assert.DoesNotContain(turn2Act.ActiveClauses, c => c.Clause.ScopeId == "rider_severe_non_covered");
        Assert.Equal(new[] { "rider_non_severe_non_covered" }, turn2Scan.PendingRiderScopeIds);
        Assert.Equal(RiderSubscriptionState.Unasked, sheet.ContractContext.RiderStates["rider_severe_non_covered"]);
        Assert.DoesNotContain(sheet.DetectedIssues, i => i.IssueId == "issue_severe_disease_causality");

        // 범용 공유 항목(field_cost_category, excludeFromStickyPin=true) 때문에 모든 조항이 무차별 Pin 되지 않아야 함
        var costField = sheet.Fields.Single(f => f.FieldId == "field_cost_category");
        Assert.NotEmpty(costField.SourceClauseIds);

        // 3) 영수증 확인 결과 "급여 대상" 단독으로 정정된 경우 -> 비급여 특약 전체가 일시 보류되어 특약 질문이 0개가 됨
        SheetRuleEvaluator.ApplyFieldUpdates(sheet, new SheetEvaluationInput
        {
            FieldUpdates = new[]
            {
                new SheetFieldUpdateInput
                {
                    FieldId = "field_cost_category",
                    Status = SheetFieldStatus.Filled,
                    RecordedContent = "영수증 확인 결과 전액 급여 대상 항목임"
                },
                new SheetFieldUpdateInput
                {
                    FieldId = "field_admission_stay_details",
                    Status = SheetFieldStatus.NotApplicable,
                    RecordedContent = "입원 없이 2시간 수액 후 귀가"
                }
            }
        });

        var turn3Act = activationEngine.Activate(
            _kbContract, _kbVersion, sheet, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings, new[] { "급여" }, Array.Empty<string>(), _insuranceTemplates);
        var turn3Scan = scanner.Scan(_kbContract, sheet, turn3Act.ActiveClauses, engineSettings);
        evaluator.Evaluate(sheet, turn3Act.ActiveClauses, turn3Scan, _insuranceTemplates, engineSettings);

        Assert.False(turn3Scan.RequireRiderResolution);
        Assert.Empty(turn3Scan.PendingRiderScopeIds);
        // 입원이 NotApplicable로 닫히면 입원 적정성 쟁점(issue_voluntary_admission)도 자동 정리되어야 함
        Assert.DoesNotContain(sheet.DetectedIssues, i => i.IssueId == "issue_voluntary_admission");

        // 4) [번복·복구 검증] 뒤늦게 "영수증 뒷장에 비급여도 있고 사실 암 산정특례 합병증 치료였다"고 추가 발화 시
        //    보류되었던 rider_severe_non_covered와 rider_non_severe_non_covered가 즉시 복구되어야 함!
        SheetRuleEvaluator.ApplyFieldUpdates(sheet, new SheetEvaluationInput
        {
            FieldUpdates = new[]
            {
                new SheetFieldUpdateInput
                {
                    FieldId = "field_cost_category",
                    Status = SheetFieldStatus.Filled,
                    RecordedContent = "급여 대상 항목 외에 비급여 치료비도 함께 있음"
                }
            }
        });

        var turn4Act = activationEngine.Activate(
            _kbContract, _kbVersion, sheet, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings, new[] { "비급여", "산정특례중증" }, Array.Empty<string>(), _insuranceTemplates);
        var turn4Scan = scanner.Scan(_kbContract, sheet, turn4Act.ActiveClauses, engineSettings);

        Assert.Equal(SheetFieldStatus.Pending, sheet.Fields.Single(f => f.FieldId == "field_severe_disease_status").Status);
        Assert.Contains(turn4Act.ActiveClauses, c => c.Clause.ScopeId == "rider_severe_non_covered");
        Assert.Contains("rider_severe_non_covered", turn4Scan.PendingRiderScopeIds);
        Assert.Contains("rider_non_severe_non_covered", turn4Scan.PendingRiderScopeIds);
    }

    [Fact]
    public void PilotRound1Regressions_EmergencyLayer3_NotSubscribedBaseRouting_AndSubscribedDefinitionPreservation()
    {
        var matcher = new KeywordTagMatcher(_kbContract.ActiveMenu);
        var activationEngine = new ClauseActivationEngine();
        var sheetComposer = new SheetComposer();
        var evaluator = new SheetRuleEvaluator();
        var scanner = new VersionAndRiderScanner();
        var engineSettings = new EngineSettings
        {
            MaxActiveClauses = 24,
            MaxActivatedClausesHardCap = 48,
            EnableLazyRiderResolution = true
        };

        // 1) CC-01 + CC-03: 협심증 산정특례 대학병원 응급실 + 심장 MRI + 간병비 발화에서
        //    응급진료(Layer 3) 기반 rider_severe::art4-disease-3-9 및 issue_emergency_status가 확실히 활성화되고,
        //    주사 미언급 시 field_medication_injection_purpose는 조립되지 않아야 함.
        var erSheet = ConsultationSheet.CreateNew("sess_pilot_er");
        ContractCatalogMatcher.InitializeContractContext(erSheet, _kbContract);
        erSheet.ContractContext.RiderStates["rider_severe_non_covered"] = RiderSubscriptionState.Subscribed;
        erSheet.ContractContext.RiderStates["rider_non_severe_non_covered"] = RiderSubscriptionState.Subscribed;

        const string erUtterance = "KB개인실손 특약 다 있고요, 협심증 산정특례로 대학병원 응급실 가서 심장 MRI 찍고 병실 5시간 있었고 간병비랑 진단서 발급비도 냈어요.";
        var erAct = activationEngine.Activate(
            _kbContract, _kbVersion, erSheet, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings,
            matcher.MatchUtterance(erUtterance),
            new[] { "응급진료", "MRI영상", "산정특례중증", "비급여", "질병", "부대비진료비용" },
            _insuranceTemplates);
        sheetComposer.Compose(erSheet, erAct.ActiveClauses, _insuranceTemplates);
        evaluator.Evaluate(erSheet, erAct.ActiveClauses, scanner.Scan(_kbContract, erSheet, erAct.ActiveClauses, engineSettings), _insuranceTemplates, engineSettings);

        Assert.Contains(erAct.ActiveClauses, c => c.Clause.ClauseId == "rider_severe::art4-disease-3-9");
        Assert.Contains(erSheet.Fields, f => f.FieldId == "field_emergency_room_status");
        Assert.Contains(erSheet.Fields, f => f.FieldId == "field_non_medical_incidental_costs");
        Assert.DoesNotContain(erSheet.Fields, f => f.FieldId == "field_medication_injection_purpose");
        Assert.Contains(erSheet.DetectedIssues, i => i.IssueId == "issue_emergency_status");

        // 2) CC-04: 응급실 언급 없는 종합건강검진 내시경 질의에서 art4-mri-4-9 및 issue_emergency_status 미혼입 검증
        var checkupSheet = ConsultationSheet.CreateNew("sess_pilot_checkup");
        ContractCatalogMatcher.InitializeContractContext(checkupSheet, _kbContract);
        const string checkupUtterance = "KB개인실손 가입자인데 종합건강검진 내시경 중에 작은 혹이 보여서 떼어내고 조직검사했어요.";
        var checkupAct = activationEngine.Activate(
            _kbContract, _kbVersion, checkupSheet, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings,
            matcher.MatchUtterance(checkupUtterance),
            new[] { "예방검진목적", "외과처치", "검사촬영" },
            _insuranceTemplates);
        sheetComposer.Compose(checkupSheet, checkupAct.ActiveClauses, _insuranceTemplates);
        evaluator.Evaluate(checkupSheet, checkupAct.ActiveClauses, scanner.Scan(_kbContract, checkupSheet, checkupAct.ActiveClauses, engineSettings), _insuranceTemplates, engineSettings);

        Assert.DoesNotContain(checkupAct.ActiveClauses, c => c.Clause.ClauseId == "rider_non_severe::art4-mri-4-9");
        Assert.DoesNotContain(checkupSheet.Fields, f => f.FieldId == "field_emergency_room_status");
        Assert.DoesNotContain(checkupSheet.DetectedIssues, i => i.IssueId == "issue_emergency_status");

        // 3) RE-02 + RE-03: 특약2 미가입(NotSubscribed) + 특약1 가입(Subscribed) + 일반 허리 염좌(NotApplicable)일 때:
        //    - 구형 rider_non_severe TriggeredExclusionClauseIds 정리
        //    - 기본형 비급여 미보장 근거 조항(base::art4bis) 자동 활성화
        //    - 가입된 특약1의 비해당 근거 정의 조항(rider_severe::art2-severe-disease) 보존
        var riderSheet = ConsultationSheet.CreateNew("sess_pilot_riders");
        ContractCatalogMatcher.InitializeContractContext(riderSheet, _kbContract);
        riderSheet.ContractContext.RiderStates["rider_severe_non_covered"] = RiderSubscriptionState.Subscribed;
        riderSheet.ContractContext.RiderStates["rider_non_severe_non_covered"] = RiderSubscriptionState.NotSubscribed;
        riderSheet.ActivatedTags = new List<string> { "재활물리치료", "도수충격파증식", "통원", "상해", "급여", "비급여" };
        riderSheet.Fields.Add(new SheetField
        {
            FieldId = "field_severe_disease_status",
            Title = "산정특례 중증질환",
            Status = SheetFieldStatus.NotApplicable,
            RecordedContent = "허리 염좌는 일반 상병으로 산정특례 비해당"
        });
        riderSheet.Fields.Add(new SheetField
        {
            FieldId = "field_rehab_musculoskeletal",
            Title = "도수치료 내역",
            Status = SheetFieldStatus.Filled,
            RecordedContent = "비급여 도수치료 시행",
            TriggersExclusion = true,
            TriggeredExclusionClauseIds = new List<string> { "rider_non_severe::art4-injury-3-16" }
        });

        var riderAct = activationEngine.Activate(
            _kbContract, _kbVersion, riderSheet, _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings, Array.Empty<string>(), Array.Empty<string>(), _insuranceTemplates);

        var rehabField = riderSheet.Fields.Single(f => f.FieldId == "field_rehab_musculoskeletal");
        Assert.Empty(rehabField.TriggeredExclusionClauseIds);
        Assert.False(rehabField.TriggersExclusion);
        Assert.Contains(riderAct.ActiveClauses, c => c.Clause.ClauseId == "base::art4bis");
        Assert.Contains(riderAct.ActiveClauses, c => c.Clause.ClauseId == "rider_severe::art2-severe-disease");
        Assert.DoesNotContain(riderAct.ActiveClauses, c => c.Clause.ScopeId == "rider_non_severe_non_covered");
        Assert.DoesNotContain(riderAct.ActiveClauses, c => c.Clause.ScopeId == "rider_severe_non_covered" && c.Clause.ClauseRole == "Coverage");
    }

    [Fact]
    public void FactFirstAndSlotFocusRegressions_AxisPruning_SpecialistGates_ScopeFairTieBreak_UnknownBasePin_AndObesityFix()
    {
        var matcher = new KeywordTagMatcher(_kbContract.ActiveMenu);
        var activationEngine = new ClauseActivationEngine();
        var engineSettings = new EngineSettings
        {
            MaxActiveClauses = 24,
            MaxActivatedClausesHardCap = 48,
            EnableLazyRiderResolution = true
        };

        // 1) CC-06 + SlotFocusRules (Core-06 도쿄 손목 상해):
        //    - "치료비만"에서 '비만요실금' 오탐 0건
        //    - 단일 축('상해') 잠금 시 순수 '질병' 조항 및 미언급 '자기공명영상진단' 면책 조항 0건
        const string tokyoUtterance = "KB개인실손인데 도쿄 여행 중에 넘어져서 손목이 부러져 현지 병원에서 치료비만 80만원 냈어요.";
        var tokyoLex = matcher.MatchUtterance(tokyoUtterance);
        Assert.DoesNotContain("비만요실금", tokyoLex);

        var tokyoSheet = ConsultationSheet.CreateNew("sess_ff_core06");
        ContractCatalogMatcher.InitializeContractContext(tokyoSheet, _kbContract);
        var tokyoAct = activationEngine.Activate(
            _kbContract,
            _kbVersion,
            tokyoSheet,
            _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings,
            tokyoLex,
            new[] { "상해", "외래", "해외병원" },
            _insuranceTemplates);

        Assert.Contains(tokyoAct.ActiveClauses, c => c.Clause.ClauseId == "rider_non_severe::art4-injury-3-7");
        Assert.DoesNotContain(tokyoAct.ActiveClauses, c =>
            (c.Bookmark.TagLayers.Layer1.Contains("질병") || c.Bookmark.TagLayers.Layer2.Contains("질병")) &&
            !(c.Bookmark.TagLayers.Layer1.Contains("상해") || c.Bookmark.TagLayers.Layer2.Contains("상해")));
        Assert.DoesNotContain(tokyoAct.ActiveClauses, c =>
            string.Equals(c.Clause.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase) &&
            c.Clause.CoverageItem.Contains("자기공명영상진단", StringComparison.Ordinal));

        // 2) RE-05 (Core-09 간암 산정특례 제한적 의료기술):
        //    - 동점 구간 ScopeId 라운드로빈 + SlotFocusRules로 rider_severe::art4-disease-3-10-na-to-ra(다목) 확실히 활성화
        var cancerSheet = ConsultationSheet.CreateNew("sess_ff_core09");
        ContractCatalogMatcher.InitializeContractContext(cancerSheet, _kbContract);
        cancerSheet.ContractContext.RiderStates["rider_severe_non_covered"] = RiderSubscriptionState.Subscribed;
        cancerSheet.ContractContext.RiderStates["rider_non_severe_non_covered"] = RiderSubscriptionState.NotSubscribed;
        const string cancerUtterance = "간암 산정특례 등록된 상태에서 대학병원 외래로 제한적 의료기술 비급여 시술을 받으려고 해요.";
        var cancerAct = activationEngine.Activate(
            _kbContract,
            _kbVersion,
            cancerSheet,
            _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings,
            matcher.MatchUtterance(cancerUtterance),
            new[] { "질병", "외래", "비급여", "산정특례중증", "신의료임상" },
            _insuranceTemplates);

        Assert.Contains(cancerAct.ActiveClauses, c => c.Clause.ClauseId == "rider_severe::art4-disease-3-10-na-to-ra");
        // CC-05: parentLeadText의 '맞지 않게 사용된' 조건부 전제 반영 -> ConditionalWithException 검증
        var limitedTechClause = cancerAct.ActiveClauses.Single(c => c.Clause.ClauseId == "rider_severe::art4-disease-3-10-na-to-ra");
        Assert.Equal(ExclusionModes.ConditionalWithException, limitedTechClause.Bookmark.ExclusionMode);

        // CD-09: ResponseGuardrail 결정론적 LaTeX 정제(JSON \r 깨짐 포함) 검증
        var sanitized = ResponseGuardrail.SanitizeLatexArtifacts(
            "가입된 경우 $\\rightarrow$ 청구 가능 / 미가입된 경우 $\rightarrow$ 보상 제외 / 1회 $50\\%$ 한도 (비용 $100)");
        Assert.DoesNotContain("\\rightarrow", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", sanitized, StringComparison.Ordinal);
        Assert.Contains("가입된 경우 → 청구 가능", sanitized, StringComparison.Ordinal);
        Assert.Contains("미가입된 경우 → 보상 제외", sanitized, StringComparison.Ordinal);
        Assert.Contains("50%", sanitized, StringComparison.Ordinal);
        Assert.Contains("$100", sanitized, StringComparison.Ordinal);

        // 3) RE-04 (Core-10 특약2 Unknown 시 base::art4bis 자동 보호):
        var unknownRiderSheet = ConsultationSheet.CreateNew("sess_ff_core10");
        ContractCatalogMatcher.InitializeContractContext(unknownRiderSheet, _kbContract);
        unknownRiderSheet.ContractContext.RiderStates["rider_non_severe_non_covered"] = RiderSubscriptionState.Unknown;
        unknownRiderSheet.Fields.Add(new SheetField
        {
            FieldId = "field_severe_disease_status",
            Title = "산정특례 중증질환",
            Status = SheetFieldStatus.NotApplicable,
            RecordedContent = "일반 산재 어깨 부상으로 산정특례 아님"
        });
        var unknownRiderAct = activationEngine.Activate(
            _kbContract,
            _kbVersion,
            unknownRiderSheet,
            _insuranceTemplates.NormalizationRules.Scoring,
            engineSettings,
            new[] { "상해", "산재자보", "MRI영상", "급여", "비급여" },
            Array.Empty<string>(),
            _insuranceTemplates);

        Assert.Contains(unknownRiderAct.ActiveClauses, c => c.Clause.ClauseId == "base::art4bis");
    }

    private sealed class GoldenSuiteDto
    {
        [JsonPropertyName("maxActiveClauses")]
        public int MaxActiveClauses { get; set; }

        [JsonPropertyName("queries")]
        public List<GoldenQueryDto> Queries { get; set; } = new();
    }

    private sealed class GoldenQueryDto
    {
        [JsonPropertyName("caseId")]
        public string CaseId { get; set; } = string.Empty;

        [JsonPropertyName("userUtterance")]
        public string UserUtterance { get; set; } = string.Empty;

        [JsonPropertyName("simulatedStage1SemanticTags")]
        public List<string> SimulatedStage1SemanticTags { get; set; } = new();

        [JsonPropertyName("expectedClauseIds")]
        public List<string> ExpectedClauseIds { get; set; } = new();

        [JsonPropertyName("expectedForbiddenTags")]
        public List<string> ExpectedForbiddenTags { get; set; } = new();

        [JsonPropertyName("expectedIssuePatternIds")]
        public List<string> ExpectedIssuePatternIds { get; set; } = new();
    }
}
