namespace ClaimSphere.Api.Services;

// Stores files under <root>/uploads, using the same relative paths the app has always
// written ("uploads/<claimId>/<guid>.pdf", "uploads/drafts/<draftId>/..."), so existing
// StoragePath values keep resolving unchanged.
public class LocalFileStorage : IFileStorage
{
    private const string UploadsFolder = "uploads";

    private readonly string _rootPath;
    private readonly string _uploadsPath;

    public LocalFileStorage(string rootPath)
    {
        _rootPath = Path.GetFullPath(rootPath);
        _uploadsPath = Path.GetFullPath(Path.Combine(_rootPath, UploadsFolder));
    }

    public async Task SaveAsync(Stream content, string relativePath, CancellationToken cancellationToken = default)
    {
        var fullPath = Resolve(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        await using var file = File.Create(fullPath);
        await content.CopyToAsync(file, cancellationToken);
    }

    public Task<Stream?> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        var fullPath = Resolve(relativePath);
        Stream? stream = File.Exists(fullPath) ? File.OpenRead(fullPath) : null;
        return Task.FromResult(stream);
    }

    public Task<bool> ExistsAsync(string relativePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(File.Exists(Resolve(relativePath)));

    public Task MoveAsync(string fromRelativePath, string toRelativePath, CancellationToken cancellationToken = default)
    {
        var from = Resolve(fromRelativePath);
        var to = Resolve(toRelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        var fullPath = Resolve(relativePath);
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }

        return Task.CompletedTask;
    }

    public Task DeleteFolderAsync(string relativeFolder, CancellationToken cancellationToken = default)
    {
        var fullPath = Resolve(relativeFolder);
        if (Directory.Exists(fullPath))
        {
            Directory.Delete(fullPath, recursive: true);
        }

        return Task.CompletedTask;
    }

    // Every path must stay inside <root>/uploads — rejects "../" escapes and absolute paths.
    private string Resolve(string relativePath)
    {
        var fullPath = Path.GetFullPath(Path.Combine(_rootPath, relativePath));
        if (!fullPath.StartsWith(_uploadsPath + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Storage path '{relativePath}' is outside the uploads folder.");
        }

        return fullPath;
    }
}
