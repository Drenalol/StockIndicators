# Stock Indicators: the machine surface

This document is for an AI agent, a script or any other program that has been handed an installation
of [Stock Indicators](https://github.com/Drenalol/StockIndicators) and asked to run it. It is the same
installation a person runs in a browser: one operator, their own market-data keys, their own database.
There is no multi-user account model here, no billing, and no telemetry - a request is either the
operator's session cookie or a machine credential, and both mean "the operator's installation".

Everything the settings page and the dashboard can do is reachable: instance state, provider
credentials, the indicator catalog and rule presets, instruments, rules, subscriptions, alert history.
Two transports, one set of use cases behind them:

| | |
| --- | --- |
| **MCP** | `POST /mcp` - Model Context Protocol over Streamable HTTP, stateless. Tools with schemas the model reads by itself. |
| **REST** | `/api/...` - the web API the dashboard uses, with the same credential in a header. |

## Credential

A token is a 40-character secret that looks like `si_live_...`. Send it as:

```http
Authorization: Bearer si_live_...
```

- **Where it comes from.** Either the environment of the installation (`SI_AGENT_TOKEN`, which is
  `AgentAccess__Token`) for a bootstrap credential, or a token the operator created for a named
  purpose, which is what they can list and revoke later. The database keeps a SHA-256 digest, never
  the secret, so a token is shown exactly once, at creation.
- **Treat it as the operator's password, because it is one.** It opens what their session opens. Store
  it in your own secret storage, never write it into a file in their repository, never print it.
- **Read-only tokens exist.** A token can be created with `readOnly: true`. State-changing calls made
  with one are refused: REST answers 403 with the error envelope, MCP answers a tool error naming the
  tool. If you were handed a read-only token, do not work around it - ask for a writable one.
- **A token never issues tokens.** Creating and revoking credentials requires the operator's session
  cookie, so granting and taking away access stays a human act done in a browser.
- **Throttling.** Each token has a request budget (`AgentAccess__MaxRequestsPerMinute`, 120 a minute
  by default); a credential that does not match has a tight per-address ceiling. Over the budget you
  get 429 with the same envelope, and the answer is to slow down, not to retry faster.
- **A landing-only instance answers 404** for `/api`, `/mcp`, `/hubs`, `/swagger`: the public product
  site of this software exposes no private surface at all.

## MCP

```
POST /mcp
Content-Type: application/json
Accept: application/json, text/event-stream
Authorization: Bearer si_live_...
```

- **Stateless on purpose.** There is no session id, so no handshake to lose and nothing to re-establish
  after a restart: every request carries its own credential and is answered on its own. `initialize`
  works for clients that insist on the handshake and is not required for the ones that do not.
- **Protocol revisions.** Supported from 2025-03-26 through 2026-07-28. Send the revision in the
  `MCP-Protocol-Version` header. One exception, from the specification itself: a stateless request
  using revision 2026-07-28 or later carries the version in
  `params._meta["io.modelcontextprotocol/protocolVersion"]` instead, and the server refuses the bare
  header with a `-32602` error.
- **Answers arrive either as a JSON body or as one `event: message` / `data: {...}` frame** - both are
  legal for this transport, so read the `data:` line if there is one.
- **A tool result is one text content block holding JSON**, serialized with the same field names,
  casing and enum spellings as the REST API: a field name you read from a REST response is the field
  name a tool gives you.
- **A refusal is a tool error that explains itself.** `isError: true` plus a message naming the tool
  and what was wrong ("`indicator_schema` failed: indicator must be one of: SMA, EMA, ..."), because a
  failure the model cannot read is a failure it will repeat. Unexpected server-side faults deliberately
  keep the generic wording and go to the application log instead.
- **Long series are trimmed.** A snapshot answer cuts its series to the newest 24 points per instrument
  and says so in a `_trim` field; `instrument_chart` returns the newest 40 candles. An agent should not
  spend its context on a year of history it did not ask for.

Client configuration, the shape most clients accept:

```json
{
  "mcpServers": {
    "stock-indicators": {
      "type": "http",
      "url": "http://<host>:8080/mcp",
      "headers": { "Authorization": "Bearer <token>" }
    }
  }
}
```

### Tools

Read-only ones leave the installation exactly as it found it. A read-only credential may call only
those; the rest answer it with a refusal.

| Tool | Credential | What it is for |
| --- | --- | --- |
| `instance_status` | read | Readiness of this installation in one call: version, database and redis health, which market-data providers and alert channels are usable, which providers wait for a restart, how many subscriptions exist, and how many credentials grant machine access. Ask this before changing anything. |
| `instance_restart` | write | Restarts the application process so configuration that is read at startup takes effect (provider keys and enablement are of that kind). Requires confirm: true. The container must have a restart policy, and this ends in-flight requests: never call it while another of your own calls is pending. |
| `providers_list` | read | Every provider this build knows - market data, enrichers and alert channels - with its fields, whether it is enabled, whether it has the keys it needs, and whether the stored configuration waits for a restart. A field the registry marks secret answers value: null: hasStored is what says a key is there and providers_test is what says it works. Every other field (a host, a port, an environment) comes back as it is. |
| `providers_set` | write | Stores a provider's enablement and credentials (the codes come from providers_list). A blank or missing value keeps what is stored, so secrets are only ever sent when they change; a field named in clearFields is deleted. Saving does not apply anything: the provider exists in the process only after instance_restart, which the answer says. |
| `providers_test` | read | Probes one provider exactly the way the settings page's connection test does (the code comes from providers_list): it reaches the provider with the credentials it would use and answers success, a message and the latency. Use it right after storing a key. A channel without a connection probe answers that it cannot be probed. |
| `indicators_list` | read | Every indicator the rule builder offers, with its description, in the requested language (en, ru, be, uk, de, es, fr, it, pt-BR). |
| `indicator_schema` | read | One indicator's parameter schema: property names with their types, the defaults, a description of each parameter and the accepted values of the enumerated ones. Read this before writing condition.templateData - a parameter name that does not exist here does not exist. |
| `rule_presets` | read | The built-in rule presets: ready-made condition trees for the common shapes (moving-average cross, RSI overbought/oversold, breakout, zero cross, divergence) with their operators and parameters, in the requested language. A preset's when-tree is the same shape rule_create takes: replace its ticker/exchange with the instrument you were given and keep everything else. |
| `instruments_search` | read | Finds an instrument by ticker or name (transliterated names and crypto asset aliases included, typos tolerated), optionally narrowed to one exchange or instrument type. Answers the ticker plus the exchange name and source every later call needs; an instrument that is not in the answer cannot be subscribed. |
| `instrument_chart` | read | Recent daily candles of an instrument plus its market phase, for a sanity check before creating a subscription (does this instrument have data at all, and what did it just do). The answer carries the newest 40 candles on purpose: an agent does not want a thousand bars in its context. Indicator overlays are not included - indicators_list and indicator_schema describe the values a rule compares. |
| `rules_list` | read | The saved rules with their full condition trees and actions: what each rule watches (indicators, instruments, time frames, operators, reference values) and what it does when it fires. A subscription is a rule plus an instrument, a cooldown and outputs, so this is where a condition is read or changed. |
| `rule_create` | write | Creates a standalone rule (a condition tree over one or more instruments) and answers its id. Prefer rule_presets for a shape that already exists there. when.conditions are leaves compared with when.operator (and/or), when.groups nest the same shape one level deeper; every condition names an indicator from indicators_list, an instrument from instruments_search and a timeFrame; thenTrue/thenFalse are the actions a signal triggers, and omitting them means 'send a notification on a rising signal'. |
| `rule_update` | write | Replaces a saved rule's name, condition tree and actions (the rule an agent did not create is still the operator's: read it with rules_list first and change only what you were asked to). A subscription that owns its rule exclusively is re-validated and re-tracked against the live providers, so an edited rule keeps working without a restart. |
| `rule_delete` | write | Deletes a saved rule that no subscription depends on. Refuses a rule a subscription owns - delete the subscription instead, which is what the settings page does. |
| `subscriptions_list` | read | A page of the installation's subscriptions, newest first: instrument and exchange, cooldown, whether it is active, its unread alert count, its delivery outputs, and the rule tree behind it (indicators, time frames, parameters). search matches a ticker; page size defaults to 20. |
| `subscription_create` | write | Creates a subscription: an instrument from instruments_search, the rule it evaluates (same rule shape as rule_create; prefer a rule_presets entry), a cooldown in seconds and where alerts go (channel is Telegram, WebPush, Email, Discord, WhatsApp or Webhook; omitting outputs delivers to the linked Telegram chat). A time frame belongs to each condition of the rule, not to the subscription. Refuses an instrument none of the enabled providers has data for, which is the usual sign a provider key is missing or the exchange is wrong. |
| `subscription_update` | write | Changes how a subscription behaves without touching its rule: cooldown in seconds, the alert outputs, and whether extended-session candles (pre-market, after-hours, overnight) may alert. Changing the condition itself is rule_update on the subscription's ruleId. |
| `subscription_set_active` | write | Turns a subscription off and back on with the operator's own switch: an inactive subscription keeps its rule, history and outputs, and evaluates nothing. This is the answer to 'stop these alerts for now', not subscription_delete. |
| `subscription_delete` | write | Deletes a subscription, its own copy of its rule and its alert history. Irreversible: prefer subscription_set_active when the intent is to pause, and confirm with the human before deleting something you did not create. |
| `subscription_snapshot` | read | What the subscription sees right now: the rule's indicator values over recent candles for every instrument it watches, trimmed to the newest bars, plus the current evaluation of each condition (did it hold on the last candle). This is how an agent verifies a rule means what the user intended before or after creating it. |
| `subscription_refresh` | write | Recomputes and stores the subscription's snapshot (the picture of indicator values a trigger keeps) instead of returning the stored one. Use it right after creating or changing a rule to see the values the new rule produces on live candles. |
| `trigger_history` | read | A subscription's alert history, newest first: when the rule fired, the candle it saw, the values the conditions compared, and per-channel delivery results (delivered, failed with why, skipped). The place to look when the user says an alert did not arrive or fired too often. |
| `subscription_mark_read` | write | Clears a subscription's unread-alert marker, the same way opening it in the dashboard does. It changes no history and no delivery. |

