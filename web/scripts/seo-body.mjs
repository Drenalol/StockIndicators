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
import { categoryOf, copy, esc, i18n, indicatorDescription, indicatorName, indicatorTitle, indicators, locales } from './seo-lib.mjs';

export const bodyStart = '<!--seo:body-->';
export const bodyEnd = '<!--seo:end-body-->';

const h1 = (text) => `      <h1>${esc(text)}</h1>`;
const h2 = (text) => `      <h2>${esc(text)}</h2>`;
const p = (text) => `      <p>${esc(text)}</p>`;
const link = (href, text) => `<a href="${esc(href)}">${esc(text)}</a>`;
const list = (items) => ['      <ul>', ...items.map((item) => `        <li>${item}</li>`), '      </ul>'].join('\n');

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

  return [
    h1(indicatorTitle(name, locale)),
    p(t.indicators.categories[categoryOf(name)]),
    h2(t.indicators.whatIsIt),
    p(indicatorDescription(name, locale) || t.indicators.publicHint),
    h2(t.indicators.detail.example),
    p(t.indicators.detail.exampleHint),
    // the rule the page's indicator is meant to be used in: the landing's first feature is the
    // sentence "an indicator here is a condition, not a picture", already translated nine times
    h2(t.landing.features.items[0].title),
    p(t.landing.features.items[0].text),
    h2(t.indicators.title),
    list(siblingsOf(name).map((other) => link(`${root(locale)}/indicators/${other}`, indicatorTitle(other, locale)))),
  ].join('\n');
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