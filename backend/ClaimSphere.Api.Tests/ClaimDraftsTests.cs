using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Intake;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Creating a draft right after the previous one is discarded ("Start Over") must produce a
// fresh draft — including when the old draft is deleted between being loaded and saved.
public class ClaimDraftsTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-drafts-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    private ClaimDraftsController Controller(ApplicationDbContext context, int customerId)
    {
        var httpContext = new DefaultHttpContext { User = TestPrincipal.ForCustomer(customerId) };
        var activityLogger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = httpContext });
        var assignmentService = new AssignmentService(context);
        var storage = new LocalFileStorage(_storageRoot);
        return new ClaimDraftsController(
            context,
            storage,
            new ClaimCreationService(context, assignmentService, activityLogger, new TestNumberGenerator()),
            TestDraftReader.WithoutAi(context, storage),
            new IntakeDraftService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }

    private static SaveClaimDraftRequest Request(int policyId, string description = "Draft") =>
        new(policyId, null, null, description, null, null, null, null, null, null, false, false, false, false, null, null, 1);

    private static int DraftId(IActionResult result) => result switch
    {
        CreatedResult created => Assert.IsType<ClaimDraftDto>(created.Value).Id,
        OkObjectResult ok => Assert.IsType<ClaimDraftDto>(ok.Value).Id,
        _ => throw new Xunit.Sdk.XunitException($"Unexpected result {result.GetType().Name}"),
    };

    [Fact]
    public async Task Create_WhenADraftExists_UpdatesAndReturnsIt()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = Controller(context, seed.CustomerA.Id);

        var first = DraftId(await controller.Create(Request(seed.PolicyA.Id, "first")));
        var second = await controller.Create(Request(seed.PolicyA.Id, "second"));

        Assert.IsType<OkObjectResult>(second);
        Assert.Equal(first, DraftId(second));
        Assert.Single(context.ClaimDrafts);
    }

    [Fact]
    public async Task Create_AfterStartOverDelete_CreatesAFreshDraft()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = Controller(context, seed.CustomerA.Id);
        var oldId = DraftId(await controller.Create(Request(seed.PolicyA.Id)));

        Assert.IsType<NoContentResult>(await controller.Delete(oldId));
        var result = await controller.Create(Request(seed.PolicyA.Id, "fresh"));

        Assert.IsType<CreatedResult>(result);
        Assert.NotEqual(oldId, DraftId(result));
    }

    [Fact]
    public async Task Create_WhenExistingDraftIsDeletedMidRequest_CreatesAFreshDraftInsteadOf500()
    {
        var root = new InMemoryDatabaseRoot();
        var name = Guid.NewGuid().ToString();
        var interceptor = new DeleteDraftsOnFirstSave(name, root);
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(name, root)
            .AddInterceptors(interceptor)
            .Options;

        using var context = new ApplicationDbContext(options);
        var seed = TestSeed.Build(context);
        var oldId = DraftId(await Controller(context, seed.CustomerA.Id).Create(Request(seed.PolicyA.Id)));
        context.ChangeTracker.Clear();

        // Arm the race: the next save finds the draft already deleted by another request.
        interceptor.Armed = true;
        var result = await Controller(context, seed.CustomerA.Id).Create(Request(seed.PolicyA.Id, "fresh"));

        Assert.IsType<CreatedResult>(result);
        var newId = DraftId(result);
        Assert.NotEqual(oldId, newId);
        using var check = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name, root).Options);
        Assert.Equal(new[] { newId }, check.ClaimDrafts.Select(d => d.Id).ToArray());
    }

    // Simulates a concurrent "Start Over" DELETE: just before the first armed save, removes
    // every draft through a separate context, so the pending update hits a missing row.
    private sealed class DeleteDraftsOnFirstSave : SaveChangesInterceptor
    {
        private readonly string _name;
        private readonly InMemoryDatabaseRoot _root;

        public DeleteDraftsOnFirstSave(string name, InMemoryDatabaseRoot root)
        {
            _name = name;
            _root = root;
        }

        public bool Armed { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed)
            {
                Armed = false;
                using var other = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                    .UseInMemoryDatabase(_name, _root).Options);
                other.ClaimDrafts.RemoveRange(other.ClaimDrafts);
                await other.SaveChangesAsync(cancellationToken);
            }

            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
