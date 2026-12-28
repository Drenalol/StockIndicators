# AGENTS.md — Stock Indicators

Self-hosted, single-user market-indicator app: one operator, their own provider keys (BYOK),
their own Postgres. AGPL-3.0, no billing, no multi-user auth, no telemetry. The frontend ships
inside the backend image; the public landing and the SEO'd indicator catalog are part of the
product. There is no hosted instance - everything in this repository must work from a fresh
`docker compose up` on the operator's machine.

## Layout

```
src/    .NET 10 solution (stock-indicators.sln)
  StockIndicators.API                composition root, controllers, SignalR hub, internal middleware
                                     (Program.cs decides which providers exist - see Providers below)
  StockIndicators.Contracts          DTOs shared with the frontend (the frontend mirrors them by hand)
  StockIndicators.Abstract           cross-cutting abstractions
  StockIndicators.Components.Utils   small shared helpers
  Application                        use cases (queries/commands + behaviors), provider-agnostic
  Domain                             entities, repository interfaces, domain events
  Infrastructure                     EF Core context + migrations, Postgres, Redis, SMTP, gateways
  StockIndicators.Providers.*        market-data adapters (Tinkoff, Alpaca, Binance, BusinessQuant)
  StockIndicators.Providers.Base     shared polling/caching plumbing for the adapters
  StockIndicators.Enrichers.Yahoo    instrument metadata enrichment
  Tests/StockIndicators.Indicators.Tests, StockIndicators.Providers.Tests   xUnit
  tools/tinkoff-tls-bridge           Go dev tool (see Running locally)
web/    React 19 + Vite + TypeScript + Tailwind v4 + shadcn/ui (PWA); no test runner -
        the checks are lint + typecheck + check:i18n + check:seo + build
packaging/  docker-compose (pulls the published image), docker-compose.source.yml (builds it),
        .env.example, image wiring
docs/   DATA_SOURCES.md, screenshots (README), releases/ (the notes each GitHub Release publishes)
.github/  ci.yml (the checks), release.yml (tag -> image -> release), issue forms
```

Requests go Controller → `IQuery`/`ICommand` → pipeline behavior (validation, logging) →
handler. Handlers stay thin; domain rules belong in Domain, I/O in Infrastructure. Responses
leave through the `Envelope` filter (`EnvelopeActionFilter`/`EnvelopeExceptionFilter`): the
frontend `request()` unwraps `{ statusCode, result }`. Client-visible failures throw typed
exceptions, not status codes.

## Commands

```bash
cd src && dotnet build && dotnet test
cd web && npm run lint && npm run typecheck && npm run check:i18n && npm run check:seo && npm run build
```

**Never push without the owner's explicit word.** Commit as the author this repository is
configured for (`git config user.name` / `user.email`) - never set an identity ad hoc per commit.

Never leave a dev server or `docker compose` stack running after a check: kill the process /
`docker compose down`. When killing test instances, kill by PID - the owner's own dev instance
usually runs `dotnet run` on 5051, and the dev Telegram bot loses updates to a second poller.

## Running locally

- Backend: `cd src && dotnet run --project StockIndicators.API` → `https://localhost:5051`.
  `src/StockIndicators.API/appsettings.Local.json` is the topmost configuration layer
  (`AddJsonFile`, gitignored): the whole dev config lives there - Postgres, Redis, `LocalAuth`,
  provider keys, dev bot. Never commit it, never quote its values.
- Frontend dev: `cd web && npm run dev` (vite proxies `/api` to the backend).
- Migrations: EF applies them at startup. Create from the API project:
  `dotnet ef migrations add <Name> --project ../Infrastructure/StockIndicators.Infrastructure`.
  The released schema is the rebaselined `InitialCreate` plus additive migrations; there are no
  third-party installs to stay compatible with yet, so prefer clean schema changes over
  compatibility shims.
- Tinkoff/T-Bank on macOS: the provider dials `invest-public-api.tbank.ru:443`, whose chain the
  OS TLS stack cannot verify - run `go run ./tools/tinkoff-tls-bridge` (port 18443) and keep
  `TinkoffProviderOptions:TlsBridgeAddress` in the Local file. The connection tester assembles
  the SDK's channel shape on purpose (authority with `:443`, `SslCredentials` + plugin
  interceptor): a plain metadata call gets `40003 Unauthenticated` with a perfectly good token.

