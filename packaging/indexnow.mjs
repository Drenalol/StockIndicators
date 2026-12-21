#!/usr/bin/env node
// IndexNow: tells the search engines that read it - Bing, Yandex, Seznam, Naver; deliberately not
// Google - about the pages of this build the moment they are published, instead of waiting for the
// next crawl of sitemap.xml. Two steps, because the key file has to be inside the bundle before it
// is uploaded, while the notification only makes sense once the site actually answers:
//
//     node packaging/indexnow.mjs stage    # writes web/dist/<key>.txt (the proof of ownership)
//     node packaging/indexnow.mjs ping     # posts the pages that changed since the last ping
//
// Why a diff instead of the whole sitemap: Yandex asks to report only pages that were added or
// changed (https://yandex.ru/support/webmaster/ru/indexing-options/index-now), and every publish
// rewrites the picture stamp into every page - a naive hash would report all 333 pages as changed
// on a build that changed a comma. So the stamp is normalized away before hashing, and the state
// of the last successful ping stays in packaging/.indexnow-state.json (gitignored): a ping that
// failed is retried by the next publish instead of being silently lost.
//
// Configuration comes from packaging/deploy-landing.env (SI_INDEXNOW_KEY, SI_SEO_BASE_URL); an
// unset key means IndexNow is off, which is also the right answer for a self-hosted install that
// does not want to notify anyone.
import { createHash } from 'node:crypto';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import process from 'node:process';

const root = path.resolve(import.meta.dirname, '..');
const dist = path.join(root, 'web', 'dist');
const stateFile = path.join(root, 'packaging', '.indexnow-state.json');
const endpoint = 'https://api.indexnow.org/indexnow';

// spec: 8-128 characters, letters, digits, dashes
const key = (process.env.SI_INDEXNOW_KEY ?? '').trim();
const baseUrl = (process.env.SI_SEO_BASE_URL ?? '').replace(/\/+$/, '');
const mode = process.argv[2];
const dryRun = process.argv.includes('--dry-run');

const usage = `usage: SI_INDEXNOW_KEY=... SI_SEO_BASE_URL=https://example.com node packaging/indexnow.mjs <stage|ping> [--dry-run]

  stage  write the key file into web/dist so the upload carries it to the site root
  ping   POST the pages whose content changed since the last successful ping
`;

if (!mode || mode === '--help' || mode === '-h') {
  console.log(usage);
  process.exit(0);
}

if (!key) {
  console.log(`indexnow: SI_INDEXNOW_KEY is empty - ${mode} skipped (IndexNow off)`);
  process.exit(0);
}

if (!/^[A-Za-z0-9]{8,128}$|^[A-Za-z0-9-]{8,128}$/.test(key)) {
  console.error('indexnow: SI_INDEXNOW_KEY must be 8-128 characters of a-z, A-Z, 0-9 and dashes');
  process.exit(1);
}

// The mask is the whole disclosure: the key is not a password, but it is what proves the host, so
// it has no business in a log line or a terminal scrollback.
const masked = `${key.slice(0, 4)}…${key.slice(-4)} (${key.length})`;

if (mode === 'stage') {
  const target = path.join(dist, `${key}.txt`);

  if (!existsSync(dist)) {
    console.error(`indexnow: ${dist} is missing - build the frontend first`);
    process.exit(1);
  }

  // UTF-8, the key alone: the engines compare the file's content with the key they were sent.
  // The file's name IS the key, so the line below names the file without spelling it out - the
  // proof is public to whoever knows the URL, and a log line has no reason to hand it out.
  writeFileSync(target, `${key}\n`);
  console.log(`indexnow: staged web/dist/<key>.txt (${masked})`);
  process.exit(0);
}

if (mode !== 'ping') {
  console.error(usage);
  process.exit(1);
}

// staging only writes a file named after the key; the host matters when notifying, not before
if (!baseUrl) {
  console.error('indexnow: SI_SEO_BASE_URL is empty, there is no host to notify');
  process.exit(1);
}

/** The sitemap is the list this build published: everything else risks notifying about a URL the site does not have. */
const listedUrls = () => {
  const file = path.join(dist, 'sitemap.xml');

  if (!existsSync(file)) {
    console.error('indexnow: web/dist/sitemap.xml is missing - build the frontend first');
    process.exit(1);
  }

  return [...readFileSync(file, 'utf8').matchAll(/<loc>([^<]+)<\/loc>/g)]
    .map(([, loc]) => loc.replace(/&amp;/g, '&').replace(/&quot;/g, '"').replace(/&lt;/g, '<').replace(/&gt;/g, '>'));
};

// A generated page is a directory whose only file is index.html, which is also what nginx serves
// for the URL (try_files $uri $uri/index.html), so the hash is taken from the bytes a crawler gets.
const fileFor = (url) => {
  const pathname = new URL(url).pathname;

  return path.join(dist, pathname, 'index.html');
};

// The picture stamp changes on every build while nothing a reader sees changes; without this the
// diff would report the whole site as updated on every publish, which is the spam Yandex warns about.
// Note the shape it has to match: attribute values are escaped by the generator, so the stamp is
// "&amp;v=1797857093" in the file and a pattern anchored on a raw "&" never sees it.
const ALGORITHM = 3;

const fingerprint = (html) => html
  // the picture stamp: a new number on every build, invisible to a searcher
  .replace(/\bv=\d+/g, 'v=')
  // the bundle graph: content-hashed chunk names move when any code moves, and a search engine
  // indexes the words of the page, not the files it boots from. Without this, touching one string
  // in one locale reports the whole site as rewritten - the noise Yandex asks to avoid.
  .replace(/\/assets\/[A-Za-z0-9._@-]+/g, '/assets/');

