// Shared data and helpers of the SEO scripts (gen-seo-pages.mjs writes the static
// link-preview pages, check-seo.mjs verifies them, sync-seo-descriptions.mjs refreshes the
// indicator description snapshot). Kept in one place so the three of them cannot disagree
// about what the set of pages is.
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
export const dist = path.join(root, 'dist');

const read = (relative) => readFileSync(path.join(root, relative), 'utf8');

/**
 * Reads a string array literal out of an app source file. The two lists the pages are built
 * from live in the app, not here: the route locales and the indicator slugs must match the
 * SPA exactly, and a slug that is not the enum's wire name would generate a page that no
 * route ever serves.
 */
export const readArray = (relative, marker) => {
  const match = new RegExp(`${marker}[^=]*=\\s*\\[([\\s\\S]*?)\\]`).exec(read(relative));

  if (!match) throw new Error(`${relative}: ${marker} not found`);

  return [...match[1].matchAll(/'([^']+)'/g)].map((found) => found[1]);
};

/**
 * Reads a string-valued object literal out of an app source file, the sibling of readArray
 * for the same reason: the indicator -> category mapping is a presentation concern of the
 * app (INDICATOR_CATEGORIES drives the card badges), and a copy here would drift from it.
 */
export const readCategories = (relative, marker) => {
  const match = new RegExp(`${marker}[^=]*=\\s*\\{([\\s\\S]*?)\\}`).exec(read(relative));

  if (!match) throw new Error(`${relative}: ${marker} not found`);

  return Object.fromEntries([...match[1].matchAll(/(\w+):\s*'([^']+)'/g)].map(([, name, category]) => [name, category]));
};

export const copy = JSON.parse(read(path.join('seo', 'copy.json')));
export const locales = readArray(path.join('src', 'i18n', 'types.ts'), 'SUPPORTED_LOCALES');
export const indicators = readArray(path.join('src', 'i18n', 'indicatorTranslations.ts'), 'KNOWN_INDICATORS');
export const categories = readCategories(path.join('src', 'i18n', 'indicatorTranslations.ts'), 'INDICATOR_CATEGORIES');

/** Mirrors getIndicatorCategory's fallback: an indicator the mapping does not know yet is a trend. */
export const categoryOf = (name) => categories[name] ?? 'trend';

/** <meta name="description"> budget; falls back to the messenger one for an old copy.json. */
export const metaBudget = copy.metaDescriptionLength ?? copy.descriptionLength;

/** The description snapshot; missing file is not fatal: the pages fall back to catalog copy. */
export const descriptions = (() => {
  try {
    return JSON.parse(read(path.join('seo', 'indicator-descriptions.json')));
  } catch {
    return { descriptions: {} };
  }
})();

/** The parameter snapshot; missing file is not fatal: those sections simply do not render. */
export const schemas = (() => {
  try {
    return JSON.parse(read(path.join('seo', 'indicator-schema.json')));
  } catch {
    return { schemas: {} };
  }
})();

/** The built-in one-tap rules, per language, as the API of the installed instance answers them. */
export const presetSnapshot = (() => {
  try {
    return JSON.parse(read(path.join('seo', 'rule-presets.json')));
  } catch {
    return { presets: {} };
  }
})();

/**
 * The "how to read this indicator" prose, written per indicator rather than per screen.
 *
 * This is the only file under seo/ that is written by hand instead of by "npm run sync:seo": the
 * indicator's own hint comes out of the backend, while these paragraphs describe how to use it, and
 * the answer lives in no code. It exists because of a measurement: with the hint as the only
 * indicator-owned text, the 35 pages of one language shared 54% of their words with each other, and
 * Google answered that by crawling some of them and refusing to index them.
 */
export const readings = (() => {
  try {
    return JSON.parse(read(path.join('seo', 'indicator-reading.json')));
  } catch {
    return { readings: {} };
  }
})();

export const i18n = Object.fromEntries(locales.map((locale) => [locale, JSON.parse(read(path.join('src', 'i18n', `${locale}.json`)))]));

export const defaultLocale = copy.defaultLocale;

export const esc = (value) =>
  String(value)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');

/**
 * og:description is shown in two or three lines and cut by the client without a sign, so
 * the cut happens here, on a word boundary. Newlines would break the attribute's shape.
 */
export const summarize = (text, budget = copy.descriptionLength) => {
  const flat = String(text ?? '').replace(/\s+/g, ' ').trim();

  if (flat.length <= budget) return flat;

  // budget - 1: the sign is part of the budget, and a cut at the budget itself made every
  // truncated description one character longer than the number it was cut to
  const cut = flat.lastIndexOf(' ', budget - 1);

  // the cut lands on a word boundary, so it can end on a separator the sentence was using
  // ("below 30 - oversold" -> "below 30 -"); the sign must not hang off one
  return `${flat.slice(0, cut > 0 ? cut : budget).replace(/\s*[,;:.-]$/, '')}…`;
};

/**
 * Mirrors src/i18n/indicatorTranslations.ts getIndicatorFullNameWithAbbr: the localized name
 * with the wire abbreviation after it ("Простая скользящая средняя | SMA"), the short name
 * alone where the two coincide (English).
 */
export const indicatorTitle = (name, locale) => {
  const localized = i18n[locale].indicators.names?.[name] ?? name;

  return localized === name ? name : `${localized} | ${name}`;
};

/** The localized name alone: the <title> wants the wire abbreviation after it, schema.org wants it in alternateName. */
export const indicatorName = (name, locale) => i18n[locale].indicators.names?.[name] ?? name;

/** The locale's og:locale code (Open Graph wants the locale_Country form). */
export const ogLocale = (locale) => copy.locales[locale]?.ogLocale ?? locale;

/**
 * The brand card of a language: a raster file the API redirects to when it cannot render a
 * picture at all. No page points at it any more (every page's picture is rendered), but it
 * must stay in the build - the fallback of an unrenderable card is this file, and nginx
 * answers a missing one with 404 on purpose, so a redirect would land on a dead end.
 * The default locale's file carries the plain name: the API does not know the visitor's
 * language when it degrades, so that name must exist.
 */
export const brandImage = (baseUrl, locale) =>
  `${baseUrl}${locale === defaultLocale ? copy.brandImage : `/og/brand-${locale}.png`}`;

/**
 * The stamp of the build the picture URLs carry. A messenger caches a preview picture by
 * its URL and not by the page that named it, so every build must hand the crawlers a new
 * URL: the brand card the messengers cached while the renderer was down would otherwise
 * stick to every page pointing at the old URL long after the real renders are back. Read
 * lazily from dist so the generator and the checker of one dist always agree about it; a
 * dist built before the stamp existed simply carries no version.
 */
const imageVersion = () => {
  try {
    return readFileSync(path.join(dist, 'og-version'), 'utf8').trim();
  } catch {
    return '';
  }
};

const imageParams = (locale) => `lang=${locale}${imageVersion() ? `&v=${imageVersion()}` : ''}`;

/**
 * The landing page and the indicator catalog are pictured with a real example chart (real
 * candles, a candle the production handler triggers on) under the brand name - not with a
 * drawn decoration. Which indicator that is belongs to the deployment
 * (ShareImage:LandingIndicator), never to the request: the endpoint is anonymous and
 * Cloudflare keeps its answers for a week.
 */
export const landingImage = (baseUrl, locale) => `${baseUrl}/api/share/landing/image.png?${imageParams(locale)}`;

export const indicatorImage = (baseUrl, name, locale) => `${baseUrl}/api/share/indicators/${name}/image.png?${imageParams(locale)}`;

export const brandAlt = (locale) => copy.brandImageAlt[locale] ?? copy.brandImageAlt[defaultLocale];

/** The alt of the landing/catalog picture: a real chart, not a logo. */
export const landingAlt = (locale) => copy.landingImageAlt[locale] ?? copy.landingImageAlt[defaultLocale];

export const indicatorAlt = (locale) => copy.imageAlt[locale] ?? copy.imageAlt[defaultLocale];

/** The description of an indicator page: the hint, falling back to English, then to copy. */
export const indicatorDescription = (name, locale) =>
  descriptions.descriptions?.[locale]?.[name] || descriptions.descriptions?.[defaultLocale]?.[name] || null;

/** How to read this indicator, in its own language; English is the fallback of a language the file
 *  does not carry yet, and null means the page gets no section rather than a repeated hint. */
export const indicatorReading = (name, locale) =>
  readings.readings?.[name]?.[locale] || readings.readings?.[name]?.[defaultLocale] || null;

/** Which catalog of the locale file translates the default of a parameter of this CLR type. The app's
 *  own form reads the same catalogs, so a page never shows a wire name the product itself hides. */
const enumCatalog = {
  TimeFrame: 'timeFrame',
  CandlePart: 'candlePart',
  AlertDirection: 'direction',
  ChandelierDirection: 'type',
  PriceChangeDirection: 'direction',
  TrailingThresholdType: 'thresholdtype',
  Week52Extreme: 'extreme',
  Week52Mode: 'mode',
};

/**
 * Defaults arrive as strings out of reflection, and a float32 field arrives as
 * 0.0005000000237487257: the value the app pre-fills is 0.0005 and the tail is the conversion
 * artifact of the field type, which nobody reads on purpose.
 */
const formatDefault = (value) => {
  const text = value === null || value === undefined ? '' : String(value);

  if (text === '' || text.length <= 8) return text;

  const num = Number(text);

  return Number.isFinite(num) ? String(Number(num.toFixed(6))) : text;
};

/**
 * The rows of the parameter table of one indicator page, as { label, value, description }, in the
 * alphabetical order of the snapshot. Labels and enum values come from the app's own locale catalog:
 * a page that showed "Minute" instead of "Минута" would be a page the product contradicts.
 */
export const indicatorParameters = (name, locale) => {
  const schema = schemas.schemas?.[locale]?.[name] ?? schemas.schemas?.[defaultLocale]?.[name];

  if (!schema) return [];

  const t = i18n[locale];

  return Object.entries(schema.descriptions ?? {}).map(([parameter, description]) => {
    const catalog = t.indicators.enums?.[enumCatalog[schema.properties?.[parameter]] ?? ''] ?? {};
    const raw = schema.defaults?.[parameter] ?? '';

    return {
      label: t.indicators.parameters?.[parameter] ?? parameter,
      value: catalog[raw] ?? formatDefault(raw),
      description,
    };
  });
};

/** The built-in one-tap rules that use this indicator, in the order the rule constructor lists them. */
export const presetsFor = (name, locale) => (presetSnapshot.presets?.[locale] ?? []).filter((preset) => preset.indicator === name);

/**
 * Every page the site publishes, as { locale, file, urlPath, title, description, image,
 * imageAlt }. The root shell is not here: it is the language-neutral fallback document of
 * every unknown path and is built separately, without canonical or alternates.
 */
export const pageEntries = (baseUrl) => {
  const pages = [];

  for (const locale of locales) {
    const t = i18n[locale];

    pages.push({
      kind: 'landing',
      locale,
      file: `${locale}/index.html`,
      urlPath: `/${locale}`,
      title: t.landing.seo.title,
      description: summarize(t.landing.seo.description),
      metaDescription: summarize(t.landing.seo.description, metaBudget),
      image: landingImage(baseUrl, locale),
      imageAlt: landingAlt(locale),
    });

    pages.push({
      kind: 'catalog',
      locale,
      file: `${locale}/indicators/index.html`,
      urlPath: `/${locale}/indicators`,
      title: `${t.indicators.title}${copy.titleSuffix}`,
      description: summarize(t.indicators.publicHint),
      metaDescription: summarize(t.indicators.publicHint, metaBudget),
      image: landingImage(baseUrl, locale),
      imageAlt: landingAlt(locale),
    });

    for (const name of indicators) {
      // an indicator the snapshot does not know yet (added after the last "npm run
      // sync:seo") still gets a page: the catalog hint says what the page is
      const hint = indicatorDescription(name, locale) || t.indicators.publicHint;

      pages.push({
        kind: 'indicator',
        locale,
        name,
        file: `${locale}/indicators/${name}/index.html`,
        urlPath: `/${locale}/indicators/${name}`,
        title: `${indicatorTitle(name, locale)}${copy.titleSuffix}`,
        description: summarize(hint),
        metaDescription: summarize(hint, metaBudget),
        image: indicatorImage(baseUrl, name, locale),
        imageAlt: indicatorAlt(locale),
      });
    }
  }

  return pages;
};

/**
 * The files whose words this page is made of, relative to web/. Not "everything the build reads".
 *
 * The answer is used as the page's last-modified date, and the field means "when the content last
 * changed substantially". So the generator is deliberately out of the set: refactoring the code that
 * composes a page changes its markup, not what it says, and a field that re-dates all 333 pages on
 * every tooling commit tells the crawler the same lie as a build-time clock. Asset names and the
 * picture stamp are out for the same reason - they move on every build and say nothing about words.
 * What stays is exactly what a translator, a copy editor or "npm run sync:seo" touches.
 */
export const pageSources = (page) => [
  `src/i18n/${page.locale}.json`,
  'seo/copy.json',
  ...(page.kind === 'landing' ? [] : ['seo/indicator-descriptions.json']),
  ...(page.kind === 'indicator'
    ? ['seo/indicator-reading.json', 'seo/indicator-schema.json', 'seo/rule-presets.json']
    : []),
];

/**
 * The newest commit date among the given files, as YYYY-MM-DD, or null when it cannot be known.
 *
 * Null is the point of the function rather than an edge case. A date the crawler can catch lying is
 * worse than no date: it learns to ignore the field for the whole host. So a build without git, a
 * shallow checkout that has never seen the file, or a working tree with uncommitted edits in one of
 * these files all answer null, and the sitemap drops <lastmod> for that page instead of guessing
 * "today" from the clock or the build time.
 */
export const lastmod = (files) => {
  const git = (args) => {
    try {
      return execFileSync('git', args, { cwd: root, encoding: 'utf8' }).trim();
    } catch {
      return '';
    }
  };

  // an uncommitted source is content newer than any commit, and its real date is unknowable
  if (git(['status', '--porcelain', '--', ...files]) !== '') return null;

  const stamp = git(['log', '-1', '--format=%cI', '--', ...files]);
  const match = /^(\d{4}-\d{2}-\d{2})/.exec(stamp);

  return match ? match[1] : null;
};