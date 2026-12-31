import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
const audit = process.argv.includes("--audit") ? await import("./audit-panel.mjs") : null;

// Chrome accepts these declarations but Cohtml drops the entire shorthand.
const panelCss = readFileSync(new URL("../../src/Noodle.Mod/Noodle.css", import.meta.url), "utf8");
assert.doesNotMatch(panelCss, /(?:^|[;{])\s*(?:padding|margin|border|border-radius|background|flex|font|inset|gap)\s*:[^;{}]*var\s*\(/i,
    "Use CSS longhands for custom properties in Cohtml");

// Exercise the shipped React components against simulated game bindings. The
// interactive Plains check covers Cohtml sizing, hit tests and native meshes.
const bindings = {}, commands = [], samples = [], edits = [], aboutTokens = [], listeners = new Map();
const slots = new Map(), links = [];
let context, state = {}, flush = [];
// Deliberately different catalog limits catch a panel that second-guesses
// the game. Keep ordinary settings populated even in sparse tool fixtures.
const settings = { reach: 0, angle: 6, transition: 26, spiral: 39, maxRoad: 6, maxRail: 1.5,
    easeIn: 20, easeOut: 20, levelStart: 175, returnLength: 0 };
const roadData = {
    maxLanes: 4, maxAngle: 85.75, angleStep: .25, minTransition: 11, maxTransition: 41,
    minSpiral: 12, maxSpiral: 104, maxGrade: 22, gradeStep: .2, roadDefault: 7.5, railDefault: 2, defaultEase: 20,
    ramp: 1, names: ["Auto", "One-Lane Highway", "Two-Lane Highway", "Three-Lane Highway", "Four-Lane Highway",
        "Oak Avenue", "Custom interchange", "Bus stop street", "Asymmetric Street",
        "Double Train Track", "Two-Way Train Track", "One-Way Train Track", "Double Tram Track", "One-Way Subway Track",
        "Wide Pavement Path", "Gravel Path"],
    counts: [0, 1, 2, 3, 4, 2, 1, 1, 2, 1, 1, 1, 1, 1, 1, 1],
    back: [0, 0, 0, 0, 0, 2, 0, 0, 1, 1, 1, 0, 1, 0, 1, 1], groups: [0, 1, 1, 1, 1, 2, 1, 2, 2, 3, 3, 3, 3, 3, 4, 4],
    trackKinds: [0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 2, 4],
    trackCounts: [0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 1, 1, 2, 1],
    custom: [false, false, false, false, false, false, true, true, false],
    favourites: Array.from({ length: 16 }, (_, i) => [1, 10, 14].includes(i)),
    widths: [0, 8, 12, 16, 20, 24, 7.5, 13, 18, 12, 8, 8, 8, 8, 8, 3]
};
const slot = () => context.key + ":" + context.index++;
const events = {
    addEventListener: (name, fn) => listeners.set(name, fn),
    removeEventListener: (name, fn) => { if (listeners.get(name) === fn) listeners.delete(name); }
};
globalThis.document = events;
globalThis.window = {
    ...events, innerWidth: 1920, innerHeight: 1080,
    React: {
        createElement(type, props, ...children) {
            audit?.observe(type, props);
            if (typeof type !== "function") return { type, props: props || {}, children };
            const parent = context;
            context = { key: type.name + "-" + (props.key || ""), index: 0 };
            const node = type(props);
            context = parent;
            return node;
        },
        memo: c => c,
        useState(initial) {
            const key = slot();
            if (!slots.has(key)) slots.set(key, initial);
            return [slots.get(key), value => slots.set(key, value)];
        },
        useRef(initial) {
            const key = slot();
            if (!slots.has(key)) slots.set(key, { current: initial });
            return slots.get(key);
        },
        useEffect(fn, deps) {
            const key = slot(), last = slots.get(key);
            if (!last || deps.some((n, i) => last.deps[i] !== n)) {
                flush.push(() => { last?.dispose?.(); slots.set(key, { deps, dispose: fn() }); });
            }
        }
    },
    "cs2/api": {
        bindValue(group, name) {
            audit?.binding("Value", name);
            return [group, name];
        },
        useValue([group, name]) {
            assert.equal(group, "noodle");
            if (name === "editKey") return state.editKey || 0;
            if (name === "version") return "1.2.3";
            if (name === "shortcut") return state.shortcut ?? "Ctrl + Shift + N";
            if (name === "markers") return JSON.stringify(state.markers || {});
            assert.ok(["preview", "catalog"].includes(name));
            return JSON.stringify(name === "preview" ? { ...settings, ...state } : roadData);
        },
        trigger(group, name, value) {
            assert.equal(group, "noodle");
            audit?.binding("Trigger", name, value);
            if (name === "openLink") return links.push(value);
            ({ command: commands, cursor: samples, editing: edits, about: aboutTokens })[name].push(value);
        }
    }
};
const { default: register, hasCSS } = await import("../../src/Noodle.Mod/Noodle.mjs");
assert.equal(hasCSS, true);
register({ append: (name, component) => { bindings[name] = component; } });
function render() {
    const result = bindings.Game();
    for (const effect of flush.splice(0)) effect();
    const invalid = JSON.stringify(result).match(/.{0,70}(?:NaN|Infinity|undefined m).{0,70}/);
    assert.equal(invalid?.[0], undefined);
    return result;
}
function all(node) { return node?.children ? [node, ...node.children.flatMap(all)] : []; }
const cls = (tree, name) => all(tree).filter(n => n.props.className?.split(" ").includes(name));
const networkOptions = (tree, group = "all") => cls(cls(tree, "noodle-" + group)[0], "noodle-list-item");
const networkIds = (tree, group) => networkOptions(tree, group).map(n => n.props.key);
const text = node => node?.props?.role === "img" ? node.props["aria-label"] :
    node?.children ? node.children.map(text).filter(x => x !== "").join(" ") : node ?? "";
const button = (tree, label) => all(tree).find(n => n.type === "button" && (text(n) === label || n.props["aria-label"] === label));
function click(tree, label) {
    const item = button(tree, label);
    assert.ok(item, "No button " + label + " in " + text(tree));
    item.props.onClick();
}
const expect = (...expected) => assert.deepEqual(commands.splice(0), expected);
const input = name => all(render()).find(n => n.type === "input" && n.props["aria-label"] === name);
function enter(name, raw, key = "Enter") {
    const element = { select() {}, blur() { p.onBlur({ currentTarget: element }); }, value: raw };
    const p = input(name).props;
    const e = { currentTarget: element, key, preventDefault() {}, stopPropagation() {} };
    p.onFocus(e);
    p.onInput(e);
    p.onKeyDown(e);
    p.onBlur(e);
    const id = edits[0];
    assert.ok(id > 0);
    assert.deepEqual(edits.splice(0), [id, -id]);
}
function gameKey(name, raw, save, duplicate = false) {
    const p = input(name).props;
    const element = { select() {}, blur() { p.onBlur({ currentTarget: element }); }, value: raw };
    const e = { currentTarget: element, key: save ? "Enter" : "Escape", preventDefault() {}, stopPropagation() {} };
    p.onFocus(e);
    p.onInput(e);
    const id = edits[0];
    assert.ok(id > 0);
    // A delayed key from a previous field cannot accept this one.
    state.editKey = id - 1;
    render();
    assert.deepEqual(edits, [id]);
    if (duplicate) p.onKeyDown(e);
    state.editKey = save ? id : -id;
    render();
    assert.deepEqual(edits.splice(0), [id, -id]);
    p.onBlur(e);
    state.editKey = 0;
    render();
    assert.equal(edits.length, 0);
}
// A text control may receive ordinary input and no Enter event at all.
// Run the actual deferred callback with the caller controlling the clock.
function withEditClock(test) {
    const originalTimer = globalThis.setTimeout, originalClear = globalThis.clearTimeout;
    let id = 0;
    const timers = new Map();
    globalThis.setTimeout = fn => { timers.set(++id, fn); return id; };
    globalThis.clearTimeout = i => timers.delete(i);
    try {
        test(() => {
            assert.equal(timers.size, 1);
            const [key, preview] = timers.entries().next().value;
            timers.delete(key);
            preview();
        });
        assert.equal(timers.size, 0, "No pending preview may overwrite the next edit");
    } finally {
        globalThis.setTimeout = originalTimer;
        globalThis.clearTimeout = originalClear;
    }
}
function liveEdit(name, raw, finish, expected, after, invalid) {
    withEditClock(preview => {
        const p = input(name).props;
        const element = { select() {}, blur() { p.onBlur({ currentTarget: element }); } };
        const e = { currentTarget: element, key: finish, preventDefault() {}, stopPropagation() {} };
        p.onFocus(e);
        for (const value of ["-", "1", raw]) {
            element.value = value;
            p.onChange(e);
            p.onInput(e);
        }
        expect();
        preview();
        expect(expected);
        assert.equal(input(name).props.value, raw, "Focus and draft survive the game redraw");
        if (invalid) { element.value = invalid; p.onInput(e); }
        if (finish) p.onKeyDown(e);
        p.onBlur(e);
        expect(...after);
        const token = edits[0];
        assert.deepEqual(edits.splice(0), [token, -token]);
    });
}
function drag(name, x, y) {
    const slider = cls(render(), "noodle-track").find(n => n.props["aria-label"] === name);
    slider.props.onMouseDown({ currentTarget: { getBoundingClientRect: () => ({ left: 0, width: 100 }) },
        preventDefault() {}, button: 0, clientX: x });
    listeners.get("mousemove")({ clientX: y });
    listeners.get("mouseup")();
    assert.deepEqual([...listeners.keys()], ["keydown"]);
}
function typeThenSlide(start, target, draft, x, y, expected, finalValue, acknowledge) {
    const p = input(start).props;
    let blurred = false;
    // Cohtml can defer the blur event until after the slider is released.
    const element = { value: draft, select() {}, blur() { blurred = true; } };
    const e = { currentTarget: element };
    p.onFocus(e);
    p.onInput(e);
    assert.equal(input(start).props.value, draft);
    if (acknowledge) {
        acknowledge();
        expect("set-gap:" + draft);
        state.gap = Number(draft);
        assert.equal(input(start).props.value, draft);
    }
    drag(target, x, y);
    assert.equal(blurred, true, "Dragging a slider must finish the active edit");
    const token = edits[0];
    assert.deepEqual(edits.splice(0), [token, -token]);
    expect(...expected);
    state.gap = finalValue;
    assert.equal(input(target).props.value, String(finalValue), "Slider value must be visible before blur");
    p.onBlur(e);
    expect();
    assert.equal(input("Road gap").props.value, String(finalValue));
}
assert.equal(render(), null);
assert.equal(cls(bindings.GameTopLeft(), "noodle-icon-logo-small").length, 1);
window["cs2/ui"] = { Button: "native-button", Tooltip: "native-tooltip" };
assert.deepEqual(cls(bindings.GameTopLeft().props.tooltip, "noodle-key").map(text), ["Ctrl", "Shift", "N"]);
assert.equal(cls(bindings.GameTopLeft().props.tooltip, "noodle-icon-key-shift").length, 1);
const launcher = cls(bindings.GameTopLeft(), "noodle-launcher-bowl")[0];
assert.equal(launcher.props.style.backgroundImage, "url('coui://noodle-icons/logo-small.svg')");
delete window["cs2/ui"];
assert.equal(button(bindings.GameTopLeft(), "Noodle").props.title, "Noodle · Ctrl + Shift + N");
state.shortcut = "Alt + F8";
assert.equal(button(bindings.GameTopLeft(), "Noodle").props.title, "Noodle · Alt + F8");
state.shortcut = "";
assert.equal(button(bindings.GameTopLeft(), "Noodle").props.title, "Noodle");
delete state.shortcut;
click(bindings.GameTopLeft(), "Noodle");
expect("open");
state = { active: true, toolbarOnly: true };
// Open from the toolbar, allow slow frames, then dismiss and reopen.
{
    const clip = { style: {}, getBoundingClientRect: () => ({ width: 31, height: 31 }) };
    const texture = { style: {}, parentNode: clip };
    const now = Date.now;
    let frame, time = 100;
    Date.now = () => time;
    globalThis.requestAnimationFrame = callback => { frame = callback; return 1; };
    globalThis.cancelAnimationFrame = () => { frame = null; };
    function show(active) {
        state.active = active;
        cls(bindings.GameTopLeft(), "noodle-sheet")[0].props.ref.current = texture;
        render();
    }
    show(true);
    frame();
    assert.equal(clip.style.backgroundImage, "none");
    assert.deepEqual(texture.style, { width: "372px", height: "329.375px", opacity: "1", left: "0px", top: "0px" });
    time = 2480;
    frame();
    assert.equal(texture.style.left, "-341px");
    assert.equal(texture.style.top, "-296.4375px");
    time = 2500;
    frame();
    assert.equal(clip.style.backgroundImage, launcher.props.style.backgroundImage);
    assert.equal(texture.style.opacity, "0");
    show(false);
    show(true);
    assert.equal(frame, null, "A second activation must not replay the animation");
    Date.now = now;
    delete globalThis.requestAnimationFrame;
    delete globalThis.cancelAnimationFrame;
}
const palette = render();
listeners.get("keydown")({ key: "Escape", preventDefault() { assert.fail("Passive toolbar intercepted Escape"); } });
expect();
click(bindings.GameTopLeft(), "Noodle");
expect("cancel");
assert.equal(cls(palette, "noodle-panel").length, 1);
assert.equal(cls(palette, "noodle-editor").length, 0);
const tools = cls(palette, "noodle-tool");
assert.deepEqual(tools.map(t => t.props["aria-label"]), ["Move","Draw","Connect","Ramp","Divide","Merge","Slope","Smooth","Parallel","Super Node","AI"]);
assert.ok(JSON.stringify(tools.at(-1)).includes("ai.svg"));
for (const tool of tools) {
    assert.equal(text(tool), "");
    assert.equal(tool.props["aria-pressed"], false);
    assert.equal(tool.props["data-noodle-title"], tool.props["aria-label"]);
    assert.ok(tool.props["data-noodle-tip"].length > 24);
    palette.props.onMouseOver({ target: {getAttribute: key => tool.props[key],
        getBoundingClientRect: () => ({top: 60, left: 6, right: 54})} });
    const tip = cls(render(), "noodle-tooltip")[0];
    assert.equal(text(tip), tool.props["aria-label"] + " " + tool.props["data-noodle-tip"]);
}
palette.props.onMouseLeave();
state.toolShortcuts = ["C", "R", "X", "V", "P", "Shift + S", "M", "G", "Shift + P"];
assert.deepEqual(cls(render(), "noodle-tool").map(t => t.props["data-noodle-shortcut"]),
    ["V", "P", "C", "R", "X", "M", "G", "Shift + S", "Shift + P", undefined, undefined]);
state.toolShortcuts[8] = "Alt + F9";
assert.equal(button(render(), "Parallel").props["data-noodle-shortcut"], "Alt + F9");
state.toolShortcuts[8] = "";
assert.equal(button(render(), "Parallel").props["data-noodle-shortcut"], undefined);
click(palette, "Move");
expect("move");
state = { active: true, mode: 0, a: 0, b: 0, road: 0, status: "", right: true };
const prompts = () => cls(cls(render(), "noodle-editor")[0], "noodle-prompt").map(text);
const points = () => text(cls(render(), "noodle-points")[0]);
const pendingPoints = () => cls(cls(render(), "noodle-points")[0], "noodle-pending").map(text);
function checkReselect(expected) {
    const row = cls(render(), "noodle-points")[0];
    for (const point of cls(row, "noodle-badge")) {
        const id = point.props["aria-label"].toLowerCase();
        assert.equal(cls(point, "noodle-icon-" + id)[0].props.style.maskImage, "url('coui://noodle-icons/" + id + ".svg')");
    }
    assert.deepEqual(cls(row, "noodle-repick").map(text), expected);
    for (const id of expected) {
        click(row, "Reselect " + id);
        expect("repick" + id);
    }
}
assert.equal(points(), "Pick point A on a road, track or path.");
checkReselect([]);
assert.equal(cls(render(), "noodle-sheet").length, 0, "The panel uses the static SVG");
assert.deepEqual(pendingPoints(), ["A"]);
state.canReset = true;
assert.equal(cls(render(), "noodle-actions").length, 0, "Do not show Reset for hidden controls");
state.canReset = false;
{
    const original = state;
    state = { ...state, a: 1, countA: 1, sourceA: 1 };
    assert.equal(points(), "A Pick point B");
    assert.deepEqual(pendingPoints(), ["B"]);
    checkReselect(["A"]);
    state.pickingSource = true;
    assert.equal(points(), "B Pick point A");
    assert.deepEqual(pendingPoints(), ["A"]);
    checkReselect(["B"]);
    state.repick = 2;
    assert.equal(points(), "B Pick a new point");
    assert.deepEqual(pendingPoints(), ["B"]);
    state.repick = 0;
    state.pickingSource = false;
    assert.equal(cls(render(), "noodle-actions").length, 0);
    Object.assign(state, { rail: true, sourceA: 9 });
    assert.equal(points(), "A Pick point B");
    state.backA = 1;
    assert.equal(points(), "A Pick point B");
    Object.assign(state, { rail: false, path: true, sourceA: 14 });
    assert.equal(points(), "A Pick point B");
    Object.assign(state, { b: 1, countB: 1, sourceB: 15, grade: 0, bend: 0, length: 148.5 });
    assert.equal(points(), "A Switch B");
    assert.deepEqual(pendingPoints(), []);
    checkReselect(["A", "B"]);
    state.repick = 1;
    assert.equal(points(), "A Pick a new point for A B");
    assert.deepEqual(pendingPoints(), ["A"]);
    listeners.get("keydown")({ key: "Escape", preventDefault() {} });
    expect(); // Unity cancels the replacement. Cohtml must not close the panel too.
    checkReselect(["A", "B"]);
    state = original;
}
const empty = render();
{
    click(empty, "About Noodle");
    const about = cls(render(), "noodle-about")[0];
    assert.match(text(about), /Akshay Verma.*v1\.2\.3.*Credits.*Luca Rager.*macsergey.*Heroicons/);
    assert.match(text(about), /Buy me a bowl of noodles$/);
    assert.equal(cls(about, "noodle-icon-noodles").length, 1);
    for (const label of ["Documentation", "Feedback", "Buy me a bowl of noodles"]) click(about, label);
    assert.deepEqual(links.splice(0), ["guide", "feedback", "support"]);
    listeners.get("keydown")({key: "Escape", preventDefault() {}});
    assert.equal(cls(render(), "noodle-about").length, 0);
    assert.deepEqual(aboutTokens, [aboutTokens[0], -aboutTokens[0]]);
    click(render(), "About Noodle");
    render();
    state.editKey = -aboutTokens.at(-1);
    render();
    state.editKey = 0;
    assert.equal(cls(render(), "noodle-about").length, 0);
    click(render(), "About Noodle");
    click(render(), "Close About");
    assert.equal(cls(render(), "noodle-about").length, 0);
    expect();
}
assert.match(text(empty), /Match the first pick.*Automatic/);
assert.doesNotMatch(text(empty), /Match A|Pick a lane|Right-click/);
click(empty, "Help");
assert.match(text(render()), /Return to toolbar Right-click/);
click(render(), "Hide help");
for (const mode of ["Connect", "Draw", "Ramp", "Divide", "Move", "Smooth", "Merge", "Slope", "Loop", "Close"]) click(empty, mode);
expect("collapse", "draw", "split", "divide", "move", "smooth", "merge", "slope", "loop", "collapse");
for (const label of ["Back", "Reset", "Clear", "Profile", "Build", "Examples"])
    assert.equal(button(empty, label), undefined);
assert.equal(cls(empty, "noodle-tool").length, 11);
click(empty, "Best fit");
expect("auto");
state.autoFit = true;
assert.equal(button(render(), "Best fit").props["aria-pressed"], true);
assert.equal(button(render(), "Curve").props["aria-pressed"], false);
state.autoFit = false;
click(empty, "Underground");
expect("underground");
click(empty, "Change Connector road");
let menu = cls(render(), "noodle-picker")[0];
assert.equal(button(menu, "Auto").props["aria-pressed"], true);
assert.equal(button(menu, "Auto").props["data-noodle-tip"], "Match the roads you pick. If they differ, use the one with fewer lanes.");
state.savedRoadChoices = true;
assert.match(button(render(), "Auto").props["data-noodle-tip"], /resets your saved highway and street choices/);
assert.match(text(menu), /Favourites One-Lane Highway .*All One-Lane Highway .*Two-Lane Highway/);
assert.match(text(menu), /Custom interchange.*7.5 m wide/);
assert.equal(button(menu, "Next"), undefined);
assert.equal(button(menu, "Previous"), undefined);
const list = cls(menu, "noodle-road-list")[0];
assert.equal(list.props.onWheel, undefined);
assert.deepEqual(networkIds(list), [1,2,3,4,5,6,7,8]);
assert.deepEqual(networkIds(menu, "recommended"), []);
assert.deepEqual(networkIds(menu, "favourites"), [1]);
assert.equal(button(menu, "Remove One-Lane Highway from favourites").props["aria-pressed"], true);
assert.ok(cls(button(menu, "Remove One-Lane Highway from favourites"), "noodle-icon-starFilled").length);
assert.ok(cls(button(menu, "Add Oak Avenue to favourites"), "noodle-icon-star").length);
click(menu, "Add Oak Avenue to favourites");
expect("favourite-5");
roadData.favourites[5] = true;
assert.deepEqual(networkIds(render(), "favourites"), [1,5]);
click(render(), "Remove Oak Avenue from favourites");
expect("favourite-5");
roadData.favourites[5] = false;
list.props.onScroll();
menu = cls(render(), "noodle-picker")[0];
assert.equal(button(menu, "Custom"), undefined);
click(menu, "Streets");
assert.match(text(cls(render(), "noodle-picker")[0]), /Bus stop street/);
click(render(), "Highways");
assert.match(text(cls(render(), "noodle-picker")[0]), /One-Lane Highway.*Custom interchange/);
input("Search roads").props.onInput({ currentTarget: { value: "builder 7.5m" } });
menu = cls(render(), "noodle-picker")[0];
assert.equal(networkOptions(menu).length, 1);
click(menu, "Clear");
networkOptions(menu)[0].props.onClick();
expect("road-6");
click(render(), "Change Connector road");
click(render(), "All");
click(render(), "Two-way");
assert.equal(networkOptions(render()).length, 2);
input("Search roads").props.onInput({ currentTarget: { value: "oak" } });
assert.equal(networkOptions(render()).length, 1);
assert.match(text(render()), /Oak Avenue/);
click(render(), "Auto");
expect("road-0");
Object.assign(state, {a: 1, b: 1, sourceA: 5, sourceB: 3, suggestedRoad: 3});
assert.match(text(button(render(), "Change Connector road")), /Connector · Auto .*Three-Lane Highway/);
click(render(), "Change Connector road");
click(render(), "Clear");
click(render(), "Any direction");
menu = cls(render(), "noodle-picker")[0];
assert.deepEqual(networkIds(menu), [1,2,3,4,5,6,7,8]);
assert.deepEqual(networkIds(menu, "recommended"), [5,3]);
assert.deepEqual(cls(cls(menu, "noodle-recommended")[0], "noodle-road-end").map(text), ["A", "B"]);
assert.match(text(menu), /Recommended Oak Avenue .*Three-Lane Highway .*Favourites One-Lane Highway .*All /);
networkOptions(menu, "recommended")[0].props.onClick();
expect("road-5");
Object.assign(state, {sourceA: 1, sourceB: 1, road: 1});
assert.doesNotMatch(text(button(render(), "Change Connector road")), /Connector · Auto/);
click(render(), "Change Connector road");
menu = cls(render(), "noodle-picker")[0];
assert.equal(button(menu, "Auto").props["aria-pressed"], false);
assert.match(button(menu, "Auto").props["data-noodle-tip"], /both A and B/);
assert.deepEqual(cls(cls(menu, "noodle-recommended")[0], "noodle-road-end").map(text), ["A + B"]);
assert.deepEqual(cls(cls(menu, "noodle-road-end")[0], "noodle-badge").map(text), ["A", "B"]);
assert.deepEqual(networkIds(menu, "recommended"), [1]);
assert.deepEqual(networkIds(menu, "favourites"), [1]);
assert.equal(networkIds(menu).filter(i => i === 1).length, 1);
click(menu, "Auto");
expect("road-0");
Object.assign(state, { sourceA: 5, sourceB: 8, countA: 2, countB: 1, road: 0, suggestedRoad: 8, connectorLanes: 1 });
assert.match(text(button(render(), "Change Connector road")), /1 out · 2 back .*Asymmetric Street/);
click(render(), "Change Connector road");
menu = cls(render(), "noodle-picker")[0];
assert.match(text(menu), /Asymmetric Street 1 out · 2 back/);
assert.match(button(menu, "Auto").props["data-noodle-tip"], /road at B because it has fewer lanes/);
assert.equal(button(menu, "Auto").props["data-noodle-title"], "Auto · Asymmetric Street");
assert.doesNotMatch(text(menu), /2 out · 1 back/);
// The four-lane highway and Oak Avenue have the same total lane count.
// At an open one-way end, direction takes priority over the tie-break.
for (const [sourceA, sourceB, end] of [[5, 4, "B"], [4, 5, "A"]]) {
    Object.assign(state, { sourceA, sourceB, alongA: end !== "A", alongB: end !== "B", suggestedRoad: 4 });
    const auto = button(cls(render(), "noodle-picker")[0], "Auto");
    assert.equal(auto.props["data-noodle-title"], "Auto · Four-Lane Highway");
    assert.match(auto.props["data-noodle-tip"], new RegExp("one-way road at " + end));
}
Object.assign(state, { sourceA: 5, sourceB: 4, alongA: true, alongB: true, suggestedRoad: 5 });
assert.match(button(cls(render(), "noodle-picker")[0], "Auto").props["data-noodle-tip"], /same number of lanes.*road at A/);
Object.assign(state, { sourceA: 8, sourceB: 4, alongB: false, suggestedRoad: 4 });
assert.match(button(cls(render(), "noodle-picker")[0], "Auto").props["data-noodle-tip"], /one-way road at B/);
Object.assign(state, { sourceA: 4, sourceB: 0, alongA: false });
assert.match(button(cls(render(), "noodle-picker")[0], "Auto").props["data-noodle-tip"], /one-way road at A/);
click(cls(render(), "noodle-picker")[0], "Auto");
expect("road-0");
Object.assign(state, { rail: true, sourceA: 9, sourceB: 10, countA: 1, countB: 1, suggestedRoad: 9 });
assert.match(text(button(render(), "Change Connector track")), /Double Train Track/);
click(render(), "Change Connector track");
assert.deepEqual(networkIds(render(), "recommended"), [9, 10]);
state.sourceB = 9;
assert.deepEqual(networkIds(render(), "recommended"), [9]);
assert.deepEqual(networkIds(render(), "favourites"), [10]);
input("Search tracks").props.onInput({ currentTarget: { value: "single two-way" } });
assert.deepEqual(networkIds(render()), [10]);
click(render(), "Clear");
state.sourceB = 10;
menu = cls(render(), "noodle-picker")[0];
assert.match(text(menu), /One-Way Train Track/);
assert.doesNotMatch(text(menu), /Streets|Highway|Tram|Subway/);
assert.match(button(menu, "Auto").props["data-noodle-tip"], /track at A/);
assert.equal(button(menu, "Auto").props["data-noodle-title"], "Auto · Double Train Track");
// The same result appears under Recommended, Favourites and All.
// Enter still chooses a single track and closes its picker.
gameKey("Search tracks", "single two-way", true);
expect("road-10");
assert.equal(cls(render(), "noodle-picker").length, 0);
click(render(), "Change Connector track");
if (button(render(), "Clear")) click(render(), "Clear");
menu = cls(render(), "noodle-picker")[0];
click(menu, "Auto");
expect("road-0");
{
    const previous = state;
    state = { ...state, a: 1, b: 1, alongA: true, alongB: true, road: 10, splitTrackA: 10, combineTrackB: 9, changeA: 0, changeB: 0 };
    assert.match(text(render()), /Tracks at A Split Keep.*Tracks at B Keep Combine/);
    click(render(), "Split");
    click(render(), "Combine");
    expect("set-changeA:-1", "set-changeB:1");
    Object.assign(state, { changeA: -1, changeB: 1, junctionA: true, alongA: false });
    assert.match(text(render()), /Tracks at A Split Keep Two-Way Train Track.*Tracks at B Keep Combine Double Train Track/);
    assert.equal(button(render(), "Split").props["aria-pressed"], true);
    Object.assign(state, { junctionA: false, alongA: true, junctionB: true, alongB: false });
    assert.match(text(render()), /Tracks at A Split Keep Two-Way Train Track.*Tracks at B Keep Combine Double Train Track/);
    state = previous;
}
state.rail = false;
Object.assign(state, { path: true, sourceA: 14, sourceB: 15, backA: 1, suggestedRoad: 14 });
for (const atNode of [true, false]) {
    const previous = state;
    state = { ...state, a: 1, b: 1, alongA: !atNode, alongB: atNode, junctionA: atNode, junctionB: !atNode,
        canReverseA: true, canReverseB: true, loop: false, straight: false };
    assert.ok(button(render(), "Change Connector path") && button(render(), "Flip A") && button(render(), "Flip B"));
    assert.doesNotMatch(text(render()), /Tracks at|Lane maths/);
    state = previous;
}
click(render(), "Change Connector path");
assert.deepEqual(networkIds(render(), "recommended"), [14, 15]);
state.sourceA = 15;
assert.deepEqual(networkIds(render(), "recommended"), [15]);
assert.deepEqual(networkIds(render(), "favourites"), [14]);
input("Search paths").props.onInput({ currentTarget: { value: "two-way 8m" } });
assert.deepEqual(networkIds(render()), [14]);
click(render(), "Clear");
menu = cls(render(), "noodle-picker")[0];
assert.match(text(menu), /Recommended Gravel Path.*Favourites Wide Pavement Path.*All Wide Pavement Path.*Gravel Path/);
assert.doesNotMatch(text(menu), /Highway|Track|Oak Avenue|lane/);
assert.equal(networkOptions(menu).length, 2);
networkOptions(menu)[1].props.onClick();
expect("road-15");
state.path = false;
Object.assign(state, {
    a: 3, countA: 3, b: 1, countB: 3, backA: 0, backB: 0, sourceA: 3, sourceB: 3, road: 1,
    alongA: true, alongB: true, changeA: 0, changeB: 0, grade: 1.2, rise: 1.19,
    length: 215.66739, bend: 0, connectorLanes: 1, canBalance: true, status: "Invalid shape", canBuild: false,
    curvature: Array.from({ length: 65 }, (_, i) => Math.sin(i * Math.PI / 32) / 100),
    elevation: Array.from({ length: 65 }, (_, i) => 100 + i / 8)
});
const connectorTip = tree => button(tree, "Change Connector road").props["data-noodle-tip"];
const pending = render();
assert.equal(input("From lane"), undefined);
assert.equal(input("To lane"), undefined);
assert.equal(button(pending, "Clothoid"), undefined);
click(pending, "Settings");
expect("advanced");
state.advanced = true;
Object.assign(state, { autoAngle: true, angle: 6, angleA: 6, angleB: 0 });
state.defaultStep = .375;
assert.equal(input("Default step").props.value, "0.375");
enter("Default step", "3.125");
click(render(), "Increase Default step");
click(render(), "Decrease Default step");
expect("set-defaultStep:3.125", "defaultStep+", "defaultStep-");
assert.match(text(render()), /A 6° · B 0°/);
{
    const label = "Automatically create roads with Road Builder";
    const check = () => button(render(), label).props;
    assert.equal(check()["aria-disabled"], true);
    assert.match(text(render()), /Install Road Builder from Paradox Mods/);
    check().onClick();
    expect();
    state.roadBuilderAvailable = true;
    assert.equal(check()["aria-checked"], false);
    assert.equal(check()["aria-disabled"], false);
    assert.doesNotMatch(text(render()), /Install Road Builder/);
    check().onClick();
    expect("autoCreateRoads");
    state.autoCreateRoads = true;
    assert.equal(check()["aria-checked"], true);
    assert.match(text(render()), /Keep Road Builder enabled/);
    state.autoCreateRoads = false;
}
state.angleB = 6;
assert.doesNotMatch(text(render()), /A 6° · B/);
{
    const field = name => cls(render(), "noodle-field").find(n => n.props["data-noodle-title"] === name);
    const muted = name => cls(field(name), "noodle-preset").length === 1;
    const reachSlider = () => cls(field("Reach"), "noodle-track")[0].props;
    state.angle = 0;
    assert.ok(muted("Ramp angle") && muted("Reach"));
    assert.equal(input("Ramp angle").props.value, "0");
    assert.equal(input("Ramp angle").props["aria-description"], "Automatic, 0°");
    assert.equal(button(field("Ramp angle"), "Auto").props["aria-pressed"], true);
    assert.equal(input("Reach").props.value, "∞");
    assert.equal(button(field("Reach"), "Full stretch").props["aria-pressed"], true);
    assert.equal(reachSlider()["aria-valuetext"], "Full stretch");
    assert.equal(reachSlider()["aria-valuenow"], reachSlider()["aria-valuemax"]);
    assert.ok(reachSlider()["aria-valuemin"] > 0);
    assert.equal(button(render(), "Increase Reach").props["aria-disabled"], true);
    for (const name of ["Reach", "Ramp angle"]) {
        const p = input(name).props;
        const e = { currentTarget: { value: p.value }, key: "Enter", stopPropagation() {}, preventDefault() {} };
        p.onFocus(e);
        assert.equal(input(name).props["aria-invalid"], false);
        p.onKeyDown(e);
        const token = edits[0];
        assert.deepEqual(edits.splice(0), [token, -token]);
        assert.ok(muted(name));
    }
    enter("Reach", "0");
    expect();
    liveEdit("Reach", "125", "Escape", "set-reach:125", ["reachFull"]);
    liveEdit("Ramp angle", "8", "Escape", "set-angle:8", ["angleAuto"]);
    enter("Ramp angle", "0");
    enter("Reach", "125.5");
    expect("set-angle:0", "set-reach:125.5");
    drag("Ramp angle", 0, 0);
    drag("Reach", 0, 100);
    expect("set-angle:0", "set-reach:1", "set-reach:300");
    state.reach = 125.5;
    state.autoAngle = false;
    assert.ok(!muted("Ramp angle") && !muted("Reach"));
    assert.equal(input("Reach").props.value, "125.5");
    assert.equal(button(field("Reach"), "Full stretch").props["aria-pressed"], false);
    assert.equal(button(field("Ramp angle"), "Auto").props["aria-pressed"], false);
    click(field("Reach"), "Full stretch");
    click(field("Ramp angle"), "Auto");
    expect("reachFull", "angleAuto");
    state.reach = 0;
    state.angle = 6;
}
state.autoAngle = false;
assert.match(button(render(), "Reset grade limits").props["data-noodle-tip"], /7.5% for roads and 2% for rail/);
for (const [label, low, high] of [["End transitions", 11, 41], ["Spiral length", 12, 104]]) {
    const slider = cls(render(), "noodle-track").find(n => n.props["aria-label"] === label).props;
    assert.equal(slider["aria-valuemin"], low);
    assert.equal(slider["aria-valuemax"], high);
    enter(label, String(low - 1));
    enter(label, String(high + 1));
}
enter("Ramp angle", "86");
enter("Roads", "23");
expect();
enter("Ramp angle", "85.75");
enter("End transitions", "41");
enter("Spiral length", "12");
enter("Roads", "22");
expect("set-angle:85.75", "set-transition:41", "set-spiral:12", "set-maxRoad:22");
drag("Ramp angle", 35, 45);
drag("Roads", 41, 43);
expect("set-angle:5.25", "set-angle:6.75", "set-maxRoad:5", "set-maxRoad:5.2");
click(render(), "Bloss");
click(render(), "Clothoid");
expect("g3", "g2");
state.advanced = false;
assert.equal(cls(pending, "noodle-profiles").length, 0);
assert.doesNotMatch(text(pending), /Invalid shape|Right-click|Ready/);
assert.equal(button(pending, "Build").props["data-noodle-tip"], "Invalid shape");
click(pending, "Build");
assert.ok(button(pending, "Change Road after A"));
assert.ok(button(pending, "Change Road after B"));
assert.match(text(pending), /Lane maths/);
click(pending, "Balance");
click(cls(pending, "noodle-lane-change")[0], "Remove");
click(cls(pending, "noodle-lane-change")[1], "Add");
expect("balance", "set-changeA:-1", "set-changeB:1");
{
    const saved = state;
    state = { ...state, connectorLanes: 2, countA: 2, countB: 3, changeA: 2, changeB: -2, autoCreateRoads: true };
    const [a, b] = cls(render(), "noodle-lane-change");
    assert.ok(button(a, "Change Road before A") && button(b, "Change Road before B"));
    assert.match(button(a, "Add").props["data-noodle-tip"], /Add 2 lanes before A/);
    assert.match(button(b, "Remove").props["data-noodle-tip"], /Remove 2 lanes before B/);
    assert.match(button(a, "Remove").props["data-noodle-tip"], /Remove 1 lane after A/);
    click(a, "Add");
    click(b, "Remove");
    click(a, "Remove");
    Object.assign(state, { countA: 4, countB: 2, changeA: -2, changeB: 2 });
    const [exit, merge] = cls(render(), "noodle-lane-change");
    assert.ok(button(exit, "Change Road after A") && button(merge, "Change Road after B"));
    click(exit, "Remove");
    click(merge, "Add");
    expect("set-changeA:2", "set-changeB:-2", "set-changeA:-1", "set-changeA:-2", "set-changeB:2");
    state = saved;
}
state.canBalance = false;
assert.equal(button(render(), "Balance").props["aria-disabled"], true);
state.canBalance = true;
{
    const saved = state;
    state = { ...state, existingA: 1, existingB: 1, alongA: false, alongB: false, road: 0, suggestedRoad: 1, snap: true };
    let atNode = render();
    assert.match(text(atNode), /One-Lane Highway.*Lane alignment.*A aligned.*B aligned/);
    assert.match(connectorTip(atNode), /Lane 3 ends.*Lane 1 begins/);
    assert.doesNotMatch(text(atNode), /Through lanes after/);
    assert.equal(button(atNode, "Snap").props["aria-pressed"], true);
    Object.assign(state, { correctionA: -2, correctionB: 2, alignA: true, alignB: false });
    assert.match(button(render(), "Align A · 2 m").props["data-noodle-tip"], /2 m left/);
    assert.equal(button(render(), "Align B · 2 m").props["aria-pressed"], false);
    click(render(), "Align A · 2 m");
    click(render(), "Align B · 2 m");
    expect("alignA", "alignB");
    state.suggestedRoad = 0;
    assert.match(text(render()), /1 lane · One-way.*Choose a matching road/);
    assert.doesNotMatch(text(render()), /Three-Lane Highway/);
    state.suggestedRoad = 1;
    click(atNode, "Snap");
    expect("snap");
    assert.equal(button(atNode, "Left"), undefined);
    state.existingA = state.existingB = 2;
    assert.match(connectorTip(render()), /Lanes 2–3 end.*Lanes 1–2 begin/);
    state = saved;
}
state.changeA = -1;
state.changeB = 1;
state.afterA = 2;
state.afterB = 4;
click(render(), "Change Road after B");
menu = cls(render(), "noodle-picker")[0];
assert.deepEqual(networkIds(menu), [4]);
click(menu, "Close");
state.mergeLane = 1;
assert.match(connectorTip(render()), /Merge into lane 1 of 4/);
assert.equal(button(render(), "Right"), undefined);
state.mergeLane = 4;
assert.match(connectorTip(render()), /Merge into lane 4 of 4/);
const single = { ...state };
Object.assign(state, { a: 1, countA: 4, b: 3, road: 2, changeA: -2, changeB: 2, mergeLane: 5,
    connectorLanes: 2, balanced: true });
assert.equal(button(cls(render(), "noodle-lane-change")[0], "Add").props["aria-disabled"], true);
assert.match(connectorTip(render()), /Exit lanes 1–2 of 4.*Merge lanes 4–5 of 5/);
click(render(), "Balance");
expect("keep");
Object.assign(state, { a: 4, b: 1, mergeLane: 1 });
assert.match(connectorTip(render()), /Exit lanes 3–4 of 4.*Merge lanes 1–2 of 5/);
Object.assign(state, { changeA: 2, exitLane: 6 });
assert.match(connectorTip(render()), /Exit lanes 5–6 of 6.*Merge lanes 1–2 of 5/);
Object.assign(state, { a: 1, countA: 1, changeA: 1, exitLane: 2, connectorLanes: 1 });
assert.match(connectorTip(render()), /Exit from lane 2 of 2/);
Object.assign(state, { connectorLanes: 2, exitLane: 0 });
Object.assign(state, { a: 1, countA: 2, b: 4, countB: 4, alongA: false, alongB: false,
    changeA: 0, changeB: 0, firstLaneA: 1, firstLaneB: 3 });
assert.match(connectorTip(render()), /A uses lanes 1–2 of 2.*B uses lanes 3–4 of 4/);
Object.assign(state, { pickingSource: true, a: 4, countA: 4, b: 0, firstLaneA: 0 });
assert.match(connectorTip(render()), /^B uses lane 4 of 4/);
state = single;
state.mergeLane = 0;
assert.match(text(render()), /3 → 2.*Two-Lane Highway.*3 → 4.*Four-Lane Highway/);
enter("Entry grade", "2.13");
enter("Bend", "-17,5");
assert.equal(input("To lane"), undefined);
enter("Entry grade", "1.2.3");
enter("Entry grade", "Infinity");
enter("Entry grade", "12", "Escape");
enter("Entry grade", "-.2", "Return");
enter("Entry grade", "-.3", "Esc");
expect("set-grade:2.13", "set-bend:-17.5", "set-grade:-.2");
gameKey("Entry grade", "2", true);
gameKey("Entry grade", "4", false);
gameKey("Bend", "8.75", true, true);
expect("set-grade:2", "set-bend:8.75");
// The game holds a key until an editor acknowledges it. Enter on an
// unfinished decimal keeps focus and renews the token exactly once.
{
    const p = input("Entry grade").props;
    const element = { value: "-", select() {}, blur() { p.onBlur({ currentTarget: element }); } };
    const e = { currentTarget: element };
    p.onFocus(e);
    p.onInput(e);
    state.editKey = edits[0];
    render();
    render();
    assert.equal(edits.length, 2);
    assert.ok(edits[1] > edits[0]);
    element.value = "-1.75";
    p.onInput(e);
    render();
    expect();
    state.editKey = edits[1];
    render();
    render();
    assert.deepEqual(edits.splice(0), [state.editKey - 1, state.editKey, -state.editKey]);
    expect("set-grade:-1.75");
    state.editKey = 0;
}
liveEdit("Entry grade", "2,17", null, "set-grade:2.17", []);
liveEdit("Entry grade", "-3.25", "Escape", "set-grade:-3.25", ["set-grade:1.2"]);
liveEdit("Bend", "0.5", "Enter", "set-bend:0.5", []);
liveEdit("Bend", "5.2", null, "set-bend:5.2", ["set-bend:0"], "5.2.3");
drag("Entry grade", 50, 75);
expect("set-grade:0", "set-grade:5");
assert.equal(input("Elevation step"), undefined);
click(render(), "Automatic grade");
expect("gradeAuto");
state.autoGrade = true;
assert.equal(button(render(), "Automatic grade").props["aria-pressed"], true);
liveEdit("Entry grade", "4", "Escape", "set-grade:4", ["gradeAuto"]);
state.autoGrade = false;
click(render(), "Height m");
state.byHeight = true;
assert.match(text(render()), /Grade % Height m Elevation step m Midpoint rise/);
enter("Midpoint rise", "−3.15");
expect("byHeight", "set-rise:-3.15");
state.advanced = true;
click(render(), "Reset tool settings");
expect("settingsDefaults");
Object.assign(state, { maxRoad: 6, maxRail: 1.5, limitRoads: true, limitRail: true });
assert.equal(button(render(), "Enable grade limits").props["aria-checked"], false);
assert.equal(cls(button(render(), "Enable grade limits"), "noodle-icon-check").length, 0);
assert.equal(button(render(), "Rail grade limit").props["aria-disabled"], true);
click(render(), "Enable grade limits");
expect("gradeLimits");
state.gradeLimits = true;
assert.equal(cls(button(render(), "Enable grade limits"), "noodle-icon-check").length, 1);
enter("Roads", "4.5");
enter("Rail", "1.25");
click(render(), "Rail grade limit");
click(render(), "Reset grade limits");
expect("set-maxRoad:4.5", "set-maxRail:1.25", "limitRail", "gradeDefaults");
click(render(), "Road profile");
expect("profiles");
state.profiles = true;
assert.equal(cls(render(), "noodle-profile-panel").length, 0, "Settings retain the normal panel style");
const hover = (plot, clientX) => cls(render(), "noodle-grid")[plot].props.onMouseMove({
    currentTarget: { getBoundingClientRect: () => ({ left: 50, width: 280 }) }, clientX });
state.advanced = false;
assert.equal(cls(render(), "noodle-profile-panel").length, 1);
assert.equal(cls(render(), "noodle-profile-divider").length, 2);
assert.equal(cls(render(), "noodle-segment").length, 192);
{
    const original = state;
    state = { ...state, corners: [36, 88], curvature: state.curvature.map(k => k * .00001) };
    assert.match(text(render()), /2 corners/);
    assert.equal(cls(render(), "noodle-turn-mark").length, 2);
    const curvatureTrace = () => cls(cls(render(), "noodle-curvature")[0], "noodle-segment");
    const flat = () => curvatureTrace().every(s => s.props.style.transform === "rotate(0deg)");
    assert.equal(curvatureTrace().length, 64);
    assert.ok(flat(), "Show corner ticks without drawing noise on the straight sections");
    state = { ...state, corners: [], curvature: original.curvature.map(k => k * .00055) };
    assert.match(text(render()), /Straight/);
    assert.ok(flat(), "A straight road must have a flat curvature trace");
    state = { ...state, curvature: original.curvature.map(k => k * .002) };
    assert.ok(!flat(), "A gradual curve above the comb threshold stays visible");
    state = original;
}
Object.assign(state, {gradeStation:104, exceedsGrade:true, steepest:6.78});
assert.equal(cls(render(), "noodle-limit-mark").length, 1);
assert.equal(cls(render(), "noodle-limit-line").length, 2);
assert.equal(text(cls(render(), "noodle-grade-limit")[0]), "Peak 6.78% · Limit 6%");
Object.assign(state, {exceedsGrade:false, gradeStation:-1});
assert.equal(text(cls(render(), "noodle-grade-limit")[0]), "Limit 6%");
assert.equal(button(render(), "Anarchy"), undefined);
click(render(), "Curvature comb");
expect("comb");
hover(0, 120);
hover(0, 121);
assert.match(text(render()), /102 m.*Grade.*%.*Right · R 100 m.*53.9 m from A/);
assert.deepEqual(cls(render(), "noodle-probe").map(n => n.props.style.left), ["79.5rem", "79.5rem", "79.5rem"]);
hover(1, 260);
hover(0, 0);
hover(1, 500);
cls(render(), "noodle-profiles")[0].props.onMouseLeave();
assert.deepEqual(samples, [16, 48, 0, 64, -1]);
{
    const previous = state;
    state = { ...previous, loop: true, length: 200, gradeLimits: false,
        curvature: [0, .01, .01, .01, 0], elevation: [99, 99.5, 105, 99.5, 99],
        distances: [0, 15, 95, 190, 200], grades: [0, 7.3, 0, -4.2, 0] };
    const profile = () => cls(render(), "noodle-profiles")[0];
    const heading = () => cls(cls(profile(), "noodle-grade")[0], "noodle-plot-heading")[0];
    const ends = () => cls(heading(), "noodle-extreme");
    const reading = () => text(cls(heading(), "noodle-grade-value")[0]);
    assert.match(text(heading()), /^Grade\s+Min\s+-4\.2%\s+Max\s+\+7\.3%$/);
    assert.equal(cls(profile(), "noodle-grade-limit").length, 0);
    assert.equal(cls(render(), "noodle-profile-summary").length, 0);
    ends()[0].props.onMouseEnter();
    assert.equal(reading(), "-4.2%");
    assert.match(text(profile()), /190 m from A/);
    assert.deepEqual(cls(profile(), "noodle-probe").map(n => n.props.style.left), Array(3).fill("303.5rem"));
    ends()[0].props.onMouseLeave();
    ends()[1].props.onMouseEnter();
    assert.equal(reading(), "+7.3%");
    assert.match(text(profile()), /15 m from A/);
    assert.equal(cls(profile(), "noodle-probe")[0].props.style.left, "23.5rem");
    ends()[1].props.onMouseLeave();
    hover(1, 71); // 15 metres into the 200 m route on a 280 px graph.
    assert.equal(reading(), "+7.3%");
    assert.match(text(profile()), /15 m from A/);
    profile().props.onMouseLeave();
    assert.deepEqual(samples.slice(-6), [3, -1, 1, -1, 1, -1]);
    hover(2, 316);
    assert.equal(reading(), "-4.2%");
    hover(0, 183);
    assert.equal(reading(), "0%");
    cls(profile(), "noodle-grid")[0].props.onMouseLeave();
    assert.equal(cls(heading(), "noodle-inspecting").length, 0);
    assert.equal(reading(), "");
    assert.equal(ends()[0].props["aria-label"], "Minimum grade -4.2% at 190 m from A");
    ends()[0].props.onFocus();
    assert.equal(reading(), "-4.2%");
    ends()[0].props.onBlur();
    assert.deepEqual(samples.slice(-5), [3, 2, -1, 3, -1]);
    state.grades = [-1, -2, -3, -4, -2];
    assert.match(text(profile()), /Min\s+-4%\s+Max\s+-1%/);
    state.grades = [3, 2, 1, 2, 3];
    assert.match(text(profile()), /Min\s+\+1%\s+Max\s+\+3%/);
    state.grades.fill(0);
    assert.match(text(profile()), /Min\s+0%\s+Max\s+0%/);
    state = previous;
}
Object.assign(state, { loop: true, over: true, byHeight: false, radius: 65, clearance: 12,
    minimumRadius: 4, firstPass: 40, secondPass: 160, canBuild: true, status: "Ready", advanced: true, spiral: 39 });
const loop = render();
state.autoRadius = true;
assert.doesNotMatch(text(loop), /U-turn|switchback|385 m/);
assert.equal(cls(loop, "noodle-pass").length, 4);
assert.equal(cls(loop, "noodle-upper").length, 2);
assert.match(text(loop), /Return above entry/);
enter("Clearance", "14.75");
click(loop, "Under");
state.over = false;
assert.match(text(render()), /Entry above return/);
assert.ok(input("Exit grade"));
assert.ok(input("Elevation step"));
click(render(), "Over");
expect("set-clearance:14.75", "under", "over");
state.over = true;
liveEdit("Loop radius", "387.5", "Escape", "set-radius:387.5", ["autoRadius"]);
state.autoRadius = false;
assert.equal(input("Loop radius").props.value, "65");
assert.equal(cls(loop, "noodle-grid").length, 3);
assert.doesNotMatch(text(loop), /Ready|150 m/);
assert.doesNotMatch(text(loop), /End rise|Cost|Length/);
enter("Loop radius", "605.125");
click(loop, "Auto");
click(loop, "Build");
click(loop, "Allow slide");
expect("set-radius:605.125", "autoRadius", "build", "slide");
Object.assign(state, {slide:true, shiftA:35, shiftB:62.5, slideSpan:60, slideTarget:157.5});
assert.match(text(render()), /A moved 35 m B moved 62.5 m/);
Object.assign(state, {shiftA:0, shiftB:0, slideSpan:240});
assert.match(text(render()), /No slide needed/);
state.slideSpan = 30;
assert.match(text(render()), /Neither end/);
state.holdingPicks = true;
assert.match(text(render()), /Original ends kept/);
Object.assign(state, {slide:false, holdingPicks:false});
Object.assign(state, {alongA:false, alongB:false});
enter("Lane at A", "1");
enter("Lane at B", "2");
expect("set-a:1", "set-b:2");
Object.assign(state, {alongA:true, alongB:true});
state.minimumRadius = 4.93;
state.angle = 2;
assert.match(text(render()), /Clearance/);
state.routingNote = "Some trees or other upgrades may be lost.";
state.centreMoved = true;
click(render(), "Recenter loop");
expect("centreAuto");
Object.assign(state, {exceedsGrade: true, limitRoads: true, maxRoad: 4.5});
click(render(), "Fit to 4.5%");
expect("fitGrade");
Object.assign(state, {exceedsGrade: false, maxRoad: 6});
state.centreMoved = false;
assert.doesNotMatch(text(render()), /Bend [AB] radius/);
Object.assign(state, { approachA: 31, approachB: 37, minApproach: 4.01, editedB: true });
liveEdit("Bend A radius", "42.5", "Escape", "set-approachA:42.5", ["approachAAuto"]);
enter("Bend B radius", "0");
click(render(), "Reset bend B");
click(render(), "Increase Bend A radius");
expect("set-approachB:4.01", "approachBAuto", "approachA+");
Object.assign(state, { approachA: 0, approachB: 0, editedB: false });
const limited = render();
assert.equal(button(limited, "Reset"), undefined);
state.canReset = true;
assert.equal(text(cls(render(), "noodle-footer")[0]), "Reset Build");
click(render(), "Switch");
expect("swapEnds");
assert.ok(button(render(), "Undo") && button(render(), "Redo"));
click(render(), "Reset");
expect("resetValues");
state.dragging = true;
assert.equal(button(render(), "Reset"), undefined);
Object.assign(state, {dragging:false, canReset:false});
assert.equal(cls(limited, "noodle-stats").length, 0);
assert.match(button(limited, "Build").props["data-noodle-tip"], /trees/);
assert.match(text(limited), /trees or other upgrades/);
assert.equal(cls(limited, "noodle-review").length, 0);
assert.doesNotMatch(text(limited), /search|Stop|No nearby/i);
drag("Loop radius", 0, -12);
expect("set-radius:4.93");
enter("Loop radius", "0.01");
expect("set-radius:4.93");
state.radius = 4.93;
assert.equal(button(render(), "Decrease Loop radius").props["aria-disabled"], true);
assert.equal(button(limited, "Anarchy"), undefined);
enter("Clearance", "0.5");
expect("set-clearance:0.5");
state.routingNote = "Traffic can get through. The game marks a required turn as unsafe.";
assert.match(button(render(), "Build").props["data-noodle-tip"], /unsafe/);
assert.equal(cls(render(), "noodle-review").length, 0);
click(render(), "Build");
expect("build");
Object.assign(state, { needsReview: true, reviewRevision: 42, routingNote: "Removes 1 extra section." });
assert.equal(button(render(), "Build"), undefined);
assert.match(text(render()), /Removes 1 extra section/);
assert.equal(cls(render(), "noodle-review").length, 1);
click(render(), "Confirm changes");
expect("confirm-42");

state = { active: true, mode: 1, picked: true, right: true, splitLanes: 1, outbound: 5, inbound: 0,
    rampChange: 2, rampLimit: 5, laneAction: -1, commonLanes: 5, throughLanes: 4,
    firstRoad: 4, secondRoad: 1, grade: 0, gap: 0, taper: 72, run: 76, rise: 0, practice: true };
state.picked = false;
state.snap = true;
assert.equal(button(render(), "Snap").props["aria-pressed"], true);
click(render(), "Snap");
expect("snap");
state.snap = false;
assert.equal(button(render(), "Snap").props["aria-pressed"], false);
state.picked = true;
const split = render();
assert.ok(cls(split, "noodle-icon-rotate").length);
const roadGap = tree => cls(tree, "noodle-field").find(n => n.props["data-noodle-title"] === "Road gap");
assert.ok(button(roadGap(split), "Tangent"));
assert.equal(cls(roadGap(split), "noodle-icon-gap").length, 1);
enter("Branch angle", "16.5");
click(render(), "Increase Branch angle");
expect("set-rampAngle:16.5", "rampAngle+");
assert.match(text(render()), /Main road lanes 5 → 4/);
assert.ok(input("Ramp lanes"));
assert.ok(button(render(), "Add 1"));
click(split, "On-ramp");
state.onRamp = true;
assert.deepEqual(cls(render(), "noodle-road-link").map(n => n.props["aria-label"]), ["Change Ramp road", "Change Main road"]);
assert.match(text(render()), /Main road lanes 4 → 5/);
enter("Ramp lanes", "2");
click(render(), "Off-ramp");
expect("entry", "set-lanes:2", "exit");
state.onRamp = false;
state.firstChoice = 4;
state.secondChoice = 1;
liveEdit("Ramp lanes", "2", "Escape", "set-lanes:2", ["set-lanes:1", "set-firstRoad:4", "set-secondRoad:1"]);
assert.match(text(split), /Off-ramp.*Ramp.*One-Lane Highway.*Main road.*Four-Lane Highway.*Ramp lanes.*Main road lanes 5 → 4/);
assert.doesNotMatch(text(split), /40 m|Forward reach|Side reach|After the run|one-way highway/i);
for (const label of ["Auto", "Add 1", "Keep", "Remove 1"]) click(split, label);
expect("ramp-auto", "ramp-add", "ramp-keep", "ramp-remove");
{
    // Auto can widen or share instead of dropping a lane. Its resolution
    // depends on the available road variants in the current city.
    const saved = state;
    state = { ...state, outbound: 3, laneAction: 1, commonLanes: 4, throughLanes: 3, rampLimit: 1 };
    assert.match(text(render()), /Main road lanes 4 → 3/);
    assert.equal(button(render(), "Increase Ramp lanes").props["aria-disabled"], true);
    enter("Ramp lanes", "2");
    expect();
    for (const [role, expected] of [["Main road", [4]], ["Ramp road", [1, 6, 7]]]) {
        click(render(), "Change " + role);
        const picker = cls(render(), "noodle-picker")[0];
        assert.deepEqual(networkIds(picker).sort(), expected);
        click(picker, "Close");
    }
    Object.assign(state, { laneAction: 0, commonLanes: 3, firstRoad: 3 });
    assert.match(text(render()), /Main road lanes 3 → 3/);
    state = saved;
}
state.splitLanes = 2;
assert.ok(button(render(), "Add 2"));
assert.ok(button(render(), "Remove 2"));
state.splitLanes = 1;
state.markers = { count: 3, angle: -37.5, icons: ["taper", "gap", "run", "stale"], hot: [true, false, false, false],
    x: [2111, 2500, 4200, 0], y: [4100, 6000, 6100, 0] };
const pins = cls(render(), "noodle-pin");
assert.equal(pins.length, 3);
assert.equal(pins[0].props.style.left, "21.11vw");
assert.equal(pins[0].props.style.top, "41vh");
assert.ok(pins[0].props.className.includes("noodle-hot"));
assert.equal(cls(pins[1], "noodle-icon-gap").length, 1);
for (const pin of pins) assert.equal(cls(pin, "noodle-icon")[0].props.style.transform, "rotate(-37.5deg)");
for (const glyph of ["a", "b", "center", "center-a", "center-b", "corner", "radius", "level", "mergeLength"]) {
    state.markers = { count: 1, icons: [glyph], hot: [false], x: [5000], y: [5000] };
    const pin = cls(render(), "noodle-pin-" + glyph)[0];
    assert.equal(cls(pin, "noodle-icon-" + glyph).length, 1, glyph);
    assert.equal(cls(pin, "noodle-icon")[0].props.style.transform, undefined);
}
delete state.markers;
assert.equal(button(split, "Decrease Road gap").props["aria-disabled"], true);
withEditClock(preview => {
    state.gap = 9;
    typeThenSlide("Road gap", "Road gap", "3", 5, 0, ["set-gap:3", "set-gap:0"], 0, preview);
    typeThenSlide("Road gap", "Road gap", "2.75", 0, 0, ["set-gap:0"], 0);
    typeThenSlide("Taper length", "Road gap", "63", 5, 10, ["set-taper:63", "set-gap:3", "set-gap:6"], 6);
    typeThenSlide("Road gap", "Road gap", "-", 10, 0, ["set-gap:6", "set-gap:0"], 0);
});
enter("Ramp lanes", "2");
enter("Road gap", "0.25");
enter("Taper length", "37");
enter("Straight run", "105");
expect("set-lanes:2", "set-gap:0.25", "set-taper:37", "set-run:105");
state.canFollow = true;
click(render(), "Follow");
state.followRamp = state.placing = true;
assert.match(text(render()), /Pick B farther/);
state.placing = false;
assert.ok(button(render(), "Reselect B"));
assert.doesNotMatch(text(render()), /Straight run|Branch angle/);
click(render(), "Match");
state.followHeight = true;
assert.doesNotMatch(text(render()), /Ramp grade|End rise/);
click(render(), "Grade %");
state.followHeight = false;
enter("Ramp grade", "4");
enter("Road gap", "0.5");
click(render(), "Straight");
expect("followRoad", "followHeight", "byGrade", "set-grade:4", "set-gap:0.5", "freeRamp");
state.followRamp = state.canFollow = false;
state.gapFloor = -12;
state.tangentGap = -4;
enter("Road gap", "-3.85");
click(render(), "Tangent");
expect("set-gap:-3.85", "tangentRamp");
state.gapFloor = 0;
click(render(), "Change Ramp road");
assert.ok(cls(render(), "noodle-picker").length);
assert.doesNotMatch(text(cls(render(), "noodle-picker")[0]), /Track/);
click(cls(render(), "noodle-picker")[0], "Close");
const savedRamp = state;
for (const kind of ["road", "rail", "path"]) {
    state = { ...savedRamp, mode: 0, a: 1, b: 1, countA: 1, countB: 1, backA: 1, backB: 1,
        connectorLanes: 1, alongA: true, alongB: true, path: kind === "path",
        rail: kind === "rail", canReverseA: true, canReverseB: true, reversedB: true, bend: 0 };
    assert.equal(button(render(), "Flip A").props["aria-pressed"], false);
    assert.equal(button(render(), "Flip B").props["aria-pressed"], true);
    if (kind !== "road") assert.doesNotMatch(text(render()), /Main road lanes/);
    click(render(), "Flip A");
    click(render(), "Flip B");
    expect("reverseA", "reverseB");
    state.canReverseA = false;
    assert.equal(button(render(), "Flip A"), undefined);
    state.straight = true;
    assert.equal(button(render(), "Flip B"), undefined);
}
state = savedRamp;
for (const mode of [1, 2, 5, 6, 7, 8]) {
    state = { ...savedRamp, mode, picked: false, placing: false, smoothing: 160, bend: 0, bearing: 0, across: 0,
        length: 175, outbound: 3, inbound: 1, path: false, rail: false };
    assert.equal(cls(render(), "noodle-actions").length, 0, "No empty footer in mode " + mode);
    if (mode <= 2) {
        assert.match(prompts()[0], mode === 1 ? /point.*branch/ : /open end.*split/);
        continue;
    }
    assert.deepEqual(prompts(), []);
    assert.deepEqual(pendingPoints(), ["A"]);
    state.picked = state.placing = true;
    assert.deepEqual(pendingPoints(), ["B"]);
    checkReselect(["A"]);
    assert.equal(cls(render(), "noodle-actions").length, 0);
    state.placing = false;
    assert.deepEqual(pendingPoints(), []);
    assert.equal(points(), mode === 6 ? "A 4 lanes across B" : mode === 7 ? "A Switch B" : "A 175 m B");
    if (mode === 7) { click(render(), "Switch"); expect("flipSlope"); }
    checkReselect(["A", "B"]);
    state.repick = 2;
    assert.deepEqual(pendingPoints(), ["B"]);
    assert.match(points(), mode === 6 ? /new open end for B/ : /new node for B/);
    checkReselect(["A", "B"]);
}
for (const [mode, label] of [[1, "Branch path"], [2, "First path"], [2, "Second path"], [6, "Merged path"]]) {
    state = { ...savedRamp, mode, path: true, firstRoad: 14, secondRoad: 15, placing: false, bearing: 0, across: 0 };
    assert.doesNotMatch(text(render()), /Main road lanes|Ramp lanes|Tangent|outbound|inbound/);
    click(render(), "Change " + label);
    menu = cls(render(), "noodle-picker")[0];
    assert.equal(networkOptions(menu).length, 2);
    assert.match(text(menu), /Pavement Path.*Gravel Path/);
    click(menu, "Close");
}
state = { ...savedRamp, rail: true, trackKind: 1, splitMainTrack: 10, firstRoad: 9, secondRoad: 11, outbound: 1, inbound: 1 };
click(render(), "Split");
expect("ramp-remove");
assert.match(text(render()), /Branch off.*Join.*One-Way Train Track.*Track gap/);
assert.doesNotMatch(text(render()), /Main road lanes|Ramp lanes|Main road|Add 1|Remove 1|Tangent/);
click(render(), "Change Branch track");
menu = cls(render(), "noodle-picker")[0];
assert.equal(networkOptions(menu).length, 3);
assert.match(text(menu), /One-Way Train Track/);
assert.doesNotMatch(text(menu), /Highway|Subway|Tram/);
click(menu, "Close");
Object.assign(state, { mode: 2, firstRoad: 11 });
click(render(), "Change Outbound track");
assert.equal(networkOptions(render()).length, 1);
click(cls(render(), "noodle-picker")[0], "Close");
Object.assign(state, { mode: 6, firstRoad: 9, bearing: 0, across: 0, placing: false });
click(render(), "Change Two-way track");
menu = cls(render(), "noodle-picker")[0];
assert.equal(networkOptions(menu).length, 2);
assert.match(text(menu), /Double Train Track.*Two-Way Train Track/);
assert.match(button(menu, "Auto").props["data-noodle-tip"], /combined running lines/);
roadData.counts[9] = roadData.back[9] = 2;
roadData.trackCounts[9] = 4;
assert.deepEqual(networkIds(render()), [9, 10]);
assert.match(text(cls(render(), "noodle-points")[0]), /4 tracks/);
assert.match(text(cls(render(), "noodle-picker")[0]), /4 tracks · Two-way/);
roadData.trackCounts[9] = 2;
roadData.counts[9] = roadData.back[9] = 1;
networkOptions(menu)[1].props.onClick();
expect("set-firstRoad:10");
state = savedRamp;
state.mode = 2;
state.outbound = state.inbound = 2;
state.firstRoad = state.secondRoad = 2;
state.byHeight = true;
state.bearing = state.across = 0;
function checkForkControls() {
    for (const [label, glyph] of [["Turn", "rotate"], ["Side offset", "offset"]]) {
        const control = cls(render(), "noodle-field").find(n => n.props["data-noodle-title"] === label);
        assert.equal(cls(control, "noodle-icon-" + glyph).length, 1);
        assert.equal(cls(control, "noodle-track").length, 1);
    }
    drag("Side offset", 40, 60);
    enter("Side offset", "-3.25");
    expect("set-across:-6", "set-across:6", "set-across:-3.25");
}
checkForkControls();
enter("Turn", "91");
enter("Turn", "-90");
drag("Turn", 25, 75);
expect("set-bearing:-90", "set-bearing:-45", "set-bearing:45");
assert.match(text(render()), /Outbound.*Inbound.*Median gap.*End rise/);
drag("Median gap", 50, 0);
enter("End rise", "-4");
expect("set-gap:30", "set-gap:0", "set-rise:-4");
{
    const original = state;
    state = { ...original, oneWayDivide: true, commonLanes: 4, splitLanes: 2, rampLimit: 3 };
    assert.match(text(render()), /Left lanes.*Left.*Right.*2 left.*2 right.*Road gap/);
    enter("Left lanes", "3");
    expect("set-lanes:3");
    Object.assign(state, { splitLanes: 3, outbound: 3, inbound: 1, firstRoad: 3, secondRoad: 1 });
    click(render(), "Change Right road");
    assert.ok(networkOptions(render()).every(item => roadData.counts[item.props.key] === 1));
    click(cls(render(), "noodle-picker")[0], "Close");
    state = { ...original, mode: 6, placing: false, oneWayMerge: true, outbound: 4, inbound: 0, firstRoad: 4 };
    assert.match(text(render()), /4 lanes.*Merged road.*Merged length/);
    click(render(), "Change Merged road");
    assert.match(button(cls(render(), "noodle-picker")[0], "Auto").props["data-noodle-tip"], /Add the lane counts/);
    assert.ok(networkOptions(render()).some(item => item.props.key === 8));
    click(cls(render(), "noodle-picker")[0], "Close");
    state = original;
}
state.mode = 6;
state.firstRoad = 5;
state.bearing = state.across = 0;
state.placing = true;
assert.doesNotMatch(text(render()), /First road|Second road|No selection/);
assert.equal(button(render(), "Build"), undefined);
state.placing = false;
assert.match(text(render()), /Two-way road.*Oak Avenue/);
checkForkControls();
enter("Turn", "-7.5");
assert.equal(cls(render(), "noodle-icon-mergeLength").length, 1);
enter("Merge length", "168");
enter("Two-way length", "90");
expect("set-bearing:-7.5", "set-taper:168", "set-run:90");
click(render(), "Change Two-way road");
assert.match(button(cls(render(), "noodle-picker")[0], "Auto").props["data-noodle-tip"], /in each direction/);
assert.equal(networkOptions(render()).length, 1);
click(cls(render(), "noodle-picker")[0], "Close");
state.mode = 5;
state.changeNodes = true;
state.smoothing = 160;
state.bend = 0;
state.affectedNodes = 6;
assert.doesNotMatch(text(render()), /Align lanes/);
assert.doesNotMatch(text(render()), /Adjust branches/);
state.hasFork = state.alignForks = true;
assert.match(text(render()), /Nodes Keep Change Smooth slope Yes No Adjust branches Yes No/);
const branchChoice = () => cls(render(), "noodle-choice").find(el => text(el).includes("Adjust branches"));
assert.equal(button(branchChoice(), "Yes").props["aria-pressed"], true);
click(branchChoice(), "No");
state.alignForks = false;
click(branchChoice(), "Yes");
expect("fork-preserve", "fork-align");
state.hasFork = false;
assert.match(text(render()), /Nodes Keep Change Smooth slope Yes No/);
assert.equal(button(render(), "Change").props["aria-pressed"], true);
click(render(), "Keep");
click(render(), "No");
expect("nodes-keep", "preserve");
state.mixedWidths = true;
assert.match(text(render()), /Align lanes Keep Left Center Right/);
click(cls(render(), "noodle-network")[0], "Right");
expect("set-alignment:3");
state.mixedWidths = false;
assert.doesNotMatch(text(render()), /Start node|End node|interior nodes/);
click(cls(render(), "noodle-network")[0], "Yes");
state.advanced = true;
click(render(), "Bloss");
enter("Bend", "12.5");
enter("Smoothing length", "112.5");
drag("Smoothing length", 0, -10);
expect("even", "g3", "set-bend:12.5", "set-smoothing:112.5", "set-smoothing:0");
enter("Refit", "75");
expect("set-refit:75");
drag("Refit", 15.8, 87.2);
expect("set-refit:16", "set-refit:87");
assert.equal(button(cls(render(), "noodle-editor")[0], "Parallel"), undefined);
assert.equal(button(cls(render(), "noodle-inspector")[0], "Parallel"), undefined);
assert.equal(button(render(), "Parallel copy"), undefined);
state.mode = 4;
state.picked = false;
state.pointCount = 0;
assert.equal(button(cls(render(), "noodle-editor")[0], "Parallel"), undefined);
click(cls(render(), "noodle-tools")[0], "Parallel");
state.mode = 8;
state.changeNodes = false;
assert.doesNotMatch(text(render()), /Smoothing length/);
assert.match(points(), /Pick node A/);
assert.equal(button(render(), "Build"), undefined);
assert.equal(button(render(), "Draw").props["aria-pressed"], false);
assert.equal(button(render(), "Parallel").props["aria-pressed"], true);
for (let mode = 0; mode < 9; mode++) {
    state.mode = mode;
    for (const name of ["Reach","Ramp angle","End transitions","Spiral length","Roads","Rail"])
        assert.ok(input(name), name + " missing in mode " + mode);
    assert.ok(button(render(), "Bloss"));
    assert.ok(button(render(), "Enable grade limits"));
}
state.advanced = false;
state.picked = true;
assert.match(text(render()), /Parallel.*Edge gap/);
assert.match(text(render()), /Nodes Keep Change/);
assert.equal(button(render(), "Keep").props["aria-pressed"], true);
click(render(), "Change");
state.changeNodes = true;
assert.equal(button(render(), "Change").props["aria-pressed"], true);
click(render(), "Keep");
state.changeNodes = false;
state.right = true;
assert.equal(button(render(), "Right").props["aria-pressed"], true);
click(render(), "Left");
state.right = false;
assert.equal(button(render(), "Left").props["aria-pressed"], true);
assert.equal(button(render(), "Right").props["aria-pressed"], false);
state.gapFloor = -12;
enter("Edge gap", "-2.5");
enter("Edge gap", "3.75");
click(render(), "Opposite");
click(render(), "Draw");
expect("parallel", "nodes-slide", "nodes-keep", "left", "set-gap:-2.5", "set-gap:3.75", "copyOpposite", "draw");
click(render(), "Super Node");
Object.assign(state, { mode: 9, picked: false, placing: true, splitNodes: false, selectedNodes: 0 });
assert.match(text(render()), /node to keep/);
click(render(), "Level");
Object.assign(state, { picked: true, placing: false, selectedNodes: 2, canBuild: true });
click(render(), "Combine nodes");
click(render(), "Separate");
Object.assign(state, { splitNodes: true, selectedNodes: 1, selectedArms: 1, mouthGap: 12 });
enter("Gap", "18");
click(render(), "Separate nodes");
expect("supernode", "junctionLevel", "build", "splitNodes", "set-mouthGap:18", "build");
click(render(), "AI");
Object.assign(state,{mode:10,picked:false,strokes:1,brushSize:80});
assert.equal(text(cls(render(), "noodle-title")[0]), "AI");
assert.equal(text(cls(render(), "noodle-section-title")[0]), "Select site");
assert.ok(!button(render(),"Build"));
enter("Brush radius","40");
click(render(),"Undo stroke");
click(render(),"Clear");
click(render(),"Done");
expect("site","set-brushSize:40","undoStroke","clearSite","collapse");
state.advanced = true;
for (const [mode, label] of [[5, "Apply smoothing"], [7, "Apply slope"]]) {
    Object.assign(state, {mode, picked:false, canUndo:true, canRedo:true});
    const switches = cls(render(), "noodle-switches")[0];
    for (const action of ["Undo", "Redo"]) {
        assert.ok(button(switches, action));
        assert.equal(text(button(switches, action)).trim(), "");
    }
    click(render(), "Undo");
    click(render(), "Redo");
    expect("undoMove", "redoMove");
    for (const message of ["Undo: Slope change", "Redo: Curve smoothing"]) {
        state.historyNotice = message;
        assert.equal(text(cls(render(), "noodle-tooltip")[0]).trim(), message);
    }
    state.historyNotice = "";
    assert.doesNotMatch(text(render()), /Redo: Curve smoothing/);
    Object.assign(state, {picked:true, placing:false, canBuild:false, status:"Choose a shorter stretch to edit.",
        buildShortcut:"Enter", undoShortcut:"Ctrl + Z", redoShortcut:"Ctrl + Shift + Z"});
    for (const [name, keys] of [[label, ["↵"]], ["Undo", ["Ctrl", "Z"]], ["Redo", ["Ctrl", "Shift", "Z"]]]) {
        const panel = render(), target = button(panel, name);
        panel.props.onMouseOver({ target: {getAttribute: key => target.props[key],
            getBoundingClientRect: () => ({top: 70, left: 65, right: 100})} });
        const tip = cls(render(), "noodle-tooltip")[0];
        assert.deepEqual(cls(cls(tip, "noodle-tooltip-title")[0], "noodle-key").map(text), keys);
        if (name === label) assert.equal(tip.children.at(-1), state.status);
        panel.props.onMouseLeave();
    }
    state.status = "";
    Object.assign(state, {picked:true, placing:false, canBuild:true});
    state.canReset = true;
    assert.equal(text(cls(render(), "noodle-footer")[0]), "Reset " + label);
    click(render(), "Reset");
    expect("resetValues");
    state.canReset = false;
    click(render(), label);
    expect("build");
    state.moveBusy = true;
    assert.ok(button(render(), "Undo").props["aria-disabled"]);
    state.moveBusy = false;
}
state.markers = { count: 0, gradeCount: 1, gradeX: [3300], gradeY: [4560], before: [-1.25], after: [3.5] };
const gradeLabel = cls(render(), "noodle-section-grade")[0];
assert.equal(gradeLabel.props["aria-label"], "Before -1.25%, after +3.5%");
assert.equal(gradeLabel.props.style.left, "33vw");
delete state.markers;
state.mode = 3;
Object.assign(state, {picked:false, canUndo:true, canRedo:true});
Object.assign(state, {historyReview:-1, reviewRevision:23, canBuild:true, needsReview:true, routingNote:"Existing tree"});
assert.match(text(render()), /Existing tree/);
listeners.get("keydown")({ key: "Escape", preventDefault() {} });
expect();
click(render(), "Confirm undo");
state.historyReview = 1;
click(render(), "Confirm redo");
click(render(), "Cancel");
expect("confirm-23", "confirm-23", "cancelHistory");
Object.assign(state, {historyReview:0, needsReview:false, routingNote:""});
click(render(), "Undo");
click(render(), "Redo");
expect("undoMove", "redoMove");
Object.assign(state, {picked:true, placing:false, canBuild:true});
assert.equal(button(render(), "Build"), undefined);
listeners.get("keydown")({ key: "Escape", preventDefault() {} });
expect();
click(render(), "Apply move");
expect("build");
Object.assign(state, {selectedNodes:3, placing:true, canRetune:true, spread:true});
for (const label of ["Move", "Add", "Remove", "Slide"]) {
    click(cls(render(), "noodle-node-tools")[0], label);
    expect("node-" + label.toLowerCase());
}
assert.match(text(render()), /3 nodes selected/);
click(render(), "Undo");
click(render(), "Redo");
click(render(), "Selection");
expect("undoMove","redoMove","single");
Object.assign(state, {placing:false, adjusting:true});
assert.ok(button(render(), "Undo").props["aria-disabled"]);
click(render(), "Apply stiffness");
click(render(), "Cancel");
expect("build","discardMove");
Object.assign(state, {selectedNodes:1, adjusting:false});
state.reach = 100;
state.spread = true;
state.stiffness = 45;
state.canMark = true;
enter("Stiffness", "82.5");
click(render(), "Sharp");
click(render(), "Whole road");
click(render(), "Elastic");
expect("set-stiffness:82.5", "corner", "whole", "spread");
enter("Reach", "135");
click(render(), "One node");
expect("set-reach:135", "single");
state.along = 15;
state.across = -8;
state.height = 2;
state.moveElevation = 118.375;
assert.match(text(render()), /Height change 118.38 m/);
click(render(), "Pick height");
expect("pickHeight");
state.pickingHeight = true;
assert.equal(button(render(), "Pick height").props["aria-pressed"], true);
click(render(), "Pick height");
expect("pickHeight");
state.pickingHeight = false;
enter("Along road", "192.8");
enter("Side offset", "11.125");
enter("Height change", "-0.25");
expect("set-along:192.8", "set-across:11.125", "set-height:-0.25");
state = { active: true, mode: 4, drawRoad: 2, drawChoice: 0, pointCount: 0, picked: false, review: false, placing: true,
    snap: true, autoGrade: true, height: 0, rise: 0, grade: 0, practice: true };
assert.match(text(render()), /Road, track or path.*Two-Lane Highway/);
const intersections = () => button(render(), "Create intersections");
assert.equal(intersections().props.role, "checkbox");
assert.equal(intersections().props["aria-checked"], true);
const tickMark = cls(intersections(), "noodle-icon-check")[0];
assert.match(tickMark.props.style.backgroundImage, /\/check\.svg/);
assert.equal(tickMark.props["aria-hidden"], true);
assert.match(intersections().props["data-noodle-tip"], /same height.*bridges.*tunnels.*open end/);
click(render(), "Create intersections");
state.intersections = false;
assert.equal(intersections().props["aria-checked"], false);
assert.equal(cls(intersections(), "noodle-icon-check").length, 0);
click(render(), "Create intersections");
state.intersections = true;
expect("intersections-off", "intersections-on");
state.rail = true;
assert.match(intersections().props["data-noodle-tip"], /track.*junction/);
state.rail = false;
assert.doesNotMatch(text(render()), /points|Back|Clear|Reset/);
assert.equal(button(render(), "Build").props["aria-disabled"], true);
listeners.get("keydown")({ key: "Return" });
expect();
assert.equal(button(render(), "Finish"), undefined);
click(render(), "Change Road, track or path");
click(render(), "Paths");
menu = cls(render(), "noodle-picker")[0];
assert.equal(networkOptions(menu).length, 2);
assert.match(text(menu), /Pavement Path Path · 8 m wide/);
networkOptions(menu)[0].props.onClick();
expect("set-drawRoad:14");
click(render(), "Change Road, track or path");
click(render(), "Tracks");
menu = cls(render(), "noodle-picker")[0];
assert.equal(networkOptions(menu).length, 5);
assert.match(text(menu), /Double Train Track Double · Two-way · 12 m wide/);
assert.match(text(menu), /Two-Way Train Track Single · Two-way · 8 m wide/);
assert.doesNotMatch(text(menu), /Oak Avenue|One-Lane Highway/);
input("Search roads, tracks and paths").props.onInput({ currentTarget: { value: "metro" } });
assert.equal(networkOptions(render()).length, 1);
networkOptions(render())[0].props.onClick();
expect("set-drawRoad:13");
click(render(), "Change Road, track or path");
click(render(), "Highways");
input("Search roads, tracks and paths").props.onInput({ currentTarget: { value: "builder" } });
networkOptions(render())[0].props.onClick();
expect("set-drawRoad:6");
assert.equal(button(render(), "Follow terrain").props["aria-pressed"], true);
assert.equal(input("Grade"), undefined);
assert.match(text(render()), /Follow terrain Grade % Height m Elevation step m Next elevation/);
enter("Elevation step", "0.375");
click(render(), "Increase Elevation step");
click(render(), "Decrease Elevation step");
click(render(), "Angles");
enter("Next elevation", "3.75");
expect("set-step:0.375", "step+", "step-", "snapAxis", "set-height:3.75");
state.canClose = true;
state.pointCount = 4;
state.status = "Checking road…";
assert.equal(cls(render(), "noodle-move-note").length, 0);
state.status = "The game blocked this section.";
assert.deepEqual(cls(render(), "noodle-move-note").map(text), [state.status]);
state.canBuild = true;
assert.equal(cls(render(), "noodle-move-note").length, 0);
state.status = "";
state.canBuild = false;
click(render(), "Join ends");
expect("closeRoad");
state.canClose = false;
state.picked = true;
state.autoGrade = false;
render();
let prevented = 0;
const finishDraft = (options = {}) => listeners.get("keydown")({ key: "Return", preventDefault() { prevented++; }, ...options });
finishDraft({ target: { tagName: "INPUT" } });
finishDraft({ target: { tagName: "BUTTON" } });
finishDraft({ repeat: true });
finishDraft({ isComposing: true });
finishDraft({ key: "Escape", target: { tagName: "INPUT" } });
finishDraft({ key: "Escape", repeat: true });
finishDraft({ defaultPrevented: true });
expect();
// The configurable Unity action owns Build. Cohtml must not also pause Draw.
finishDraft();
expect();
assert.equal(prevented, 0);
click(render(), "About Noodle");
render();
finishDraft();
expect();
click(render(), "Close About");
click(render(), "Snap");
click(render(), "Reverse");
state.advanced = true;
click(render(), "Bloss");
enter("Start elevation", "3.25");
enter("Grade", "-1.25");
assert.equal(button(render(), "Build").props["aria-disabled"], true);
state.canBuild = true;
state.routingNote = "Nearby buildings may need a new road connection.";
assert.match(text(render()), /Nearby buildings/);
assert.doesNotMatch(button(render(), "Build").props.className, /noodle-review/);
click(render(), "Build");
state.needsReview = false;
state.routingNote = "";
expect("snap", "reverse", "g3", "set-height:3.25", "set-grade:-1.25", "buildDraw");
Object.assign(state, { review: true, placing: false, canBuild: true, byHeight: true });
click(render(), "Extend");
finishDraft();
expect("extend");
finishDraft({ key: "Escape", target: { tagName: "BUTTON" } });
expect("collapse");
click(render(), "Build");
expect("build");
state.closed = true;
assert.doesNotMatch(text(render()), /Closed road|points/);
click(render(), "Reopen");
expect("extend");
state.closed = false;
state.tiedEnd = state.tiedStart = true;
assert.match(text(render()), /Matches the road.*Midpoint rise/);
assert.equal(button(render(), "Extend"), undefined);
state.advanced = false;
assert.equal(button(render(), "Examples"), undefined);
click(render(), "Help");
assert.match(text(render()), /Shift-click for a straight section/);
assert.match(text(render()), /Click either end to continue/);
assert.ok(text(render()).includes("Ctrl Shift N"));
assert.match(text(render()), /Remove last point Right-click/);
state.shortcut = "Alt + F8";
assert.ok(text(render()).includes("Alt F8"));
state.shortcut = "";
assert.ok(text(render()).includes("Unassigned") && !text(render()).includes("Ctrl ⇧ N"));
delete state.shortcut;
const examples = cls(render(), "noodle-inspector")[0];
for (const title of ["One-lane ramp", "Balanced ramp", "Lane ends", "Lane begins", "Loop over", "Loop under", "Curved ends", "Bridge", "Off-ramp", "5 → 4 + 1", "Divide", "Move", "Draw", "Road sizes", "Centre", "On-ramp", "Merge parallel", "Merge angled", "Straight entry loop", "Add a lane", "Move together", "Smooth", "Slope up", "Slope down", "Ramp on a bend", "Parallel copy", "Move a group", "Slide road ends"])
    click(examples, title);
expect("visit-ramp", "visit-balance", "visit-ends", "visit-begins", "visit-loop", "visit-under", "visit-curve", "visit-bridge",
    "visit-split", "visit-five", "visit-divide", "visit-move", "visit-draw", "visit-types", "visit-centre", "visit-entry", "visit-merge", "visit-angled", "visit-tangent", "visit-entry-mid", "visit-together", "visit-smooth", "visit-crest", "visit-dip", "visit-bend-exit", "visit-offset", "visit-group", "visit-slide");
state = { active: true, mode: 7, picked: true, placing: false, grade: 2,
    slopeMode: 0, easeIn: 20, easeOut: 20, levelStart: 200, affectedNodes: 0, canBuild: true,
    elevation: [10,11,12,13,14], length: 200, rail: true, snap: true, elevationStep: 1.25 };
assert.equal(button(render(), "Free end").props["aria-disabled"], false);
assert.equal(button(render(), "Crest or dip").props["aria-disabled"], false);
assert.equal(button(render(), "Snap").props["aria-pressed"], true);
assert.match(button(render(), "Snap").props["data-noodle-tip"], /crest or dip.*level run.*nearby nodes/);
click(render(), "Snap");
expect("snap");
state.snap = false;
assert.equal(button(render(), "Snap").props["aria-pressed"], false);
assert.match(text(render()), /Nodes Keep Change/);
assert.equal(button(render(), "Keep").props["aria-disabled"], false);
assert.match(text(render()), /Track profile.*2%/);
assert.equal(cls(render(), "noodle-grid").length, 1);
const easeField = label => cls(render(), "noodle-field").find(n => n.props["data-noodle-title"] === label);
const easeSlider = label => cls(easeField(label), "noodle-track")[0];
const easeMetres = label => text(cls(easeField(label), "noodle-secondary")[0]);
const resetEase = label => cls(easeField(label), "noodle-label")[0].props.onDoubleClick();
for (const label of ["Ease in", "Ease out"]) {
    assert.equal(input(label).props.value, "20");
    assert.equal(easeMetres(label), "40 m");
    assert.equal(text(cls(easeField(label), "noodle-unit")[0]), "%");
    assert.equal(cls(easeSlider(label), "noodle-thumb")[0].props.style.left, "20.000%");
    assert.equal(easeSlider(label).props["aria-valuemax"], 80);
    click(render(), "Increase " + label);
    click(render(), "Decrease " + label);
}
expect("easeIn+", "easeIn-", "easeOut+", "easeOut-");
liveEdit("Ease in", "12.5", "Escape", "set-easeIn:12.5", ["set-easeIn:20"]);
liveEdit("Ease out", "32.75", "Escape", "set-easeOut:32.75", ["set-easeOut:20"]);
enter("Ease in", "0");
enter("Ease out", "74.5");
expect("set-easeIn:0", "set-easeOut:74.5");
Object.assign(state, { easeIn: 0, easeOut: 82.5 });
enter("Ease in", "18");
expect();
drag("Ease in", 10, 100);
expect("set-easeIn:10", "set-easeIn:17.5");
resetEase("Ease in");
resetEase("Ease out");
expect("set-easeIn:17.5", "set-easeOut:20");
state.easeOut = 100;
assert.equal(easeSlider("Ease in").props["aria-disabled"], true);
assert.equal(button(render(), "Increase Ease in").props["aria-disabled"], true);
assert.equal(button(render(), "Decrease Ease in").props["aria-disabled"], true);
drag("Ease out", 80, 0);
expect("set-easeOut:80", "set-easeOut:0");
Object.assign(state, { easeIn: 20, easeOut: 20 });
click(render(), "Crest or dip");
Object.assign(state, {slopeMode: 1, changeNodes: true, byHeight:true, rise: 8.75, peak:100, peakMin: .1, peakMax:199.9,
    deck:0, deckLimit:99.9, levelStart: 100, returnLength: 100, outboundGrade: 4.6, returnGrade: -14.32});
assert.equal(easeMetres("Ease in"), "20 m");
assert.equal(button(render(), "Change").props["aria-pressed"], true);
assert.match(easeField("Ease in").props["data-noodle-tip"], /away from A and back into B/);
assert.match(easeField("Ease out").props["data-noodle-tip"], /crest or dip/);
assert.equal(button(render(), "Keep").props["aria-disabled"], true);
assert.match(button(render(), "Keep").props["data-noodle-tip"], /node between A and B/);
click(render(), "Keep");
assert.match(text(render()), /\+4\.6% → -14\.32%/);
enter("Position", "50");
assert.equal(cls(render(), "noodle-icon-level").length, 1);
enter("Level run", "50");
enter("Rise from A", "-10");
click(render(), "Grade %");
state.byHeight = false;
enter("Approach grade", "-3.5");
expect("slope-crest", "set-peak:50", "set-deck:50", "set-rise:-10", "byGrade", "set-grade:-3.5");
Object.assign(state, {affectedNodes: 3, changeNodes: false, autoNodes: true, deck: 50, returnLength: 50, easeOut: 15});
assert.equal(easeMetres("Ease in"), "20 / 10 m");
assert.equal(easeMetres("Ease out"), "15 / 7.5 m");
assert.match(easeField("Ease out").props["data-noodle-tip"], /A side first, then the B side/);
assert.equal(button(render(), "Keep").props["aria-disabled"], false);
assert.equal(button(render(), "Keep").props["aria-pressed"], true);
liveEdit("Position", "72.5", "Escape", "set-peak:72.5", ["set-peak:100", "set-deck:50", "nodes-auto"]);
state.autoNodes = false;
liveEdit("Position", "177.5", "Escape", "set-peak:177.5", ["set-peak:100", "set-deck:50", "nodes-keep"]);
liveEdit("Level run", "46.7", "Escape", "set-deck:46.7", ["set-deck:50", "nodes-keep"]);
drag("Position", 50, 15);
drag("Level run", 50, 75);
expect("set-peak:30.1", "set-deck:74.9");
click(render(), "Change");
state.changeNodes = true;
enter("Position", "79.75");
enter("Level run", "32.15");
click(render(), "Return");
Object.assign(state, {limitHeight:true, heightLimit:10, grade:-3, limited:true, levelStart:52.5});
assert.match(text(render()), /Level after.*52.5 m/);
assert.equal(input("Position"), undefined);
enter("Max drop", "8.75");
click(render(), "Keep");
expect("nodes-slide", "set-peak:79.75", "set-deck:32.15", "limit-on", "set-limit:8.75", "nodes-keep");
click(render(), "Free end");
Object.assign(state, {slopeMode:2, fromEnd:true, byHeight:true, rise:0, outboundGrade:-2.5});
assert.equal(easeMetres("Ease in"), "10.5 m");
assert.match(easeField("Ease in").props["data-noodle-tip"], /away from B/);
assert.match(easeField("Ease out").props["data-noodle-tip"], /into A/);
assert.match(text(render()), /Track profile.*-2\.5%/);
assert.equal(button(render(), "Increase Rise from B").props["data-noodle-title"], "Rise from B");
assert.match(button(render(), "Increase Rise from B").props["data-noodle-tip"], /Raise A/);
const slopeControls = () => cls(render(), "noodle-slope")[0];
assert.equal(button(slopeControls(), "A").props["aria-disabled"], false);
enter("Rise from B", "8.75");
click(slopeControls(), "A");
click(slopeControls(), "B");
click(render(), "Fixed ends");
expect("slope-end", "set-rise:8.75", "hold-a", "hold-b", "slope-between");
audit?.report();
console.log("PASS panel: road filters, balanced groups, live edits, cancellation, held and duplicate keys, text to slider transitions, grade steps, profiles, tooltips, all modes and examples.");
