// The visible body and the JSON-LD of the static link-preview pages: gen-seo-pages.mjs writes
// both into the built shell, check-seo.mjs re-runs these same functions and requires the
// result to be inside the file, so the generator and its check cannot disagree about it.
//
// Why a body at all: the documents gen-seo-pages.mjs writes are what a crawler reads, and
// theirs held nothing but the Logo.dev line of the noscript fallback. Google executes the SPA
// and renders the real page; a crawler that does not run JavaScript - and every AI answer
// engine - read a page with no headline, no text and not one link, so the 333 pages existed
// only as far as sitemap.xml was trusted.
//
// React replaces this content when the app boots (createRoot in src/main.tsx, not
// hydrateRoot), and what it paints says the same thing in the same words: every text here is
// read from the app's own locale catalogs and from the seo/indicator-descriptions.json
// snapshot. Nothing is translated twice, so adding a page language stays one job - translate
// the catalog.
import { categoryOf, copy, esc, i18n, indicatorDescription, indicatorName, indicatorParameters, indicatorReading, indicatorTitle, indicators, locales, presetsFor } from './seo-lib.mjs';

export const bodyStart = '<!--seo:body-->';
export const bodyEnd = '<!--seo:end-body-->';

const h1 = (text) => `      <h1>${esc(text)}</h1>`;
const h2 = (text) => `      <h2>${esc(text)}</h2>`;
const p = (text) => `      <p>${esc(text)}</p>`;
const link = (href, text) => `<a href="${esc(href)}">${esc(text)}</a>`;
const list = (items) => ['      <ul>', ...items.map((item) => `        <li>${item}</li>`), '      </ul>'].join('\n');

/** A real table, not a styled list: the parameter rows are three-column facts, and a reader that does
 *  not run JavaScript reads a <table> as exactly that. */
const table = (head, rows) => [
  '      <table>',
  '        <thead><tr>' + head.map((title) => `<th>${esc(title)}</th>`).join('') + '</tr></thead>',
  '        <tbody>',
  ...rows.map((row) => '          <tr>' + row.map((cell) => `<td>${esc(cell)}</td>`).join('') + '</tr>'),
  '        </tbody>',
  '      </table>',
].join('\n');

/** The page's own language root ("/ru"). Paths stay relative: the canonical declares the host. */
const root = (locale) => `/${locale}`;

/** Home / Indicators / <current>. The landing is the root itself, so it gets no trail. */
const trail = (page, current) => {
  const crumbs = [link(root(page.locale), copy.siteName)];

  if (page.kind !== 'landing') crumbs.push(link(`${root(page.locale)}/indicators`, i18n[page.locale].indicators.title));
  if (current) crumbs.push(`<span>${esc(current)}</span>`);

  return `      <nav>\n        ${crumbs.join(' / ')}\n      </nav>`;
};

/** A title with its items: the landing's feature and step lists, shaped the same way. */
const blocks = (title, items) => [h2(title), list(items.map((item) => `<strong>${esc(item.title)}</strong> - ${esc(item.text)}`))].join('\n');

const landingBody = (locale) => {
  const landing = i18n[locale].landing;

  return [
    h1(landing.hero.title),
    p(landing.problem),
    p(landing.hero.subtitle),
    blocks(landing.features.title, landing.features.items),
    blocks(landing.steps.title, landing.steps.items),
    h2(landing.install.title),
    p(landing.install.subtitle),
    h2(landing.agentCard.title),
    p(landing.agentCard.text),
    `      <p>${link(`${root(locale)}/indicators`, landing.cta.browseIndicators)}</p>`,
  ].join('\n');
};

// The catalog earns its keep here: it is the one page whose whole job is to name every other
// page, so the crawl graph a crawler without JavaScript can follow starts from it.
const catalogBody = (locale) => {
  const t = i18n[locale];

  return [
    h1(t.indicators.title),
    p(t.indicators.publicHint),
    list(indicators.map((name) => `${link(`${root(locale)}/indicators/${name}`, indicatorTitle(name, locale))} (${esc(t.indicators.categories[categoryOf(name)])})`)),
  ].join('\n');
};

/**
 * What to read next: the indicators of the same category first (in the app's own order), then
 * whatever fills the row. Deterministic on purpose - a generator that reshuffles its output
 * rewrites every page on every build and makes a diff of the shells unreadable.
 */