## Providers (BYOK)

`Application/Providers/ProviderRegistry.cs` is the single source of truth the settings page
renders: code, kind, env section, docs URL, markets, fields. Semantics:

- The database (`ProviderSettings`) wins over the environment (`<Section>:<Field>`); env stays
  the fallback. Secrets round-trip to the UI in full - the page is behind the password and the
  UI masks them behind a reveal toggle.
- Wiring happens once, at composition: enablement and required keys decide whether a provider
  exists in the process at all. Saves update the live `ProviderSettingsSnapshot` in place, but
  take effect only after restart - `StartupRows` (frozen at startup) vs the stored row is what
  marks a provider `restartPending`, and the amber icon on the settings page shows that.
- `EnvEnabledDefault`: channels that are free when configured come up enabled; WhatsApp is
  opt-in (`false`) - registry default, sender check and the `whatsappEnabled` config flag must
  stay in agreement.
- Connection tests probe exactly what the provider itself calls (Shares for Tinkoff, Trading-API
  assets for Alpaca) - never an endpoint that tests an entitlement the key may legitimately
  lack (GetAccounts scopes, the paid overnight feed). The Telegram test fails when link buttons
  are on but the instance address is one Telegram refuses.
- `ProviderFieldKind.Url` marks an address something outside the process opens (the bot's
  `InstanceUrl`, `BotLink`). `Notifications/Telegram/PublicWebAddress.cs` and
  `web/src/lib/publicUrl.ts` mirror each other and reject loopback, LAN names and LAN addresses:
  Telegram validates every button URL on its own servers, so a local address fails the whole
  message with `Wrong HTTP URL`. The providers page flags it while the value is being typed.
- `TelegramBotOptions.IncludeWebLinks` (off by default) is what makes the instance address used
  at all: `CanSendWebLinks` gates every url button, and bot forms and alerts go out without a
  keyboard while it is off or the address is unusable - never with a link Telegram rejects.
- Display copy: the registry stays English; the frontend localizes it by code through
  `settings.providers.items` in each locale (backend labels are the fallback). Connection-test
  result messages are backend English diagnostics.

## Frontend

- **No browser scrollbar.** A page must never overflow the viewport; all scrolling happens
  inside the content container. Page root is `flex flex-col` with `h-[var(--app-page-h)]` (or
  `h-[var(--app-page-h-bar)]` when there is a fixed mobile action bar); the scroller is
  `relative flex-1 min-h-0 overflow-y-auto`. `relative` is not cosmetic: an `sr-only` span inside
  a tall skeleton with no positioned ancestor escapes the scroller and opens a phantom browser
  scrollbar. Chrome geometry lives in the tokens in `index.css` — never hardcode
  `calc(100dvh - 177px)` or `bottom-14`, and never add a global `overflow: hidden`.
- **Loading states.** Content still loading → `Skeleton` laid out like the real content, wrapped
  in `role="status"` with the visible label moved to an `sr-only` span. Lazy route chunk →
  `RouteFallback`. A pending user action → `Loader2` inside the button. A waiting page with
  nothing to replace (link/consent screens) → `Loader2`.
- **Hints on touch.** Radix tooltips never open on touch, so a trigger without its own action
  uses `Hint`/`HintTrigger`/`HintContent` (tooltip on hover devices, popover on touch, detected
  via `hooks/useHasHover.ts`). A trigger with an action keeps the tooltip for hover and shows the
  explanation another way (toast on tap, or `aria-disabled` + `Hint` wrapper when the guard blocks
  the button). Native `title` is never enough — it does not show in mobile WebView at all.
- **Touch targets** are at least 44×44 (`size-11`, or `min-h-11` plus `flex-1`); insets under the
  status bar / home indicator use `--safe-t` / `--safe-b` only.
- **Routing.** Everything inside the app lives under `/{locale}/dashboard/...`; build paths with
  `dashboardPrefix(locale)` from `lib/paths.ts`, never by hand. Legacy un-prefixed paths are
  permanent redirects — backend links stay locale-neutral (`/dashboard/...`) and get localized on
  arrival, so old notification links keep working.
