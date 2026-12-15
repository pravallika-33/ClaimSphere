using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services.ClaimRules;

// Which money pot a family's reserves and payments go in (LOB_EXPANSION_PLAN.md §4): Auto uses one (Loss);
// Property splits ACV / recoverable depreciation, Liability Loss / ALAE, Workers' Comp Medical / Indemnity.
public interface IClaimReserves
{
    ProductFamily Family { get; }

    // The pot for the claim's main reserve and payments.
    ReserveBucket MainBucket { get; }
}

public sealed class AutoClaimReserves : IClaimReserves
{
    public static readonly AutoClaimReserves Instance = new();

    public ProductFamily Family => ProductFamily.Auto;

    public ReserveBucket MainBucket => ReserveBucket.Loss;
}

// Liability (stage 5): the claimant's damages in Loss; defence costs in ALAE.
public sealed class LiabilityClaimReserves : IClaimReserves
{
    public static readonly LiabilityClaimReserves Instance = new();

    public ProductFamily Family => ProductFamily.Liability;

    public ReserveBucket MainBucket => ReserveBucket.Loss;
}

// Workers' Comp (stage 5): medical bills in Medical; wage benefits in Indemnity.
public sealed class WorkersCompClaimReserves : IClaimReserves
{
    public static readonly WorkersCompClaimReserves Instance = new();

    public ProductFamily Family => ProductFamily.WorkersComp;

    public ReserveBucket MainBucket => ReserveBucket.Medical;
}
