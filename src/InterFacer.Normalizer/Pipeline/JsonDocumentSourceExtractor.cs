using System.Text.Json;
using InterFacer.Normalizer.Abstractions;
using InterFacer.Normalizer.Models;

namespace InterFacer.Normalizer.Pipeline;

/// <summary>
/// Stage N1 구현체: 원문 블록 소스를 로드하고 비규범 영역(유의사항·분쟁사례·법령단순전재 등)을
/// clauses.json 생성 대상에서 엄격히 배제한다.
/// </summary>
public sealed class JsonDocumentSourceExtractor : IDocumentSourceExtractor
{
    private static readonly HashSet<string> AllowedContractZones = new(StringComparer.OrdinalIgnoreCase)
    {
        "NormativeContract",
        "GlossaryAndSynonym"
    };

    public RawPolicySourceDocument LoadSource(string sourcePath)
    {
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException($"원문 소스 파일을 찾을 수 없습니다: {sourcePath}");
        }

        var json = File.ReadAllText(sourcePath);
        return JsonSerializer.Deserialize<RawPolicySourceDocument>(json)
               ?? throw new InvalidOperationException("원문 소스 JSON 역직렬화에 실패했습니다.");
    }

    public (IReadOnlyList<RawSourceBlock> NormativeAndDefinitionBlocks, int FilteredCount) FilterNormativeBlocks(
        RawPolicySourceDocument source)
    {
        var kept = new List<RawSourceBlock>();
        var filtered = 0;

        foreach (var block in source.Blocks)
        {
            if (AllowedContractZones.Contains(block.Zone))
            {
                kept.Add(block);
            }
            else
            {
                filtered++;
            }
        }

        return (kept, filtered);
    }
}
