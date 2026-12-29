// Auto Detailer's local, file-based transport with per-city scoping, expiry
// and atomic publication. Also usable by other local CS2 planning clients.
import { randomUUID } from "node:crypto";
import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { setTimeout as sleep } from "node:timers/promises";

export const root = path.join(process.env.CSII_USERDATAPATH ||
    path.join(os.homedir(), "AppData", "LocalLow", "Colossal Order", "Cities Skylines II"),
    "ModsData", "Noodle", "Mcp");

export async function send(action, input, { signal, directory = root, timeout = 45000 } = {}) {
    const id = randomUUID().replaceAll("-", "");
    const file = suffix => path.join(directory, id + suffix);
    const inbox = file(".request");
    const deadline = Date.now() + timeout;
    const body = JSON.stringify({ ...input, action, id, deadline });
    if (Buffer.byteLength(body) > 1048576) throw new Error("Split this plan into batches below 1 MB.");
    await fs.mkdir(directory, { recursive: true });
    await fs.writeFile(file(".tmp"), body, { flag: "wx" });
    let published = false, complete = false;
    try {
        // Every request owns its own path, including timeouts and cancellations.
        signal?.throwIfAborted();
        await fs.rename(file(".tmp"), inbox);
        published = true;
        while (Date.now() < deadline) {
            await sleep(60, undefined, { signal });
            let reply;
            try { reply = JSON.parse(await fs.readFile(file(".json"), "utf8")); }
            catch (e) { if (e.code === "ENOENT") continue; throw e; }
            complete = true;
            if (!reply.error && action === "capture") reply.jpeg = await fs.readFile(file(".jpg"), "base64");
            return reply;
        }
        throw new Error("No reply from Noodle. Check the loaded city and survey before retrying any edits.");
    } finally {
        if (published && !complete) {
            await fs.writeFile(file(".cancel"), "");
            try {
                await fs.unlink(inbox);
                await fs.rm(file(".cancel"), { force:true });
            } catch (error) { if (error.code !== "ENOENT") throw error; }
        }
        await Promise.all([".tmp", ".png", ".jpg", ".json"].map(s => fs.rm(file(s), { force: true })));
    }
}
