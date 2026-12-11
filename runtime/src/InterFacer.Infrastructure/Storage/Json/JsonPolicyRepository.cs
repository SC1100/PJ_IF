using System.Text;
using System.Text.Json;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Engine;
using InterFacer.Core.Models;
using InterFacer.Core.Options;
using InterFacer.Core.Utilities;

namespace InterFacer.Infrastructure.Storage.Json;

/// <summary>
/// 도메인 공통 템플릿(data/templates/)과 계약별 정규화 패키지(data/policies/ 재귀 탐색)를
/// 로컬 JSON 파일로부터 로드·인덱싱·캐싱하는 1차 저장소 구현체.
/// </summary>
public sealed class JsonPolicyRepository : IPolicyRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly StorageSettings _storageSettings;
    private readonly WorkspacePathResolver _pathResolver;
    private readonly object _syncRoot = new();

    private bool _loaded;
    private Dictionary<string, DomainMasterTemplates> _domainTemplates = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, ContractPolicyPackage> _contracts = new(StringComparer.OrdinalIgnoreCase);

    public JsonPolicyRepository(StorageSettings storageSettings, WorkspacePathResolver pathResolver)
    {
        _storageSettings = storageSettings ?? throw new ArgumentNullException(nameof(storageSettings));
        _pathResolver = pathResolver ?? throw new ArgumentNullException(nameof(pathResolver));
    }

    public IReadOnlyList<ContractPolicyPackage> GetAllContracts()
    {
        EnsureLoaded();
        return _contracts.Values.ToList();
    }

    public ContractPolicyPackage? GetContract(string contractGroupId)
    {
        if (string.IsNullOrWhiteSpace(contractGroupId))
        {
            return null;
        }

        EnsureLoaded();
        return _contracts.TryGetValue(contractGroupId.Trim(), out var package) ? package : null;
    }

    public DomainMasterTemplates GetDomainTemplates(string domainId)
    {
        if (string.IsNullOrWhiteSpace(domainId))
        {
            throw new ArgumentException("domainId가 비어 있습니다.", nameof(domainId));
        }

        EnsureLoaded();
        if (_domainTemplates.TryGetValue(domainId.Trim(), out var templates))
        {
            return templates;
        }

        throw new KeyNotFoundException($"도메인 공통 템플릿을 찾을 수 없습니다: '{domainId}'");
    }

    public PolicyVersionPackage? ResolveVersion(
        string contractGroupId,
        string? versionId = null,
        string defaultStrategy = "Latest")
    {
        var contract = GetContract(contractGroupId);
        if (contract is null || contract.VersionsById.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(versionId) &&
            contract.VersionsById.TryGetValue(versionId.Trim(), out var exact))
        {
            return exact;
        }

        var orderedEntries = contract.Manifest.Versions
            .Where(v => contract.VersionsById.ContainsKey(v.VersionId))
            .OrderBy(v => v.EffectiveFrom, StringComparer.Ordinal)
            .ThenBy(v => v.VersionId, StringComparer.Ordinal)
            .ToList();

        if (orderedEntries.Count == 0)
        {
            return contract.VersionsById.Values.FirstOrDefault();
        }

        var selectedEntry = string.Equals(defaultStrategy, "Oldest", StringComparison.OrdinalIgnoreCase)
            ? orderedEntries.First()
            : orderedEntries.Last();

        return contract.VersionsById[selectedEntry.VersionId];
    }

    public void Reload()
    {
        lock (_syncRoot)
        {
            var templates = LoadAllDomainTemplates();
            var contracts = LoadAllContracts();

            _domainTemplates = templates;
            _contracts = contracts;
            _loaded = true;
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        Reload();
    }

    private Dictionary<string, DomainMasterTemplates> LoadAllDomainTemplates()
    {
        var result = new Dictionary<string, DomainMasterTemplates>(StringComparer.OrdinalIgnoreCase);
        var templatesRoot = _pathResolver.ResolvePath(_storageSettings.TemplatesRootPath);
        if (!Directory.Exists(templatesRoot))
        {
            return result;
        }

        foreach (var domainDir in Directory.GetDirectories(templatesRoot))
        {
            var domainId = Path.GetFileName(domainDir);
            var sheetTemplatePath = Path.Combine(domainDir, "sheet_field_template.json");
            var issueTemplatePath = Path.Combine(domainDir, "master_issue_template.json");
            var statuteTemplatePath = Path.Combine(domainDir, "master_statute_template.json");
            var rulesPath = Path.Combine(domainDir, "normalization_rules.json");
            var factSchemaPath = Path.Combine(domainDir, "fact_collection_schema.json");
            var tagRoutingExamplesPath = Path.Combine(domainDir, "tag_routing_examples.json");

            if (!File.Exists(sheetTemplatePath) && !File.Exists(issueTemplatePath) && !File.Exists(rulesPath))
            {
                continue;
            }

            var sheetTemplate = File.Exists(sheetTemplatePath)
                ? ReadJson<SheetFieldTemplateDocument>(sheetTemplatePath)
                : new SheetFieldTemplateDocument { DomainId = domainId };

            var issueTemplate = File.Exists(issueTemplatePath)
                ? ReadJson<MasterIssueTemplateDocument>(issueTemplatePath)
                : new MasterIssueTemplateDocument { DomainId = domainId };

            var statuteTemplate = File.Exists(statuteTemplatePath)
                ? ReadJson<MasterStatuteTemplateDocument>(statuteTemplatePath)
                : new MasterStatuteTemplateDocument { DomainId = domainId };

            var rules = File.Exists(rulesPath)
                ? ReadJson<NormalizationRulesDocument>(rulesPath)
                : new NormalizationRulesDocument { DomainId = domainId };

            var factSchema = File.Exists(factSchemaPath)
                ? ReadJson<FactCollectionSchemaDocument>(factSchemaPath)
                : null;

            var tagRoutingExamples = File.Exists(tagRoutingExamplesPath)
                ? ReadJson<TagRoutingExamplesDocument>(tagRoutingExamplesPath)
                : null;

            var effectiveDomainId = !string.IsNullOrWhiteSpace(sheetTemplate.DomainId)
                ? sheetTemplate.DomainId
                : domainId;

            result[effectiveDomainId] = new DomainMasterTemplates
            {
                DomainId = effectiveDomainId,
                SheetFieldTemplate = sheetTemplate,
                MasterIssueTemplate = issueTemplate,
                MasterStatuteTemplate = statuteTemplate,
                NormalizationRules = rules,
                FactCollectionSchema = factSchema,
                TagRoutingExamples = tagRoutingExamples,
                SheetFieldsById = sheetTemplate.Fields
                    .Where(f => !string.IsNullOrWhiteSpace(f.FieldId))
                    .ToDictionary(f => f.FieldId, StringComparer.Ordinal),
                IssuePlaybooksById = issueTemplate.Playbooks
                    .Where(p => !string.IsNullOrWhiteSpace(p.IssuePatternId))
                    .ToDictionary(p => p.IssuePatternId, StringComparer.Ordinal),
                StatuteEntriesById = statuteTemplate.Entries
                    .Where(e => !string.IsNullOrWhiteSpace(e.StatuteRefId))
                    .GroupBy(e => e.StatuteRefId, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal)
            };
        }

        return result;
    }

    private Dictionary<string, ContractPolicyPackage> LoadAllContracts()
    {
        var result = new Dictionary<string, ContractPolicyPackage>(StringComparer.OrdinalIgnoreCase);
        var policiesRoot = _pathResolver.ResolvePath(_storageSettings.PoliciesRootPath);
        if (!Directory.Exists(policiesRoot))
        {
            return result;
        }

        // Q6 확정: 폴더 깊이 고정 없이 product_manifest.json 재귀 탐색
        var manifestPaths = Directory.GetFiles(policiesRoot, "product_manifest.json", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);

        foreach (var manifestPath in manifestPaths)
        {
            var packageDir = Path.GetDirectoryName(manifestPath)!;
            var manifest = ReadJson<ProductManifestDocument>(manifestPath);
            if (string.IsNullOrWhiteSpace(manifest.ContractGroupId))
            {
                continue;
            }

            var activeMenuPath = Path.Combine(packageDir, "active_menu.json");
            var activeMenu = File.Exists(activeMenuPath)
                ? ReadJson<ContractActiveMenuDocument>(activeMenuPath)
                : new ContractActiveMenuDocument
                {
                    ContractGroupId = manifest.ContractGroupId,
                    DomainId = manifest.DomainId
                };

            var versionsById = LoadVersions(packageDir, manifest);
            var diffIndex = PolicyIndexBuilder.BuildVersionDiffIndex(versionsById.Values);

            var scopesById = manifest.Scopes
                .Where(s => !string.IsNullOrWhiteSpace(s.ScopeId))
                .ToDictionary(s => s.ScopeId, StringComparer.Ordinal);

            result[manifest.ContractGroupId] = new ContractPolicyPackage
            {
                ContractGroupId = manifest.ContractGroupId,
                DomainId = manifest.DomainId,
                PackageDirectory = Path.GetFullPath(packageDir),
                Manifest = manifest,
                ActiveMenu = activeMenu,
                ScopesById = scopesById,
                VersionsById = versionsById,
                VersionDiffIndex = diffIndex
            };
        }

        return result;
    }

    private static Dictionary<string, PolicyVersionPackage> LoadVersions(
        string packageDir,
        ProductManifestDocument manifest)
    {
        var versionsById = new Dictionary<string, PolicyVersionPackage>(StringComparer.Ordinal);
        var versionsRoot = Path.Combine(packageDir, "versions");
        if (!Directory.Exists(versionsRoot))
        {
            return versionsById;
        }

        var manifestVersionsById = manifest.Versions
            .Where(v => !string.IsNullOrWhiteSpace(v.VersionId))
            .ToDictionary(v => v.VersionId, StringComparer.Ordinal);

        var anchorClausesById = new Dictionary<string, ClausesDocument>(StringComparer.Ordinal);
        var pendingDeltas = new List<(string VersionId, string VersionDir, ClauseDeltaDocument Delta, PolicyMetadataDocument Metadata, ExternalReferencesDocument? ExternalRefs, PolicyVersionEntry VersionInfo)>();

        // 1차 패스: Full clauses.json을 가진 Anchor Base 버전들을 먼저 로드
        foreach (var versionDir in Directory.GetDirectories(versionsRoot))
        {
            var versionId = Path.GetFileName(versionDir);
            var clausesPath = Path.Combine(versionDir, "clauses.json");
            var deltaPath = Path.Combine(versionDir, "delta_clauses.json");
            var metadataPath = Path.Combine(versionDir, "metadata.json");
            if (!File.Exists(metadataPath))
            {
                continue;
            }

            var metadataDoc = ReadJson<PolicyMetadataDocument>(metadataPath);
            var externalRefsPath = Path.Combine(versionDir, "external_refs.json");
            var externalRefs = File.Exists(externalRefsPath)
                ? ReadJson<ExternalReferencesDocument>(externalRefsPath)
                : null;

            var versionInfo = manifestVersionsById.TryGetValue(versionId, out var entry)
                ? entry
                : new PolicyVersionEntry { VersionId = versionId };

            if (File.Exists(clausesPath))
            {
                var clausesDoc = ReadJson<ClausesDocument>(clausesPath);
                anchorClausesById[versionId] = clausesDoc;
                versionsById[versionId] = BuildVersionPackage(versionInfo, clausesDoc, metadataDoc, externalRefs);
            }
            else if (File.Exists(deltaPath))
            {
                var deltaDoc = ReadJson<ClauseDeltaDocument>(deltaPath);
                pendingDeltas.Add((versionId, versionDir, deltaDoc, metadataDoc, externalRefs, versionInfo));
            }
        }

        // 2차 패스: Flat Delta 버전들을 단일 Anchor Base(clauses.json)에 1단계 합성하여 완전한 PolicyVersionPackage 구축
        foreach (var (versionId, _, deltaDoc, metadataDoc, externalRefs, versionInfo) in pendingDeltas)
        {
            var baseId = !string.IsNullOrWhiteSpace(deltaDoc.BaseVersionId)
                ? deltaDoc.BaseVersionId.Trim()
                : versionInfo.BaseVersionId?.Trim();

            if (string.IsNullOrWhiteSpace(baseId) ||
                !anchorClausesById.TryGetValue(baseId, out var anchorClauses))
            {
                throw new InvalidOperationException(
                    $"Flat Delta 버전 '{versionId}'가 참조하는 Anchor Base 버전 '{baseId ?? "(null)"}'의 clauses.json을 찾을 수 없습니다 (체이닝 불가).");
            }

            var materializedClauses = ApplyFlatDelta(anchorClauses, deltaDoc, versionId);
            versionsById[versionId] = BuildVersionPackage(versionInfo, materializedClauses, metadataDoc, externalRefs);
        }

        return versionsById;
    }

    private static PolicyVersionPackage BuildVersionPackage(
        PolicyVersionEntry versionInfo,
        ClausesDocument clausesDoc,
        PolicyMetadataDocument metadataDoc,
        ExternalReferencesDocument? externalRefs)
    {
        var clausesById = clausesDoc.Clauses
            .Where(c => !string.IsNullOrWhiteSpace(c.ClauseId))
            .ToDictionary(c => c.ClauseId, StringComparer.Ordinal);

        var bookmarksById = metadataDoc.ClauseBookmarks
            .Where(b => !string.IsNullOrWhiteSpace(b.ClauseId))
            .ToDictionary(b => b.ClauseId, StringComparer.Ordinal);

        return new PolicyVersionPackage
        {
            VersionInfo = versionInfo,
            ClausesDocument = clausesDoc,
            MetadataDocument = metadataDoc,
            ExternalReferences = externalRefs,
            ClausesById = clausesById,
            BookmarksById = bookmarksById
        };
    }

    private static ClausesDocument ApplyFlatDelta(
        ClausesDocument anchorClauses,
        ClauseDeltaDocument delta,
        string versionId)
    {
        var removedSet = new HashSet<string>(delta.RemovedClauseIds, StringComparer.Ordinal);
        var modifiedMap = delta.ModifiedClauses
            .Where(c => !string.IsNullOrWhiteSpace(c.ClauseId))
            .ToDictionary(c => c.ClauseId, StringComparer.Ordinal);

        var merged = new List<NormalizedClause>(anchorClauses.Clauses.Count + delta.AddedClauses.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var baseClause in anchorClauses.Clauses)
        {
            if (removedSet.Contains(baseClause.ClauseId))
            {
                continue;
            }

            if (modifiedMap.TryGetValue(baseClause.ClauseId, out var modClause))
            {
                merged.Add(modClause);
            }
            else
            {
                merged.Add(baseClause);
            }

            seen.Add(baseClause.ClauseId);
        }

        foreach (var added in delta.AddedClauses)
        {
            if (!string.IsNullOrWhiteSpace(added.ClauseId) && seen.Add(added.ClauseId))
            {
                merged.Add(added);
            }
        }

        return new ClausesDocument
        {
            VersionId = versionId,
            Clauses = merged
        };
    }

    private static T ReadJson<T>(string filePath) where T : new()
    {
        var content = File.ReadAllText(filePath, Encoding.UTF8);
        return JsonSerializer.Deserialize<T>(content, JsonOptions) ?? new T();
    }
}