export const siblingsOf = (name) => {
  const peers = indicators.filter((other) => other !== name && categoryOf(other) === categoryOf(name));
  const rest = indicators.filter((other) => other !== name && categoryOf(other) !== categoryOf(name));

  return [...peers, ...rest].slice(0, 4);
};

const indicatorBody = (page) => {
  const { locale, name } = page;
  const t = i18n[locale];

  const parts = [
    h1(indicatorTitle(name, locale)),
    p(t.indicators.categories[categoryOf(name)]),
    h2(t.indicators.whatIsIt),
    p(indicatorDescription(name, locale) || t.indicators.publicHint),
  ];

  // Written per indicator (seo/indicator-reading.json) rather than per screen, and the only block here
  // that no code generates. It took the place of the "example" heading and its sentence about synthetic
  // candles: that block described a chart the static page does not contain, so it was pure boilerplate,
  // and boilerplate is what makes 35 pages of one language read as a single page.
  const reading = indicatorReading(name, locale);

  if (reading) {
    parts.push(h2(t.indicators.detail.howToRead), p(reading));
  }

  const rows = indicatorParameters(name, locale);

  if (rows.length > 0) {
    parts.push(
      h2(t.indicators.parametersTitle),
      table(
        [t.indicators.detail.parameter, t.indicators.detail.default, t.indicators.detail.description],
        rows.map((row) => [row.label, row.value, row.description]),
      ),
    );
  }

  // The rules this indicator is used in, taken from the preset catalog: "what do I do with it" answered
  // with something specific to this indicator instead of a promise.
  const ready = presetsFor(name, locale);

  if (ready.length > 0) {
    parts.push(h2(t.rules.presetsTitle), list(ready.map((preset) => `<strong>${esc(preset.name)}</strong>. ${esc(preset.description)}`)));
  }

  // the rule the page's indicator is meant to be used in: the landing's first feature is the
  // sentence "an indicator here is a condition, not a picture", already translated nine times
  parts.push(
    h2(t.landing.features.items[0].title),
    p(t.landing.features.items[0].text),
    h2(t.indicators.title),
    list(siblingsOf(name).map((other) => link(`${root(locale)}/indicators/${other}`, indicatorTitle(other, locale)))),
  );

  return parts.join('\n');
};

/**
 * The whole block, markers included, exactly as it goes inside <div id="root">.
 *
 * Hidden while the app boots, shown again by <noscript>. The reason is honest: this is plain
 * HTML in the document, so without the style a person reloading the page read a column of
 * unstyled words for the few hundred milliseconds before React mounted, and those words then
 * jumped into the real layout.
 *
 * Hiding costs the crawler nothing it had. React replaces this content on mount either way, so
 * the rendered document - the one Google's renderer sees - never contained it in any case. What
 * a fetcher that does not run JavaScript reads is the source, and the source keeps every word.
 * <noscript> is what keeps the text for a visitor who turned JavaScript off: the one audience
 * that never gets the SPA to replace it with, and it is the legitimate mechanism for that, not
 * a user-agent guess.
 */
export const pageBody = (page) => {
  const inner = page.kind === 'landing' ? landingBody(page.locale) : page.kind === 'catalog' ? catalogBody(page.locale) : indicatorBody(page);
  const nav = page.kind === 'landing' ? '' : `${trail(page, page.kind === 'indicator' ? indicatorTitle(page.name, page.locale) : '')}\n`;

  const gated = '<style>.si-seo-body{display:none}</style>\n    <noscript><style>.si-seo-body{display:block}</style></noscript>';

  return `\n    ${bodyStart}\n    ${gated}\n    <main class="si-seo-body">\n${nav}${inner}\n    </main>\n    ${bodyEnd}\n  `;
};

/**
 * The JSON-LD of one page. This is not a rich-results ticket: DefinedTerm and BreadcrumbList
 * earn almost nothing in the snippet. It is for the machine reading the page cold - it gets a
 * typed definition, the language it is written in and where the page sits, instead of guessing
 * from a <title>.
 */
