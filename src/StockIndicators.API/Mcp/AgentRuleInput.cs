using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using StockIndicators.Application.Configuration.Validation;
using StockIndicators.Contracts.Candles;
using StockIndicators.Contracts.Rules;

namespace StockIndicators.Mcp;

/// <summary>
/// The rule-tree contract of the machine surface, mirroring the web API's field names so that one
/// description of a rule is true for both.
/// <para>
/// Deliberately separate from <see cref="RuleGroupDto"/> and its friends: those DTOs are the web
/// client's, built on Newtonsoft's <c>JToken</c> and on enum converters the protocol serializer here
/// does not use, and an agent-facing contract should not move when the frontend does. The conversion
/// below is where the two meet. Enums are strings on purpose: a wrong one comes back naming the
/// values that exist, which is something an agent can act on, while a JSON number standing in for a
/// word is a misunderstanding nobody notices.
/// </para>
/// </summary>
public sealed record AgentRuleInput(
  [property: Description("Rule name: the operator's own label for it.")]
  string Name,

  [property: Description("WHEN: the condition tree. Its operator combines this group's conditions and nested groups.")]
  AgentGroupInput When,

  [property: Description("Actions on a rising signal (the condition became true). Omit it to send a notification, which is what almost every rule does.")]
  AgentActionInput[]? ThenTrue = null,

  [property: Description("Actions on a falling signal (the condition became false). Omit it to do nothing when the signal goes away.")]
  AgentActionInput[]? ThenFalse = null)
{
  public CreateRuleRequest ToCreateRequest() => new()
  {
    Name = Name,
    When = When.ToContract(),
    ThenTrue = ThenTrue?.Select(action => action.ToContract()).ToArray(),
    ThenFalse = ThenFalse?.Select(action => action.ToContract()).ToArray(),
  };
}

public sealed record AgentGroupInput(
  [property: Description("How this group combines its own parts: And or Or.")]
  string Operator,

  [property: Description("The leaves of this group: comparisons of one indicator against something.")]
  AgentConditionInput[]? Conditions = null,

  [property: Description("Nested groups of the same shape, for a tree deeper than one level (for example: (A and B) or C).")]
  AgentGroupInput[]? Groups = null)
{
  public RuleGroupDto ToContract() => new(
    null,
    AgentEnums.Required<LogicalOperatorDto>(Operator, "when.operator"),
    (Conditions ?? []).Select(condition => condition.ToContract()).ToArray(),
    (Groups ?? []).Select(group => group.ToContract()).ToArray());
}

