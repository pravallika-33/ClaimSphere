namespace ClaimSphere.Api.Services.Fraud;

// Graph analysis for fraud rings: claims are joined when they share a car (VIN), a repair shop
// outside the insurer's network, or the same other driver. Following those joins from one claim
// finds every customer connected to it, however indirectly. Three or more different customers
// connected this way is a pattern worth a look (two are already their own signals).
public static class ClaimGraph
{
    public const int RingCustomers = 3;

    public record GraphClaim(int ClaimId, string Number, int CustomerId, List<GraphLink> Links);

    // Kind is what they share ("car", "repair shop", "other driver"); Key is the normalised value
    // used to match; Label is what the adjuster reads.
    public record GraphLink(string Kind, string Key, string Label);

    public record Ring(List<int> CustomerIds, List<string> ClaimNumbers, List<string> Steps);

    public static Ring? RingFor(int claimId, IReadOnlyList<GraphClaim> claims)
    {
        var start = claims.FirstOrDefault(c => c.ClaimId == claimId);
        if (start is null) return null;

        var byLink = claims.SelectMany(c => c.Links.Select(l => (Link: l, Claim: c)))
            .GroupBy(x => (x.Link.Kind, x.Link.Key))
            .ToDictionary(g => g.Key, g => g.ToList());

        // Breadth-first over claims, remembering how each one was reached for the explanation.
        var reached = new Dictionary<int, (GraphClaim From, GraphLink Via)?> { [start.ClaimId] = null };
        var queue = new Queue<GraphClaim>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var claim = queue.Dequeue();
            foreach (var link in claim.Links)
            {
                foreach (var (_, next) in byLink[(link.Kind, link.Key)])
                {
                    if (reached.ContainsKey(next.ClaimId)) continue;
                    reached[next.ClaimId] = (claim, link);
                    queue.Enqueue(next);
                }
            }
        }

        var connected = claims.Where(c => reached.ContainsKey(c.ClaimId)).ToList();
        var customers = connected.Select(c => c.CustomerId).Distinct().ToList();
        if (customers.Count < RingCustomers) return null;

        // One step per claim of another customer: how it connects back toward this claim.
        var steps = connected.Where(c => c.ClaimId != start.ClaimId && reached[c.ClaimId] is not null)
            .Select(c => reached[c.ClaimId]!.Value is var (from, via)
                ? $"{(from.ClaimId == start.ClaimId ? "This claim" : from.Number)} → same {via.Kind} ({via.Label}) → {c.Number}{(c.CustomerId == start.CustomerId ? " (same customer)" : "")}"
                : c.Number)
            .ToList();
        return new Ring(customers, connected.Where(c => c.ClaimId != start.ClaimId).Select(c => c.Number).ToList(), steps);
    }
}
