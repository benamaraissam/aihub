using FluentValidation;
using McpStore.Application.DTOs;
using McpStore.Domain.Enums;
using McpStore.Domain.Rules;

namespace McpStore.Application.Validation;

internal static class Urls
{
    /// <summary>Remote endpoints must use https (loopback http is allowed for development).</summary>
    public static bool IsSecureRemote(string? url) =>
        string.IsNullOrEmpty(url)
        || (Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps
                || (uri.Scheme == Uri.UriSchemeHttp && (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)))));

    public static bool IsHttpUrl(string? url) =>
        string.IsNullOrEmpty(url)
        || (Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp));
}

public sealed class ServerVersionRequestValidator : AbstractValidator<ServerVersionRequest>
{
    public ServerVersionRequestValidator()
    {
        RuleFor(v => v.Version).NotEmpty().MaximumLength(50)
            .Matches(Naming.VersionRegex()).WithMessage("Version may only contain letters, digits, '.', '-' and '+'");
        RuleFor(v => v.RemoteUrl).Must(Urls.IsSecureRemote).WithMessage("remote_url must use https (http only on localhost / 127.0.0.1)");
        RuleFor(v => v.RemoteUrl).NotEmpty()
            .When(v => v.RegistryType == PackageRegistry.Remote || v.Transport != TransportType.Stdio)
            .WithMessage("A remote server needs a remote_url");
        RuleFor(v => v.PackageIdentifier).NotEmpty()
            .When(v => v.RegistryType != PackageRegistry.Remote && v.Transport == TransportType.Stdio)
            .WithMessage("A stdio package needs a package_identifier");
        RuleFor(v => v.PackageIdentifier).MaximumLength(300);
        RuleForEach(v => v.EnvVars).ChildRules(e => e.RuleFor(x => x.Name).NotEmpty().MaximumLength(200));
        RuleForEach(v => v.Headers).ChildRules(h => h.RuleFor(x => x.Name).NotEmpty().MaximumLength(200)
            .Matches("^[A-Za-z0-9!#$%&'*+.^_`|~-]+$").WithMessage("Header names may only contain letters, digits and - _ . (no spaces or colons)"));
        RuleForEach(v => v.Tools).ChildRules(t => t.RuleFor(x => x.Name).NotEmpty().MaximumLength(200));
        RuleForEach(v => v.BundledSkills).Matches(Naming.SkillNameRegex()).WithMessage("Bundled skills must be skill names");
    }
}

public sealed class BundledSkillsRequestValidator : AbstractValidator<BundledSkillsRequest>
{
    public const int MaxSkills = 50;

    public BundledSkillsRequestValidator()
    {
        RuleFor(r => r.BundledSkills).NotNull()
            .Must(s => s.Count <= MaxSkills).WithMessage($"A server bundles at most {MaxSkills} skills");
        RuleForEach(r => r.BundledSkills).Matches(Naming.SkillNameRegex()).WithMessage("Bundled skills must be skill names");
    }
}

public sealed class ServerCreateRequestValidator : AbstractValidator<ServerCreateRequest>
{
    public ServerCreateRequestValidator()
    {
        RuleFor(s => s.Name).NotEmpty().Length(3, 200)
            .Matches(Naming.ServerNameRegex()).WithMessage("Use a reverse-DNS namespace/name, e.g. io.contoso.mcp/weather");
        RuleFor(s => s.Title).NotEmpty().Length(2, 200);
        RuleFor(s => s.Summary).NotEmpty().Length(10, 500);
        RuleFor(s => s.Readme).MaximumLength(100_000);
        RuleFor(s => s.Tags).Must(t => t.Count <= Naming.MaxTags).WithMessage($"At most {Naming.MaxTags} tags");
        RuleFor(s => s.IconUrl).Must(Urls.IsHttpUrl).WithMessage("Must be an http(s) URL");
        RuleFor(s => s.Homepage).Must(Urls.IsHttpUrl).WithMessage("Must be an http(s) URL");
        RuleFor(s => s.RepositoryUrl).Must(Urls.IsHttpUrl).WithMessage("Must be an http(s) URL");
        RuleFor(s => s.License).MaximumLength(100);
        RuleFor(s => s.InitialVersion).NotNull().SetValidator(new ServerVersionRequestValidator()!);
    }
}

public sealed class ServerUpdateRequestValidator : AbstractValidator<ServerUpdateRequest>
{
    public ServerUpdateRequestValidator()
    {
        RuleFor(s => s.Title!).Length(2, 200).When(s => s.Title is not null);
        RuleFor(s => s.Summary!).Length(10, 500).When(s => s.Summary is not null);
        RuleFor(s => s.Tags!).Must(t => t.Count <= Naming.MaxTags).When(s => s.Tags is not null).WithMessage($"At most {Naming.MaxTags} tags");
        RuleFor(s => s.Homepage).Must(Urls.IsHttpUrl).WithMessage("Must be an http(s) URL");
        RuleFor(s => s.RepositoryUrl).Must(Urls.IsHttpUrl).WithMessage("Must be an http(s) URL");
        RuleFor(s => s.IconUrl).Must(Urls.IsHttpUrl).WithMessage("Must be an http(s) URL");
    }
}

public sealed class ReviewRequestValidator : AbstractValidator<ReviewRequest>
{
    public ReviewRequestValidator()
    {
        RuleFor(r => r.Rating).InclusiveBetween(1, 5);
        RuleFor(r => r.Title).MaximumLength(200);
        RuleFor(r => r.Body).MaximumLength(4000);
    }
}

public sealed class SkillPublishRequestValidator : AbstractValidator<SkillPublishRequest>
{
    public SkillPublishRequestValidator()
    {
        RuleFor(s => s.Version).NotEmpty().MaximumLength(50)
            .Matches(Naming.VersionRegex()).WithMessage("Version may only contain letters, digits, '.', '-' and '+'");
        RuleForEach(s => s.Files).ChildRules(f => f.RuleFor(x => x.Path).NotEmpty().MaximumLength(512));
        RuleFor(s => s.Tags).Must(t => t.Count <= Naming.MaxTags).WithMessage($"At most {Naming.MaxTags} tags");
        RuleFor(s => s.RepositoryUrl).Must(Urls.IsHttpUrl).WithMessage("Must be an http(s) URL");
    }
}

public sealed class ModerationRequestValidator : AbstractValidator<ModerationRequest>
{
    public ModerationRequestValidator()
    {
        RuleFor(m => m.Status).IsInEnum();
        RuleFor(m => m.Note).MaximumLength(1000);
    }
}
