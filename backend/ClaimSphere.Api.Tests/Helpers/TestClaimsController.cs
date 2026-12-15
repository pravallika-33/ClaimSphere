using System.Security.Claims;
using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ClaimSphere.Api.Tests.Helpers;

// Builds a ClaimsController the way DI does at runtime, including the real ActivityLogger
// reading the same HttpContext user, so tests exercise actual audit rows rather than a fake.
public static class TestClaimsController
{
    public static ClaimsController Build(ApplicationDbContext context, ClaimsPrincipal user)
    {
        var httpContext = new DefaultHttpContext { User = user };
        var activityLogger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = httpContext });
        var assignmentService = new AssignmentService(context);

        return new ClaimsController(
            context,
            assignmentService,
            new ClaimCreationService(context, assignmentService, activityLogger, new TestNumberGenerator()),
            activityLogger,
            new ClaimVerificationService(context, new ClaimEligibilityService(context)),
            new ClaimEvaluationService(context, activityLogger, new RepairBenchmarkService(context),
                Microsoft.Extensions.Options.Options.Create(new EvaluationOptions())),
            new ClaimSettlementService(context, activityLogger))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }
}
