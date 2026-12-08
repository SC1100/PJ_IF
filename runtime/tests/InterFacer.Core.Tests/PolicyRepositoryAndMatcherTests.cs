using System.Text.Json;
using InterFacer.Core.Engine;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;
using InterFacer.Infrastructure.Storage.Json;
using Xunit;

namespace InterFacer.Core.Tests;

public sealed class PolicyRepositoryAndMatcherTests
{
    [Fact]
    public void JsonPolicyRepository_LoadsRealInsuranceTemplatesAndKbSilsonPackage_IncludingExclusionScopeAndExternalRefs()
    {
        var resolver = new WorkspacePathResolver();
        var repo = new JsonPolicyRepository(new StorageSettings(), resolver);

        var templates = repo.GetDomainTemplates("insurance");
        Assert.Equal(14, templates.SheetFieldsById.Count);
        Assert.Equal(8, templates.IssuePlaybooksById.Count);
        Assert.Equal(6, templates.NormalizationRules.Scoring.Layer1Weight);
        Assert.Equal(16, templates.NormalizationRules.Scoring.Layer3Weight);

        var allContracts = repo.GetAllContracts();
        Assert.Single(allContracts);

        var contract = repo.GetContract("kb_insurer::kb_personal_silson");
        Assert.NotNull(contract);
        Assert.Equal("KB개인실손의료비보험", contract!.Manifest.DisplayName);
        Assert.Equal(44, contract.ActiveMenu.MenuItems.Count);

        var version = repo.ResolveVersion("kb_insurer::kb_personal_silson");
        Assert.NotNull(version);
        Assert.Equal("2026-05", version!.VersionInfo.VersionId);
        Assert.Equal(349, version.ClausesById.Count);
        Assert.Equal(349, version.BookmarksById.Count);
        Assert.NotNull(version.ExternalReferences);
        Assert.True(version.ExternalReferences!.TotalDistinctLaws > 0);

        // 정식 컴파일 패키지 exclusionScope 카운트 검증 (EncounterWide 185, ItemSpecific 64, None 100)
        var bookmarks = version.MetadataDocument.ClauseBookmarks;
        Assert.Equal(185, bookmarks.Count(b => b.EffectiveExclusionScope == ExclusionScopes.EncounterWide));
        Assert.Equal(64, bookmarks.Count(b => b.EffectiveExclusionScope == ExclusionScopes.ItemSpecific));
        Assert.Equal(100, bookmarks.Count(b => b.EffectiveExclusionScope == ExclusionScopes.None));
    }

    [Fact]
    public void ClauseBookmarkGuide_EffectiveExclusionScope_FallsBackGracefullyWhenOmittedInLegacyJson()
    {
        const string legacyStrictJson = """{"clauseId":"c1","exclusionMode":"StrictShortCircuit"}""";
        const string legacyNoneJson = """{"clauseId":"c2","exclusionMode":"None"}""";

        var strictBm = JsonSerializer.Deserialize<ClauseBookmarkGuide>(legacyStrictJson)!;
        var noneBm = JsonSerializer.Deserialize<ClauseBookmarkGuide>(legacyNoneJson)!;

        Assert.Equal(ExclusionScopes.EncounterWide, strictBm.EffectiveExclusionScope);
        Assert.Equal(ExclusionScopes.None, noneBm.EffectiveExclusionScope);
    }

    [Fact]
    public void ContractCatalogMatcher_DistinguishesExactMatch_VsCategoryCandidateTier()
    {
        var resolver = new WorkspacePathResolver();
        var repo = new JsonPolicyRepository(new StorageSettings(), resolver);
        var realContract = repo.GetContract("kb_insurer::kb_personal_silson")!;
        var matcher = new ContractCatalogMatcher();

        // 1) Alias 유일 일치 -> ExactMatch
        var exactResult = matcher.Match("제가 KB 실손 가입했는데 수액 청구 되나요?", new[] { realContract });
        Assert.Equal(ContractMatchConfidence.ExactMatch, exactResult.Confidence);
        Assert.NotNull(exactResult.ExactContract);
        Assert.Equal("kb_insurer::kb_personal_silson", exactResult.ExactContract!.ContractGroupId);

        // 2) 일반 categoryKeywords/productTags만 일치하면 DB에 상품이 1개뿐이어도 Candidates 반환 (임의 확정 금지)
        var taggedContract = new ContractPolicyPackage
        {
            ContractGroupId = "kb_insurer::kb_personal_silson",
            DomainId = "insurance",
            PackageDirectory = realContract.PackageDirectory,
            Manifest = new ProductManifestDocument
            {
                ContractGroupId = "kb_insurer::kb_personal_silson",
                DomainId = "insurance",
                DisplayName = "KB개인실손의료비보험",
                Aliases = new List<string> { "KB실손", "KB개인실손" },
                ProductTags = new List<string> { "실손" },
                CategoryKeywords = new List<string> { "실비보험", "실손보험" },
                Scopes = realContract.Manifest.Scopes,
                Versions = realContract.Manifest.Versions
            },
            ActiveMenu = realContract.ActiveMenu,
            ScopesById = realContract.ScopesById,
            VersionsById = realContract.VersionsById,
            VersionDiffIndex = realContract.VersionDiffIndex
        };

        var softResult = matcher.Match("실비보험 청구 가능한지 궁금해요", new[] { taggedContract });
        Assert.Equal(ContractMatchConfidence.Candidates, softResult.Confidence);
        Assert.Null(softResult.ExactContract);
        Assert.Single(softResult.Candidates);
        Assert.Equal(ContractMatchSource.CategoryKeyword, softResult.Candidates[0].MatchSource);

        // 3) 미매칭 -> None
        var noneResult = matcher.Match("어제 병원에서 주사 맞았어요", new[] { taggedContract });
        Assert.Equal(ContractMatchConfidence.None, noneResult.Confidence);
        Assert.Empty(noneResult.Candidates);
    }

