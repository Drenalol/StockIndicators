#!/usr/bin/env bash
# Publishes the project's own landing (a public-site instance) to the operator's server:
# the built frontend shells, the published API, a service restart, and a check that the
# deployment actually serves what it was supposed to. The host details live in
# packaging/deploy-landing.env (gitignored, see deploy-landing.env.example).
#
# The two failure modes this script exists to catch - both shipped once, in October 2026:
#
#   - a publish from a mac carries only the darwin Playwright node driver (MSBuild picks the
#     driver of the build platform), so the deployed renderer cannot start Chromium on a
#     Linux server and every link preview degrades to the static brand card. The publish
#     below passes -p:PlaywrightPlatform=linux-x64; the Dockerfile needs neither, it builds
#     inside the target image.
#
#   - the static site rsynced into the directory nginx serves. While the transfer runs, that
#     directory is a half-old, half-new tree with individual files missing, and whoever asks in
#     that second gets a 404 or the SPA shell instead of the previous version - which is how
#     Google got its soft 404 on /en/indicators/Ichimoku on a day with four publishes. The site
#     is now published as a release directory behind a symlink, and the swap is one rename.
#
#   - the service's env file (systemd EnvironmentFile, outside the app directory) rewritten
#     without ChartImage__PageHtmlPath silently switches the renderer off - appsettings.json
#     ships it null, only the Dockerfile's ENV sets it. The script keeps the line and, after
#     the restart, requires the shared picture to be a real render rather than the brand
#     redirect.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
conf="$root/packaging/deploy-landing.env"

if [[ ! -f $conf ]]; then
  echo "deploy-landing: packaging/deploy-landing.env is missing - copy packaging/deploy-landing.env.example and fill in the host" >&2
  exit 1
fi
# shellcheck source=/dev/null
source "$conf"

for what in SI_DEPLOY_TARGET SI_DEPLOY_DIR SI_DEPLOY_SERVICE SI_SERVICE_ENV_FILE SI_SEO_BASE_URL; do
  if [[ -z ${!what:-} ]]; then
    echo "deploy-landing: $what is not set in packaging/deploy-landing.env" >&2
    exit 1
  fi
done

ssh_port=${SI_DEPLOY_SSH_PORT:-22}
ssh_cmd=(ssh -p "$ssh_port" -o BatchMode=yes "$SI_DEPLOY_TARGET")
publish="$root/artifacts/landing-publish"

echo "deploy-landing: building the frontend (SEO_BASE_URL=$SI_SEO_BASE_URL)"
[[ -d $root/web/node_modules ]] || (cd "$root/web" && npm ci --no-audit --no-fund)
# SITE_LANDING_ONLY: nginx serves these shells, so the backend's runtime stamp never reaches
# them - the landing build bakes landingOnly=true into every shell instead (gen-seo-pages).
# SEO_LASTMOD: the published landing is the one build that runs from a real checkout, so it is the one
# that can say when a page's text last changed (web/scripts/seo-lib.mjs). Without it the sitemap stays
# a plain <loc> list, which is the honest answer for a container with a shallow history.
(cd "$root/web" && SEO_BASE_URL="$SI_SEO_BASE_URL" SITE_LANDING_ONLY=1 SEO_LASTMOD=1 npm run build >/dev/null)
(cd "$root/web" && SEO_BASE_URL="$SI_SEO_BASE_URL" SEO_LASTMOD=1 npm run check:seo)

# The IndexNow proof has to travel inside the bundle: the engines fetch it from the site root, which
# is the directory the next rsync mirrors, so a file written on the server would be deleted by the
# publish that follows. An unset key makes this a no-op.
(cd "$root" && SI_INDEXNOW_KEY="${SI_INDEXNOW_KEY:-}" node packaging/indexnow.mjs stage)

echo "deploy-landing: publishing the API for linux-x64"
dotnet publish "$root/src/StockIndicators.API" -c Release -o "$publish" -p:PlaywrightPlatform=linux-x64 -v q --nologo

driver="$publish/.playwright/node/linux-x64/node"
if [[ ! -f $driver ]]; then
  echo "deploy-landing: the publish carries no linux-x64 Playwright driver ($driver); the server's renderer would not start" >&2
  exit 1
fi

