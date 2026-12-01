using System.ComponentModel;
using MediatR;
using ModelContextProtocol.Server;
using StockIndicators.Application.Providers;
using StockIndicators.Application.Providers.GetProviders;
using StockIndicators.Application.Providers.SaveProviderSettings;
using StockIndicators.Application.Providers.TestProvider;
using StockIndicators.Contracts.Providers;

namespace StockIndicators.Mcp.Tools;

/// <summary>
/// Market data and alert channels: what exists, what is missing, and the credentials the operator
/// hands over for it to work.
/// </summary>
[McpServerToolType]
public static class ProviderTools
{
  [McpServerTool(Name = AgentToolSurface.ProvidersList, ReadOnly = true, Destructive = false)]
  [Description(AgentToolSurface.ProvidersListSummary)]
  public static async Task<IReadOnlyList<ProviderDto>> List(
    AgentCaller caller,
    IMediator mediator,
    CancellationToken cancellationToken)
  {
    var providers = await mediator.Send(new GetProvidersQuery(), cancellationToken);

    // A tool result is copied into a model's context and into whatever transcript the agent's vendor
    // keeps, so a stored key never travels further than it has to. The row already answers what an
    // agent needs of a secret - hasStored says one is there, providers_test says it works - and the
    // value itself is read by the one person it belongs to, in their own settings page.
    return providers
      .Select(provider => provider with { Fields = provider.Fields.Select(WithoutSecret).ToArray() })
      .ToList();
  }

  private static ProviderFieldDto WithoutSecret(ProviderFieldDto field) =>
    IsSecret(field) ? field with { Value = null } : field;

  /// <summary>
  /// Whether this field is a credential, by the registry's own marking rather than by a name that
  /// happens to look like one. The DTO spells <see cref="ProviderFieldKind"/> in lowercase.
  /// </summary>
  private static bool IsSecret(ProviderFieldDto field) =>
    Enum.TryParse<ProviderFieldKind>(field.Kind, ignoreCase: true, out var kind) && kind == ProviderFieldKind.Secret;

  [McpServerTool(Name = AgentToolSurface.ProvidersSet, Destructive = true)]
  [Description(AgentToolSurface.ProvidersSetSummary)]
  public static async Task Set(
    AgentCaller caller,
    IMediator mediator,
    [Description("Provider code, exactly as providers_list names it: tinkoff, alpaca, businessquant, binance, yahoo, telegram, whatsapp, smtp, webpush, logos.")]
    string code,
    [Description("Whether the provider is switched on. A provider with a missing required key is stored but reported unusable until the key arrives.")]
    bool enabled,
    [Description("Field name to value, field names from that provider's fields in providers_list. Absent keys keep what is stored, so send only the fields you are setting; a blank value is treated the same way.")]
    IReadOnlyDictionary<string, string?>? credentials = null,
    [Description("Field names to delete from storage (a key the operator asked you to remove).")]
    IReadOnlyList<string>? clearFields = null,
    CancellationToken cancellationToken = default)
  {
    caller.RequireWritable(AgentToolSurface.ProvidersSet);

    await mediator.Send(
      new SaveProviderSettingsCommand(code, enabled, credentials ?? Empty, clearFields ?? []),
      cancellationToken);
  }

  [McpServerTool(Name = AgentToolSurface.ProvidersTest, ReadOnly = true, Destructive = false)]
  [Description(AgentToolSurface.ProvidersTestSummary)]
  public static async Task<ProviderTestResultDto> Test(
    AgentCaller caller,
    IMediator mediator,
    [Description("Provider code, exactly as providers_list names it.")]
    string code,
    [Description("Fields to probe with, same shape as providers_set. Omit it to probe with what is already stored (the usual case after a save).")]
    IReadOnlyDictionary<string, string?>? credentials = null,
    CancellationToken cancellationToken = default) =>
    await mediator.Send(new TestProviderCommand(code, credentials), cancellationToken);

  private static readonly IReadOnlyDictionary<string, string?> Empty = new Dictionary<string, string?>();
}