- **Instance mode.** `lib/siteMode.ts` reads `/api/site/config` once; the API also stamps the answer
  (`window.__SI_SITE_LANDING_ONLY__`) into every HTML shell it serves (`Internal/SiteModeScript.cs`,
  marker comment in `web/index.html`), so a backend-served instance knows its shape at first paint
  and the landing never flashes a sign-in affordance it would take back - the probe is the fallback
  for environments without the stamp (vite dev). On a public-site instance
  (`PublicSite:LandingOnly` on the backend) the landing's entry points and calls to action go to
  the install section and the repository instead of a login, and `/login` plus every dashboard
  route lead back to the localized landing (`AppArea` in `App.tsx`). An unreadable answer means
  the whole product: a self-hosted install is the shape this software exists for, so a failed
  probe may cost a button, never a working dashboard.
- **Static SEO pages are pages, not only meta.** `web/scripts/gen-seo-pages.mjs` writes one document per
  locale and route (`dist/<locale>/...`) carrying its own meta block, a real `<body>` inside `#root` and
  its JSON-LD, all composed by `web/scripts/seo-body.mjs` out of the app's own locale catalogs and
  `seo/indicator-descriptions.json`: a crawler that does not run JavaScript must find a headline, text and
  links, and `/<locale>/indicators` is where that crawl graph starts (a body-less shell left 333 pages
  reachable only through `sitemap.xml`). React (`createRoot`) replaces it when the app boots and paints the
  same words, so nothing is translated twice - adding a page language stays "translate the catalog". The block
  is wrapped in `.si-seo-body` and hidden by an inline `<style>` with a `<noscript>` that shows it again: plain
  HTML in the document paints before React mounts, so an ungated body flashes a column of unstyled text on
  every reload (measured against a build with the gate removed - the difference is a wall of text versus a
  blank screen). Hiding costs nothing the crawler had: the rendered document never contained the block, React
  replaced it anyway, and the source a fetcher without JavaScript reads keeps every word.
  An indicator page is more than its hint: `sync:seo` also snapshots `GET /api/indicator/<name>` (parameter names,
  the value the app pre-fills and the `ParameterHint` prose) into `seo/indicator-schema.json` and `GET
  /api/rule-preset` into `seo/rule-presets.json`, so the page carries a parameters table and the built-in rules of
  that indicator, with labels and enum defaults read from the app's own catalogs - a page must not contradict the
  product. `seo/indicator-reading.json` is the one file under `seo/` written by hand: one "how to read" paragraph
  per indicator per language, and it exists for a measured reason rather than a decorative one - with the hint as
  the only indicator-owned text the 35 pages of a language shared 54% of their words, and Google crawled some of
  them and refused to index them; now they share 29%. A language missing there is a build failure, not a fallback.
  `npm run check:seo` re-runs `seo-body.mjs` against
  the built `dist`, so a shell that lost its body, its single `<h1>`, its internal links or its JSON-LD
  fails the build instead of quietly going empty; `seo/copy.json` keeps two description budgets on purpose
  (`descriptionLength` for messengers, `metaDescriptionLength` for the search snippet). With `SEO_LASTMOD=1`
  (set by the landing publish, never by a container build) the sitemap also carries the newest commit date
  among the files whose *words* the page is made of - never the build time and never the generator's own
  files, because a date that re-dates all 333 pages on a tooling commit teaches the crawler to ignore the
  field; an unknown date is omitted rather than guessed. `check:seo` recomputes them and, with the flag
  off, requires them to be absent.
- **Charts** all render through `components/InteractiveChart.tsx` over `lib/chartCore`; a new
  chart surface wraps it instead of drawing its own chart code.
- **i18n.** Interface texts live in `src/i18n/<locale>.json`; `en.json` is the type source
  (`Translations = typeof en`), so all nine locales (en, ru, be, uk, de, es, fr, it, pt-BR) must
  be edited in the same commit and `npm run check:i18n` must pass. A script touching a locale
  file rewrites the **whole document** back (`json.dump` of the parsed tree) - partial splicing
  has destroyed locale files before. `fr`/`de` address the user as `tu`/`du`.
- **Single dashes in UI text.** User-facing copy never uses a double dash: write ` - ` (a plain
  hyphen, spaces around it where a dash reads) - never `—`, `–` or `--` - in locale files, in
  strings rendered by components, and in backend-owned user text (`LocalizationCatalog`,
  indicator template descriptions, Telegram messages, alert images). Code comments, log lines
  and verbatim license texts (`lib/openSourceLicenses.ts`) are exempt.
