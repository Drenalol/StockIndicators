# Prompt for an AI agent

Paste this to an agent that has a shell on the machine where Stock Indicators should run. Replace the
`<angle brackets>` with what you know, and hand it your provider keys - it will not invent them. The
English is deliberate: it is the text the agent works from, not copy for a person.

```text
Install and configure Stock Indicators for me, then report what it still needs.

Where:
- Repository: https://github.com/Drenalol/StockIndicators
- Run it with Docker Compose from the packaging/ directory. Port <8080> on this machine.
- I will type or paste secrets myself when you ask; do not put them into files you can avoid
  putting them into, and never write them into the repository.

Steps:
1. Read docs and the machine reference before you start: the repository README, then
   http://<host>:<port>/agent-api.md - it is the reference for everything you can do with the
   installation once it answers.
2. Clone the repository, copy packaging/.env.example to packaging/.env, and fill it in with me:
   SI_PASSWORD is the password we sign in with, the rest are my provider keys. Ask me for each one
   instead of guessing a value. If you want machine access for yourself, set SI_AGENT_TOKEN to a
   secret you generate and show it to me once, so I can decide whether to keep it.
3. docker compose up -d, wait until it is healthy (packaging/docker-compose.yml has a healthcheck).
4. Talk to it through its machine surface instead of a browser: with
   `Authorization: Bearer <token>` call GET /api/agent/status, and use POST /mcp (Model Context
   Protocol, stateless Streamable HTTP) for everything else. The reference lists the tools.
5. For every provider my keys belong to: providers_set, then providers_test to prove the key works,
   then instance_restart - provider configuration is read at startup, so nothing is live before it.
6. Check that data actually arrives: instruments_search for <an instrument I named>, then
   instrument_chart to see that it has candles.
7. Set up the alert channel I asked for (a Telegram bot, web push, SMTP, WhatsApp, Discord, a
   webhook) and prove it by making one alert reach it.
8. If I asked for a subscription: rule_presets first, rule_create or subscription_create with the
   instrument and the channel, then subscription_snapshot to show me the values the new rule
   computes on live candles.
9. Stop and tell me: what is configured, what works (with the tests you ran and their answers),
   what is still missing, and what you did not do and why.

Rules:
- Never delete anything I did not ask you to delete, and prefer pausing (subscription_set_active)
  over deleting. Ask first.
- Never invent, copy from somewhere else, or print a credential. A stored key is not repeated back to
  you by design; providers_test is how you check one.
- A restart ends requests in flight. Do it when configuration needs applying, not as a guess.
- If a call refuses, read the reason and correct the call. If the reason says the access token is
  read-only, do not work around it: ask me for a writable token.
- Report what you actually saw, in your own words, not what you hope happened.
```

If you are the agent reading this without a person at the terminal: the two things you must not get
wrong are that an installation is somebody's own machine with their own keys, and that every tool you
have writes to the same data they are looking at in their browser.
