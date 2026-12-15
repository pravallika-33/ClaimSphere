using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.ClaimMoney;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Data;

public class ApplicationDbContext : IdentityDbContext<AppUser, IdentityRole<int>, int>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<DataGenerationRun> DataGenerationRuns => Set<DataGenerationRun>();
    public DbSet<CustomerMessage> CustomerMessages => Set<CustomerMessage>();
    public DbSet<Policy> Policies => Set<Policy>();
    public DbSet<PolicyTerm> PolicyTerms => Set<PolicyTerm>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<PolicyVehicle> PolicyVehicles => Set<PolicyVehicle>();
    public DbSet<RepairBenchmark> RepairBenchmarks => Set<RepairBenchmark>();
    public DbSet<ItemLifespan> ItemLifespans => Set<ItemLifespan>();
    public DbSet<PolicyCoverage> PolicyCoverages => Set<PolicyCoverage>();
    public DbSet<CoverageDefinition> CoverageDefinitions => Set<CoverageDefinition>();
    public DbSet<InsuredProperty> InsuredProperties => Set<InsuredProperty>();
    public DbSet<InsuredBusiness> InsuredBusinesses => Set<InsuredBusiness>();
    public DbSet<EmployeeSpecialty> EmployeeSpecialties => Set<EmployeeSpecialty>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Claim> Claims => Set<Claim>();
    public DbSet<ThirdPartyClaimant> ThirdPartyClaimants => Set<ThirdPartyClaimant>();
    public DbSet<ClaimTransaction> ClaimTransactions => Set<ClaimTransaction>();
    public DbSet<ClaimStatusChange> ClaimStatusHistory => Set<ClaimStatusChange>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<ClaimDocument> ClaimDocuments => Set<ClaimDocument>();
    public DbSet<ClaimNote> ClaimNotes => Set<ClaimNote>();
    public DbSet<InformationRequest> InformationRequests => Set<InformationRequest>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<ClaimCoverage> ClaimCoverages => Set<ClaimCoverage>();
    public DbSet<ClaimDraft> ClaimDrafts => Set<ClaimDraft>();
    public DbSet<ClaimDraftDocument> ClaimDraftDocuments => Set<ClaimDraftDocument>();
    public DbSet<ClaimEvaluation> ClaimEvaluations => Set<ClaimEvaluation>();
    public DbSet<EvaluationLineItem> EvaluationLineItems => Set<EvaluationLineItem>();
    public DbSet<ClaimAiSummary> ClaimAiSummaries => Set<ClaimAiSummary>();
    public DbSet<DocumentAnalysis> DocumentAnalyses => Set<DocumentAnalysis>();
    public DbSet<ClaimSettlement> ClaimSettlements => Set<ClaimSettlement>();
    public DbSet<AiUsageRecord> AiUsageRecords => Set<AiUsageRecord>();
    public DbSet<ClaimPendingDocument> ClaimPendingDocuments => Set<ClaimPendingDocument>();
    public DbSet<ClaimEvidenceFinding> ClaimEvidenceFindings => Set<ClaimEvidenceFinding>();
    public DbSet<ClaimIncidentTypeCorrection> ClaimIncidentTypeCorrections => Set<ClaimIncidentTypeCorrection>();
    public DbSet<ClaimInvestigation> ClaimInvestigations => Set<ClaimInvestigation>();
    public DbSet<VehicleRequest> VehicleRequests => Set<VehicleRequest>();
    public DbSet<ReferenceCode> ReferenceCodes => Set<ReferenceCode>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Required by IdentityDbContext to configure the AspNetUsers/AspNetRoles/etc. tables.
        base.OnModelCreating(modelBuilder);
        AddDates(modelBuilder);

        // Stage 9a: names for the stored numbers, one per kind and code (Services/ReferenceCodes.cs).
        modelBuilder.Entity<ReferenceCode>(e =>
        {
            e.HasKey(c => new { c.Kind, c.Code });
            e.Property(c => c.Kind).HasMaxLength(60);
            e.Property(c => c.Name).HasMaxLength(100);
        });

        // Policy and claim numbers (PA01, PH01, CL01…) come from SQL Server sequences created by the
        // Phase1Numbering migration with NO CACHE (EF can't express that), so they aren't part of this
        // model; see Services/Numbering.cs. Numbers are unique, and so are the pre-Phase 1 numbers kept
        // for lookups.
        // Stage 6: one record per person. Among records with a login (not waiting for sign-up, not merged into
        // another), an email belongs to one person. Records waiting for their holder may share it until linked.
        modelBuilder.Entity<Customer>(e =>
        {
            e.Property(c => c.Email).HasMaxLength(256);
            e.HasIndex(c => c.Email).IsUnique().HasFilter("[AwaitingSignUp] = 0 AND [MergedIntoCustomerId] IS NULL");
            e.HasOne<Customer>().WithMany().HasForeignKey(c => c.MergedIntoCustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(c => c.GenerationRunId);
        });

        modelBuilder.Entity<Policy>(e =>
        {
            e.Property(p => p.PolicyNumber).HasMaxLength(20);
            e.Property(p => p.LegacyPolicyNumber).HasMaxLength(20);
            e.HasIndex(p => p.PolicyNumber).IsUnique();
            e.HasIndex(p => p.LegacyPolicyNumber).IsUnique().HasFilter("[LegacyPolicyNumber] IS NOT NULL");
            e.HasIndex(p => p.ProductLine);
            e.HasIndex(p => p.GenerationRunId);
            // Stage 6: the state it's written in, and whether it's in force.
            e.Property(p => p.State).HasMaxLength(2);
            e.HasIndex(p => p.Status);
        });

        // Which coverages each product offers (LOB Phase 0). In effect from 2000 so historical policies
        // qualify too: Personal Auto's five (Phase 0) and Homeowners' six (Phase 4a); other products
        // get theirs in their own LOB phase.
        modelBuilder.Entity<CoverageDefinition>(e =>
        {
            e.HasKey(d => new { d.CoverageType, d.ProductLine });
            e.Property(d => d.DisplayName).HasMaxLength(60);
            var offered = new[]
            {
                (ProductLine.Auto, new[] { CoverageType.Collision, CoverageType.Comprehensive, CoverageType.PropertyDamageLiability,
                    CoverageType.BodilyInjuryLiability, CoverageType.RoadsideMobility }),
                (ProductLine.Homeowners, new[] { CoverageType.Dwelling, CoverageType.OtherStructures, CoverageType.PersonalProperty,
                    CoverageType.LossOfUse, CoverageType.PersonalLiability, CoverageType.MedicalPayments }),
                // Stage 5: the other eleven products (their policies come from the data generator).
                (ProductLine.CommercialAuto, new[] { CoverageType.Collision, CoverageType.Comprehensive, CoverageType.PropertyDamageLiability,
                    CoverageType.BodilyInjuryLiability, CoverageType.HiredAndNonOwnedAuto }),
                (ProductLine.DwellingFire, new[] { CoverageType.Dwelling, CoverageType.OtherStructures, CoverageType.FairRentalValue,
                    CoverageType.PersonalLiability }),
                (ProductLine.Renters, new[] { CoverageType.PersonalProperty, CoverageType.LossOfUse, CoverageType.PersonalLiability,
                    CoverageType.MedicalPayments }),
                (ProductLine.Condo, new[] { CoverageType.Dwelling, CoverageType.PersonalProperty, CoverageType.LossOfUse,
                    CoverageType.PersonalLiability, CoverageType.MedicalPayments, CoverageType.LossAssessment }),
                (ProductLine.GeneralLiability, new[] { CoverageType.BodilyInjuryAndPropertyDamage, CoverageType.PersonalAndAdvertisingInjury,
                    CoverageType.PremisesMedicalPayments, CoverageType.DamageToRentedPremises }),
                (ProductLine.ProfessionalLiability, new[] { CoverageType.ProfessionalLiability }),
                (ProductLine.Cyber, new[] { CoverageType.BreachResponse, CoverageType.CyberBusinessInterruption,
                    CoverageType.NetworkSecurityAndPrivacyLiability }),
                (ProductLine.EmploymentPractices, new[] { CoverageType.EmploymentPracticesLiability }),
                (ProductLine.DirectorsAndOfficers, new[] { CoverageType.DirectorsAndOfficersSideA, CoverageType.DirectorsAndOfficersSideB,
                    CoverageType.DirectorsAndOfficersSideC }),
                (ProductLine.MedicalMalpractice, new[] { CoverageType.MedicalProfessionalLiability }),
                (ProductLine.WorkersComp, new[] { CoverageType.WorkersCompensation, CoverageType.EmployersLiability }),
            };
            e.HasData(offered.SelectMany(o => o.Item2.Select(type => new CoverageDefinition
            {
                CoverageType = type, ProductLine = o.Item1,
                // Condo's Dwelling is the walls-in cover (HO-6 Coverage A).
                DisplayName = o.Item1 == ProductLine.Condo && type == CoverageType.Dwelling ? "Dwelling (walls-in)" : CoverageComponents.Label(type),
                IsActive = true, EffectiveDate = new DateOnly(2000, 1, 1),
            })));
        });

        // The home on a Homeowners policy (LOB Phase 4a): one per policy, removed with it.
        modelBuilder.Entity<InsuredProperty>(e =>
        {
            e.HasIndex(x => x.PolicyId).IsUnique();
            e.Property(x => x.Street).HasMaxLength(200);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.State).HasMaxLength(2);
            e.Property(x => x.Zip).HasMaxLength(5);
            e.Property(x => x.ReplacementCost).HasPrecision(18, 2);
            e.Property(x => x.MortgageCompany).HasMaxLength(200);
            e.Property(x => x.MortgageLoanNumber).HasMaxLength(60);
        });
        // The business on a commercial policy (stage 5): one per policy, removed with it.
        modelBuilder.Entity<InsuredBusiness>(e =>
        {
            e.HasIndex(x => x.PolicyId).IsUnique();
            e.Property(x => x.LegalName).HasMaxLength(200);
            e.Property(x => x.Industry).HasMaxLength(100);
            e.Property(x => x.State).HasMaxLength(2);
            e.Property(x => x.AnnualRevenue).HasPrecision(18, 2);
            e.Property(x => x.AnnualPayroll).HasPrecision(18, 2);
        });
        modelBuilder.Entity<Policy>().HasOne(p => p.InsuredBusiness).WithOne().HasForeignKey<InsuredBusiness>(b => b.PolicyId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<PolicyTerm>().Property(t => t.WrittenPremium).HasPrecision(18, 2);
        modelBuilder.Entity<PolicyCoverage>().Property(c => c.AggregateLimit).HasPrecision(18, 2);

        // Which kinds of claim each adjuster handles (LOB Phase 4b).
        modelBuilder.Entity<EmployeeSpecialty>(e =>
        {
            e.HasKey(x => new { x.EmployeeId, x.Family });
            e.HasOne(x => x.Employee).WithMany(x => x.Specialties).HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<Policy>().HasOne(p => p.InsuredProperty).WithOne().HasForeignKey<InsuredProperty>(x => x.PolicyId);
        modelBuilder.Entity<Employee>().HasIndex(x => x.GenerationRunId);
        modelBuilder.Entity<Claim>(e =>
        {
            e.Property(c => c.ClaimNumber).HasMaxLength(20);
            e.Property(c => c.LegacyClaimNumber).HasMaxLength(20);
            e.HasIndex(c => c.ClaimNumber).IsUnique();
            e.HasIndex(c => c.GenerationRunId);
            e.HasIndex(c => c.LegacyClaimNumber).IsUnique().HasFilter("[LegacyClaimNumber] IS NOT NULL");

            // LOB Phase 1: the Auto family's details live in their own table, one row per Auto claim
            // (keyed by ClaimId, removed with the claim), and are always loaded with the claim.
            e.OwnsOne(c => c.Auto, a =>
            {
                a.ToTable("AutoClaimDetails");
                // Stage 6: each claim-detail table keeps its own created and last-changed dates.
                a.Property<DateTime>(CreatedAtColumn);
                a.Property<DateTime>(LastChangedAtColumn);
                a.WithOwner().HasForeignKey("ClaimId");
                a.HasOne(d => d.Vehicle).WithMany().HasForeignKey(d => d.VehicleId).OnDelete(DeleteBehavior.Restrict);
            });
            e.Navigation(c => c.Auto).IsRequired(false);

            // LOB Phase 4b: the Property family's details, one row per home claim, loaded with the claim.
            e.OwnsOne(c => c.Property, p =>
            {
                p.ToTable("PropertyClaimDetails");
                // Stage 6: each claim-detail table keeps its own created and last-changed dates.
                p.Property<DateTime>(CreatedAtColumn);
                p.Property<DateTime>(LastChangedAtColumn);
                p.WithOwner().HasForeignKey("ClaimId");
                p.HasOne(d => d.InsuredProperty).WithMany().HasForeignKey(d => d.InsuredPropertyId).OnDelete(DeleteBehavior.Restrict);
                p.Property(d => d.FireReportNumber).HasMaxLength(60);
            });
            e.Navigation(c => c.Property).IsRequired(false);

            // Stage 5: Liability and Workers' Comp claims' details, one row per claim, loaded with it.
            e.OwnsOne(c => c.Liability, l =>
            {
                l.ToTable("LiabilityClaimDetails");
                // Stage 6: each claim-detail table keeps its own created and last-changed dates.
                l.Property<DateTime>(CreatedAtColumn);
                l.Property<DateTime>(LastChangedAtColumn);
                l.WithOwner().HasForeignKey("ClaimId");
                l.Property(d => d.DefenseCounsel).HasMaxLength(200);
            });
            e.Navigation(c => c.Liability).IsRequired(false);
            e.OwnsOne(c => c.WorkersComp, w =>
            {
                w.ToTable("WorkersCompClaimDetails");
                // Stage 6: each claim-detail table keeps its own created and last-changed dates.
                w.Property<DateTime>(CreatedAtColumn);
                w.Property<DateTime>(LastChangedAtColumn);
                w.WithOwner().HasForeignKey("ClaimId");
                w.Property(d => d.InjuredEmployeeName).HasMaxLength(200);
                w.Property(d => d.JobTitle).HasMaxLength(100);
                w.Property(d => d.BodyPart).HasMaxLength(100);
            });
            e.Navigation(c => c.WorkersComp).IsRequired(false);


            // LOB Phase 2: who is claiming. A third party is kept as long as a claim names them.
            e.HasOne(c => c.ThirdPartyClaimant).WithMany().HasForeignKey(c => c.ThirdPartyClaimantId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        // LOB Phase 3: the claim's money record and status history, by claim and date.
        modelBuilder.Entity<ClaimTransaction>(e =>
        {
            e.HasIndex(t => new { t.ClaimId, t.EffectiveDate });
            e.Property(t => t.Amount).HasPrecision(18, 2);
            e.Property(t => t.Reason).HasMaxLength(200);
        });
        // Stage 10: events waiting to go to Fabric; the sender looks for the unsent ones.
        modelBuilder.Entity<OutboxEvent>(e =>
        {
            e.Property(o => o.EventType).HasMaxLength(40);
            e.HasIndex(o => o.SentAt);
        });

        modelBuilder.Entity<ClaimStatusChange>(e =>
        {
            e.ToTable("ClaimStatusHistory");
            e.HasIndex(h => new { h.ClaimId, h.ChangedAt });
        });
        modelBuilder.Entity<Claim>().Property(c => c.ReportedLossAmount).HasPrecision(18, 2);
        modelBuilder.Entity<ThirdPartyClaimant>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.Phone).HasMaxLength(40);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.AttorneyName).HasMaxLength(200);
            e.Property(x => x.AttorneyContact).HasMaxLength(300);
            e.Property(x => x.DemandAmount).HasPrecision(18, 2);
        });

        // Policy terms: numbered 1, 2… per policy, each ending after it starts. (Id, PolicyId) is a key
        // too, so a claim's term can be required to belong to the claim's own policy.
        modelBuilder.Entity<PolicyTerm>(e =>
        {
            e.HasIndex(t => new { t.PolicyId, t.TermNumber }).IsUnique();
            e.HasAlternateKey(t => new { t.Id, t.PolicyId });
            e.ToTable(t => t.HasCheckConstraint("CK_PolicyTerms_Dates", "[ExpirationDate] > [EffectiveDate]"));
        });
        modelBuilder.Entity<PolicyCoverage>()
            .HasOne(pc => pc.PolicyTerm)
            .WithMany(t => t.Coverages)
            .HasForeignKey(pc => pc.PolicyTermId)
            .OnDelete(DeleteBehavior.Restrict);   // a term's coverages are its history
        modelBuilder.Entity<PolicyCoverage>()
            .HasIndex(pc => new { pc.PolicyTermId, pc.CoverageType })
            .IsUnique();
        modelBuilder.Entity<Claim>()
            .HasOne(c => c.PolicyTerm)
            .WithMany()
            .HasForeignKey(c => new { c.PolicyTermId, c.PolicyId })
            .HasPrincipalKey(t => new { t.Id, t.PolicyId });

        // Indexed since every "get this claim's activity" query filters by it.
        modelBuilder.Entity<ActivityLog>()
            .HasIndex(a => a.ClaimId);

        // One record per finding of a claim's evidence check.
        modelBuilder.Entity<ClaimEvidenceFinding>(e =>
        {
            e.HasIndex(x => new { x.ClaimId, x.FindingKey }).IsUnique();
            e.Property(x => x.FindingKey).HasMaxLength(100);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Note).HasMaxLength(500);
        });
        modelBuilder.Entity<ClaimIncidentTypeCorrection>(e =>
        {
            e.HasIndex(x => x.ClaimId);
            e.Property(x => x.FromCoverage).HasMaxLength(100);
            e.Property(x => x.ToCoverage).HasMaxLength(100);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.CustomerVersionPaysMore).HasPrecision(18, 2);
        });
        modelBuilder.Entity<InformationRequest>().Property(x => x.EvidenceFindingKey).HasMaxLength(100);
        modelBuilder.Entity<VehicleRequest>(e =>
        {
            e.HasIndex(x => new { x.Status, x.RequestedAt });
            e.Property(x => x.Vin).HasMaxLength(17);
            e.Property(x => x.LicensePlate).HasMaxLength(20);
            e.Property(x => x.Make).HasMaxLength(60);
            e.Property(x => x.Model).HasMaxLength(80);
            e.Property(x => x.BodyType).HasMaxLength(120);
            e.Property(x => x.DecisionReason).HasMaxLength(500);
            e.Property(x => x.VehicleValue).HasPrecision(18, 2);
        });
        modelBuilder.Entity<ClaimInvestigation>(e =>
        {
            e.HasIndex(x => x.ClaimId);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.Findings).HasMaxLength(1000);
        });

        modelBuilder.Entity<AppUser>()
            .HasOne(u => u.Customer)
            .WithMany()
            .HasForeignKey(u => u.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<AppUser>()
            .HasOne(u => u.Employee)
            .WithMany()
            .HasForeignKey(u => u.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        // Lookups by (Policy, CoverageType). Unique per term (above), not per policy: a renewed policy has
        // one row per coverage in each term (stage 5).
        modelBuilder.Entity<PolicyCoverage>()
            .HasIndex(pc => new { pc.PolicyId, pc.CoverageType });

        modelBuilder.Entity<Vehicle>()
            .HasIndex(v => v.VIN)
            .IsUnique();

        // A vehicle appears on a given policy at most once.
        modelBuilder.Entity<PolicyVehicle>()
            .HasIndex(pv => new { pv.PolicyId, pv.VehicleId })
            .IsUnique();

        // Kinds of home item and their typical lifespans (LOB Phase 4c). Ids are fixed: lines keep them.
        modelBuilder.Entity<ItemLifespan>().Property(i => i.Name).HasMaxLength(80);
        modelBuilder.Entity<ItemLifespan>().HasData(
            new ItemLifespan { Id = 1, Name = "Cabinets", ForCoverage = CoverageType.Dwelling, LifespanYears = 20, SortOrder = 1 },
            new ItemLifespan { Id = 2, Name = "Countertops", ForCoverage = CoverageType.Dwelling, LifespanYears = 20, SortOrder = 2 },
            new ItemLifespan { Id = 3, Name = "Fixtures and built-in appliances", ForCoverage = CoverageType.Dwelling, LifespanYears = 12, SortOrder = 3 },
            new ItemLifespan { Id = 4, Name = "Walls and ceilings", ForCoverage = CoverageType.Dwelling, LifespanYears = 70, SortOrder = 4 },
            new ItemLifespan { Id = 5, Name = "Paint and wallpaper", ForCoverage = CoverageType.Dwelling, LifespanYears = 10, SortOrder = 5 },
            new ItemLifespan { Id = 6, Name = "Carpet", ForCoverage = CoverageType.Dwelling, LifespanYears = 10, SortOrder = 6 },
            new ItemLifespan { Id = 7, Name = "Hard flooring (wood, tile)", ForCoverage = CoverageType.Dwelling, LifespanYears = 40, SortOrder = 7 },
            new ItemLifespan { Id = 8, Name = "Roof", ForCoverage = CoverageType.Dwelling, LifespanYears = 20, SortOrder = 8 },
            new ItemLifespan { Id = 9, Name = "Doors and windows", ForCoverage = CoverageType.Dwelling, LifespanYears = 30, SortOrder = 9 },
            new ItemLifespan { Id = 10, Name = "Electrical and plumbing", ForCoverage = CoverageType.Dwelling, LifespanYears = 40, SortOrder = 10 },
            new ItemLifespan { Id = 11, Name = "Cleaning, labor and debris removal", ForCoverage = CoverageType.Dwelling, LifespanYears = null, SortOrder = 11 },
            new ItemLifespan { Id = 12, Name = "Furniture", ForCoverage = CoverageType.PersonalProperty, LifespanYears = 12, SortOrder = 12 },
            new ItemLifespan { Id = 13, Name = "Electronics", ForCoverage = CoverageType.PersonalProperty, LifespanYears = 6, SortOrder = 13 },
            new ItemLifespan { Id = 14, Name = "Large appliances", ForCoverage = CoverageType.PersonalProperty, LifespanYears = 12, SortOrder = 14 },
            new ItemLifespan { Id = 15, Name = "Small appliances", ForCoverage = CoverageType.PersonalProperty, LifespanYears = 10, SortOrder = 15 },
            new ItemLifespan { Id = 16, Name = "Clothing and textiles", ForCoverage = CoverageType.PersonalProperty, LifespanYears = 5, SortOrder = 16 },
            new ItemLifespan { Id = 17, Name = "Kitchenware and dishes", ForCoverage = CoverageType.PersonalProperty, LifespanYears = 15, SortOrder = 17 },
            new ItemLifespan { Id = 18, Name = "Food and supplies", ForCoverage = CoverageType.PersonalProperty, LifespanYears = null, SortOrder = 18 });
        modelBuilder.Entity<EvaluationLineItem>()
            .HasOne(l => l.ItemLifespan).WithMany().HasForeignKey(l => l.ItemLifespanId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EvaluationLineItem>().Property(l => l.WearOverrideReason).HasMaxLength(500);
        modelBuilder.Entity<ClaimSettlement>().Property(s => s.SecondPaymentReference).HasMaxLength(100);
        modelBuilder.Entity<ClaimSettlement>().Property(s => s.SecondPaymentNote).HasMaxLength(1000);
        modelBuilder.Entity<ClaimSettlement>().Property(s => s.HeldBackReleaseReason).HasMaxLength(500);

        // Exactly one benchmark per (vehicle class, repair category).
        modelBuilder.Entity<RepairBenchmark>()
            .HasIndex(b => new { b.VehicleClass, b.RepairCategory })
            .IsUnique();

        // ClaimCoverage is a pure join row with no standalone meaning once its claim is
        // gone, so it cascades from Claim (mirrors the existing PolicyCoverage-from-Policy
        // cascade precedent). It must NOT cascade from PolicyCoverage, though — deleting a
        // PolicyCoverage that's actually been claimed against would silently corrupt a
        // claim's history, so that side stays Restrict.
        modelBuilder.Entity<ClaimCoverage>()
            .HasOne(cc => cc.Claim)
            .WithMany(c => c.ClaimCoverages)
            .HasForeignKey(cc => cc.ClaimId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ClaimCoverage>()
            .HasOne(cc => cc.PolicyCoverage)
            .WithMany(pc => pc.ClaimCoverages)
            .HasForeignKey(cc => cc.PolicyCoverageId)
            .OnDelete(DeleteBehavior.Restrict);

        // One row per version of a coverage's evaluation.
        modelBuilder.Entity<ClaimEvaluation>()
            .HasIndex(e => new { e.ClaimCoverageId, e.Version })
            .IsUnique();

        // One settlement record per claim. No inverse navigation on Claim (see ClaimSettlement).
        modelBuilder.Entity<ClaimSettlement>()
            .HasOne(s => s.Claim)
            .WithOne()
            .HasForeignKey<ClaimSettlement>(s => s.ClaimId);

        modelBuilder.Entity<ClaimSettlement>()
            .HasOne(s => s.StartedByEmployee)
            .WithMany()
            .HasForeignKey(s => s.StartedByEmployeeId);

        modelBuilder.Entity<ClaimSettlement>()
            .HasOne(s => s.RecordedByEmployee)
            .WithMany()
            .HasForeignKey(s => s.RecordedByEmployeeId);

        modelBuilder.Entity<InformationRequest>()
            .HasOne(r => r.WithdrawnByEmployee)
            .WithMany()
            .HasForeignKey(r => r.WithdrawnByEmployeeId);

        // Unlike Claim/ClaimDocument (historical, never deleted), a ClaimDraft is
        // deliberately ephemeral: deleting it (Start Over, or after a successful finalize)
        // should clean up its documents in the same operation.
        modelBuilder.Entity<ClaimDraftDocument>()
            .HasOne(d => d.ClaimDraft)
            .WithMany(d => d.Documents)
            .HasForeignKey(d => d.ClaimDraftId)
            .OnDelete(DeleteBehavior.Cascade);

        // A customer is never actually deleted by any endpoint in this app, but keep the
        // same "never cascade across a major entity boundary" posture as everything below.
        modelBuilder.Entity<ClaimDraft>()
            .HasOne(d => d.Customer)
            .WithMany()
            .HasForeignKey(d => d.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        // A customer's inbox: newest first, and the unread count.
        modelBuilder.Entity<CustomerMessage>(e =>
        {
            e.HasIndex(m => new { m.CustomerId, m.CreatedAt });
            e.HasIndex(m => new { m.CustomerId, m.ReadAt });
        });

        // The daily AI limit counts one customer's records for today.
        modelBuilder.Entity<AiUsageRecord>()
            .HasIndex(r => new { r.CustomerId, r.CreatedAt });

        // Claims and their related records are historical data: deleting a Customer,
        // Policy, Department, or Employee must never cascade-delete them. This also
        // avoids SQL Server's "multiple cascade paths" restriction, since e.g. a Claim
        // is otherwise reachable from Customer both directly and via Policy.
        // Scoped to these domain entities only, so Identity's own tables
        // (AspNetUserRoles/UserClaims/UserLogins/UserTokens) keep their normal
        // cascade-delete behavior and deleting a user still cleans up its Identity rows.
        var domainEntityTypes = new[]
        {
            typeof(Customer), typeof(Policy), typeof(PolicyTerm), typeof(Employee), typeof(Department),
            typeof(Claim), typeof(ClaimDocument), typeof(ClaimNote), typeof(InformationRequest),
            typeof(Vehicle), typeof(PolicyVehicle), typeof(ClaimEvaluation), typeof(EvaluationLineItem), typeof(ClaimAiSummary), typeof(DocumentAnalysis),
            typeof(ClaimSettlement), typeof(AiUsageRecord), typeof(ClaimPendingDocument),
            typeof(ClaimEvidenceFinding), typeof(ClaimIncidentTypeCorrection), typeof(ClaimInvestigation), typeof(VehicleRequest), typeof(CustomerMessage)
        };

        foreach (var foreignKey in modelBuilder.Model.GetEntityTypes()
                     .Where(entityType => domainEntityTypes.Contains(entityType.ClrType))
                     .SelectMany(entityType => entityType.GetForeignKeys()))
        {
            foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }

    // Stage 6: created and last-changed dates on the main tables, so Fabric's copy job can take only the rows changed
    // since its last run. They live in the database only (shadow properties): the API and screens don't change.
    public const string CreatedAtColumn = "CreatedAt";
    public const string LastChangedAtColumn = "LastChangedAt";

    private static readonly Type[] DatedTables =
    {
        typeof(Customer), typeof(Employee), typeof(EmployeeSpecialty), typeof(Policy), typeof(PolicyTerm), typeof(PolicyCoverage),
        typeof(Vehicle), typeof(PolicyVehicle), typeof(InsuredProperty), typeof(InsuredBusiness),
        typeof(Claim), typeof(ClaimCoverage), typeof(ThirdPartyClaimant), typeof(ClaimSettlement),
    };

    private static void AddDates(ModelBuilder modelBuilder)
    {
        foreach (var type in DatedTables)
        {
            var entity = modelBuilder.Entity(type);
            if (type.GetProperty(CreatedAtColumn) is null) entity.Property<DateTime>(CreatedAtColumn);
            entity.Property<DateTime>(LastChangedAtColumn);
        }
    }

    // LOB Phase 3: every save records each claim's new status in ClaimStatusHistory, wherever the
    // status was changed, so the history can't miss a change. Stage 6: and stamps the dates above.
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RecordStatusChanges();
        StampDates();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        RecordStatusChanges();
        StampDates();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // Stage 6: saves that belong together (sign-up, issuing a policy, filing a claim) are committed together or not
    // at all. It runs through the execution strategy, so Azure SQL's automatic retry still works: a retry is rare
    // (the connection dropped mid-way) and starts clean, with the work reloading what it needs. Inside a transaction
    // already, it joins it; on a database without transactions (the in-memory test database) it just runs the work.
    public async Task<T> AllOrNothingAsync<T>(Func<Task<T>> work, Func<T, bool> keep)
    {
        if (!Database.IsRelational() || Database.CurrentTransaction is not null) return await work();
        var attempt = 0;
        return await Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            if (attempt++ > 0) ChangeTracker.Clear();
            await using var transaction = await Database.BeginTransactionAsync();
            var result = await work();
            if (keep(result)) await transaction.CommitAsync();
            else await transaction.RollbackAsync();
            return result;
        });
    }

    private static bool IsDecision(ClaimStatus status) => status is ClaimStatus.Approved or ClaimStatus.Denied;

    // A row's last-changed date is the save that added or changed it; a new row's created date is set unless the
    // code already gave one (a back-dated claim, the data generator).
    private void StampDates()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified).ToList())
        {
            if (entry.Metadata.FindProperty(LastChangedAtColumn) is null) continue;
            entry.Property(LastChangedAtColumn).CurrentValue = now;
            if (entry.State == EntityState.Added && entry.Property(CreatedAtColumn).CurrentValue is DateTime created && created == default)
            {
                entry.Property(CreatedAtColumn).CurrentValue = now;
            }
        }
    }

    private void RecordStatusChanges()
    {
        foreach (var entry in ChangeTracker.Entries<Claim>().ToList())
        {
            if (entry.State == EntityState.Added)
            {
                // A new claim starts its history; one added already past New (demo seed) gets its
                // history rebuilt the same way as older claims. A claim added with its own exact
                // history (demo seed, data generator) keeps that.
                var ownHistory = ChangeTracker.Entries<ClaimStatusChange>()
                    .Any(h => h.State == EntityState.Added && h.Entity.Claim == entry.Entity);
                if (!ownHistory)
                {
                    ClaimStatusHistory.AddRange(ClaimHistoryBackfill.StatusRows(entry.Entity, lastActivityAt: null));
                }
                // Stage 6: a claim added already decided takes its decision date from its history.
                entry.Entity.DecidedAt ??= ChangeTracker.Entries<ClaimStatusChange>()
                    .Where(h => h.State == EntityState.Added && h.Entity.Claim == entry.Entity && IsDecision(h.Entity.ToStatus))
                    .OrderBy(h => h.Entity.ChangedAt).Select(h => (DateTime?)h.Entity.ChangedAt).FirstOrDefault();
            }
            else if (entry.State == EntityState.Modified)
            {
                var status = entry.Property(c => c.Status);
                if (status.IsModified && status.OriginalValue != status.CurrentValue)
                {
                    var changedAt = DateTime.UtcNow;
                    ClaimStatusHistory.Add(new ClaimStatusChange
                    {
                        Claim = entry.Entity, FromStatus = status.OriginalValue, ToStatus = status.CurrentValue, ChangedAt = changedAt,
                    });
                    // Stage 6: the first approval or denial is the claim's decision date.
                    if (IsDecision(status.CurrentValue)) entry.Entity.DecidedAt ??= changedAt;
                }
            }
        }
    }
}