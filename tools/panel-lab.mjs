// Developer preview of the actual UI with representative read-only game data.
// Run npm install --prefix artifacts/panel-lab --no-save --ignore-scripts react@18.3.1 react-dom@18.3.1
// followed by node tools/panel-lab.mjs. No game code or writable routes.
import { createServer } from "node:http";
import { readdirSync, readFileSync, mkdtempSync, realpathSync, rmSync } from "node:fs";
import { execFile } from "node:child_process";
import { promisify } from "node:util";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("../", import.meta.url));
const pkg = join(root, "artifacts/panel-lab/node_modules");
const resources = new Map([
    ["/", ["text/html", join(root, "tools/panel-lab.html")]],
    ["/panel.mjs", ["text/javascript", join(root, "src/Noodle.Mod/Noodle.mjs")]],
    ["/panel.css", ["text/css", join(root, "src/Noodle.Mod/Noodle.css")]],
    ["/react.js", ["text/javascript", join(pkg, "react/umd/react.production.min.js")]],
    ["/dom.js", ["text/javascript", join(pkg, "react-dom/umd/react-dom.production.min.js")]],
]);
const icons = join(root, "src/Noodle.Mod/Icons");
resources.set("/icons/logo-animation.png", ["image/png", join(icons, "logo-animation.png")]);
for (const name of readdirSync(icons)) if (name.endsWith(".svg")) {
    resources.set("/icons/" + name, ["image/svg+xml", join(icons, name)]);
}
if (process.env.CSII_INSTALLATIONPATH) for (const weight of ["Regular","Bold"]) {
    const font = "Overpass-" + weight + ".ttf";
    resources.set("/" + font, ["font/ttf", resolve(process.env.CSII_INSTALLATIONPATH,
        "Cities2_Data/Content/Game/UI/Fonts", font)]);
}
const check = process.argv.includes("--check-layout");
if (check) resources.set("/test-layout.mjs", ["text/javascript", join(root, "tests/ui/test-layout.mjs")]);
const host = "127.0.0.1";
const server = createServer((req, res) => {
    const route = resources.get(req.url.split("?")[0]);
    if (req.method === "GET" && req.headers.host === host + ":" + server.address().port && route) {
        try {
            const data = readFileSync(route[1]);
            res.writeHead(200, { "Content-Type": route[0], "Cache-Control": "no-store", "X-Content-Type-Options": "nosniff" });
            return res.end(data);
        } catch { /* Unavailable optional typeface or file */ }
    }
    res.writeHead(404);
    res.end();
});
await new Promise(resolve => server.listen(check ? 0 : 49271, host, resolve));
const url = "http://" + host + ":" + server.address().port + "/";
if (!check) console.log("Noodle panel preview at " + url);
else {
    try { await runLayoutChecks(); }
    finally { server.close(); }
}

// The lab serves only the files above. Use a fresh profile, never a
// player's browser session. Only DOM measurements leave the browser.
async function runLayoutChecks() {
    const chrome = process.env.NOODLE_CHROME || join(process.env.ProgramFiles, "Google/Chrome/Application/chrome.exe");
    const run = promisify(execFile);
    const lab = realpathSync(join(root, "artifacts/panel-lab"));
    const profile = mkdtempSync(join(lab, "layout-"));
    try {
        for (const size of ["1306,820", "1946,1180", "2586,1540"]) {
            const { stdout } = await run(chrome, [
                "--headless", "--no-first-run", "--no-default-browser-check", "--disable-sync",
                "--disable-background-networking", "--disable-component-update", "--disable-extensions",
                "--disable-gpu", "--dump-dom", "--window-size=" + size, "--virtual-time-budget=8000",
                "--user-data-dir=" + profile, url + "?check#connect"
            ], { windowsHide: true, timeout: 45000, maxBuffer: 2500000 });
            const report = stdout.match(/<body[^>]*>(NOODLE.+?)<\/body>/s)?.[1];
            if (!report?.startsWith("NOODLE PASS ")) throw new Error(report || "Panel did not load. Check the lab dependencies.");
            console.log(report);
        }
    } finally {
        if (realpathSync(profile) === profile && profile.startsWith(join(lab, "layout-")))
            rmSync(profile, { recursive: true, force: true, maxRetries: 3 });
    }
}
