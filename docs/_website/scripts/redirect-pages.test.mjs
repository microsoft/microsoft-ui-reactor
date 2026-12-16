import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { after, describe, test } from "node:test";
import vm from "node:vm";

import { GET_STARTED, legacyFragmentScript, MOVED_FRAGMENTS, resolveMovedFragments } from "./legacy-fragments.mjs";
import { keepFragment, keepFragments } from "./redirect-pages.mjs";
import { headingIdsAt, listMarkdown, planPlacement, routeFor } from "./sync.mjs";

const scratch = fs.mkdtempSync(path.join(os.tmpdir(), "reactor-docs-redirects-test-"));
after(() => fs.rmSync(scratch, { recursive: true, force: true }));

// The page Astro 5 writes for a static redirect, as Blume 2.2.7 builds it.
const astroStub = (to) =>
  `<!doctype html><title>Redirecting to: ${to}</title><meta http-equiv="refresh" content="0;url=${to}">` +
  `<meta name="robots" content="noindex"><link rel="canonical" href="https://microsoft.github.io${to}">` +
  `<body>\t<a href="${to}">Redirecting from <code>/x</code> to <code>${to}</code></a></body>`;

/** Runs the page's inline script against a fake location and returns where it went. */
function navigate(html, { search = "", hash = "" }) {
  const scripts = [...html.matchAll(/<script[^>]*>([\s\S]*?)<\/script>/g)].map((m) => m[1]);
  assert.equal(scripts.length, 1, "expected one inline script");
  let went = null;
  vm.runInNewContext(scripts[0], { location: { search, hash, replace: (url) => (went = url) } });
  return went;
}

describe("redirect pages", () => {
  test("carry the fragment and query to the new page", () => {
    const html = keepFragment(astroStub("/microsoft-ui-reactor/latest/get-started/quickstart"));
    assert.equal(
      navigate(html, { hash: "#manual-setup", search: "?q=1" }),
      "/microsoft-ui-reactor/latest/get-started/quickstart?q=1#manual-setup"
    );
  });

  test("the script runs before the meta refresh", () => {
    const html = keepFragment(astroStub("/a"));
    assert.ok(html.indexOf("<script") < html.indexOf('http-equiv="refresh"'));
  });

  test("patching twice leaves one script", () => {
    const once = keepFragment(astroStub("/a"));
    assert.equal(keepFragment(once), once);
  });

  test("a page that is not a redirect is reported", () => {
    assert.equal(keepFragment("<!doctype html><title>Hooks</title>"), null);
  });

  test("every listed redirect is patched, and a missing page is reported", () => {
    const dist = path.join(scratch, "dist");
    fs.mkdirSync(path.join(dist, "getting-started"), { recursive: true });
    fs.writeFileSync(path.join(dist, "getting-started", "index.html"), astroStub("/get-started/quickstart"));
    const result = keepFragments(dist, [
      { from: "/getting-started", to: "/get-started/quickstart" },
      { from: "/hooks", to: "/guides/hooks" },
    ]);
    assert.deepEqual(result, { patched: 1, missing: ["/hooks"] });
    const html = fs.readFileSync(path.join(dist, "getting-started", "index.html"), "utf8");
    assert.equal(navigate(html, { hash: "#one-file-no-project" }), "/get-started/quickstart#one-file-no-project");
  });
});

