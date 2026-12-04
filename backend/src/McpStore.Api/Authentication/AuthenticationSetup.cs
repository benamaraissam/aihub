using System.Security.Claims;
using McpStore.Api.DevIdp;
using McpStore.Application.Abstractions;
using McpStore.Application.Auth;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using McpStore.Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace McpStore.Api.Authentication;

/// <summary>Wires multi-provider OAuth 2.0 / OIDC bearer authentication (one JwtBearer scheme per provider, picked by issuer), personal access tokens and authorization policies.</summary>
public static class AuthenticationSetup
{
    public static IServiceCollection AddStoreAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var auth = AuthConfiguration.Read(configuration);
        var store = configuration.GetSection(StoreOptions.SectionName).Get<StoreOptions>() ?? new StoreOptions();

        // Fails fast on an incomplete provider (missing authority / client id).
        var providers = auth.ResolveProviders(store);

        services.AddHttpClient("oidc", c => c.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<AuthProviderRegistry>();
        services.AddHostedService<ProviderConfigurationReport>();
        services.AddSingleton<IOidcMetadataProvider, OidcMetadataProvider>();
        services.AddSingleton<StoreSigningKey>();
        services.AddSingleton<StoreSessionTokens>();
        services.AddSingleton<McpAccessTokens>();
        services.AddSingleton<Application.Abstractions.IMcpAccessTokenIssuer>(sp => sp.GetRequiredService<McpAccessTokens>());
        services.AddSingleton<ProviderTokenValidator>();
        services.AddHttpContextAccessor();
        services.AddScoped<Application.Abstractions.ICurrentUser, HttpCurrentUser>();
        if (providers.Any(p => p.IsDev))
        {
            services.AddSingleton<DevIdentityProvider>();
        }

        var builder = services.AddAuthentication(AuthSchemes.Store)
            .AddPolicyScheme(AuthSchemes.Store, "Bearer (JWT, opaque or personal access token)", o =>
            {
                o.ForwardDefaultSelector = context =>
                {
                    var registry = context.RequestServices.GetRequiredService<AuthProviderRegistry>();
                    var token = BearerToken.From(context.Request);
                    if (token is null)
                    {
                        return registry.Primary.Scheme;
                    }

                    if (token.StartsWith(ApiTokenEntity.Prefix, StringComparison.Ordinal))
                    {
                        return AuthSchemes.Pat;
                    }

                    if (token.Count(c => c == '.') != 2)
                    {
                        return registry.All.Any(p => p.UserInfoFallback) ? AuthSchemes.Opaque : registry.Primary.Scheme;
                    }

                    // Route the JWT to whoever issued it (the store itself, or a provider); signature, issuer and
                    // audience are validated by that scheme. The store issues two kinds, told apart by their 'typ'.
                    var jwt = UnvalidatedJwt(token);
                    if (jwt is not null && jwt.Issuer == context.RequestServices.GetRequiredService<StoreSigningKey>().Issuer)
                    {
                        return McpAccessTokens.IsAccessToken(jwt) ? AuthSchemes.McpAccess : AuthSchemes.Session;
                    }

                    if (registry.ForIssuer(jwt?.Issuer) is { } issuedBy)
                    {
                        return issuedBy.Scheme;
                    }

                    AuthLog.UnknownIssuer(
                        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(AuthLog.Category),
                        jwt?.Issuer ?? "unreadable token",
                        context.Request.Path,
                        registry.Primary.Scheme,
                        string.Join(", ", registry.All.SelectMany(p => p.ValidIssuers).Where(i => !i.EndsWith('/')).Distinct(StringComparer.Ordinal)));
                    return registry.Primary.Scheme;
                };
            })
            .AddScheme<AuthenticationSchemeOptions, PatAuthenticationHandler>(AuthSchemes.Pat, _ => { })
            .AddScheme<AuthenticationSchemeOptions, OpaqueTokenAuthenticationHandler>(AuthSchemes.Opaque, _ => { });

        builder.AddJwtBearer(AuthSchemes.Session, _ => { });
        services.AddOptions<JwtBearerOptions>(AuthSchemes.Session)
            .Configure<StoreSessionTokens, IOptions<AuthOptions>>((o, sessions, options) => ConfigureSessionBearer(o, sessions, options.Value));
        builder.AddJwtBearer(AuthSchemes.McpAccess, _ => { });
        services.AddOptions<JwtBearerOptions>(AuthSchemes.McpAccess)
            .Configure<StoreSigningKey, IOptions<AuthOptions>>((o, key, options) => McpAccessTokens.Configure(o, key, options.Value));

        foreach (var provider in providers)
        {
            var name = provider.Name;
            builder.AddJwtBearer(provider.Scheme, _ => { });
            services.AddOptions<JwtBearerOptions>(provider.Scheme)
                .Configure<AuthProviderRegistry, IOptions<AuthOptions>, IServiceProvider>((o, registry, options, sp) =>
                    ConfigureJwtBearer(o, registry.Find(name) ?? throw new InvalidOperationException($"Unknown auth provider '{name}'"), options.Value, sp));
        }

        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder(AuthSchemes.Store)
                .RequireAuthenticatedUser()
                .RequireClaim(StoreClaims.UserId)
                .Build())
            .AddPolicy(AuthSchemes.AdminPolicy, p => p
                .AddAuthenticationSchemes(AuthSchemes.Store)
                .RequireAuthenticatedUser()
                .RequireClaim(StoreClaims.IsAdmin, "true"));
        return services;
    }

    /// <summary>A JWT read without validation (only used to pick the validating scheme).</summary>
    private static JsonWebToken? UnvalidatedJwt(string token)
    {
        try
        {
            return new JsonWebTokenHandler().ReadJsonWebToken(token);
        }
        catch (ArgumentException)
        {
            // Includes SecurityTokenMalformedException: fall back to the primary provider, which rejects it.
            return null;
        }
    }

    /// <summary>Store session tokens: signed by <see cref="StoreSessionTokens"/>; the user is loaded by id (no provisioning).</summary>
    private static void ConfigureSessionBearer(JwtBearerOptions o, StoreSessionTokens sessions, AuthOptions auth)
    {
        o.MapInboundClaims = false;
        o.RequireHttpsMetadata = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = sessions.Issuer,
            ValidAudience = StoreSessionTokens.Audience,
            IssuerSigningKey = sessions.SigningKey,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(auth.ClockSkewSeconds),
            NameClaimType = "preferred_username",
            RoleClaimType = StoreClaims.Role,
        };
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var claims = context.Principal!.Claims.ToList();
                if (!Guid.TryParse(claims.FirstOrDefault(c => c.Type == "sub")?.Value, out var userId))
                {
                    context.Fail("Session token has no store user");
                    return;
                }

                var db = context.HttpContext.RequestServices.GetRequiredService<IStoreDbContext>();
                var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, context.HttpContext.RequestAborted);
                if (user is null)
                {
                    context.Fail("Session user no longer exists");
                    return;
                }

                var principal = new IdentityPrincipal
                {
                    Issuer = user.Issuer,
                    Subject = user.Subject,
                    Username = user.Username,
                    DisplayName = user.DisplayName,
                    Email = user.Email,
                    Roles = claims.Where(c => c.Type == "roles").Select(c => c.Value).Distinct(StringComparer.Ordinal).ToList(),
                    IsAdmin = user.IsAdmin,
                    ClientId = claims.FirstOrDefault(c => c.Type == "provider")?.Value,
                    TokenKind = TokenKinds.Session,
                };
                context.Principal = new ClaimsPrincipal(PrincipalFactory.StoreIdentity(user, principal, AuthSchemes.Session));
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                await AuthChallenge.WriteUnauthorizedAsync(context.HttpContext, Describe(context.AuthenticateFailure) ?? "Session expired");
            },
            OnForbidden = context => AuthChallenge.WriteForbiddenAsync(context.HttpContext),
        };
    }

    private static void ConfigureJwtBearer(JwtBearerOptions o, AuthProvider provider, AuthOptions auth, IServiceProvider services)
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuers = provider.ValidIssuers.ToList(),
            ValidateIssuer = true,
            ValidateAudience = provider.ValidAudiences.Count > 0,
            ValidAudiences = provider.ValidAudiences,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(auth.ClockSkewSeconds),
            NameClaimType = "preferred_username",
            RoleClaimType = StoreClaims.Role,
        };

        if (provider.IsDev)
        {
            // In-process issuer: validate with its key directly (no discovery round trip).
            var idp = services.GetRequiredService<DevIdentityProvider>();
            o.TokenValidationParameters.IssuerSigningKey = idp.SigningKey;
            o.RequireHttpsMetadata = false;
        }
        else
        {
            o.Authority = provider.Issuer;
            o.MetadataAddress = provider.DiscoveryUrl;
            o.RequireHttpsMetadata = provider.RequireHttpsMetadata;
            // JWKS are cached and refreshed automatically when an unknown 'kid' shows up.
            o.RefreshOnIssuerKeyNotFound = true;
        }

        o.Events = new JwtBearerEvents
        {
            OnAuthenticationFailed = context =>
            {
                var header = context.Request.Headers.Authorization.ToString();
                var (issuer, audience, clientApp, version, expires) = AuthLog.Describe(header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null);
                AuthLog.TokenRejected(
                    context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(AuthLog.Category),
                    provider.Name,
                    context.Request.Path,
                    Describe(context.Exception) ?? "rejected",
                    context.Exception.GetType().Name,
                    issuer, audience, clientApp, version, expires,
                    string.Join(", ", provider.ValidIssuers.Where(i => !i.EndsWith('/')).Distinct(StringComparer.Ordinal)),
                    provider.ValidAudiences.Count > 0 ? string.Join(", ", provider.ValidAudiences) : "(not validated)");
                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var principal = ClaimsNormalizer.Normalize(context.Principal!.Claims, auth, provider.Issuer, TokenKinds.Jwt, provider.RolesClaim);
                var provisioning = context.HttpContext.RequestServices.GetRequiredService<IUserProvisioningService>();
                var aborted = context.HttpContext.RequestAborted;
                try
                {
                    var user = await provisioning.UpsertAsync(principal, aborted);
                    context.Principal = new ClaimsPrincipal(PrincipalFactory.StoreIdentity(user, principal, AuthSchemes.Jwt));
                }
                catch (OperationCanceledException) when (aborted.IsCancellationRequested)
                {
                    // The client went away mid-request: nothing to authenticate, nothing to log as an error.
                    context.NoResult();
                }
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                await AuthChallenge.WriteUnauthorizedAsync(context.HttpContext, Describe(context.AuthenticateFailure));
            },
            OnForbidden = context => AuthChallenge.WriteForbiddenAsync(context.HttpContext),
        };
    }

    private static string? Describe(Exception? failure) => failure switch
    {
        null => null,
        SecurityTokenExpiredException => "Token has expired",
        SecurityTokenInvalidAudienceException => "Token audience is not accepted",
        SecurityTokenInvalidIssuerException => "Token issuer is not trusted",
        SecurityTokenSignatureKeyNotFoundException or SecurityTokenInvalidSignatureException => "Token signature is invalid",
        _ => "The access token is invalid",
    };
}
