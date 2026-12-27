// The artist's local reference kit uses nested arrays, which Unity's
// JsonUtility cannot read. Keep the original coordinates in screen pixels.
import { readFileSync, writeFileSync } from "node:fs";

const source = new URL("../assets/Screenshots/Source/shot-plans.json", import.meta.url);
const { frames } = JSON.parse(readFileSync(source, "utf8"));
const paths = [];
for (let i = 1; i <= 9; i++) {
    const frame = frames[String(i).padStart(2, "0")];
    for (const { points } of frame.alignments) {
        if (points.length < 2 || points.some(p => p.length !== 2 || !p.every(Number.isFinite)))
            throw new Error(`Invalid alignment in shot ${i}`);
        paths.push([i, ...points.flat()].join(","));
    }
}
writeFileSync(process.argv[2], paths.join("\n"), { flag: "wx" });