export const structuredData = (page, base) => {
  const t = i18n[page.locale];
  const self = base + page.urlPath;
  const catalog = `${base}${root(page.locale)}/indicators`;

  if (page.kind === 'landing') {
    return {
      '@context': 'https://schema.org',
      '@graph': [
        {
          '@type': 'WebSite',
          name: copy.siteName,
          url: `${base}/`,
          inLanguage: [...locales],
        },
        {
          '@type': 'SoftwareApplication',
          name: copy.siteName,
          applicationCategory: 'FinanceApplication',
          operatingSystem: 'Docker, Linux',
          description: page.metaDescription,
          url: self,
          image: page.image,
          license: 'https://spdx.org/licenses/AGPL-3.0.html',
          codeRepository: copy.repository,
          sameAs: [copy.repository],
          offers: { '@type': 'Offer', price: '0', priceCurrency: 'USD' },
        },
      ],
    };
  }

  if (page.kind === 'catalog') {
    return {
      '@context': 'https://schema.org',
      '@type': 'CollectionPage',
      name: t.indicators.title,
      url: self,
      inLanguage: page.locale,
      mainEntity: {
        '@type': 'ItemList',
        numberOfItems: indicators.length,
        itemListElement: indicators.map((name, position) => ({
          '@type': 'ListItem',
          position: position + 1,
          url: `${catalog}/${name}`,
          item: { '@type': 'DefinedTerm', name: indicatorName(name, page.locale), alternateName: name },
        })),
      },
    };
  }

  return {
    '@context': 'https://schema.org',
    '@graph': [
      {
        '@type': 'DefinedTerm',
        name: indicatorName(page.name, page.locale),
        alternateName: page.name,
        description: indicatorDescription(page.name, page.locale) || t.indicators.publicHint,
        url: self,
        inLanguage: page.locale,
        inDefinedTermSet: { '@type': 'DefinedTermSet', name: t.indicators.title, url: catalog },
      },
      {
        '@type': 'BreadcrumbList',
        itemListElement: [
          { '@type': 'ListItem', position: 1, name: copy.siteName, item: base + root(page.locale) },
          { '@type': 'ListItem', position: 2, name: t.indicators.title, item: catalog },
          { '@type': 'ListItem', position: 3, name: indicatorTitle(page.name, page.locale) },
        ],
      },
    ],
  };
};

/**
 * The whole document for an address that is not a page: nginx answers it with the 404 status under
 * the indicator prefix (see packaging/nginx.stockindicators.conf). It is a file of its own and
 * deliberately standalone - a dead end has to speak without the app bundle, and a shell answering
 * there is exactly how a soft 404 begins: the crawler is handed a document that looks like content.
 *
 * The words are the app's own `notFound` route copy, so the message at a mistyped address is the
 * message the SPA itself shows at one - no new strings, no ninth locale left behind. Which language
 * answers is nginx's choice from Accept-Language; the document then links the two pages that exist
 * in that language and the catalog of every other one, so a visitor who landed in a language they
 * did not ask for still has a way in.
 *
 * noindex, and never a canonical: this is a status, not a page, and an error document that reaches
 * an index (an edge answering it 200) teaches nothing the real pages do not already say.
 */
export const notFoundPage = (locale) => {
  const t = i18n[locale].notFound;
  const languages = locales.map((other) => link(`/${other}/indicators`, `${other}: ${i18n[other].nav.indicators}`));

  return [
    '<!doctype html>',
    `<html lang="${locale}">`,
    '<head>',
    '  <meta charset="utf-8">',
    '  <meta name="viewport" content="width=device-width, initial-scale=1">',
    // no og:* block on purpose: nobody shares a dead address, and a card for one is a picture of the
    // words "page not found"
    '  <meta name="robots" content="noindex">',
    `  <title>${esc(t.title)}${esc(copy.titleSuffix)}</title>`,
    `  <meta name="description" content="${esc(t.description)}">`,
    // the palette stays the browser's: color-scheme alone gives a light page to a light browser and a
    // dark one to a dark browser, and an error page inventing a brand colour is not worth the drift
    '  <style>',
    '    :root { color-scheme: light dark }',
    '    body { margin: 0; padding: 3rem 1.25rem; max-width: 42rem; font: 16px/1.6 ui-sans-serif, system-ui, -apple-system, "Segoe UI", Roboto, sans-serif }',
    '    h1 { font-size: 1.6rem; margin: 0 0 .5rem }',
    '    p { margin: 0 0 1rem }',
    '    nav { margin-top: 2rem; font-size: .9rem }',
    '  </style>',
    '</head>',
    '<body>',
    '<main>',
    `  <h1>${esc(t.title)}</h1>`,
    `  <p>${esc(t.description)}</p>`,
    `  <p>${link(`/${locale}`, t.backHome)} \u00b7 ${link(`/${locale}/indicators`, i18n[locale].indicators.title)}</p>`,
    `  <nav>${languages.join(' \u00b7 ')}</nav>`,
    '</main>',
    '</body>',
    '</html>',
    '',
  ].join('\n');
};