## REST

The web API the dashboard speaks. Send the bearer token as above; responses use one envelope:

```json
{ "statusCode": 200, "result": { } }
```

```json
{ "statusCode": 400, "error": "Reference value is required", "errorCode": 7 }
```

`/swagger/v1/swagger.json` (and `/swagger`) describes every route, including the request bodies, while
the installation is running. What an agent most often needs:

| | |
| --- | --- |
| `GET /api/agent/status` | The same answer as `instance_status`, in REST form. Start here. |
| `POST /api/system/restart?confirm=true` | The same as `instance_restart`. |
| `GET /api/Providers` | Providers, fields and state (the `providers_list` answer). |
| `PUT /api/Providers/{code}`, `POST /api/Providers/{code}/test` | Store and probe (the `providers_set` / `providers_test` calls). |
| `GET /api/Indicator/catalog`, `GET /api/Rule`, `POST /api/Rule`, `GET /api/Instrument`, `GET /api/Subscription` | Catalog, rules, instruments, subscriptions. |
| `POST /api/Instrument/{ticker}/subscription`, `PATCH /api/Subscription/{id}`, `POST /api/Subscription/{id}/active`, `DELETE /api/Subscription/{id}` | The subscription's own actions. |
| `GET /api/Subscription/{id}/snapshot`, `POST .../snapshot/refresh`, `GET .../trigger-history` | What a rule sees now, and what it did. |
| `GET /api/agent-token`, `POST /api/agent-token`, `DELETE /api/agent-token/{id}` | Token management. Session cookie only: a token cannot use these. |