    [Fact]
    public void InitializeContractContext_ResolvesSingleVersionImmediately_AndLeavesMultiVersionUnresolved()
    {
        var resolver = new WorkspacePathResolver();
        var repo = new JsonPolicyRepository(new StorageSettings(), resolver);
        var realContract = repo.GetContract("kb_insurer::kb_personal_silson")!;

        var multiVersionSheet = ConsultationSheet.CreateNew("sess_multi");
        ContractCatalogMatcher.InitializeContractContext(multiVersionSheet, realContract);

        Assert.Equal("kb_insurer::kb_personal_silson", multiVersionSheet.ContractContext.ContractGroupId);
        Assert.Equal("2026-05", multiVersionSheet.ContractContext.ActiveBaseVersionId);
        Assert.Equal(VersionResolutionState.Unresolved, multiVersionSheet.ContractContext.VersionResolutionState);
        Assert.Equal(RiderSubscriptionState.Unasked, multiVersionSheet.ContractContext.RiderStates["rider_severe_non_covered"]);
        Assert.Equal(RiderSubscriptionState.Unasked, multiVersionSheet.ContractContext.RiderStates["rider_non_severe_non_covered"]);
        Assert.False(multiVersionSheet.ContractContext.RiderStates.ContainsKey("rider_non_covered"));

        // 단일 버전 상품은 즉시 Resolved로 초기화되는지 함께 검증
        var singleOnlyContract = new ContractPolicyPackage
        {
            ContractGroupId = "single::demo",
            DomainId = realContract.DomainId,
            PackageDirectory = realContract.PackageDirectory,
            Manifest = new ProductManifestDocument
            {
                ContractGroupId = "single::demo",
                DomainId = realContract.DomainId,
                DisplayName = "단일버전상품",
                Scopes = realContract.Manifest.Scopes,
                Versions = new List<PolicyVersionEntry> { realContract.Manifest.Versions.Last() }
            },
            ActiveMenu = realContract.ActiveMenu,
            ScopesById = realContract.ScopesById,
            VersionsById = new Dictionary<string, PolicyVersionPackage>(StringComparer.Ordinal)
            {
                ["2026-05"] = realContract.VersionsById["2026-05"]
            },
            VersionDiffIndex = realContract.VersionDiffIndex
        };

        var singleVersionSheet = ConsultationSheet.CreateNew("sess_single");
        ContractCatalogMatcher.InitializeContractContext(singleVersionSheet, singleOnlyContract);
        Assert.Equal(VersionResolutionState.Resolved, singleVersionSheet.ContractContext.VersionResolutionState);
    }

    [Fact]
    public async Task JsonSessionRepository_SavesLoadsListsAndDeletesConsultationSheet()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"interfacer_sess_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var repo = new JsonSessionRepository(
                new StorageSettings { SessionsRootPath = "data/sessions" },
                new WorkspacePathResolver(tempRoot));

            var sheet = ConsultationSheet.CreateNew("sess_roundtrip_001");
            sheet.State = SessionPhase.ActiveExploration;
            sheet.UserGoal = "영양수액 실손 청구 가능 여부 확인";
            sheet.SituationSummary = "암 치료 중 비급여 영양수액 투여";
            sheet.ContractContext.ContractGroupId = "kb_insurer::kb_personal_silson";
            sheet.ContractContext.RiderStates["rider_severe_non_covered"] = RiderSubscriptionState.Subscribed;
            sheet.Fields.Add(new SheetField
            {
                FieldId = "field_medication_injection_purpose",
                Title = "약제·주사 투여 종류 및 식약처 허가 치료목적 경위",
                SourceClauseIds = new List<string> { "rider_severe::art4-disease-3-2" },
                Status = SheetFieldStatus.Filled,
                RecordedContent = "항암 치료 보조 목적의 비타민 수액",
                TriggersExclusion = false
            });
            sheet.Messages.Add(new TurnMessage { Turn = 1, Role = "user", Content = "영양수액 청구 되나요?" });

            await repo.SaveAsync(sheet);

            var loaded = await repo.LoadAsync("sess_roundtrip_001");
            Assert.NotNull(loaded);
            Assert.Equal("영양수액 실손 청구 가능 여부 확인", loaded!.UserGoal);
            Assert.Equal(SessionPhase.ActiveExploration, loaded.State);
            Assert.Equal(RiderSubscriptionState.Subscribed, loaded.ContractContext.RiderStates["rider_severe_non_covered"]);
            Assert.Single(loaded.Fields);
            Assert.Equal(SheetFieldStatus.Filled, loaded.Fields[0].Status);

            var recent = await repo.ListRecentAsync();
            Assert.Single(recent);
            Assert.Equal("sess_roundtrip_001", recent[0].SessionId);

            Assert.True(await repo.DeleteAsync("sess_roundtrip_001"));
            Assert.Null(await repo.LoadAsync("sess_roundtrip_001"));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }
}
