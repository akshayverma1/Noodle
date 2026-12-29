import test from "node:test";
import assert from "node:assert/strict";
import { setTimeout as sleep } from "node:timers/promises";
import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { send } from "./mailbox.mjs";

async function mailbox(t) {
    const directory = await fs.mkdtemp(path.join(os.tmpdir(), "noodle-mailbox-"));
    t.after(() => fs.rm(directory,{recursive:true,force:true}));
    return directory;
}

test("two clients receive only their own result, even in reverse order", async t => {
    const directory = await mailbox(t);
    const pending = [1,2].map(number => send("survey", {number}, {directory,timeout:3000}));
    for (let i=0;i<100;i++) {
        const messages = (await fs.readdir(directory)).filter(f=>f.endsWith(".request"));
        if (messages.length < 2) { await sleep(10); continue; }
        for (const name of messages.reverse()) {
            const file = path.join(directory,name);
            const request = JSON.parse(await fs.readFile(file,"utf8"));
            assert.equal(name,request.id+".request");
            assert.equal(request.action,"survey");
            await fs.unlink(file);
            await fs.writeFile(path.join(directory,request.id+".json"),JSON.stringify({number:request.number}));
        }
        break;
    }
    assert.deepEqual(await Promise.all(pending),[{number:1},{number:2}]);
    assert.deepEqual(await fs.readdir(directory),[]);
});

test("an absent game cannot replay a timed-out edit", async t => {
    const directory = await mailbox(t);
    await assert.rejects(send("plan",{apply:true},{directory,timeout:25}), /No reply/);
    assert.deepEqual(await fs.readdir(directory),[]);
});

test("cancelling after pickup leaves a signal for the running tool", async t => {
    const directory = await mailbox(t);
    const controller = new AbortController();
    const pending = send("plan",{}, {directory,signal:controller.signal});
    for (let i=0;i<100;i++) {
        const name = (await fs.readdir(directory)).find(f=>f.endsWith(".request"));
        if (!name) { await sleep(10); continue; }
        await fs.unlink(path.join(directory,name));
        controller.abort();
        await assert.rejects(pending,{name:"AbortError"});
        assert.deepEqual(await fs.readdir(directory),[name.replace(".request",".cancel")]);
        return;
    }
    controller.abort();
    await assert.rejects(pending);
    assert.fail("Request was never published.");
});
