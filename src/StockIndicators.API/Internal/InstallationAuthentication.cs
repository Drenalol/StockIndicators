using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Application.Auth;

namespace StockIndicators.Internal;

/// <summary>
/// The two ways into an installation: the operator's session cookie and the access token handed to a
/// machine, both meaning the same thing downstream - the installation's one account.
/// <para>
/// The composition is a policy scheme in front of the two real ones rather than a default
/// authorization policy that lists both. That difference is not cosmetic: an
/// <c>AuthorizationPolicy</c> seeded with schemes keeps them wherever it is reused, so
/// <c>[Authorize(AuthenticationSchemes = Cookies)]</c> on the token endpoint would still have
/// accepted a bearer token, and a credential that can issue credentials is not a read-only boundary
/// but a skeleton key. With the composite scheme, "which credential is this request carrying" is
/// answered once per request, and an endpoint that names a scheme means it.
/// </para>
/// </summary>
public static class InstallationAuthentication
{
  /// <summary>
  /// The composite scheme everything authenticates with. It is never a real handler: it forwards to
  /// one of the two schemes below, per request.
  /// </summary>
  public const string CompositeScheme = "CookieOrBearer";

  private const string BearerPrefix = "Bearer ";

  public static IServiceCollection AddInstallationAuthentication(this IServiceCollection services, TimeSpan sessionLifetime)
  {
    services
      .AddAuthentication(options =>
      {
        // Sign-in, sign-out and challenges stay with the cookie: a refusal is a 401 from the API,
        // the cookie is the only credential the browser writes, and the login endpoint already names
        // its scheme. Only authentication - the question of who is calling - is composite.
        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultAuthenticateScheme = CompositeScheme;
      })
      .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
      {
        options.Cookie.Name = LocalAuthOptions.CookieName;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = sessionLifetime;
        options.SlidingExpiration = true;
        options.Events.OnRedirectToLogin = context =>
        {
          context.Response.StatusCode = StatusCodes.Status401Unauthorized;
          return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
          context.Response.StatusCode = StatusCodes.Status403Forbidden;
          return Task.CompletedTask;
        };
      })
      // Bearer tokens for machines. Registering the scheme costs an installation nothing while it
      // holds no credential: the handler answers "not my request" before it would touch the
      // database, so a browser never pays for a surface it does not use.
      .AddScheme<AuthenticationSchemeOptions, AgentTokenAuthenticationHandler>(AgentPrincipal.SchemeName, _ => { })
      .AddPolicyScheme(CompositeScheme, "Session cookie or access token", options => options.ForwardDefaultSelector = context =>
        // The request says which credential it carries. A bearer header that turns out to be wrong is
        // answered as an anonymous request - the same shape as a cookie that does not validate - and
        // the rate limiter keeps the per-address ceiling for exactly those attempts.
        context.Request.Headers.Authorization.ToString().StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)
          ? AgentPrincipal.SchemeName
          : CookieAuthenticationDefaults.AuthenticationScheme);

    // The default policy says "authenticated", nothing more: the composite scheme above decides with
    // what, and a policy that named schemes here would leak them into every endpoint that inherits
    // the default (see the class summary).
    services.AddAuthorization();

    return services;
  }
}
