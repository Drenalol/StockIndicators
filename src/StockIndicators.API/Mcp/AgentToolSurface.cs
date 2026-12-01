namespace StockIndicators.Mcp;

/// <summary>
/// The machine surface of this installation as data: every tool's name, what it is for, and whether
/// it leaves the installation as it found it.
/// <para>
/// One list, three jobs. It is what <c>[McpServerTool(Name = ...)]</c> and <c>[Description]</c>
/// reference, so a tool cannot be added without naming it here; it answers "may a read-only
/// credential call this" (a question the answer to cannot live only in the UI, because a read-only
/// token is a security boundary); and it is what <c>web/public/agent-api.md</c> is checked against by
/// <c>AgentToolSurfaceTests</c>, so the reference an agent reads cannot drift from the tools it
/// actually gets.
/// </para>
/// </summary>
public static class AgentToolSurface
{
  /// <summary>
  /// Where the machine surface is mounted. Named here because three places have to agree on it: the
  /// endpoint mapping in <c>Program.cs</c>, the read-only guard (which cannot judge an MCP call by its
  /// HTTP method), and the public-site gate (which has to answer 404 for it on a landing-only
  /// instance).
  /// </summary>
  public const string EndpointPath = "/mcp";

  // Instance ------------------------------------------------------------------
  public const string InstanceStatus = "instance_status";
  public const string InstanceStatusSummary = "Readiness of this installation in one call: version, database and redis health, which market-data providers and alert channels are usable, which providers wait for a restart, how many subscriptions exist, and how many credentials grant machine access. Ask this before changing anything.";

  public const string InstanceRestart = "instance_restart";
  public const string InstanceRestartSummary = "Restarts the application process so configuration that is read at startup takes effect (provider keys and enablement are of that kind). Requires confirm: true. The container must have a restart policy, and this ends in-flight requests: never call it while another of your own calls is pending.";

  // Providers -----------------------------------------------------------------
  public const string ProvidersList = "providers_list";
  public const string ProvidersListSummary = "Every provider this build knows - market data, enrichers and alert channels - with its fields, whether it is enabled, whether it has the keys it needs, and whether the stored configuration waits for a restart. A field the registry marks secret answers value: null: hasStored is what says a key is there and providers_test is what says it works. Every other field (a host, a port, an environment) comes back as it is.";

  public const string ProvidersSet = "providers_set";
  public const string ProvidersSetSummary = "Stores a provider's enablement and credentials (the codes come from providers_list). A blank or missing value keeps what is stored, so secrets are only ever sent when they change; a field named in clearFields is deleted. Saving does not apply anything: the provider exists in the process only after instance_restart, which the answer says.";

  public const string ProvidersTest = "providers_test";
  public const string ProvidersTestSummary = "Probes one provider exactly the way the settings page's connection test does (the code comes from providers_list): it reaches the provider with the credentials it would use and answers success, a message and the latency. Use it right after storing a key. A channel without a connection probe answers that it cannot be probed.";

  // Catalog -------------------------------------------------------------------
  public const string IndicatorsList = "indicators_list";
  public const string IndicatorsListSummary = "Every indicator the rule builder offers, with its description, in the requested language (en, ru, be, uk, de, es, fr, it, pt-BR).";

  public const string IndicatorSchema = "indicator_schema";
  public const string IndicatorSchemaSummary = "One indicator's parameter schema: property names with their types, the defaults, a description of each parameter and the accepted values of the enumerated ones. Read this before writing condition.templateData - a parameter name that does not exist here does not exist.";

  public const string RulePresets = "rule_presets";
  public const string RulePresetsSummary = "The built-in rule presets: ready-made condition trees for the common shapes (moving-average cross, RSI overbought/oversold, breakout, zero cross, divergence) with their operators and parameters, in the requested language. A preset's when-tree is the same shape rule_create takes: replace its ticker/exchange with the instrument you were given and keep everything else.";

  public const string InstrumentsSearch = "instruments_search";
  public const string InstrumentsSearchSummary = "Finds an instrument by ticker or name (transliterated names and crypto asset aliases included, typos tolerated), optionally narrowed to one exchange or instrument type. Answers the ticker plus the exchange name and source every later call needs; an instrument that is not in the answer cannot be subscribed.";

  public const string InstrumentChart = "instrument_chart";
  public const string InstrumentChartSummary = "Recent daily candles of an instrument plus its market phase, for a sanity check before creating a subscription (does this instrument have data at all, and what did it just do). The answer carries the newest 40 candles on purpose: an agent does not want a thousand bars in its context. Indicator overlays are not included - indicators_list and indicator_schema describe the values a rule compares.";

  // Rules ---------------------------------------------------------------------
  public const string RulesList = "rules_list";
  public const string RulesListSummary = "The saved rules with their full condition trees and actions: what each rule watches (indicators, instruments, time frames, operators, reference values) and what it does when it fires. A subscription is a rule plus an instrument, a cooldown and outputs, so this is where a condition is read or changed.";

  public const string RuleCreate = "rule_create";
  public const string RuleCreateSummary = "Creates a standalone rule (a condition tree over one or more instruments) and answers its id. Prefer rule_presets for a shape that already exists there. when.conditions are leaves compared with when.operator (and/or), when.groups nest the same shape one level deeper; every condition names an indicator from indicators_list, an instrument from instruments_search and a timeFrame; thenTrue/thenFalse are the actions a signal triggers, and omitting them means 'send a notification on a rising signal'.";

  public const string RuleUpdate = "rule_update";
  public const string RuleUpdateSummary = "Replaces a saved rule's name, condition tree and actions (the rule an agent did not create is still the operator's: read it with rules_list first and change only what you were asked to). A subscription that owns its rule exclusively is re-validated and re-tracked against the live providers, so an edited rule keeps working without a restart.";

