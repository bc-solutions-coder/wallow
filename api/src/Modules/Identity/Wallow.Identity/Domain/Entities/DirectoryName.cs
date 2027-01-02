using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Kernel.Domain;

namespace Wallow.Identity.Domain.Entities;

public readonly record struct DirectoryName
{
    public string Name { get; }
    public string Slug { get; }

    public DirectoryName(string name, string slug)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 256 || string.IsNullOrWhiteSpace(slug)
            || slug.Length > 256 || slug[0] == '-' || slug[^1] == '-'
            || slug.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
        {
            throw new BusinessRuleException(IdentityErrors.InvalidDirectoryName);
        }

        Name = name.Trim();
        Slug = slug.ToLowerInvariant();
    }
}
