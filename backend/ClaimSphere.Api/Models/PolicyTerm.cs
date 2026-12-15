namespace ClaimSphere.Api.Models;

// One period of a policy (Phase 1). A policy keeps its number across renewals; each renewal adds
// the next term with its own dates and its own coverage rows, and earlier terms never change.
// Terms of one policy never overlap; there may be a gap between them. A claim belongs to the term
// that covered its incident date.
public class PolicyTerm
{
    public int Id { get; set; }
    public int PolicyId { get; set; }
    public Policy Policy { get; set; } = null!;
    // 1 for the policy as first issued, then 2, 3… for each renewal.
    public int TermNumber { get; set; } = 1;
    // Stage 6: term 1 is New business, every later term a Renewal.
    public TermType TermType { get; set; } = TermType.New;
    public DateOnly EffectiveDate { get; set; }
    public DateOnly ExpirationDate { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Stage 5: the premium written for this term (loss ratio), and for claims-made products the
    // retroactive date: incidents before it aren't covered.
    public decimal? WrittenPremium { get; set; }
    public DateOnly? RetroactiveDate { get; set; }
    public ICollection<PolicyCoverage> Coverages { get; set; } = new List<PolicyCoverage>();

    public bool Covers(DateOnly date) => date >= EffectiveDate && date <= ExpirationDate;
}