const hash = (html) => createHash('sha256').update(fingerprint(html)).digest('hex').slice(0, 16);

const readState = () => {
  if (!existsSync(stateFile)) return null;

  try {
    return JSON.parse(readFileSync(stateFile, 'utf8'));
  } catch {
    console.warn('indexnow: the state file does not parse, this publish will report every page');
    return null;
  }
};

const urls = listedUrls();
const state = readState();

// An algorithm change means the recorded fingerprints are not comparable, so everything counts as
// changed exactly once - the honest reading, since there is no way to tell a stale fingerprint from
// an unchanged page. Cheap: one batch of a few hundred URLs, then the diff is a diff again.
if (state && state.algorithm !== ALGORITHM) {
  console.log(`indexnow: the fingerprint algorithm is ${ALGORITHM}, the state was written by ${state.algorithm ?? 1} - reporting every page once`);
  state.algorithm = undefined;
}

const previous = state?.algorithm === ALGORITHM ? (state.pages ?? {}) : {};

const changed = [];
const unreadable = [];

for (const url of urls) {
  const file = fileFor(url);

  if (!existsSync(file)) {
    unreadable.push(url);
    continue;
  }

  if (previous[url] !== hash(readFileSync(file, 'utf8'))) changed.push(url);
}

if (unreadable.length > 0) {
  console.warn(`indexnow: ${unreadable.length} sitemap urls have no file in dist (first: ${unreadable[0]}) - not notified`);
}

if (!state) {
  console.log(`indexnow: first run for ${host}, nothing has been notified yet - reporting all ${changed.length} pages`);
} else if (Object.keys(previous).length === 0) {
  console.log(`indexnow: the state holds no fingerprints - reporting all ${changed.length} pages`);
} else {
  console.log(`indexnow: ${changed.length} of ${urls.length} pages changed since the last ping (key ${masked})`);
}

if (changed.length === 0) {
  console.log('indexnow: nothing to report');
  process.exit(0);
}

if (dryRun) {
  for (const url of changed) console.log(`  ${url}`);
  console.log(`indexnow: dry run, nothing sent`);
  process.exit(0);
}

// A 403 from the API means the key file is missing or wrong; asking is cheaper than learning it
// from the response code, and it tells us whether nginx is serving the file at all.
const proof = await fetch(`${baseUrl}/${key}.txt`, { headers: { 'User-Agent': 'IndexNow deploy check' } }).catch((e) => ({ ok: false, status: 0, text: () => Promise.resolve(String(e)) }));
const proofText = (await proof.text()).trim();

if (!proof.ok || proofText !== key) {
  console.error(`indexnow: ${baseUrl}/${key}.txt answers ${proof.status} and does not contain the key - the engines would answer 403`);
  console.error('indexnow: the key file is staged into web/dist, so a publish carries it; nothing was notified, the next publish retries');
  process.exit(1);
}

const host = new URL(baseUrl).host;
const chunks = [];

// the spec allows 10 000 urls per post; a smaller chunk keeps one bad request from costing the site
for (let i = 0; i < changed.length; i += 2000) chunks.push(changed.slice(i, i + 2000));

const sent = [];

// The engine has to have crawled the key file before it accepts anything, and on the first run it
// has not: it answers 403 SiteVerificationNotCompleted and says to try again later. Back off twice
// inside this publish, then give up loudly - the next publish retries, because the state only
// advances over what was accepted.
const waits = [0, 30, 90];

const post = async (urlList) => {
  for (const [attempt, waitSeconds] of waits.entries()) {
    if (waitSeconds > 0) {
      console.log(`indexnow: waiting ${waitSeconds}s before retrying (the engine validates the key file asynchronously)`);
      await new Promise((resolve) => setTimeout(resolve, waitSeconds * 1000));
    }

    const response = await fetch(endpoint, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json; charset=utf-8' },
      body: JSON.stringify({ host, key, urlList }),
    }).catch(() => null);

    if (!response) continue;

    const body = (await response.text()).slice(0, 200);

    // 200 accepted, 202 accepted with the key check still pending - both are a delivered report
    if (response.status === 200 || response.status === 202) return { ok: true, status: response.status, body };

    // 403 here is almost always the key file not crawled yet, which is a moment in time, not a
    // configuration error; 429 is the same story told the other way round
    const transient = response.status === 403 || response.status === 429 || response.status >= 500;
    console.error(`indexnow: batch answered ${response.status} ${body}`);

    if (!transient || attempt === waits.length - 1) return { ok: false, status: response.status, body };
  }

  return { ok: false, status: 0, body: 'no response' };
};

for (const [index, urlList] of chunks.entries()) {
  const result = await post(urlList);

  if (!result.ok) {
    console.error(`indexnow: batch ${index + 1} was not accepted (${result.status}) - nothing was recorded, the next publish retries`);
    process.exit(1);
  }

  console.log(`indexnow: batch ${index + 1} (${urlList.length} urls) accepted with ${result.status}`);
  sent.push(...urlList);
}

// Only pages the engines actually received: a page left out of the state is reported again next time
const pages = { ...previous };

for (const url of sent) pages[url] = hash(readFileSync(fileFor(url), 'utf8'));

writeFileSync(stateFile, `${JSON.stringify({ host, algorithm: ALGORITHM, notifiedAt: new Date().toISOString(), pages }, null, 2)}\n`);
console.log(`indexnow: notified ${sent.length} pages and recorded their fingerprints`);