public sealed record AgentConditionInput(
  [property: Description("The indicator being compared, spelled as indicators_list names it (for example \"Ema\", \"Rsi\"). \"Close\" is the candle close, for a raw price comparison.")]
  string Indicator,

  [property: Description("The instrument the indicator is computed on; it must come from instruments_search.")]
  string Ticker,

  [property: Description("Exchange of that instrument as instruments_search answered it (NASDAQ, MOEX; empty for crypto).")]
  string? Exchange,

  [property: Description("Candle time frame the condition is evaluated on: Minute1, Minute5, Minute15, Minute30, Hour1, Hour2, Hour4, Day, Week, Month.")]
  string TimeFrame,

  [property: Description("Comparison: CrossesAbove, CrossesBelow, GreaterThan, LessThan, Equal, GreaterThanOrEqual, LessThanOrEqual, WithinDeviation.")]
  string Operator,

  [property: Description("What the left side is compared against: Indicator (another indicator of the same instrument), Price (a candle part of the instrument) or Value (referenceValue). Omit it for the reference the rule editor would pick for this operator.")]
  string? ReferenceType = null,

  [property: Description("When referenceType is Indicator: that other indicator, spelled as indicators_list names it (for example \"Sma\" for an EMA crossing an SMA).")]
  string? ReferenceIndicator = null,

  [property: Description("When referenceType is Value: the number to compare against.")]
  decimal? ReferenceValue = null,

  [property: Description("When referenceType is Price: which candle part - Open, High, Low or Close. Defaults to Close.")]
  string? ReferenceCandlePart = null,

  [property: Description("For WithinDeviation: the distance still considered equal, in percent (2.5 means 2.5%).")]
  decimal? Deviation = null,

  [property: Description("Parameters of the left indicator, from indicator_schema (for example {\"Period\": 20}). Omit it for that indicator's defaults.")]
  IReadOnlyDictionary<string, JsonElement>? TemplateData = null,

  [property: Description("Parameters of referenceIndicator when referenceType is Indicator, same rules as templateData.")]
  IReadOnlyDictionary<string, JsonElement>? ReferenceTemplateData = null)
{
  public RuleConditionDto ToContract() => new(
    null,
    Indicator,
    TemplateData.ToPayload(),
    AgentEnums.Required<ConditionOperatorDto>(Operator, "condition.operator"),
    AgentEnums.Optional(ReferenceType, DefaultReferenceType(Operator), "condition.referenceType"),
    ReferenceIndicator,
    ReferenceTemplateData.ToPayload(),
    AgentEnums.Optional(ReferenceCandlePart, CandlePartDto.Close, "condition.referenceCandlePart"),
    ReferenceValue,
    Deviation,
    Ticker,
    Exchange,
    AgentEnums.Required<TimeFrame>(TimeFrame, "condition.timeFrame"));

  /// <summary>
  /// The reference the rule editor picks when the operator did not choose one: an operator that
  /// compares against a candle compares against a price, one that measures a distance compares
  /// against a number, everything else against another indicator. Same defaults here, so a rule an
  /// agent created without saying it behaves like one that was clicked together.
  /// </summary>
  private static ReferenceTypeDto DefaultReferenceType(string op) =>
    op.Trim().Equals(nameof(ConditionOperatorDto.WithinDeviation), StringComparison.OrdinalIgnoreCase)
      ? ReferenceTypeDto.Value
      : ReferenceTypeDto.Indicator;
}

public sealed record AgentActionInput(
  [property: Description("What a signal does: SendNotification (deliver to the subscription's outputs) or DisableSubscription (stop the subscription after it fired). Defaults to SendNotification.")]
  string? Type = null,

  [property: Description("Id of a stored notification template to render the message with. Omit it for the default message.")]
  Guid? NotificationTemplateId = null)
{
  public RuleActionDto ToContract() => new(
    null,
    AgentEnums.Optional(Type, ActionTypeDto.SendNotification, "action.type"),
    NotificationTemplateId,
    null);
}

internal static class AgentEnums
{
  /// <summary>A value the caller has to name; leaving it out is answered with what could be named.</summary>
  public static T Required<T>(string? value, string parameter) where T : struct, Enum =>
    Parse<T>(value, parameter);

  /// <summary>A value the caller may leave to the default this surface shares with the rule editor.</summary>
  public static T Optional<T>(string? value, T fallback, string parameter) where T : struct, Enum =>
    string.IsNullOrWhiteSpace(value)
      ? fallback
      : Parse<T>(value, parameter);

  private static T Parse<T>(string? value, string parameter) where T : struct, Enum
  {
    if (Enum.TryParse<T>(value?.Trim(), ignoreCase: true, out var parsed))
      return parsed;

    throw new ValidationException(
      $"{parameter} must be one of: {string.Join(", ", Enum.GetNames<T>())}.",
      null);
  }
}

internal static class AgentTemplateData
{
  /// <summary>
  /// Indicator parameters as the contract stores them: a free-form JSON document, handed over in the
  /// document type the rule validators know. Absent means "the indicator's defaults", which is not the
  /// same thing as an empty document to a template that needs a period.
  /// </summary>
  public static JToken? ToPayload(this IReadOnlyDictionary<string, JsonElement>? parameters)
  {
    if (parameters is null || parameters.Count == 0)
      return null;

    return JsonConvert.DeserializeObject<JToken>(System.Text.Json.JsonSerializer.Serialize(parameters));
  }
}