A read-only token is enforced by HTTP method here: `GET`, `HEAD`, `OPTIONS` and `TRACE` pass, anything
else gets 403 with the envelope.

## The rule shape

One shape serves `rule_create`, `subscription_create` and `rule_presets`, and the same field names come
back from `rules_list`:

```json
{
  "name": "SMA200 breakout",
  "when": {
    "operator": "And",
    "conditions": [
      {
        "indicator": "Sma",
        "ticker": "AAPL",
        "exchange": "NASDAQ",
        "timeFrame": "Day",
        "operator": "CrossesAbove",
        "referenceType": "Price",
        "referenceCandlePart": "High",
        "templateData": { "Period": 200 }
      }
    ]
  },
  "thenTrue": [{ "type": "SendNotification" }]
}
```

- `when.operator` is `And` or `Or` and combines this group's `conditions` and its nested `groups`
  (same shape, one level deeper, for `(A and B) or C`).
- Every condition names an `indicator` from `indicators_list`, the `ticker` and `exchange` exactly as
  `instruments_search` answered them, and its own `timeFrame`:
  `Minute1, Minute5, Minute15, Minute30, Hour1, Hour2, Hour4, Day, Week, Month`.
- `operator` is one of `CrossesAbove, CrossesBelow, GreaterThan, LessThan, Equal, GreaterThanOrEqual,
  LessThanOrEqual, WithinDeviation`.
