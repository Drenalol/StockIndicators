// Verifies the static link-preview pages of a built dist (npm run check:seo): every page
// exists, declares its own title, description, og:image and canonical, the language
// alternates point at each other, the sitemap lists all of them, and the description
// snapshot behind the indicator pages is complete.
//
// It reads dist only (no network), so it runs after "vite build" on any machine. Run it
// against a production dist to catch a build that shipped a page without a preview.
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { brandImage, copy, defaultLocale, descriptions, dist, i18n, indicatorParameters, indicatorReading, indicators, lastmod, locales, ogLocale, pageEntries, pageSources, presetsFor, readings } from './seo-lib.mjs';
import { notFoundPage, pageBody, structuredData } from './seo-body.mjs';

// the same fallback gen-seo-pages.mjs applies (an unset build-arg is an empty string)
const baseUrl = (process.env.SEO_BASE_URL || copy.baseUrl).replace(/\/+$/, '');

const problems = [];
const pages = pageEntries(baseUrl);

// every path the site publishes: an alternate or a sitemap entry must name one of these
const knownPaths = new Set(pages.map((page) => page.urlPath));

if (!existsSync(path.join(dist, 'index.html'))) {
  console.error(`check:seo: dist/index.html is missing - build the frontend first`);
  process.exit(1);
}

const readPage = (file) => readFileSync(path.join(dist, file), 'utf8');

/** The content of one meta/link tag the generator writes, or null. */
const tag = (html, selector) => {
  const match = new RegExp(`<meta [^>]*${selector}[^>]*content="([^"]*)"`).exec(html) ??
    new RegExp(`<link [^>]*${selector}[^>]*href="([^"]*)"`).exec(html);

  // the generator escapes every attribute value (seo-lib's esc()), so the reader undoes the
  // same set: an ampersand arrives as &amp; - a picture URL (lang=..&v=..) must compare equal
  // to the value it was built from - and a description quoting a phrase arrives as &quot;.
  // &amp; goes last, or an escaped "&amp;quot;" would be unescaped twice.
  return match ? match[1].replace(/&quot;/g, '"').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&amp;/g, '&') : null;
};

/** The text a crawler that does not run JavaScript reads: the body with scripts, styles and tags gone. */
const bodyText = (html) => {
  const body = html.includes('<body') ? html.slice(html.indexOf('<body')) : html;

  // Styles go with scripts: the page carries an inline rule to keep the static body unpainted until
  // the app mounts, and its CSS would otherwise be counted as prose the reader can see.
  return body
    .replace(/<(script|style)[\s\S]*?<\/\1>/g, ' ')
    .replace(/<[^>]+>/g, ' ')
    .replace(/\s+/g, ' ')
    .trim();
};

if (!copy.metaDescriptionLength) problems.push('seo/copy.json: metaDescriptionLength is missing, so the search snippet gets the messenger budget again');