- **Unsaved changes.** A form with unsaved edits registers the shared
  `NavigationGuardProvider` guard (see `SubscriptionFormPage`) so navigation, logout, tab close
  and reload confirm first; dirty sections highlight (`border-primary/50 bg-primary/[0.04]`) and
  carry the `common.updated` chip. The providers panel follows the same rules.
- **Contracts.** `web/src/types/contracts.ts` is a hand-maintained mirror of the C# DTOs -
  change both sides in the same commit; there is no generator.
- **Agent-facing files are product files.** `web/public/agent-api.md` is the one reference an agent
  reads; `AgentApiDocumentTests` compares its tool table with `AgentToolSurface`, so adding or renaming
  a tool means editing the document in the same commit. `web/public/agent-prompt.md` is the text the
  landing's install tab copies and `llms.txt` links both. Machine-facing copy stays English in all nine
  locales - only the human's own intro around it is translated.
- **JSX gotchas.** `//` outside `{}` in JSX renders as visible text; `///` doc comments inside
  a record's parameter list are CS1587 - use `//`.

## Backend

- The backend does not localize: user-facing copy is frontend i18n. Strings the backend sends
  to the browser (connection-test results, delivery-error codes mapped in
  `subscriptions.triggerHistory.errors.*`) follow the existing conventions - prefer stable codes
  and single dashes (the frontend "Single dashes in UI text" rule applies to them too).
- UI-owned state that must persist (the settings guide's dismissal) goes to the `AppSettings`
  key/value table (jsonb, `IAppSettingsStore`); provider credentials have their own table.
- Redis is a best-effort second-level cache only. Nothing may require it: the app must start and
  work with an empty `RedisConfiguration.Hosts`.
- No secret, provider key or user data ever goes into the repository or into a log line; all
  configuration arrives through `appsettings.json` / `Section__Key` environment variables
  (plus the gitignored `appsettings.Local.json` for development).
- Every behavior change gets a test in `Tests/StockIndicators.Indicators.Tests` — the suite is
  the contract for the rules/indicators pipeline.
- **Machine surface.** `/mcp` (MCP over stateless Streamable HTTP, one POST per call) and REST with
  `Authorization: Bearer <access token>` are the same use cases. Tool names, read-only flags and
  descriptions live in `StockIndicators.API/Mcp/AgentToolSurface.cs`: the tool attributes reference it,
  the read-only rule reads it and `AgentToolSurfaceTests` checks all three, so a tool that is not named
  there does not exist. Read-only means refused per transport, by the HTTP method for REST
  (`AgentReadOnlyGuard`) and per call for MCP (`AgentCaller.RequireWritable`) — an MCP call is always a
  POST, so the method says nothing there. A refusal passes its reason to the caller
  (`AgentToolErrorFilter`): the protocol library hides exception messages by default, and an agent that
  is not told what it did wrong repeats it.
- **Machine credentials.** Tokens are `si_live_...`, stored as a SHA-256 digest in `AppSettings`
  (no migration), with `AgentAccess:Token` / `SI_AGENT_TOKEN` as the bootstrap credential. Minting and
  revoking is cookie-only: `Internal/InstallationAuthentication.cs` composes cookie-or-bearer as a
  *policy scheme*, because a default policy seeded with schemes is added to every endpoint that
  inherits it - a policy naming the cookie would then still accept a token, and a token that mints
  tokens is not a limited credential. Never name a scheme in the default policy.
  Settings → Integrations is where a token is born (`IntegrationsSection.tsx`): the secret is shown
  once, because only its digest is stored, so the create response is the only place it can be copied
  from - and copying there goes through `lib/clipboard.ts`, since an instance opened over plain HTTP
  has no clipboard API.
- Alert images render through headless Chromium against the frontend's `renderer` page
  (`ChartImage` section; `ChartImage:PageHtmlPath` is null in `appsettings.json`, but the
  Dockerfile turns the renderer on with an `ENV` and ships the browser - the published landing
  gets its real link-preview pictures from it, so keep the Dockerfile's chromium/font layers in
  sync with the frontend's rendering needs). Without a working renderer (path unset or unreadable,
  or Chromium that will not start) the share endpoints redirect to the static brand card, so a
  link is never left without a picture.
- The project's own landing is published by `packaging/deploy-landing.sh` (host details in the
  gitignored `packaging/deploy-landing.env`). A publish from a mac must carry
  `-p:PlaywrightPlatform=linux-x64` - MSBuild otherwise copies only the darwin node driver and
  the server's renderer starts without Chromium, degrading every link preview to the brand card -
  and the service's env file must keep `ChartImage__PageHtmlPath` (`appsettings.json` ships it
  null, only the Dockerfile's ENV sets it); the script enforces both and verifies the picture
  after the restart.
