namespace ClaimSphere.Api.Services;

// All document file access goes through this interface, addressed by the relative
// StoragePath already stored on ClaimDocument/ClaimDraftDocument (e.g. "uploads/12/abc.pdf").
// LocalFileStorage keeps files on the API host's disk; a cloud implementation only needs
// a different DI registration.
public interface IFileStorage
{
    Task SaveAsync(Stream content, string relativePath, CancellationToken cancellationToken = default);

    // Null when the file does not exist. The caller owns (and disposes) the stream.
    Task<Stream?> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(string relativePath, CancellationToken cancellationToken = default);

    Task MoveAsync(string fromRelativePath, string toRelativePath, CancellationToken cancellationToken = default);

    // No-op when the file or folder does not exist.
    Task DeleteAsync(string relativePath, CancellationToken cancellationToken = default);

    Task DeleteFolderAsync(string relativeFolder, CancellationToken cancellationToken = default);
}