  public const string RuleDelete = "rule_delete";
  public const string RuleDeleteSummary = "Deletes a saved rule that no subscription depends on. Refuses a rule a subscription owns - delete the subscription instead, which is what the settings page does.";

  // Subscriptions -------------------------------------------------------------
  public const string SubscriptionsList = "subscriptions_list";
  public const string SubscriptionsListSummary = "A page of the installation's subscriptions, newest first: instrument and exchange, cooldown, whether it is active, its unread alert count, its delivery outputs, and the rule tree behind it (indicators, time frames, parameters). search matches a ticker; page size defaults to 20.";

  public const string SubscriptionCreate = "subscription_create";
  public const string SubscriptionCreateSummary = "Creates a subscription: an instrument from instruments_search, the rule it evaluates (same rule shape as rule_create; prefer a rule_presets entry), a cooldown in seconds and where alerts go (channel is Telegram, WebPush, Email, Discord, WhatsApp or Webhook; omitting outputs delivers to the linked Telegram chat). A time frame belongs to each condition of the rule, not to the subscription. Refuses an instrument none of the enabled providers has data for, which is the usual sign a provider key is missing or the exchange is wrong.";

  public const string SubscriptionUpdate = "subscription_update";
  public const string SubscriptionUpdateSummary = "Changes how a subscription behaves without touching its rule: cooldown in seconds, the alert outputs, and whether extended-session candles (pre-market, after-hours, overnight) may alert. Changing the condition itself is rule_update on the subscription's ruleId.";

  public const string SubscriptionSetActive = "subscription_set_active";
  public const string SubscriptionSetActiveSummary = "Turns a subscription off and back on with the operator's own switch: an inactive subscription keeps its rule, history and outputs, and evaluates nothing. This is the answer to 'stop these alerts for now', not subscription_delete.";

  public const string SubscriptionDelete = "subscription_delete";
  public const string SubscriptionDeleteSummary = "Deletes a subscription, its own copy of its rule and its alert history. Irreversible: prefer subscription_set_active when the intent is to pause, and confirm with the human before deleting something you did not create.";

  public const string SubscriptionSnapshot = "subscription_snapshot";
  public const string SubscriptionSnapshotSummary = "What the subscription sees right now: the rule's indicator values over recent candles for every instrument it watches, trimmed to the newest bars, plus the current evaluation of each condition (did it hold on the last candle). This is how an agent verifies a rule means what the user intended before or after creating it.";

  public const string SubscriptionRefresh = "subscription_refresh";
  public const string SubscriptionRefreshSummary = "Recomputes and stores the subscription's snapshot (the picture of indicator values a trigger keeps) instead of returning the stored one. Use it right after creating or changing a rule to see the values the new rule produces on live candles.";

  public const string TriggerHistory = "trigger_history";
  public const string TriggerHistorySummary = "A subscription's alert history, newest first: when the rule fired, the candle it saw, the values the conditions compared, and per-channel delivery results (delivered, failed with why, skipped). The place to look when the user says an alert did not arrive or fired too often.";

  public const string SubscriptionMarkRead = "subscription_mark_read";
  public const string SubscriptionMarkReadSummary = "Clears a subscription's unread-alert marker, the same way opening it in the dashboard does. It changes no history and no delivery.";

  /// <summary>
  /// Whether a read-only credential may call <paramref name="name"/>. Unknown names answer false:
  /// a tool nobody registered here is not something a limited credential gets to try.
  /// </summary>
  public static bool IsReadOnly(string name) =>
    name switch
    {
      InstanceStatus or ProvidersList or ProvidersTest or IndicatorsList or IndicatorSchema or RulePresets
        or InstrumentsSearch or InstrumentChart or RulesList or SubscriptionsList or SubscriptionSnapshot
        or TriggerHistory => true,
      _ => false,
    };

  /// <summary>Every tool, in the order the reference document lists them.</summary>
  public static IReadOnlyList<(string Name, bool ReadOnly, string Summary)> All { get; } =
    new (string Name, bool ReadOnly, string Summary)[]
    {
      (InstanceStatus, true, InstanceStatusSummary),
      (InstanceRestart, false, InstanceRestartSummary),
      (ProvidersList, true, ProvidersListSummary),
      (ProvidersSet, false, ProvidersSetSummary),
      (ProvidersTest, true, ProvidersTestSummary),
      (IndicatorsList, true, IndicatorsListSummary),
      (IndicatorSchema, true, IndicatorSchemaSummary),
      (RulePresets, true, RulePresetsSummary),
      (InstrumentsSearch, true, InstrumentsSearchSummary),
      (InstrumentChart, true, InstrumentChartSummary),
      (RulesList, true, RulesListSummary),
      (RuleCreate, false, RuleCreateSummary),
      (RuleUpdate, false, RuleUpdateSummary),
      (RuleDelete, false, RuleDeleteSummary),
      (SubscriptionsList, true, SubscriptionsListSummary),
      (SubscriptionCreate, false, SubscriptionCreateSummary),
      (SubscriptionUpdate, false, SubscriptionUpdateSummary),
      (SubscriptionSetActive, false, SubscriptionSetActiveSummary),
      (SubscriptionDelete, false, SubscriptionDeleteSummary),
      (SubscriptionSnapshot, true, SubscriptionSnapshotSummary),
      (SubscriptionRefresh, false, SubscriptionRefreshSummary),
      (TriggerHistory, true, TriggerHistorySummary),
      (SubscriptionMarkRead, false, SubscriptionMarkReadSummary),
    };
}