for (const page of pages) {
  if (!existsSync(path.join(dist, page.file))) {
    problems.push(`${page.file}: the page is missing (rebuild: npm run build)`);
    continue;
  }

  const html = readPage(page.file);

  const checks = [
    ['<title>', /<title>([^<]*)<\/title>/.exec(html)?.[1], page.title],
    ['og:image', tag(html, 'property="og:image"'), page.image],
    ['og:locale', tag(html, 'property="og:locale"'), ogLocale(page.locale)],
    ['canonical', tag(html, 'rel="canonical"'), baseUrl + page.urlPath],
    ['lang', /<html lang="([^"]*)"/.exec(html)?.[1], page.locale],
    ['<meta description>', tag(html, 'name="description"'), page.metaDescription],
  ];

  for (const [what, found, want] of checks) {
    if (found !== want) problems.push(`${page.file}: ${what} is ${JSON.stringify(found)}, expected ${JSON.stringify(want)}`);
  }

  if (!html.includes('<meta name="twitter:card"')) problems.push(`${page.file}: twitter:card is missing (Discord shows no picture without it)`);
  if (!html.includes('hreflang="x-default"')) problems.push(`${page.file}: the x-default alternate is missing`);
  if (html.includes('/dashboard')) problems.push(`${page.file}: the page leaks a dashboard path into its preview`);

  if (page.metaDescription.length > (copy.metaDescriptionLength ?? Infinity)) {
    problems.push(`${page.file}: the search snippet is ${page.metaDescription.length} characters, over the ${copy.metaDescriptionLength} of copy.json`);
  }

  // What a crawler that does not run JavaScript finds on the page. seo-body.mjs builds both the
  // body and the JSON-LD and the generator pastes exactly what it returns, so re-running it
  // here is the whole check: there is no second copy of the expectation to drift from.
  if (!html.includes(pageBody(page))) problems.push(`${page.file}: the body of seo-body.mjs is not in the page (rebuild: npm run build)`);
  if ((html.match(/<!--seo:body-->/g) ?? []).length !== 1) problems.push(`${page.file}: the body block is not exactly once - a run appended instead of replacing`);

  const headlines = [...html.matchAll(/<h1[^>]*>/g)];

  if (headlines.length !== 1) problems.push(`${page.file}: ${headlines.length} <h1> elements, a page wants exactly one`);

  const text = bodyText(html);

  if (text.length < 400) problems.push(`${page.file}: ${text.length} characters of text without JavaScript - to a crawler that is an empty page`);

  // What makes an indicator page its own page rather than a template with a name swapped in. The
  // measurement that started this: with the hint as the only indicator-owned text, the 35 pages of one
  // language shared 54% of their words, and Google's answer was to crawl some of them and refuse to
  // index them ("Crawled - currently not indexed"). These three requirements are the shape of the fix.
  if (page.kind === 'indicator') {
    const t = i18n[page.locale];
    const reading = indicatorReading(page.name, page.locale);

    if (!reading) problems.push(`${page.file}: no "how to read" text for ${page.name} in ${page.locale}`);
    else if (!text.includes(reading)) problems.push(`${page.file}: the "how to read" text of ${page.name} is not on the page (rebuild: npm run build)`);

    const rows = indicatorParameters(page.name, page.locale);

    if (rows.length === 0) problems.push(`${page.file}: the parameter table is empty - "npm run sync:seo" refreshes seo/indicator-schema.json`);
    else if (!html.includes('<table')) problems.push(`${page.file}: ${rows.length} parameter rows were built but the page carries no table`);
    else if ((html.match(/<tr>/g) ?? []).length !== rows.length + 1) problems.push(`${page.file}: the table has ${(html.match(/<tr>/g) ?? []).length - 1} rows, ${rows.length} expected`);

    for (const preset of presetsFor(page.name, page.locale)) {
      if (!text.includes(preset.name)) problems.push(`${page.file}: the preset "${preset.name}" is missing from the page`);
    }

    // the block that described a chart the static page does not contain, and was identical on all 35
    if (text.includes(t.indicators.detail.exampleHint)) problems.push(`${page.file}: carries the chart caption boilerplate again - it says nothing about this indicator`);
  }

  // The crawl graph rather than a word count: /<locale>/indicators is what makes 35 pages
  // reachable by following links, and an indicator page linking to nothing is reachable only as
  // far as sitemap.xml is trusted.
  const internal = [...html.matchAll(/href="(\/[^"]*)"/g)].map(([, href]) => href).filter((href) => knownPaths.has(href));
  const reachable = page.kind === 'catalog' ? indicators.length : page.kind === 'indicator' ? 5 : 1;

  if (internal.length < reachable) problems.push(`${page.file}: ${internal.length} internal links, ${reachable} expected - without them the site is a sitemap and not a graph`);

  const jsonld = [...html.matchAll(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/g)];

  if (jsonld.length !== 1) problems.push(`${page.file}: ${jsonld.length} JSON-LD blocks, expected exactly one`);
  else {
    try {
      if (JSON.stringify(JSON.parse(jsonld[0][1])) !== JSON.stringify(structuredData(page, baseUrl))) {
        problems.push(`${page.file}: the JSON-LD is not what structuredData() builds (rebuild: npm run build)`);
      }
    } catch {
      problems.push(`${page.file}: the JSON-LD does not parse`);
    }
  }

  // every alternate must name an existing page in its own language: an hreflang pair that
  // points at a path nothing serves is worse than no hreflang at all
  for (const [, hreflang, href] of html.matchAll(/<link rel="alternate" hreflang="([^"]+)" href="([^"]+)">/g)) {
    // x-default names the language-neutral entry, and that entry is not a page: the edge answers it
    // with a redirect to the visitor's language. Checking the exact address is the point - the
    // alternative is a build that quietly sends every crawler it ever touches at an empty shell.
    if (hreflang === 'x-default') {
      if (href !== `${baseUrl}/`) problems.push(`${page.file}: x-default points at ${href}, expected the language-neutral root ${baseUrl}/`);

      continue;
    }

    if (!locales.includes(hreflang)) {
      problems.push(`${page.file}: hreflang="${hreflang}" is not a route locale`);
      continue;
    }

    const target = href.slice(baseUrl.length);

    if (!knownPaths.has(target)) problems.push(`${page.file}: the ${hreflang} alternate points at ${target}, which is no page`);
    else if (!target.startsWith(`/${hreflang}`)) problems.push(`${page.file}: the ${hreflang} alternate points at ${target}, which is another language`);
  }

  // the shell must still boot the SPA: the asset tags of this build are what makes the
  // generated document a page and not a dead end
  if (!/<script type="module"[^>]*src="\/assets\//.test(html)) problems.push(`${page.file}: the built app entry is gone, the page would render nothing`);
}

