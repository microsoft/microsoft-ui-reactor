// Before the move to Blume, the guide's index page was the site root, so links
// like /latest/#minimal-project-setup point at its sections. That page now
// lives at /get-started and the root is the custom home page. This script, put
// inline on the home page, sends a fragment the home page does not have to the
// same section on /get-started, keeping the query. Sections that later moved
// or were renamed (#1692) go to where they are now, through MOVED_FRAGMENTS.
//
// Blume uses Astro's client router, which runs an inline script only once and
// keeps its listeners across page swaps. So the listeners are registered once,
// act only while the home page is showing, and also run on `astro:page-load`
// for a client-side navigation back to the home page.

/** The page the old index's sections forward to by default. */
export const GET_STARTED = "/get-started";

/** Written by scripts/sync.mjs: MOVED_FRAGMENTS resolved against the guide being built. */
export const LEGACY_FRAGMENTS_FILE = "legacy-fragments.generated.json";

/**
 * Old index anchors that are no longer on /get-started under the same id, and
 * where they went. An empty `id` drops the fragment: the section is gone and
 * the page is the closest match. The ids are the ones MkDocs gave the old
 * index's headings (see headingIds in sync.mjs), so a repeated heading is `_1`.
 * @type {Readonly<Record<string, { route: string, id: string }>>}
 */
export const MOVED_FRAGMENTS = Object.freeze({
  "minimal-project-setup": { route: "/get-started/install", id: "minimal-project-setup" },
  "why-reactor": { route: GET_STARTED, id: "why-pick-reactor" },
  "quick-look": { route: GET_STARTED, id: "a-first-look" },
  // The old "Documentation" section and its subsections; the site nav replaces them.
  documentation: { route: GET_STARTED, id: "" },
  "get-started": { route: GET_STARTED, id: "" },
  guides: { route: GET_STARTED, id: "" },
  controls: { route: GET_STARTED, id: "" },
  recipes: { route: GET_STARTED, id: "" },
  "api-reference": { route: GET_STARTED, id: "" },
  "how-it-works_1": { route: GET_STARTED, id: "" },
});

/**
 * The entries of `table` that apply to the guide being built, as old id ->
 * site route with an optional #fragment. An old tag rebuilt with this site
 * still has its sections on /get-started, so an entry whose old id is still a
 * heading there is left out and the default forward keeps it. An entry whose
 * target page or heading does not exist is a problem, so a renamed heading
 * fails the sync instead of breaking old links.
 * @param {Set<string>} live          the routes that have a page
 * @param {(route: string) => Set<string>} idsAt  the heading ids on a live route
 */
export function resolveMovedFragments(live, idsAt, table = MOVED_FRAGMENTS) {
  const moved = {};
  const problems = [];
  // Without /get-started there is no old index to forward into at all.
  if (!live.has(GET_STARTED)) return { moved, problems };
  const kept = idsAt(GET_STARTED);
  for (const [from, { route, id }] of Object.entries(table)) {
    if (kept.has(from)) continue;
    if (!live.has(route)) problems.push(`The old home-page anchor #${from} moves to ${route}, which no page lives at.`);
    else if (id && !idsAt(route).has(id)) problems.push(`The old home-page anchor #${from} moves to ${route}, which has no #${id} heading.`);
    else moved[from] = id ? `${route}#${id}` : route;
  }
  return { moved, problems };
}

/**
 * The inline script for the home page.
 * @param {(route: string) => string} href  makes a site route base-aware, e.g.
 *   "/get-started" -> "/microsoft-ui-reactor/latest/get-started"
 * @param {Record<string, string>} moved  from resolveMovedFragments
 */
export function legacyFragmentScript(href, moved = {}) {
  const targets = {};
  for (const [from, to] of Object.entries(moved)) {
    const at = to.indexOf("#");
    targets[from] = at < 0 ? href(to) : href(to.slice(0, at)) + to.slice(at);
  }
  return `(() => {
  if (globalThis.__reactorLegacyFragments) return;
  globalThis.__reactorLegacyFragments = true;
  const home = ${JSON.stringify(href("/").replace(/\/+$/, ""))};
  const target = ${JSON.stringify(href(GET_STARTED))};
  const moved = ${JSON.stringify(targets)};
  const forward = () => {
    if (location.pathname.replace(/\\/+$/, "") !== home) return;
    const id = decodeURIComponent(location.hash.slice(1));
    if (!id || document.getElementById(id)) return;
    const to = Object.prototype.hasOwnProperty.call(moved, id) ? moved[id] : null;
    if (to === null) location.replace(target + location.search + location.hash);
    else {
      const at = to.indexOf("#");
      location.replace(at < 0 ? to + location.search : to.slice(0, at) + location.search + to.slice(at));
    }
  };
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", forward);
  else forward();
  addEventListener("hashchange", forward);
  document.addEventListener("astro:page-load", forward);
})();`;
}
