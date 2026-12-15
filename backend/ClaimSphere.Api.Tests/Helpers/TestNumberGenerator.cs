using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;

namespace ClaimSphere.Api.Tests.Helpers;

// The EF InMemory provider has no SQL sequences, so tests count in memory. Same formats as the real
// generator (PA01, PH01, CL01…), each counter starting at 1.
public class TestNumberGenerator : INumberGenerator
{
    private readonly Dictionary<string, int> _next = new();

    public Task<string> NextPolicyNumberAsync(ProductLine product) =>
        Task.FromResult(BusinessNumbers.Format(BusinessNumbers.PolicyPrefix(product), Next(BusinessNumbers.PolicySequence(product))));

    public Task<string> NextClaimNumberAsync() =>
        Task.FromResult(BusinessNumbers.Format(BusinessNumbers.ClaimPrefix, Next(BusinessNumbers.ClaimSequence)));

    private int Next(string sequence) => _next[sequence] = _next.GetValueOrDefault(sequence) + 1;
}