- **The landing's nginx rules are product files too**: `packaging/nginx.stockindicators.conf` is the
  file the host runs at `/etc/nginx/sites-available/stockindicators`; installing a change is copy →
  `nginx -t` → `systemctl reload nginx`, and a reload of a config that fails the test leaves the old
  one in place (done that way, not learned later). Two of its rules serve the index rather than the app.
  An unknown `/<locale>/indicators/...` URL answers a real 404 with one of the localized documents
  `gen-seo-pages.mjs` writes into `dist/404/` (`notFoundPage()`, built from the app's own `notFound`
  copy, noindex, never a canonical), the language chosen by a `map` - and that map has to anchor on the
  request's *first* language tag, because nginx scans map regexes in declaration order, so "matches
  anywhere in the header" would answer `uk,ru` by which line comes first in the file instead of by what
  the visitor asked for. The SPA shell at those URLs was a soft 404 with 333 crawled pages pointing into
  it. Everywhere else the shell stays: `/dashboard` links from notifications and unknown paths belong to
  the router, which leads them to the landing. HTML carries `Cache-Control: no-cache` (revalidate, cheap:
  a static file answers `If-Modified-Since` with 304), so a deploy is never hidden behind an edge cache.
  **One URL per document is that file's job too**: `/index.html`, `<dir>/index.html` and a trailing slash each
  answered 200 next to the canonical address, and Google billed them as separate index rows (44 "page with
  redirect" and 33 "alternate page" lines after a week of crawling). The edge now 301s those forms, answers the
  bare domain with a 302 to the language the visitor asked for (the same `map`, plus `Vary: Accept-Language` and
  `no-store` - a permanent redirect cached at the edge pins one language to everyone), and 302s the un-prefixed
  `/indicators...` into a locale. The two `index.html` rules are `if ($request_uri ...)` inside `location /` and
  not locations, because `try_files ... /index.html` hands the request back to nginx *as* `/index.html`: a
  location answering that name 301s every SPA deep link to the root and loses its path - measured, the first
  version turned `/en/dashboard` into a 301 to `/`. `$request_uri` is the original request, so the internal
  fallback stays invisible; `[.]` instead of an escaped dot for the reason in the next paragraph.
  Syntax traps of that file: a `map` key must be quoted or nginx reads its parentheses as its own,
  `//` is not a comment, and inside double quotes nginx drops the backslash of an unknown escape - so
  `\s` in a pattern silently becomes `s*` and matches nothing; write `[[:space:]]`.
- **The landing publishes, it does not overwrite**: the static site is rsynced into `SI_RELEASES_DIR/<stamp>` and
  `SI_WEB_ROOT` - the directory nginx serves - is a symlink swapped onto it by one `mv -T`, which is atomic, so no
  request ever sees a half-transferred tree. This replaced `rsync --delete` into the served directory, which left a
  window where individual pages were absent and a crawler in it filed a soft 404 (Google's one soft 404, on
  `/en/indicators/Ichimoku`, was that). `deploy-landing.sh` proves the property rather than asserting it: it samples
  a strip of sitemap URLs straight from the origin (`--resolve`, no CDN) across the swap and fails the publish if any
  answer is not 200 - and the probe was calibrated against a deliberate one-file hole it did catch. The last
  `SI_KEEP_RELEASES` releases stay on disk, and rolling back is the same `ln -sfn` + `mv -T` aimed at an older one.
  The first publish on a host migrates a real `SI_WEB_ROOT` directory into a release automatically.
- **IndexNow is a publish step, never a replacement for the sitemap**: `SI_INDEXNOW_KEY` in the
  gitignored deploy env makes `deploy-landing.sh` stage `web/dist/<key>.txt` (the ownership proof the
  engines fetch from the site root, so it must travel inside the bundle - a file written on the server
  would be deleted by the next `rsync --delete`) and, once the site is verified live, POST the *changed*
  pages to `api.indexnow.org`, which shares them with Bing, Yandex, Seznam and Naver - and not Google,
  which ignores the protocol. `packaging/indexnow.mjs` fingerprints the built pages with the picture
  stamp normalized away and keeps the last accepted set in the gitignored
  `packaging/.indexnow-state.json`: Yandex asks to report only added or changed URLs, and without the
  normalization every publish would claim all 333 pages are new because the `og-version` stamp moved.
  An unset key keeps the step silent - the right answer for a self-hosted install that notifies nobody.
- **Public-site mode** (`PublicSite:LandingOnly`, how the project's own landing is published):
  `Program.cs` registers `AddPublicSite` instead of the application, so no session, database,
  provider, hub or scheduler exists to be reached, and `PublicSiteGate` answers every other
  `/api`, `/hubs`, `/swagger`, `/metrics` path with the 404 envelope. A controller is public only
  when it carries `[PublicSite]` - the gate reads its own route templates, so forgetting the marker
  hides an endpoint rather than exposing one, and a marked controller must stay anonymous. The
  public handlers are listed in `AddPublicSite`: MediatR scans both assemblies and the rest is
  filtered back out, because development container validation would build those handlers against
  repositories this graph does not have.
- Rule presets are product content owned by the code (`Application/Rules/Data/rule-presets.json`,
  read by `RulePresetCatalog`), not a seeded table: the public catalog serves them without a
  database, and changing a preset is a release change guarded by `RulePresetCatalogTests` instead
  of a migration.

## Image and release

`packaging/docker-compose.yml` runs the **published** image
(`ghcr.io/drenalol/stockindicators:${SI_IMAGE_TAG:-latest}`) and has no `build:` at all: a fresh
`docker compose up` pulls and never compiles. Building from the checkout is the
`docker-compose.source.yml` override (`-f docker-compose.yml -f docker-compose.source.yml up -d
--build`), which merges into the same service and therefore replaces the same tag locally - after a
source build the plain command keeps using it. `SEO_BASE_URL` only exists in that path: it is baked
into the SEO shells at build time, so a pulled image keeps relative canonical/og/sitemap addresses
(documented in README and `.env.example`; runtime canonicals would be the follow-up that removes the
limitation).

The version an instance reports is the release tag, and there is no version file to bump besides the
release notes: `src/Directory.Build.props` carries the pre-release `1.0.0-dev` for source builds, the
Dockerfile turns `APP_VERSION`/`GIT_SHA` build args into `-p:Version`/`-p:SourceRevisionId` (both
tolerate being empty), `StockIndicators.API/Internal/AppVersion.cs` splits the resulting
informational version, and `GET /api/config` hands it to Settings → About. `/api/config` is
`[Authorize]` on purpose: the public landing never advertises which release the instances run.
`AppVersionTests` guards the parsing.

Releasing (never move or re-tag a published release - cut the next one):

1. `main` is green in CI (`ci.yml`), including the nine-locale i18n commit.
2. Add `docs/releases/vX.Y.Z.md` - that file *is* the release text (the workflow appends the image
   table and the pinned digest to it).
3. `git tag vX.Y.Z && git push origin vX.Y.Z`. `release.yml` then runs `ci.yml` as a reusable job,
   builds the image once per architecture (`ubuntu-24.04` / `ubuntu-24.04-arm`, both native), merges
   them with `docker buildx imagetools create` into `:X.Y.Z` plus `:X.Y` and `:latest` (the aliases
   skip a pre-release), and creates the GitHub Release with the compose files as assets.
4. Verify anonymously - a private package is the classic silent failure of this flow:
   `docker manifest inspect ghcr.io/<owner>/stockindicators:latest` without a login must succeed and
   list both architectures. A package pushed from a public repository inherits public visibility;
   the image path stays lowercase while the repository is not (`${GITHUB_REPOSITORY_OWNER,,}`).

`workflow_dispatch` on `release.yml` re-publishes an existing tag (the release job edits the release
and `--clobber`s the assets instead of failing). The per-architecture tags (`:1.0.0-arm64`) stay in
the package on purpose: they are the input of the merge and the fallback when it misbehaves.

## Data sources

The application redistributes no market data: each user connects their own provider account with
their own key. Do not add a shared/demo key, a proxy through our own account, or a seeded
"try it out" feed — that both breaks the providers' terms and defeats the point of self-hosting.
