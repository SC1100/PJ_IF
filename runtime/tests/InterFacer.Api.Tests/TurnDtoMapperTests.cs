using InterFacer.Api.Services;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;
using InterFacer.Infrastructure.Prompts;
using InterFacer.Infrastructure.Storage.Json;
using Xunit;

namespace InterFacer.Api.Tests;

public sealed class TurnDtoMapperTests
{
    [Fact]
    public void MapTurnResult_Projects_CitedClauses_VersionDiffCaveat_And_Disclaimer_For_Ambiguous_FinalBriefing()
    {
        var pathResolver = new WorkspacePathResolver();
        var settings = new InterFacerSettings
        {
            Storage = new StorageSettings
            {
                Provider = "Json",
                TemplatesRootPath = "data/templates",
                PoliciesRootPath = "data/policies",
                SessionsRootPath = "data/sessions"
            },
            Engine = new EngineSettings
            {
                DisclaimerPath = "data/prompts/disclaimer.txt"
            }
        };

        var policyRepo = new JsonPolicyRepository(settings.Storage, pathResolver);
        var promptProvider = new FilePromptProvider(pathResolver);
        var mapper = new TurnDtoMapper(policyRepo, promptProvider, settings);

        var contract = policyRepo.GetContract("kb_insurer::kb_personal_silson");
        Assert.NotNull(contract);

        var latestVersion = policyRepo.ResolveVersion("kb_insurer::kb_personal_silson", "2026-05");
        Assert.NotNull(latestVersion);

        // 5세대 도수·이학요법 관련 Exclusion 조항을 북마크 Layer3 태그로 동적 선택 (4세대와 보장/면책이 달라 CrossVersionClauseComparer 비교 대상)
        var candidateBookmark = latestVersion!.MetadataDocument.ClauseBookmarks
            .First(bm => bm.TagLayers.Layer3.Contains("도수충격파증식", StringComparer.Ordinal) &&
                         latestVersion.ClausesById.TryGetValue(bm.ClauseId, out var c) &&
                         string.Equals(c.ClauseRole, "Exclusion", StringComparison.OrdinalIgnoreCase));
        var candidateClause = latestVersion.ClausesById[candidateBookmark.ClauseId];

        var sheet = ConsultationSheet.CreateNew("sess_mapper_test_001");
        sheet.State = SessionPhase.FinalBriefing;
        sheet.UserGoal = "도수치료 실손 청구 가능 여부 확인";
        sheet.SituationSummary = "정형외과에서 비급여 도수치료 시행";
        sheet.ContractContext.ContractGroupId = "kb_insurer::kb_personal_silson";
        sheet.ContractContext.ActiveBaseVersionId = "2026-05";
        sheet.ContractContext.VersionResolutionState = VersionResolutionState.Ambiguous;
        sheet.ActivatedTags.AddRange(new[] { "도수충격파증식", "비급여", "통원", "질병" });
        sheet.Messages.Add(new TurnMessage
        {
            Turn = 1,
            Role = "user",
            Content = "KB실손 가입시기는 모르겠고 도수치료 청구 되나요?"
        });
        sheet.Messages.Add(new TurnMessage
        {
            Turn = 1,
            Role = "assistant",
            Content = "### [약관 원문 기준 안내]\n도수치료는 가입 세대에 따라 보장 여부가 달라집니다.",
            CitedClauseIds = new List<string> { candidateClause.ClauseId }
        });

        var result = mapper.MapTurnResult(sheet, new ChatTurnResponse
        {
            SessionId = sheet.SessionId,
            StateLabel = "FinalBriefing",
            AssistantMessage = "CLI_RAW_WITH_APPENDIX",
            ElapsedMs = 450,
            PromptTokens = 1000,
            CompletionTokens = 200
        });

        Assert.Equal("FinalBriefing", result.ResponseKind);
        // CLI 부록 문자열이 아닌 StoredMessage 본문만 투영됨을 확인
        Assert.StartsWith("### [약관 원문 기준 안내]", result.BodyMarkdown);
        Assert.Single(result.CitedClauses);
        Assert.Equal(candidateClause.Text, result.CitedClauses[0].Text);
        Assert.False(string.IsNullOrWhiteSpace(result.Disclaimer));
        Assert.NotNull(result.VersionDiffCaveat);
        Assert.NotEmpty(result.VersionDiffCaveat!.Comparisons);
        Assert.Equal("KB개인실손의료비보험", result.SheetSnapshot.ContractContext.DisplayName);
        Assert.Equal("5세대", result.SheetSnapshot.ContractContext.GenerationLabel);
    }
}
