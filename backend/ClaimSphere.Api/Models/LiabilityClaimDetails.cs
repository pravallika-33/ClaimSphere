namespace ClaimSphere.Api.Models;

// A Liability claim's own facts (stage 5): what is alleged and whether it became a lawsuit. The claimant
// is the claim's ThirdPartyClaimant. Money goes in the Loss and ALAE (defence costs) pots.
public class LiabilityClaimDetails
{
    public LiabilityAllegation Allegation { get; set; }
    public bool LawsuitFiled { get; set; }
    public DateOnly? LawsuitFiledOn { get; set; }
    public string? DefenseCounsel { get; set; }
}