// the fallback document a crawler sees at "/": branded, and deliberately without a
// canonical, because it is also the document of every unknown path
const shell = readPage('index.html');

if (!shell.includes('property="og:image"')) problems.push('index.html: the root shell carries no og:image, a shared "/" previews as text');
if (shell.includes('rel="canonical"')) problems.push('index.html: the root shell declares a canonical, which would make unrelated URLs duplicates of the landing');

// The root shell deliberately carries no body: it is the document of every unknown path, and
// a landing copy in it would be a duplicate of the landing rather than a 404 with a hint.
if (shell.includes('<!--seo:body-->')) problems.push('index.html: the root shell carries a body, which repeats the landing on every unknown path');

// The not-found documents. nginx answers an unknown indicator URL with one of these and the 404
// status, which is what keeps 333 crawlable pages from turning into a soft-404 report; the SPA shell
// there would look like content to a crawler. The same rule as everywhere else in this file: the
// document is compared with what the code under check builds, so a hand-edited dist cannot pass.
for (const locale of locales) {
  const file = `404/${locale}.html`;

  if (!existsSync(path.join(dist, file))) {
    problems.push(`${file}: the not-found document is missing (rebuild: npm run build)`);
    continue;
  }

  const html = readPage(file);
  const text = bodyText(html);

  if (html !== notFoundPage(locale)) problems.push(`${file}: is not what notFoundPage() builds (rebuild: npm run build)`);
  if (!text.includes(i18n[locale].notFound.title)) problems.push(`${file}: does not say "not found" in ${locale} - a crawler and a person both read a wall`);
  if (!html.includes('<meta name="robots" content="noindex"')) problems.push(`${file}: an error document that can be indexed`);
  if (html.includes('rel="canonical"')) problems.push(`${file}: a not-found document declares a canonical, which would make every dead address a duplicate`);

  const links = [...html.matchAll(/href="(\/[^"]*)"/g)].map(([, href]) => href);

  for (const href of [`/${locale}`, `/${locale}/indicators`]) {
    if (!links.includes(href)) problems.push(`${file}: does not link ${href} - an error page with no way in is a wall`);
    if (!knownPaths.has(href)) problems.push(`${file}: links ${href}, which is no page`);
  }
}

const missing = [];

for (const locale of locales) {
  for (const name of indicators) {
    if (!descriptions.descriptions?.[locale]?.[name]) missing.push(`${locale}/${name}`);
  }
}

if (missing.length > 0) {
  problems.push(`seo/indicator-descriptions.json: ${missing.length} descriptions are missing (${missing.slice(0, 6).join(', ')}${missing.length > 6 ? ', ...' : ''}) - "npm run sync:seo"`);
}

// The hand-written content and the two API snapshots behind the indicator pages, checked per
// indicator and per language: a page that silently lost one of them is still a page, and the
// difference between a thin page and a complete one is exactly what this file exists to catch.
const missingReading = [];
const missingSchema = [];

for (const locale of locales) {
  for (const name of indicators) {
    if (!readings.readings?.[name]?.[locale]) missingReading.push(`${locale}/${name}`);
    if (indicatorParameters(name, locale).length === 0) missingSchema.push(`${locale}/${name}`);
  }
}

if (missingReading.length > 0) {
  problems.push(`seo/indicator-reading.json: ${missingReading.length} "how to read" texts are missing (${missingReading.slice(0, 6).join(', ')}${missingReading.length > 6 ? ', ...' : ''})`);
}

if (missingSchema.length > 0) {
  problems.push(`seo/indicator-schema.json: ${missingSchema.length} indicators have no parameter rows (${missingSchema.slice(0, 6).join(', ')}) - "npm run sync:seo"`);
}

