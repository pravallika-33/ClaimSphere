using ClaimSphere.Api.Data;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ClaimSphere.Api.Tests.Helpers;

public static class TestDraftReader
{
    // A reader with no AI configured, for tests that never read documents.
    public static DraftDocumentReader WithoutAi(ApplicationDbContext context, IFileStorage storage)
    {
        var options = Options.Create(new AiOptions());
        return new DraftDocumentReader(context, storage, new AiProviderRegistry(options), new FakeAiTextService(), options,
            NullLogger<DraftDocumentReader>.Instance);
    }
}