echo "deploy-landing: uploading to $SI_DEPLOY_TARGET:$SI_DEPLOY_DIR"
# --delete keeps the directory a mirror of this build (an old dll left behind is a dll that
# still loads); wwwroot is the frontend step below, the Local file is the server's own layer.
rsync -a --delete -e "ssh -p $ssh_port" \
  --exclude wwwroot/ --exclude appsettings.Local.json \
  "$publish/" "$SI_DEPLOY_TARGET:$SI_DEPLOY_DIR/"
# The frontend lives in two places on this host: nginx serves the static site from its own
# root (only /api/ reaches the service), while the service needs dist for its wwwroot and
# for the renderer page ChartImage__PageHtmlPath points at. Both get the same build; an
# install whose service serves the site itself leaves SI_WEB_ROOT unset (the wwwroot step
# is then the whole story - point it at the very same wwwroot and it stays a no-op).
rsync -a --delete -e "ssh -p $ssh_port" \
  "$root/web/dist/" "$SI_DEPLOY_TARGET:$SI_DEPLOY_DIR/wwwroot/"
if [[ -n ${SI_WEB_ROOT:-} && $SI_WEB_ROOT != "$SI_DEPLOY_DIR/wwwroot" ]]; then
  # The static site is published, not overwritten. rsync into the served directory leaves that
  # directory a half-old, half-new tree for the length of the transfer, and a crawler or a reader
  # arriving inside that window gets a 404 or the SPA shell where a page used to be - Google's
  # soft 404 on /en/indicators/Ichimoku was exactly this: four publishes that day. A release
  # directory behind a symlink has no such window: the new tree is uploaded where nothing reads
  # it, and one rename (atomic in the kernel) makes every later request see either the whole old
  # release or the whole new one.
  releases=${SI_RELEASES_DIR:-"$(dirname "$SI_WEB_ROOT")/releases"}
  stamp="$(date -u +%Y%m%d-%H%M%S)"
  keep=${SI_KEEP_RELEASES:-4}

  # rsync creates the last component of a path only, and the parent is this script's own idea of
  # where releases live, so the parent is made here rather than left to a failed transfer.
  "${ssh_cmd[@]}" "mkdir -p '$releases'"

  echo "deploy-landing: uploading the static site to $releases/$stamp"
  rsync -a --delete -e "ssh -p $ssh_port" \
    "$root/web/dist/" "$SI_DEPLOY_TARGET:$releases/$stamp/"

  # The proof is the point of the whole design, so it is measured rather than trusted: sample the
  # real addresses straight from the origin (no CDN in between, --resolve answers for the host),
  # through the swap, and require 200 on every one of them.
  probe_host=${SI_SEO_BASE_URL#*://}
  probe_host=${probe_host%%/*}
  origin_ip=${SI_DEPLOY_TARGET#*@}
  probe_urls=$(grep -o '<loc>[^<]*' "$root/web/dist/sitemap.xml" | sed 's|<loc>||' | awk 'NR % 40 == 1')
  probe_log=$(mktemp)

  # One request at a time samples too few addresses in the seconds that matter, so a round is
  # several requests wide: more samples per second, still a volume the origin will not notice.
  (
    while :; do
      printf '%s\n' $probe_urls | xargs -P 6 -I{} curl -s -m 10 -o /dev/null -w '%{http_code} {}\n' \
        --resolve "$probe_host:443:$origin_ip" {} >>"$probe_log"
      sleep 0.2
    done
  ) &
  probe_pid=$!

  # First publish migrates the real directory into a release; mv on the same filesystem is a
  # rename, so even that step leaves no gap for a request to fall into.
  if ! "${ssh_cmd[@]}" "
    set -e
    mkdir -p '$releases'
    if [[ -d '$SI_WEB_ROOT' && ! -L '$SI_WEB_ROOT' ]]; then
      mv '$SI_WEB_ROOT' '$releases/migrated-$stamp'
    fi
    ln -sfn '$releases/$stamp' '$SI_WEB_ROOT.tmp'
    mv -T '$SI_WEB_ROOT.tmp' '$SI_WEB_ROOT'
    readlink '$SI_WEB_ROOT'
  "; then
    kill "$probe_pid" 2>/dev/null || true
    rm -f "$probe_log"
    echo "deploy-landing: the symlink swap failed - $SI_WEB_ROOT is untouched, the previous release is still serving" >&2
    exit 1
  fi

  # The swap itself is one rename, so the window it opens is shorter than a request; the probe
  # therefore keeps sampling for a few seconds after it, which is where a wrong symlink (a release
  # that does not exist, a permission the old directory had and the new one lost) would answer.
  sleep 4
  kill "$probe_pid" 2>/dev/null || true
  wait "$probe_pid" 2>/dev/null || true

  probes=$(grep -c '' "$probe_log")
  holes=$(grep -cv '^200 ' "$probe_log" || true)
  if [[ $holes != 0 ]]; then
    echo "deploy-landing: $holes of $probes requests answered something other than 200 during the swap:" >&2
    grep -v '^200 ' "$probe_log" | sort | uniq -c | sort -rn | head -10 >&2
    echo "deploy-landing: 000 means the probe itself timed out; anything else is a real gap - the site is on the new release either way" >&2
    rm -f "$probe_log"
    exit 1
  fi
  if [[ $probes -lt 40 ]]; then
    echo "deploy-landing: warning - only $probes origin requests landed during the swap, too few to call that a proof" >&2
  else
    echo "deploy-landing: $probes origin requests during the swap, all 200"
  fi
  rm -f "$probe_log"

  # Previous releases are the rollback: the same ln -sfn + mv -T pointing at an older name.
  "${ssh_cmd[@]}" "cd '$releases' && ls -1dt */ 2>/dev/null | tail -n +$((keep + 1)) | xargs -r rm -rf --" || true
fi

echo "deploy-landing: restarting $SI_DEPLOY_SERVICE"
"${ssh_cmd[@]}" \
  "grep -q '^ChartImage__PageHtmlPath=' '$SI_SERVICE_ENV_FILE' || echo 'ChartImage__PageHtmlPath=$SI_DEPLOY_DIR/wwwroot/render/renderer.html' >> '$SI_SERVICE_ENV_FILE'"
"${ssh_cmd[@]}" "systemctl restart '$SI_DEPLOY_SERVICE' && sleep 6 && systemctl is-active '$SI_DEPLOY_SERVICE'"

echo "deploy-landing: verifying the public surface"
# The bare domain is a redirect by design (it answers in the language that was asked for), so the
# check follows it and requires a real page at the end of the hop.
root_code=$(curl -s -m 20 -o /dev/null -w '%{http_code}' "$SI_SEO_BASE_URL/")
case $root_code in
  2??) ;;
  3??) ;;
  *) echo "deploy-landing: $SI_SEO_BASE_URL/ answers $root_code, expected a page or a redirect" >&2; exit 1 ;;
