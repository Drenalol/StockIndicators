// Refreshes the snapshots the static link-preview pages are generated from (npm run sync:seo):
//
//   seo/indicator-descriptions.json  the backend's IndicatorHint texts, GET /api/indicator/catalog
//   seo/indicator-schema.json        parameters, defaults and ParameterHint texts, GET /api/indicator/<name>
//   seo/rule-presets.json            the built-in one-tap rules of each indicator, GET /api/rule-preset
//
// All three are documentation prose that lives in the backend (template attributes, preset data) and is
// localized there: repeating it in the frontend's catalogs would translate it twice, and a build must not
// need a running API. So the texts are snapshotted here, reviewed as a normal diff, and the generators
// read the files. The prose only ever changes with the template or the preset data, which is also when
// this has to be re-run:
//
//   npm run sync:seo                       # from prod
//   SI_API_URL=https://localhost:5051 npm run sync:seo
//
// It also fails (exit 1) when a snapshot was already behind the API, so it can be run as a gate:
// SEO_CHECK=1 npm run sync:seo. What the built pages look like is checked offline by "npm run check:seo".
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const baseUrl = (process.env.SI_API_URL ?? 'https://localhost:5051').replace(/\/+$/, '');

// The route locales are the backend's supported language codes (UserLocale.SupportedLanguages)
const LOCALES = ['en', 'ru', 'es', 'it', 'de', 'fr', 'pt-BR', 'uk', 'be'];

// A plain curl/node request is not what the site expects to see; the catalog is anonymous,
// this only keeps the edge from treating the sync as a bot it must not answer
const HEADERS = { 'User-Agent': 'stock-indicators-seo-sync/1.0', Accept: 'application/json' };

/** The schema of one indicator is one request, so a refresh is 9 x 35 of them: a small pool keeps the
 *  run polite against the host it refreshes from instead of turning it into a burst. */
const pool = async (items, limit, work) => {
  const results = new Array(items.length);
  let next = 0;

  await Promise.all(Array.from({ length: Math.min(limit, items.length) }, async () => {
    while (next < items.length) {
      const at = next++;
      results[at] = await work(items[at]);
    }
  }));

  return results;
};

/** Unwraps the API's response envelope ({ statusCode, result | error }). */
const unwrap = async (response) => {
  if (!response.ok) throw new Error(`HTTP ${response.status} ${response.statusText}`);

  const body = await response.json();
  const result = body && typeof body === 'object' && 'result' in body ? body.result : body;

  if (result === null || result === undefined) throw new Error(`unexpected response: ${JSON.stringify(body).slice(0, 160)}`);

  return result;
};

const get = async (route) => unwrap(await fetch(`${baseUrl}${route}`, { headers: HEADERS }));

/** Alphabetical: the API orders premium-first, which reshuffles the whole file on every
 *  premium change and makes the review diff unreadable. */
const byName = (items) =>
  Object.fromEntries(items.slice().sort((a, b) => a.name.localeCompare(b.name)).map((item) => [item.name, item]));

const sorted = (value) => Object.fromEntries(Object.entries(value ?? {}).sort(([a], [b]) => a.localeCompare(b)));

const fetchCatalog = async (locale) =>
  Object.fromEntries(
    Object.entries(byName(await get(`/api/indicator/catalog?lang=${encodeURIComponent(locale)}`)))
      .map(([name, item]) => [name, item.description ?? '']),
  );

/**
 * The parameter surface of one indicator: which parameters it has, the value the app pre-fills, and the
 * ParameterHint text in this language. Types are kept because they say which defaults are enum wire
 * names the frontend catalog translates: "Minute" on a ru page reads as nothing, "1 минута" reads as a
 * timeframe, and only the property type says which of the two this value is.
 */
const fetchSchema = async (locale, name) => {
  const schema = await get(`/api/indicator/${encodeURIComponent(name)}?lang=${encodeURIComponent(locale)}`);

  return {
    properties: sorted(schema.properties),
    defaults: sorted(schema.defaults),
    descriptions: sorted(schema.descriptions),
  };
};

// The API orders presets by their "order" field, which is the product intent behind the list a person
// sees in the rule constructor; the snapshot keeps it and drops the "when" condition tree, because a
// link-preview page shows names and sentences, not a rule.
const fetchPresets = async (locale) =>
  (await get(`/api/rule-preset?lang=${encodeURIComponent(locale)}`)).map(({ key, indicator, name, description }) => ({ key, indicator, name, description }));

const read = (file) => {
  try {
    return JSON.parse(readFileSync(file, 'utf8'));
  } catch {
    return null;
  }
};

/** Writes one snapshot and says whether anything inside its payload actually moved. */
const writeSnapshot = (file, key, snapshot) => {
  const previous = read(file);
  const body = `${JSON.stringify(snapshot, null, 2)}\n`;

  if (previous && previous[key] && JSON.stringify(previous[key]) === JSON.stringify(snapshot[key])) {
    console.log(`${path.relative(root, file)} is up to date`);

    return false;
  }

  mkdirSync(path.dirname(file), { recursive: true });
  writeFileSync(file, body);
  console.log(`${path.relative(root, file)} written (${body.length} bytes)`);

  return true;
};

const indicators = Object.keys(await fetchCatalog('en'));
const descriptions = {};
const schemas = {};

for (const locale of LOCALES) {
  descriptions[locale] = await fetchCatalog(locale);

  const built = await pool(indicators, 4, (name) => fetchSchema(locale, name));
  schemas[locale] = Object.fromEntries(indicators.map((name, at) => [name, built[at]]));

  const hints = Object.values(schemas[locale]).reduce((sum, s) => sum + Object.keys(s.descriptions).length, 0);
  console.log(`${locale}: ${indicators.length} indicators, ${hints} parameter hints`);
}

const presets = Object.fromEntries(await pool(LOCALES, 3, async (locale) => [locale, await fetchPresets(locale)]));

const changed = [
  writeSnapshot(path.join(root, 'seo', 'indicator-descriptions.json'), 'descriptions', {
    _comment: 'Snapshot of GET /api/indicator/catalog?lang=<locale> (the backend IndicatorHint texts) that the static link-preview pages are generated from. Regenerate with "npm run sync:seo" whenever an indicator description changes.',
    source: baseUrl,
    locales: LOCALES,
    descriptions,
  }),
  writeSnapshot(path.join(root, 'seo', 'indicator-schema.json'), 'schemas', {
    _comment: 'Snapshot of GET /api/indicator/<name>?lang=<locale>: the parameters of each indicator template, the value the app pre-fills and the backend ParameterHint text, which the parameter table of the static indicator pages renders. Regenerate with "npm run sync:seo" whenever a template parameter or its hint changes.',
    source: baseUrl,
    locales: LOCALES,
    schemas,
  }),
  writeSnapshot(path.join(root, 'seo', 'rule-presets.json'), 'presets', {
    _comment: 'Snapshot of GET /api/rule-preset?lang=<locale>: the built-in one-tap rules each indicator can be used in, which the static indicator pages list. The "when" condition tree the rule constructor consumes is deliberately not here: a link-preview page shows names and sentences, not a rule. Regenerate with "npm run sync:seo".',
    source: baseUrl,
    locales: LOCALES,
    presets,
  }),
];

if (!changed.some(Boolean)) {
  console.log('\nall snapshots are up to date');
  process.exit(0);
}

if (process.env.SEO_CHECK === '1') {
  console.error('a snapshot is behind the API - commit the regenerated files in seo/');
  process.exit(1);
}