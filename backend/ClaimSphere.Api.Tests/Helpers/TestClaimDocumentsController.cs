using System.Security.Claims;
using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ClaimSphere.Api.Tests.Helpers;

// Builds a ClaimDocumentsController the way DI does at runtime (real ActivityLogger,
// ClaimDocumentService and storage), with files written to the given temp storage root.
public static class TestClaimDocumentsController
{
    // reader: how late uploads are read (A2); by default layout rules only, no AI.
    public static ClaimDocumentsController Build(ApplicationDbContext context, ClaimsPrincipal user, IFileStorage storage,
        ClaimSphere.Api.Services.Ai.DraftDocumentReader? reader = null)
    {
        var httpContext = new DefaultHttpContext { User = user };
        var activityLogger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = httpContext });

        return new ClaimDocumentsController(
            context,
            storage,
            new AssignmentService(context),
            activityLogger,
            new ClaimDocumentService(context, storage, activityLogger),
            new LateDocumentService(context, reader ?? TestDraftReader.WithoutAi(context, storage), new AssignmentService(context), activityLogger))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }

    public static IFormFile Pdf(string name = "estimate.pdf")
    {
        var bytes = "%PDF-1.7\n% test document\n%%EOF\n"u8.ToArray();
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "File", name);
    }
}
