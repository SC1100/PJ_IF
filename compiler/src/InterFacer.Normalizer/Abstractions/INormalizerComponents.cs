using InterFacer.Normalizer.Models;

namespace InterFacer.Normalizer.Abstractions;

/// <summary>
/// Stage N1: 원문 소스 추출 및 규범/비규범 영역(Zone) 분류기
/// </summary>
public interface IDocumentSourceExtractor
{
    RawPolicySourceDocument LoadSource(string sourcePath);

    (IReadOnlyList<RawSourceBlock> NormativeAndDefinitionBlocks, int FilteredCount) FilterNormativeBlocks(
        RawPolicySourceDocument source);
}

/// <summary>
/// Stage N2: 판단 완결 단위 원문 구성 및 계층 Breadcrumb 상속기
/// </summary>
public interface IClauseDecomposer
{
    NormalizedClause ComposeClause(RawSourceBlock block);
}

/// <summary>
/// Stage N3a: 외부 법령·시행령·시행규칙·고시 인용 추출 및 역색인 생성기
/// </summary>
public interface IStatuteCitationExtractor
{
    (ExternalReferencesDocument ExternalRefs, IReadOnlyDictionary<string, List<string>> ClauseToStatuteIds)
        ExtractCitations(string versionId, IReadOnlyList<NormalizedClause> clauses);

    StatuteCandidatesDocument CollectNewStatuteCandidates(
        RawPolicySourceDocument source,
        ExternalReferencesDocument externalRefs,
        MasterStatuteTemplateDocument existingStatuteTemplate);
}

/// <summary>
/// Stage N3b: KCD 질병코드 추출, 단서('다만') 단락평가 마커(exclusionMode) 및 면책 범위(exclusionScope) 판별기
/// </summary>
public interface IRuleMarkerExtractor
{
    IReadOnlyList<string> ExtractKcdCodes(string text);
    string DetermineExclusionMode(string clauseRole, string verbatimText, string? parentLeadText = null);
    string DetermineExclusionScope(string clauseRole, string verbatimText);
}

/// <summary>
/// Stage N4 보조(선택적): 외부 프롬프트(normalizer_tagger.md)와 도메인 공통 템플릿 닫힌 집합을 이용해
/// 보조 책갈피 태그 및 필수 상담 시트 항목 ID를 선택하는 선택적 의미 어노테이터
/// </summary>
public interface ISemanticClauseAnnotator
{
    (IReadOnlyList<string> SelectedTagIds, IReadOnlyList<string> RequiredFieldIds) SelectFromMasterTemplates(
        NormalizedClause clause,
        MasterTagTemplateDocument masterTagTemplate,
        SheetFieldTemplateDocument sheetFieldTemplate);
}

/// <summary>
/// Stage N4: 도메인 공통 템플릿과 정규화 규칙만으로
/// 3-Layer 책갈피 태그·시트 항목 단일 매핑(requiredFieldIds)·자동 조항 링크·실무 쟁점을 생성하는 프로세스 어노테이터
/// </summary>
public interface ITagAndIssueMapper
{
    List<ClauseBookmarkGuide> BuildBookmarkGuides(
        RawPolicySourceDocument rawSource,
        IReadOnlyList<RawSourceBlock> rawBlocks,
        IReadOnlyList<NormalizedClause> clauses,
        IReadOnlyDictionary<string, IReadOnlyList<string>> clauseToKcdCodes,
        IReadOnlyDictionary<string, string> clauseToExclusionMode,
        IReadOnlyDictionary<string, string> clauseToExclusionScope,
        IReadOnlyDictionary<string, List<string>> clauseToStatuteIds,
        MasterTemplatePack masterPack);

    LexiconCandidatesDocument CollectNewLexiconCandidates(
        RawPolicySourceDocument source,
        MasterLexiconTemplateDocument existingLexicon);
}

/// <summary>
/// Stage N5: 도메인 공통 템플릿으로부터 해당 계약 원문에 실제 사용된 태그·단일명사·코드만 발췌하여
/// 계약 하위 레벨의 전용 태그 메뉴판(active_menu.json)을 컴파일하는 컴파일러
/// </summary>
public interface IContractMenuCompiler
{
    ContractActiveMenuDocument CompileActiveMenu(
        ProductManifestDocument manifest,
        IReadOnlyList<PolicyMetadataDocument> versionMetadatas,
        MasterTemplatePack masterPack);
}

/// <summary>
/// Stage N6a: 원문 무변형·외래 참조 무결성(requiredFieldIds 포함)·단서 안전성·불용 태그 제거·화이트리스트 가드레일 검증기
/// </summary>
public interface IPolicyPackageValidator
{
    (bool IsValid, bool GuardrailVerified, List<string> Errors, Dictionary<string, string> Summary) Validate(
        RawPolicySourceDocument rawSource,
        NormalizedPolicyPackage package,
        MasterTemplatePack masterPack,
        IReadOnlyList<PolicyMetadataDocument>? siblingMetadatas = null);
}

/// <summary>
/// Stage N6b: 업로드된 도메인 공통 템플릿(sheet_field_template, normalization_rules 등)과
/// 정규화된 계약 패키지(active_menu.json, metadata.json)를 함께 참조하여
/// 배타 강제 소거 없는 책갈피 활성화 및 C# 최소 상담 시트 동적 조립을 시뮬레이션하는 검증기
/// </summary>
public interface IRecallSimulator
{
    List<GoldenQuerySimulationResult> RunSuite(
        GoldenQuerySuiteDocument suite,
        NormalizedPolicyPackage package,
        SheetFieldTemplateDocument sheetFieldTemplate);
}
