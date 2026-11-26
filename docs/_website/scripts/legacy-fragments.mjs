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

/**
 * Old index anchors that are no longer on /get-started under the same id, and
 * where they went. An empty `id` drops the fragment: the section is gone and
 * the page is the closest match. The ids are the ones MkDocs gave the old
 * index's headings (see headingIds in sync.mjs), so a repeated heading is `_1`.
 * redirect-pages.test.mjs checks that every target heading still exists.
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
 * The inline script for the home page.
 * @param {(route: string) => string} href  makes a site route base-aware, e.g.
 *   "/get-started" -> "/microsoft-ui-reactor/latest/get-started"
 */
export function legacyFragmentScript(href) {
  const moved = {};
  for (const [from, { route, id }] of Object.entries(MOVED_FRAGMENTS)) {
    moved[from] = href(route) + (id ? `#${id}` : "");
  }
  return `(() => {
  if (globalThis.__reactorLegacyFragments) return;
  globalThis.__reactorLegacyFragments = true;
  const home = ${JSON.stringify(href("/").replace(/\/+$/, ""))};
  const target = ${JSON.stringify(href(GET_STARTED))};
  const moved = ${JSON.stringify(moved)};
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
