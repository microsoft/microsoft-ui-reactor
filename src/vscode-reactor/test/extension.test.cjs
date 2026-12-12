const assert = require("node:assert/strict");
const { EventEmitter } = require("node:events");
const fs = require("node:fs");
const Module = require("node:module");
const path = require("node:path");
const { PassThrough } = require("node:stream");
const test = require("node:test");
const { setImmediate: tick } = require("node:timers/promises");

const extensionPath = require.resolve("../out/extension.js");
const project = path.resolve(__dirname, "../../../samples/apps/hello-world-aot-devtools-on");
const dotnetName = process.platform === "win32" ? "dotnet.exe" : "dotnet";
const activeEndpoint = "http://127.0.0.1:54321/mcp";

function conflictLine(endpoint = activeEndpoint) {
  return "[devtools] another session for this project is active at " + endpoint + " (pid 1234); stop it first";
}

function activateExtension() {
  const commands = new Map();
  const watchers = [];
  const panels = [];
  const errors = [];
  const requests = [];
  const switches = [];
  const status = { text: "", show() {}, hide() {} };
  const disposable = { dispose() {} };
  const mocks = {
    vscode: {
      StatusBarAlignment: { Right: 1 },
      ViewColumn: { Beside: 2 },
      window: {
        activeTextEditor: {
          document: {
            languageId: "csharp",
            uri: { fsPath: path.join(project, "Program.cs") },
            getText: () => "",
          },
        },
        createOutputChannel: () => ({ append() {}, appendLine() {} }),
        createStatusBarItem: () => status,
        onDidChangeActiveTextEditor: () => disposable,
        showErrorMessage: (message) => { errors.push(message); },
        createWebviewPanel: (_viewType, title) => {
          const events = new EventEmitter();
          const panel = {
            title,
            disposed: false,
            webview: {
              html: "",
              onDidReceiveMessage(callback) { this.receiveMessage = callback; },
              postMessage() {},
            },
            onDidDispose: (callback) => events.on("dispose", callback),
            dispose() {
              this.disposed = true;
              events.emit("dispose");
            },
          };
          panels.push(panel);
          return panel;
        },
      },
      commands: {
        registerCommand: (name, handler) => {
          commands.set(name, handler);
          return disposable;
        },
      },
      workspace: { workspaceFolders: [{ uri: { fsPath: project } }] },
    },
    fs: {
      ...fs,
      statSync: (file) => path.basename(file) === dotnetName ? { isFile: () => true } : fs.statSync(file),
    },
    child_process: {
      spawn(_command, args) {
        const watcher = new EventEmitter();
        Object.assign(watcher, {
          args,
          pid: 7000 + watchers.length,
          exitCode: null,
          signalCode: null,
          stdout: new PassThrough(),
          stderr: new PassThrough(),
        });
        watchers.push(watcher);
        return watcher;
      },
      execFileSync(command, args) {
        assert.equal(command, "taskkill");
        const watcher = watchers.find((candidate) => candidate.pid === Number(args.at(-1)));
        assert.ok(watcher, "only kill a watcher owned by the extension");
        setImmediate(() => {
          watcher.exitCode = 1;
          watcher.emit("exit", 1);
          watcher.stdout.end();
          watcher.stderr.end();
          watcher.emit("close", 1);
        });
      },
    },
    http: {
      get(url, options, callback) {
        requests.push({ url, authorization: options.headers?.Authorization });
        const request = new EventEmitter();
        request.setTimeout = () => {};
        const response = new PassThrough();
        response.statusCode = 200;
        queueMicrotask(() => {
          callback(response);
          response.end(JSON.stringify({ components: ["Counter"], current: "Counter" }));
        });
        return request;
      },
      request(url, options, callback) {
        const request = new EventEmitter();
        request.setTimeout = () => {};
        request.write = () => {};
        request.end = () => {
          switches.push(() => {
            const response = new PassThrough();
            callback(response);
            response.end(JSON.stringify({ ok: true }));
          });
        };
        return request;
      },
    },
  };

  delete require.cache[extensionPath];
  const load = Module._load;
  Module._load = function (name, ...args) {
    return Object.hasOwn(mocks, name) ? mocks[name] : load.call(this, name, ...args);
  };
  try {
    require(extensionPath).activate({ subscriptions: [] });
  } finally {
    Module._load = load;
  }

  return {
    start: () => commands.get("reactor.preview")(),
    stop: () => commands.get("reactor.previewStop")(),
    watchers,
    panels,
    errors,
    requests,
    switches,
    status,
  };
}