- What the left side is compared against is `referenceType`: `Indicator` (another indicator, named in
  `referenceIndicator`), `Price` (a candle part, `referenceCandlePart`: Open, High, Low, Close) or
  `Value` (a number in `referenceValue`). Omit it and you get the reference the rule editor would pick
  for that operator.
- `templateData` holds the indicator's own parameters. `indicator_schema` is the only source of what a
  name means; a parameter that is not in the schema does not exist.
- `thenTrue` / `thenFalse` are the actions on a rising / falling signal. Omitting `thenTrue` means "send
  a notification", which is what almost every rule wants.
- A subscription adds the delivery on top: `cooldown` in seconds, `isActive`, and `outputs`
  (`Telegram`, `WebPush`, `Email`, `Discord`, `WhatsApp`, `Webhook`). No outputs means the operator's
  linked Telegram chat.

## Recipes

**Configure a fresh installation.** `instance_status` - it lists the providers this build knows and what
each still needs. Then `providers_list` for the field names, `providers_set` for what the human handed
you, `providers_test` to check the key, `instance_restart` to apply it (configuration that is read at
startup is not read again before then), and `instance_status` once more to confirm.

**Add an alert.** `instruments_search` for the instrument - a ticker that is not in the answer cannot be
subscribed. `rule_presets` for a shape that exists, or `indicators_list` plus `indicator_schema` for one
you are writing. `subscription_create` with the rule, a cooldown and the outputs. Then
`subscription_snapshot` to see the values the new rule computes on live candles, and `trigger_history`
later to see what it did.

**"My alert did not arrive."** `subscriptions_list` (or `instruments_search` first, to find the id) -
is it active? `trigger_history` - did the rule fire at all, and what did each channel answer? A firing
rule with a failed delivery is a channel problem; no firing at all is a rule problem, and
`subscription_snapshot` shows what the conditions currently evaluate to.

## Rules of the road

- **Ask a human before destroying what you did not create.** `subscription_set_active` pauses, and a
  paused subscription keeps its rule, its history and its outputs.
- **Never invent a credential and never repeat one you read.** Provider keys come from the operator;
  this surface does not hand them back to you, and `providers_test` is how a stored key is verified.
- **A restart is not free.** It ends in-flight requests, including your own, and only works where the
  process has a supervisor (`restart: unless-stopped` in the shipped compose file). Do it when you have
  been told to, not on speculation.
- **A missing instrument is almost always a missing provider key or a wrong exchange**, not a bug:
  `instance_status` and `providers_test` are how you find out which.
- **You are writing to the operator's installation.** The rules, subscriptions and settings you change
  are the ones they see in their browser a minute later.

## Also worth reading

- [`llms.txt`](/llms.txt): what the product is, in the shape a model's system prompt swallows.
- [`agent-prompt.md`](/agent-prompt.md): a short install-and-configure prompt to paste to an agent.
- [/swagger](/swagger): the REST contract, from the running instance.
- [The repository](https://github.com/Drenalol/StockIndicators): installation, provider notes, license.
