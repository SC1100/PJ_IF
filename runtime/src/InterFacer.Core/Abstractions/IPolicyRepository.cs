using InterFacer.Core.Models;

namespace InterFacer.Core.Abstractions;

public interface IPolicyRepository
{
    IReadOnlyList<ContractPolicyPackage> GetAllContracts();
    ContractPolicyPackage? GetContract(string contractGroupId);
    DomainMasterTemplates GetDomainTemplates(string domainId);
    PolicyVersionPackage? ResolveVersion(
        string contractGroupId,
        string? versionId = null,
        string defaultStrategy = "Latest");
    void Reload();
}