test("Stop Preview before capture allows another launch", async () => {
  const preview = activateExtension();
  await preview.start();
  assert.equal(preview.watchers.length, 1);
  assert.match(preview.status.text, /Starting/);

  await preview.stop();
  await preview.start();
  assert.equal(preview.watchers.length, 2);
  await preview.stop();
});

test("launches with --devtools run --vscode and never relaunches with --preview", async () => {
  const preview = activateExtension();
  await preview.start();
  assert.equal(preview.watchers.length, 1);
  assert.deepEqual(preview.watchers[0].args.slice(-4), ["--", "--devtools", "run", "--vscode"]);

  // A `[preview]` stdout prefix used to trigger a kill and a relaunch with the removed flag.
  preview.watchers[0].stdout.write("[preview] Starting\n");
  await tick();
  await tick();
  assert.equal(preview.watchers.length, 1);
  assert.equal(preview.watchers[0].exitCode, null);
  assert.ok(preview.watchers.every((w) => !w.args.includes("--preview")));
  await preview.stop();
});

test("a conflict invalidates the old panel and retry uses the new capture session", async () => {
  const preview = activateExtension();
  await preview.start();
  const first = preview.watchers[0];
  first.stdout.write("CAPTURE_PORT=5001\nCAPTURE_TOKEN=first_token\n");
  await tick();
  const originalPanel = preview.panels[0];
  assert.match(originalPanel.webview.html, /const PORT = 5001;/);
  const oldSwitch = originalPanel.webview.receiveMessage({ type: "selectComponent", name: "OldSelection" });
  assert.equal(preview.switches.length, 1);

  const line = conflictLine();
  first.stderr.write(line.slice(0, 60));
  assert.equal(preview.errors.length, 0);
  first.stderr.write(line.slice(60) + "\r\n" + line + "\r\n");
  assert.equal(preview.errors.length, 1);
  assert.match(preview.errors[0], /http:\/\/127\.0\.0\.1:54321\/mcp \(PID 1234\).*Close that session/);
  assert.equal(originalPanel.disposed, true);

  await tick();
  await preview.start();
  const retry = preview.watchers[1];
  retry.stdout.write("CAPTURE_PORT=5002\nCAPTURE_TOKEN=retry_token\n");
  await tick();
  assert.equal(preview.panels.length, 2);
  assert.match(preview.panels[1].webview.html, /const PORT = 5002;/);
  assert.deepEqual(preview.requests.at(-1), {
    url: "http://localhost:5002/components",
    authorization: "Bearer retry_token",
  });
  preview.switches[0]();
  await oldSwitch;
  assert.equal(preview.panels[1].title, "Reactor: Counter");
  await preview.stop();
});

test("invalid addresses never make it into the conflict notification", async () => {
  const preview = activateExtension();
  await preview.start();
  const watcher = preview.watchers[0];
  const invalidEndpoints = [
    "[example](https://example.test)",
    "http://example.test:5001/mcp",
    "http://127.0.0.1:0/mcp",
    "http://127.0.0.1:65536/mcp",
    "http://127.0.0.1:5001/mcp?extra=1",
  ];
  for (const endpoint of invalidEndpoints) {
    watcher.stderr.write(conflictLine(endpoint) + "\n");
    assert.equal(preview.errors.length, 0, endpoint);
  }
  assert.equal(watcher.exitCode, null);

  watcher.stderr.write(conflictLine("stdio") + "\n");
  assert.equal(preview.errors.length, 1);
  assert.match(preview.errors[0], /stdio \(PID 1234\)/);
  await tick();
  await preview.stop();
});
