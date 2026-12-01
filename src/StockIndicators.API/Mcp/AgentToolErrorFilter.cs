using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using StockIndicators.Application.Configuration.Validation;

namespace StockIndicators.Mcp;

/// <summary>
/// What a failed tool call answers with.
/// <para>
/// The MCP library deliberately hides exception messages from clients: an arbitrary exception may
/// carry a connection string or a stack trace, and a model has no business reading either. It
/// replaces them with "An error occurred invoking 'x'", which for this surface would be the end of
/// the story - and the failures an agent produces are mostly correctable mistakes: an indicator name
/// that does not exist, a ticker no provider knows, a rule tree missing a parameter. Those arrive as
/// <see cref="ValidationException"/> and <see cref="NotFoundException"/>, the two exceptions this
/// installation already considers safe to show a caller: they are exactly what REST answers with an
/// envelope body, and what the settings page shows the operator.
/// </para>
/// <para>
/// So the rule is the same one the REST pipeline applies, in the shape a tool result has: the two
/// known kinds of client-facing failure are named and their message is passed through, everything
/// else keeps the library's generic answer and reaches the application log instead.
/// </para>
/// </summary>
public static class AgentToolErrorFilter
{
  public static void Add(IMcpRequestFilterBuilder filters) =>
    filters.AddCallToolFilter(next => async (context, cancellationToken) =>
    {
      try
      {
        return await next(context, cancellationToken);
      }
      catch (Exception e) when (IsClientsOwn(e))
      {
        // The tool's name leads the text: an agent that fired several calls in parallel has to be
        // able to tell which one to correct, and the library would have said only that "something"
        // failed.
        var tool = context.Params?.Name;
        var reason = e is ValidationException { Details: { } details }
          ? $"{e.Message}: {details}"
          : e.Message;

        return new CallToolResult
        {
          IsError = true,
          Content = [new TextContentBlock { Text = string.IsNullOrEmpty(tool) ? reason : $"'{tool}' failed: {reason}" }],
        };
      }
    });

  /// <summary>
  /// Whether the caller caused this failure by what it sent, which is the same test the REST exception
  /// filter uses to decide between a 400/404 it explains and a 500 it does not.
  /// </summary>
  private static bool IsClientsOwn(Exception e) => e is ValidationException or NotFoundException;
}