esac
if [[ $(curl -sL -m 20 -o /dev/null -w '%{http_code}' "$SI_SEO_BASE_URL/") != 200 ]]; then
  echo "deploy-landing: $SI_SEO_BASE_URL/ does not lead to a page after the restart" >&2
  exit 1
fi
if [[ $(curl -s -m 20 -o /dev/null -w '%{http_code}' "$SI_SEO_BASE_URL/en/indicators/RSI") != 200 ]]; then
  echo "deploy-landing: $SI_SEO_BASE_URL/en/indicators/RSI is not a page after the restart" >&2
  exit 1
fi
# The picture this deployment exists to serve: a 302 here is the brand fallback, which means
# the renderer is off again (journalctl -u $SI_DEPLOY_SERVICE will say which of the causes).
if [[ $(curl -s -m 60 -o /dev/null -w '%{http_code}' "$SI_SEO_BASE_URL/api/share/landing/image.png?lang=en&deploy=$(date +%s)") != 200 ]]; then
  echo "deploy-landing: the shared picture answers the brand fallback, not a render - check: ssh -p $ssh_port $SI_DEPLOY_TARGET journalctl -u $SI_DEPLOY_SERVICE -n 50" >&2
  exit 1
fi

echo "deploy-landing: $SI_DEPLOY_SERVICE is live and the link-preview picture renders"

# A notification is not the publish: the site is live and sitemap.xml carries every page whatever
# the engines answer, so a refused ping is reported and retried by the next publish (the state file
# only advances over what was actually accepted).
if ! (cd "$root" && SI_INDEXNOW_KEY="${SI_INDEXNOW_KEY:-}" SI_SEO_BASE_URL="$SI_SEO_BASE_URL" node packaging/indexnow.mjs ping); then
  echo "deploy-landing: the IndexNow notification did not go through - the pages are reported again by the next publish" >&2
fi
