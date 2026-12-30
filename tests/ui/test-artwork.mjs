// Check the files the game and the README actually use. No editor, working
// artwork or game installation is needed to run this check.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

const read = (name, encoding) => readFileSync(new URL("../../" + name, import.meta.url), encoding);
for (const [icon, glyph] of [["logo", "Small"], ["logo-small", "Micro"]]) {
    const asset = read("assets/Toolbar/Noodle-Glyph-" + glyph + ".svg", "utf8");
    const actual = read("src/Noodle.Mod/Icons/" + icon + ".svg", "utf8");
    assert.equal(actual.trim().replace(/\r\n/g, "\n"), asset.trim().replace(/\r\n/g, "\n"), icon);
}
for (const tool of ["move", "draw", "connect", "ramp", "divide", "merge", "slope", "smooth", "parallel", "superNode", "site"]) {
    const svg = read("src/Noodle.Mod/Icons/" + tool + ".svg", "utf8");
    assert.match(svg, /<svg\b[^>]*\bviewBox=/, tool);
    assert.doesNotMatch(svg, /<script\b|(?:href|src)=["'](?:https?:|file:|\/\/)/i, tool);
}
const animation = read("src/Noodle.Mod/Icons/logo-animation.png");
assert.equal(animation.readUInt32BE(16), 12 * 96);
assert.equal(animation.readUInt32BE(20), 10 * 102);
const cover = "assets/Paradox-Mods/Gallery.jpg";
assert.ok(read("README.md", "utf8").includes('src="' + cover + '"'));
assert.equal(read(cover).readUInt16BE(0), 0xffd8);
console.log("PASS launcher and panel glyphs, tool icons and README cover");