describe("legacy home-page fragments", () => {
  const BASE = "/microsoft-ui-reactor/latest";
  const guide = path.resolve(import.meta.dirname, "..", "..", "guide");
  const nav = JSON.parse(fs.readFileSync(path.resolve(import.meta.dirname, "..", "nav.json"), "utf8"));
  const { placements } = planPlacement(nav, listMarkdown(guide));
  const liveIds = headingIdsAt(guide, placements);
  const current = resolveMovedFragments(new Set([...placements.values()].map(({ dest }) => routeFor(dest))), liveIds);
  const script = legacyFragmentScript((route) => BASE + route, current.moved);

  // One browser tab: the client router keeps globals and listeners across page swaps.
  const tab = ({ pathname = `${BASE}/`, hash = "", search = "", ids = [] } = {}) => {
    const page = { went: null, listeners: {}, ids };
    page.location = { pathname, hash, search, replace: (url) => (page.went = url) };
    const on = (type, fn) => (page.listeners[type] ??= []).push(fn);
    page.context = vm.createContext({
      location: page.location,
      document: { readyState: "complete", getElementById: (id) => (page.ids.includes(id) ? {} : null), addEventListener: on },
      addEventListener: on,
      decodeURIComponent,
    });
    page.run = () => vm.runInContext(script, page.context);
    page.fire = (type) => (page.listeners[type] ?? []).forEach((fn) => fn());
    page.run();
    return page;
  };

  test("a section the home page lacks goes to the same section on /get-started", () => {
    const page = tab({ hash: "#tips", search: "?q=1" });
    assert.equal(page.went, `${BASE}/get-started?q=1#tips`);
  });

  test("a section that moved goes to its new page, keeping the query (#1731)", () => {
    const page = tab({ hash: "#minimal-project-setup", search: "?q=1" });
    assert.equal(page.went, `${BASE}/get-started/install?q=1#minimal-project-setup`);
  });

  test("a renamed section goes to its new anchor", () => {
    assert.equal(tab({ hash: "#why-reactor" }).went, `${BASE}/get-started#why-pick-reactor`);
    assert.equal(tab({ hash: "#quick-look" }).went, `${BASE}/get-started#a-first-look`);
  });

  test("a section that is gone goes to the page without a dead fragment", () => {
    assert.equal(tab({ hash: "#documentation", search: "?q=1" }).went, `${BASE}/get-started?q=1`);
    assert.equal(tab({ hash: "#how-it-works_1" }).went, `${BASE}/get-started`);
  });

  test("an inherited object key is not mistaken for a moved section", () => {
    assert.equal(tab({ hash: "#constructor" }).went, `${BASE}/get-started#constructor`);
  });

  test("the moved table resolves against this guide and nav.json", () => {
    assert.deepEqual(current.problems, []);
    assert.equal(current.moved["minimal-project-setup"], "/get-started/install#minimal-project-setup");
    for (const id of ["how-it-works", "tips", "prefer-rust", "next-steps"]) {
      assert.ok(liveIds(GET_STARTED).has(id), `index.md lost #${id}; add it to MOVED_FRAGMENTS`);
      assert.ok(!Object.hasOwn(current.moved, id), `#${id} is still on /get-started`);
    }
  });

  test("an old tag whose sections are still on /get-started keeps the default forward", () => {
    const old = new Set([...Object.keys(MOVED_FRAGMENTS), "how-it-works", "tips"]);
    const { moved, problems } = resolveMovedFragments(new Set([GET_STARTED]), () => old);
    assert.deepEqual(moved, {});
    assert.deepEqual(problems, []);
  });

  test("a moved section whose target page or heading is missing is a problem", () => {
    const table = {
      "minimal-project-setup": { route: "/get-started/install", id: "minimal-project-setup" },
      "why-reactor": { route: GET_STARTED, id: "why-pick-reactor" },
    };
    const { moved, problems } = resolveMovedFragments(new Set([GET_STARTED]), () => new Set(), table);
    assert.deepEqual(moved, {});
    assert.equal(problems.length, 2);
    assert.match(problems[0], /#minimal-project-setup moves to \/get-started\/install, which no page lives at/);
    assert.match(problems[1], /#why-reactor .* has no #why-pick-reactor heading/);
  });
  test("the home page's own anchors and a bare root stay put", () => {
    assert.equal(tab({ hash: "#guides-title", ids: ["guides-title"] }).went, null);
    assert.equal(tab({ hash: "" }).went, null);
    assert.equal(tab({ pathname: BASE, hash: "#prefer-rust" }).went, `${BASE}/get-started#prefer-rust`);
  });

  test("a fragment set after the page loaded is forwarded too", () => {
    const page = tab();
    page.location.hash = "#next-steps";
    page.fire("hashchange");
    assert.equal(page.went, `${BASE}/get-started#next-steps`);
  });

  test("home, then a guide, then a legacy home link through the client router", () => {
    const page = tab();
    page.location.pathname = `${BASE}/guides/hooks`;
    page.ids = ["usestate"];
    page.fire("astro:page-load");
    page.location.hash = "#not-on-this-page";
    page.fire("hashchange");
    assert.equal(page.went, null, "the listeners must not redirect other pages");

    page.location.pathname = `${BASE}/`;
    page.location.hash = "#minimal-project-setup";
    page.ids = [];
    page.run(); // the router skips an inline script that already ran; this must stay a no-op
    page.fire("astro:page-load");
    assert.equal(page.went, `${BASE}/get-started/install#minimal-project-setup`);
    assert.equal(page.listeners.hashchange.length, 1, "listeners are registered once");
  });
});