using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Helpers;

public static class RequestedDocumentTypesHelper
{
    public static string? Format(IEnumerable<ClaimDocumentType>? types)
    {
        if (types is null)
        {
            return null;
        }

        var distinct = types.Distinct().OrderBy(t => t).ToList();
        return distinct.Count == 0 ? null : string.Join(",", distinct.Select(t => (int)t));
    }

    public static List<ClaimDocumentType> Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return new List<ClaimDocumentType>();
        }

        return stored
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => (ClaimDocumentType)int.Parse(s))
            .ToList();
    }
}
