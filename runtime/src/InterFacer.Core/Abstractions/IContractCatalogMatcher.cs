using InterFacer.Core.Models;

namespace InterFacer.Core.Abstractions;

public interface IContractCatalogMatcher
{
    ContractMatchResult Match(string utterance, IEnumerable<ContractPolicyPackage> contracts);
}