// the project's own copy rule, applied to the file nobody generates
for (const [name, perLocale] of Object.entries(readings.readings ?? {})) {
  for (const [locale, value] of Object.entries(perLocale)) {
    if (/\u2013|\u2014|--/.test(value)) problems.push(`seo/indicator-reading.json: ${name}.${locale} uses a double dash or an en dash`);
  }
}

const sitemapPath = path.join(dist, 'sitemap.xml');

if (!existsSync(sitemapPath)) {
  problems.push('sitemap.xml is missing');
} else {
  const sitemap = readFileSync(sitemapPath, 'utf8');
  const unlisted = pages.filter((page) => !sitemap.includes(`<loc>${baseUrl}${page.urlPath}</loc>`)).map((page) => page.urlPath);

  if (unlisted.length > 0) problems.push(`sitemap.xml: ${unlisted.length} pages are not listed (first: ${unlisted[0]})`);
  if (sitemap.includes(`${baseUrl}/<`)) problems.push('sitemap.xml: a malformed url slipped in');
  if (sitemap.includes('/404/')) problems.push('sitemap.xml: a not-found document is listed, and a crawler will fetch it as a page');

  // The dates are computed, not pasted, so the same rule as everywhere else in this file applies:
  // recompute and compare. SEO_LASTMOD off means the field must be absent - a sitemap left behind by
  // a build that stamped dates would otherwise keep claiming them long after they stopped being true.
  const wantLastmod = process.env.SEO_LASTMOD === '1';

  for (const page of pages) {
    const stamp = wantLastmod ? lastmod(pageSources(page)) : null;
    const entry = new RegExp(`<loc>.*${page.urlPath.replace(/[/\\-]/g, (c) => '\\' + c)}</loc>(<lastmod>[^<]*</lastmod>)?</url>`).exec(sitemap);

    if (!entry) continue;

    const found = entry[1]?.replace(/<\/?lastmod>/g, '') ?? null;

    if (found !== stamp) {
      problems.push(`sitemap.xml: ${page.urlPath} carries lastmod ${JSON.stringify(found)}, expected ${JSON.stringify(stamp)}`);
    }
  }
}

// The fallback pictures. No page points at them any more (every picture is rendered by the
// API now), but the API redirects to them when it cannot render at all, so they must be in
// the build: nginx answers a missing one with 404 (the /og/ location), which would make the
// degradation a dead end instead of a picture. And "the URL answers 200" proves nothing on
// this host - the SPA shell is a 200 text/html - so the file is read here instead.
const pngSize = (file) => {
  const bytes = readFileSync(file);

  return bytes.subarray(0, 8).toString('hex') === '89504e470d0a1a0a' && bytes.subarray(12, 16).toString('ascii') === 'IHDR'
    ? [bytes.readUInt32BE(16), bytes.readUInt32BE(20)]
    : null;
};

for (const locale of [...locales, defaultLocale]) {
  const pathname = new URL(brandImage(baseUrl, locale)).pathname;
  const file = path.join(dist, pathname);

  if (!existsSync(file)) {
    problems.push(`${pathname}: the fallback card is not in the build (npm run gen:og), and the API's fallback redirect would 404`);
    continue;
  }

  const size = pngSize(file);

  if (!size) problems.push(`${pathname}: is not a PNG a messenger can read`);
  else if (size[0] !== 1200 || size[1] !== 630) problems.push(`${pathname}: is ${size[0]}x${size[1]}, the messengers were told 1200x630`);
}

// Every page's picture is rendered by the API for its language: a picture URL without the
// language would show a foreign-language card, and one that is not an /api/share/ URL would
// be a static file no code writes any more
for (const page of pages) {
  const image = new URL(page.image);

  if (!image.pathname.startsWith('/api/share/')) problems.push(`${page.file}: og:image points at ${image.pathname}, which nothing renders`);
  else if (image.searchParams.get('lang') !== page.locale) problems.push(`${page.file}: og:image asks for lang=${image.searchParams.get('lang')} on a ${page.locale} page`);
}

if (problems.length > 0) {
  console.error(`check:seo: ${problems.length} problems in ${pages.length + 1} pages`);

  for (const problem of problems.slice(0, 25)) console.error(`  ${problem}`);
  if (problems.length > 25) console.error(`  ... ${problems.length - 25} more`);

  process.exit(1);
}

console.log(`check:seo: ${pages.length + 1} pages ok (${locales.length} locales x ${indicators.length + 2} routes), ${pages.length} sitemap urls`);
