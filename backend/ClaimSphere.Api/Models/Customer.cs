namespace ClaimSphere.Api.Models;

public class Customer
{
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    // Optional profile details, filled in later by the customer — not required at signup.
    public DateOnly? DateOfBirth { get; set; }
    public Gender? Gender { get; set; }

    // A policyholder record received from the insurer's policy system that nobody has claimed
    // online yet: no login. A customer who signs up adds the policy with its number (C1).
    public bool AwaitingSignUp { get; set; }

    // Stage 6: one record per person. When a customer adds a policy that was waiting on another record of
    // theirs, everything moves to their account and the old record points here; it's kept, not deleted.
    public int? MergedIntoCustomerId { get; set; }

    // Stage 8: set on rows made by the data generator (tools/ClaimSphere.DataGen), the run that made them; null for
    // everything made in the app. `datagen remove` deletes a run's rows and nothing else.
    [System.Text.Json.Serialization.JsonIgnore]
    public int? GenerationRunId { get; set; }

    public ICollection<Vehicle> Vehicles { get; set; } = new List<Vehicle>();
    public ICollection<Policy> Policies { get; set; } = new List<Policy>();
    public ICollection<Claim> Claims { get; set; } = new List<Claim>();
}
