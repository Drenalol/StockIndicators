using System.Security.Claims;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Envelope;
using StockIndicators.Mcp;

namespace StockIndicators.Internal;

/// <summary>
/// What a read-only token means in practice: state-changing calls made with it are refused.
/// <para>
/// The rule lives in the pipeline rather than in the use cases, for three reasons: a command must
/// not know how its caller proved itself, an agent should hit the limit before a validator runs,
/// and the same answer has to hold for every way into the installation, not only for the ones that
/// pass through an MVC filter.
/// </para>
/// </summary>
public static class AgentReadOnlyGuard
{
  public static IApplicationBuilder UseAgentReadOnlyGuard(this IApplicationBuilder app) =>
    app.UseMiddleware<AgentReadOnlyGuardMiddleware>();
}

public class AgentReadOnlyGuardMiddleware
{
  private readonly RequestDelegate _next;

  public AgentReadOnlyGuardMiddleware(RequestDelegate next) => _next = next;

  public async Task InvokeAsync(HttpContext context)
  {
    // The MCP endpoint answers one POST per call, whatever that call was, so the method carries no
    // information here; that endpoint refuses a read-only caller by tool name instead, where the
    // refusal can name the tool and stay inside the protocol an agent is reading.
    if (IsToolEndpoint(context.Request.Path) || IsAllowed(context.User, context.Request.Method))
    {
      await _next(context);
      return;
    }

    context.Response.StatusCode = StatusCodes.Status403Forbidden;

    // the same envelope every other refusal in this API answers with, so an agent reads one shape
    await context.Response.WriteAsJsonAsync(
      ErrorEnvelope.Create(StatusCodes.Status403Forbidden, "This access token is read-only, state-changing calls are refused"));
  }

  /// <summary>
  /// Whether this request belongs to the machine surface rather than to the REST API: see
  /// <see cref="InvokeAsync"/> for why that distinction changes what the guard can say.
  /// </summary>
  private static bool IsToolEndpoint(PathString path) =>
    path.StartsWithSegments(AgentToolSurface.EndpointPath, StringComparison.OrdinalIgnoreCase);

  /// <summary>
  /// True when the request may pass. Reads always do; the switch is a property of a machine
  /// credential, so a browser session is never limited by it - the operator's own dashboard firing a
  /// POST is not the thing this guards.
  /// </summary>
  public static bool IsAllowed(ClaimsPrincipal user, string method) =>
    !AgentPrincipal.IsReadOnly(user)
    || HttpMethods.IsGet(method)
    || HttpMethods.IsHead(method)
    || HttpMethods.IsOptions(method)
    || HttpMethods.IsTrace(method);
}
