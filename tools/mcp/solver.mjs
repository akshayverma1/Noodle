// Keep one copy of Noodle.Core warm while the client is editing a draft.
// The worker owns no city state and speaks newline-delimited JSON only.
import { spawn } from "node:child_process";
import { createInterface } from "node:readline";
import { existsSync } from "node:fs";
import { fileURLToPath } from "node:url";

const file = fileURLToPath(new URL("./engine/bin/Release/net8.0/Noodle.Planner.dll", import.meta.url));
let active;
function start() {
    if (!existsSync(file)) throw new Error("Compile the Noodle planner first with dotnet build tools/mcp/engine -c Release.");
    const process = spawn("dotnet", [file], { stdio: ["pipe","pipe","inherit"], windowsHide: true });
    const worker = { process, requests: [] };
    function stop(reason) {
        if (active === worker) active = null;
        clearTimeout(worker.timer);
        for (const entry of worker.requests.splice(0)) entry.reject(reason);
        if (process.exitCode == null) process.kill();
    }
    createInterface({ input: process.stdout }).on("line", line => {
        const entry = worker.requests.shift();
        if (!entry) return;
        try {
            const value = JSON.parse(line);
            if (value.error) entry.reject(new Error(value.error));
            else entry.resolve(value);
        } catch (error) { entry.reject(error); }
        if (!worker.requests.length) {
            worker.timer = setTimeout(() => stop(new Error("Idle")), 15000);
            worker.timer.unref();
            // Stdio readers must not keep command line clients alive.
            ref(worker, false);
        }
    });
    process.stdin.on("error", stop);
    process.on("error", stop);
    process.on("exit", code => stop(new Error("Noodle planner exited (" + code + ").")));
    return worker;
}
function ref(worker, value) {
    for (const handle of [worker.process, worker.process.stdin, worker.process.stdout])
        value ? handle.ref() : handle.unref();
}
export function solve(request) {
    const data = JSON.stringify(request);
    const worker = active ??= start();
    clearTimeout(worker.timer);
    ref(worker, true);
    return new Promise((resolve, reject) => {
        worker.requests.push({resolve, reject});
        worker.process.stdin.write(data + "\n");
    });
}
