// The game exposes React and cs2/api directly. No UI bundle or third-party runtime.
const { createElement: h, memo, useState, useEffect, useRef } = window.React;
const { bindValue, trigger, useValue } = window["cs2/api"];
const preview = bindValue("noodle", "preview", "{}");
const catalog = bindValue("noodle", "catalog", "{}");
const editKey = bindValue("noodle", "editKey", 0);
const markers = bindValue("noodle", "markers", "{}");
const iconHost = window.noodlePreviewIcons || "coui://noodle-icons/";
const logo = "logo-small";
const icon = name => h("div", { className: "noodle-icon noodle-icon-" + name,
    "aria-hidden": true, style: { backgroundImage: "url('" + iconHost + name + ".svg')" } });
const named = (name, label) => div("noodle-row noodle-named", icon(name), h("span", null, label));
function iconButton(label, glyph, action, tip, active = false) {
    return button(icon(glyph), action, "noodle-action" + (active ? " noodle-selected" : ""), false, tip,
        { "aria-label": label, "aria-pressed": active });
}
const div = (className, ...children) => h("div", { className }, ...children);
// Only visible siblings create gaps. A missing first row or footer must
// leave the same inset as any other tool.
const stack = (name, ...children) => div("noodle-stack " + name, ...children);
const actions = (...children) => children.some(Boolean) ? div("noodle-actions", ...children) : null;
const command = key => trigger("noodle", "command", key);
const set = (key, value) => command("set-" + key + ":" + value);
const editing = value => trigger("noodle", "editing", value);
const format = (n, digits = 2) => String(Number((n || 0).toFixed(digits)));
const signed = n => (n > .005 ? "+" : "") + format(n);
const metres = n => format(n, 1) + " m";
const percent = n => signed(n) + "%";
const lanes = n => n + (n === 1 ? " lane" : " lanes");
const clamp = (n, lo, hi) => Math.max(lo, Math.min(hi, n));
const help = (text, title) => ({ "data-noodle-tip": text || undefined, "data-noodle-title": title || undefined });
const confirmEdit = e => e.key === "Enter" || e.key === "Return" || e.code === "NumpadEnter" ||
    e.keyCode === 13 || e.which === 13 || e.nativeEvent?.keyCode === 13;
const cancelEdit = e => e.key === "Escape" || e.key === "Esc" || e.keyCode === 27 ||
    e.which === 27 || e.nativeEvent?.keyCode === 27;

function button(label, action, classes = "", disabled = false, tip = "", attrs = {}) {
    return h("button", {
        type: "button", className: "noodle-button " + classes + (disabled ? " noodle-disabled" : ""),
        "aria-disabled": !!disabled, ...help(tip, attrs["aria-label"]),
        onClick: () => { if (!disabled) typeof action === "function" ? action() : command(action); },
        ...attrs
    }, label);
}
function checkbox(label, checked, action, tip) {
    return button(div("noodle-row", div("noodle-check", checked ? icon("check") : null), label),
        action, "noodle-quiet noodle-check-button", false, tip,
        { role: "checkbox", "aria-label": label, "aria-checked": !!checked });
}
function option(label, action, selected, tip = "", disabled = false) {
    return button(label, action, selected ? "noodle-selected" : "noodle-option", disabled, tip, { "aria-pressed": selected });
}
const toggle = (...buttons) => div("noodle-row noodle-toggle" + (buttons.length === 2 ? " noodle-pair" : ""), ...buttons);
const sideToggle = (right, tip) => toggle(option("Left", "left", !right, tip("left")), option("Right", "right", right, tip("right")));
const row = (label, control, tip = "") => h("div", { className: "noodle-row noodle-choice", ...help(tip, label) },
    div("noodle-label", label), control);
const badge = id => div("noodle-badge noodle-" + id.toLowerCase(), id.toUpperCase());
const modes = ["Connect", "Ramp", "Divide", "Move", "Draw", "Smooth", "Merge", "Slope", "Parallel"];
const toolbarOrder = [3, 4, 0, 1, 2, 6, 7, 5, 8];
const shortcut = bindValue("noodle", "shortcut", "");
const version = bindValue("noodle", "version", "");
const instructions = [
    "Pick two points on roads, tracks or paths. You can use existing junctions. Join them with a straight, a curve or a loop.",
    "Choose where traffic leaves or joins the main road. Pick a track or path to make a branch.",
    "Split a two-way road or track into two one-way sections, or fork a path into two paths.",
    "Drag a node or a section between nodes. Shift-click to move several nodes together. Alt-click a node to switch between sharp and smooth.",
    "Click to place points and drag to adjust the curve. Press Enter to pause or Build to place the road, track or path.",
    "Pick two nodes to smooth out the bends between them. Both ends stay in place.",
    "Join two open paths, or pick two one-way roads or tracks with opposing traffic.",
    "Pick the first node, then hover to preview the route through junctions and road changes. Click to set the other end.",
    "Pick two nodes to copy the road, track or path between them. Drag across the original to switch sides."
];

// Keep a key that the game has already processed scoped to its original
// edit. The DOM and game may both report the same key in one frame.
let focusToken = 0;
function useEditor(onKey) {
    const focused = useRef(null);
    const key = useValue(editKey);
    function focus(element) {
        const token = ++focusToken;
        focused.current = { element, token };
        editing(token);
    }
    function end() {
        if (!focused.current) return;
        editing(-focused.current.token);
        focused.current = null;
    }
    useEffect(() => end, []);
    useEffect(() => {
        const field = focused.current;
        if (!field || Math.abs(key) !== field.token) return;
        onKey(field.element, key > 0);
        // An invalid number or ambiguous search stays open. Acknowledge
        // the key without committing this field or replaying an old key.
        if (focused.current === field) focus(field.element);
    }, [key]);
    function keyDown(e) {
        e.stopPropagation();
        if (!focused.current || !confirmEdit(e) && !cancelEdit(e)) return;
        e.preventDefault();
        onKey(e.currentTarget, confirmEdit(e));
    }
    return { active: () => focused.current !== null, focus, end, keyDown };
}

// Give the dialog its own focus token. A delayed Escape from a field or
// an earlier visit must not close a newly opened dialog.
function useAboutEscape(open, close) {
    const key = useValue(editKey);
    const token = useRef(0);
    useEffect(() => {
        if (!open) return;
        const id = ++focusToken;
        token.current = id;
        trigger("noodle", "about", id);
        return () => trigger("noodle", "about", -id);
    }, [open]);
    useEffect(() => {
        if (open && key < 0 && key === -token.current) close();
    }, [open, key]);
}

// Keep the draft local even as the game redraws the road. Preview a valid
// number after a short pause so a swallowed Return never strands an edit.
let activeNumber = null;
function NumberField({ id, label, value, unit, min, max, whole, restore, preset }) {
    const [draft, setDraft] = useState(null);
    const edit = useRef(null);
    const shown = value === null ? "∞" : format(value, id === "step" || id === "defaultStep" ? 3 : 2);
    useEffect(() => () => {
        clearTimeout(edit.current?.timer);
        if (activeNumber === edit.current) activeNumber = null;
    }, []);
    const editor = useEditor((element, save) => {
        const next = save ? parse(element.value) : null;
        if (save && next === null && !(value === null && element.value === shown)) return;
        finish(next);
        element.blur?.();
    });
    const selectOnClick = useRef(false);
    const parse = raw => {
        const input = raw.trim().replace("−", "-").replace(",", ".");
        if (!/^[+-]?(?:\d+\.?\d*|\.\d+)$/.test(input)) return null;
        const n = Number(input);
        if (!Number.isFinite(n)) return null;
        if (id === "radius" || id === "approachA" || id === "approachB") return String(Math.max(min, n));
        return n >= min && n <= max && (!whole || Number.isInteger(n)) ? input : null;
    };
    function preview(entry, next) {
        if (entry.last === next) return;
        entry.last = next;
        entry.sent = true;
        set(id, next);
    }
    function finish(next, replaced = false) {
        const entry = edit.current;
        if (!editor.active() || !entry) return;
        clearTimeout(entry.timer);
        if (!replaced) {
            if (next !== null) preview(entry, next);
            else if (entry.sent) {
                if (entry.restore) entry.restore();
                else set(id, entry.original);
            }
        }
        if (activeNumber === entry) activeNumber = null;
        edit.current = null;
        setDraft(null);
        editor.end();
    }
    const bad = draft !== null && draft !== shown && parse(draft) === null;
    function onInput(e) {
        const entry = edit.current;
        if (!entry) return;
        const raw = e.currentTarget.value;
        // Typing the same number as Auto (including 0°) is a manual choice.
        // Focusing and leaving the untouched field must keep Auto.
        if (entry.preset && !entry.sent) entry.last = null;
        setDraft(raw);
        clearTimeout(entry.timer);
        const next = parse(raw);
        if (next !== null) entry.timer = setTimeout(() => {
            if (edit.current === entry) preview(entry, next);
        }, 200);
    }
    return h("div", { className: "noodle-row noodle-number" + (draft !== null ? " noodle-focus" : preset ? " noodle-preset" : "") + (bad ? " noodle-bad" : ""),
        ...help(bad ? "Enter a valid " + (whole ? "whole number" : "number") +
            (Number.isFinite(min) ? " from " + min : "") + (Number.isFinite(max) ? " to " + max : "") + "."
            : draft !== null ? "Press Enter to keep this value or Esc to undo what you typed." : "", label) },
        h("input", {
            type: "text", inputMode: "decimal", className: "noodle-input", value: draft ?? shown,
            maxLength: 14, spellCheck: false, "aria-label": label, "aria-invalid": bad,
            "aria-description": draft === null ? preset : undefined,
            onFocus: e => {
                const element = e.currentTarget;
                editor.focus(element);
                activeNumber = edit.current = {
                    original: value, last: shown, restore, preset,
                    slide(target) {
                        finish(parse(element.value), id === target);
                        element.blur?.();
                    }
                };
                selectOnClick.current = true;
                setDraft(shown);
                e.currentTarget.select?.();
            },
            onClick: e => {
                if (selectOnClick.current) e.currentTarget.select?.();
                selectOnClick.current = false;
            },
            onInput, onChange: onInput,
            onBlur: e => finish(parse(e.currentTarget.value)),
            onKeyDown: editor.keyDown, onKeyUp: editor.keyDown
        }), unit ? div("noodle-unit", unit) : null);
}

// Sliders provide a convenient working range. Unbounded quantities can be
// entered outside the range and the track expands to include the new value.
function Slider({ id, label, value, range, precision, preset }) {
    // Keep the thumb under the pointer even if the working range expands.
    const [activeRange, setActiveRange] = useState(null);
    const [low, high] = activeRange || range;
    const drag = useRef(null);
    function stop() {
        if (!drag.current) return;
        document.removeEventListener("mousemove", drag.current);
        document.removeEventListener("mouseup", stop);
        window.removeEventListener("blur", stop);
        drag.current = null;
        setActiveRange(null);
    }
    useEffect(() => stop, []);
    const fraction = value === null ? 1 : clamp((value - low) / (high - low), 0, 1);
    const offset = (100 * fraction).toFixed(3) + "%";
    function start(e) {
        if (e.button !== undefined && e.button !== 0 || drag.current) return;
        e.preventDefault();
        const box = e.currentTarget.getBoundingClientRect();
        if (!(box.width > 0)) return;
        // Capturing a drag suppresses normal blur in Cohtml. Clear any
        // pending draft before the first slider command, even when the
        // pointer lands on the value from the previous game frame.
        let last = activeNumber || preset ? null : value;
        activeNumber?.slide(id);
        e.currentTarget.focus?.();
        setActiveRange(range);
        function update(event) {
            const t = clamp((event.clientX - box.left) / box.width, 0, 1);
            // The geometric limit can fall between the usual half-metre steps.
            const n = t === 0 ? low : t === 1 ? high :
                clamp(Number((Math.round((low + t * (high - low)) / precision) * precision).toFixed(3)), low, high);
            if (last !== n) { set(id, n); last = n; }
        }
        drag.current = update;
        document.addEventListener("mousemove", update);
        document.addEventListener("mouseup", stop);
        window.addEventListener("blur", stop);
        update(e);
    }
    return h("div", {
        className: "noodle-track", role: "slider", tabIndex: 0, "aria-label": label,
        "aria-valuemin": low, "aria-valuemax": high, "aria-valuenow": value ?? high,
        "aria-valuetext": preset, onMouseDown: start,
        onKeyDown: e => {
            const direction = { ArrowLeft: -1, ArrowDown: -1, ArrowRight: 1, ArrowUp: 1 }[e.key];
            if (direction) { e.preventDefault(); command(id + (direction > 0 ? "+" : "-")); }
        }
    }, div("noodle-rail"), h("div", { className: "noodle-fill", style: { width: offset } }),
        h("div", { className: "noodle-thumb", style: { left: offset } }));
}

// Cancelling a live numeric edit must also restore the original automatic mode.
function autoFit(action, active, tip, bend) {
    return {
        prefix: button("Auto", action, "noodle-quiet noodle-fit" + (active ? " noodle-selected" : ""),
            !!bend && active, tip, bend ? { "aria-label": "Reset bend " + bend } : { "aria-pressed": !!active }),
        restore: active ? () => command(action) : null
    };
}
function field(id, label, value, options = {}) {
    const { unit = "m", min = -Infinity, max = Infinity, whole = false, tip, range, precision = .5, prefix } = options;
    function adjust(increase) {
        const limit = value === null ? increase : increase ? value >= max : value <= min || !!options.atFloor;
        return button(icon(increase ? "plus" : "minus"), id + (increase ? "+" : "-"), "noodle-increment", limit,
            limit ? "Already at the " + (increase ? "maximum." : "minimum.") : tip,
            { "aria-label": (increase ? "Increase " : "Decrease ") + label, "data-noodle-title": label });
    }
    const controls = div("noodle-row noodle-adjust",
        adjust(false),
        h(NumberField, { key: id, id, label, unit, value, min, max, whole, restore: options.restore, preset: options.preset }),
        adjust(true));
    const glyph = options.icon || ({run: "run", taper: "taper", radius: "radius", gap: "gap", bend: "bend", grade: "grade"})[id];
    return h("div", { key: id, className: "noodle-field noodle-row" + (range ? " noodle-has-range" : ""), ...help(tip, label) },
        div("noodle-field-label", div("noodle-row noodle-line", glyph && (!prefix || id === "gap") ? icon(glyph) : null,
            div("noodle-label", label), prefix),
            range && range[1] > range[0] ? h(Slider, { key: id, id, label, value, range, precision, preset: options.preset }) : null), controls);
}
// Fixed game UI units keep the traces crisp at any UI scale. Draw ordinary
// Cohtml boxes instead of relying on browser canvas or SVG support.
const width = 320, height = 40;
const gradeLimit = s => !s.path && s.gradeLimits && (s.rail ? s.limitRail && s.maxRail : s.limitRoads && s.maxRoad);
const profileName = s => s.path ? "Path profile" : s.rail ? "Track profile" : "Road profile";
const rem = n => n + "rem";
const xAt = (values, i, distances) => distances?.length === values.length ?
    width * distances[i] / distances[distances.length - 1] : i * width / (values.length - 1);
const yAt = (value, low, high) => high === low ? height / 2
    : 4 + (height - 8) * (high - value) / (high - low);

const Trace = memo(function Trace({ values, low, high, distances }) {
    const lines = [];
    let x = 0;
    let y = yAt(values[0], low, high);
    for (let i = 1; i < values.length; ++i) {
        const right = xAt(values, i, distances), dx = right - x;
        const next = yAt(values[i], low, high);
        const dy = next - y;
        lines.push(h("div", {
            className: "noodle-segment", key: i,
            style: {
                left: rem(x), top: rem(y - 1),
                width: rem(Math.sqrt(dx * dx + dy * dy) + .6),
                transform: "rotate(" + Math.atan2(dy, dx) * 180 / Math.PI + "deg)"
            }
        }));
        x = right;
        y = next;
    }
    return div("noodle-trace", ...lines);
});

function plot(name, title, readout, values, low, high, index, distances, events, crossing, summary) {
    const marker = index < 0 ? null : h("div", {
        className: "noodle-probe", style: { left: rem(xAt(values, index, distances) - .5) }
    }, h("div", {
        className: "noodle-dot", style: { top: rem(yAt(values[index], low, high) - 3) }
    }));
    return div("noodle-plot noodle-" + name,
        div("noodle-row noodle-plot-heading", div("noodle-label", title), div("noodle-reading", readout)),
        h("div", { className: "noodle-grid", ...events },
            div("noodle-vertical noodle-quarter"), div("noodle-vertical noodle-half"), div("noodle-vertical noodle-three-quarters"),
            div("noodle-zero"), h(Trace, { values, low, high, distances }), ...(crossing || []), marker), summary);
}

function Profiles({ state }) {
    const [probe, setIndex] = useState(-1);
    const last = useRef(-1);
    const raw = state.curvature, z = state.elevation;
    const peak = Math.max(Math.abs(Math.min(...raw)), Math.abs(Math.max(...raw)));
    // Use the same resolution as the comb and the radius readout.
    // Resampling a straight segment at float world coordinates can
    // otherwise turn a tiny rounding error into an apparent bend.
    const straight = .00001;
    const k = peak < straight ? raw.map(() => 0) : raw;
    const low = Math.min(...z), high = Math.max(...z);
    // A flat road can still have a few micrometres of height variation
    // after conversion to game coordinates. Keep the graph honest at this scale.
    const padding = Math.max(0, (.2 - (high - low)) / 2);
    const kScale = Math.max(straight, peak);
    const turns = state.corners || [];
    const count = k.length - 1;
    const index = probe <= count ? probe : -1;
    const distances = state.distances?.length === z.length ? state.distances : z.map((_, i) => state.length * i / count);
    function closest(d) {
        let nearest = 0;
        for (let i = 1; i <= count; i++)
            if (Math.abs(distances[i] - d) < Math.abs(distances[nearest] - d)) nearest = i;
        return nearest;
    }
    const grades = state.grades?.length === z.length ? state.grades : z.map((_, i) => {
        const a = Math.max(0, i - 1), b = Math.min(count, i + 1);
        return (z[b] - z[a]) * 100 / (distances[b] - distances[a]);
    });
    const down = Math.min(...grades), up = Math.max(...grades);
    const steepest = Math.max(.1, Math.abs(down), Math.abs(up));
    const inspecting = index >= 0;
    function seek(i) {
        if (last.current === i) return;
        last.current = i;
        setIndex(i);
        trigger("noodle", "cursor", i);
    }
    function move(event) {
        const box = event.currentTarget.getBoundingClientRect();
        if (box.width > 0) seek(closest(state.length * clamp((event.clientX - box.left) / box.width, 0, 1)));
    }
    const magnitude = inspecting ? Math.abs(k[index]) : peak;
    const corner = inspecting && turns.some(d => closest(d) === index);
    const markers = turns.map((d, i) => h("div", { key: "turn" + i, className: "noodle-turn-mark",
        style: {left: rem(clamp(width * d / state.length - 1, 0, width - 2))} }));
    const radius = corner ? "Corner" : !inspecting && turns.length && peak < straight ?
        turns.length + (turns.length === 1 ? " corner" : " corners") : magnitude < straight ? "Straight" :
        (inspecting ? (k[index] > 0 ? "Right" : "Left") + " · R " : "Min radius ") + format(1 / magnitude) + " m";
    const level = inspecting ? metres(z[index]) : low.toFixed(1) === high.toFixed(1)
        ? metres(low) : low.toFixed(1) + " – " + metres(high);

    const pass = (at, upper) => h("div", {
        key: upper ? "over" : "under", className: "noodle-pass" + (upper ? " noodle-upper" : ""),
        style: { left: rem(width * at / state.length - 1) }
    });
    const crossing = state.loop && state.secondPass > state.firstPass
        ? [pass(state.firstPass, !state.over), pass(state.secondPass, state.over)] : null;
    const gradeLines = crossing ? [...crossing] : [];
    const limit = gradeLimit(state);
    const error = state.exceedsGrade && state.gradeStation >= 0 && typeof limit === "number";
    const gradeScale = Math.max(steepest, error ? state.steepest : 0);
    if (typeof limit === "number" && limit < gradeScale) {
        for (const v of limit === 0 ? [0] : [limit, -limit])
            gradeLines.push(h("div", { key: "limit" + v, className: "noodle-limit-line",
                style: {top: rem(yAt(v, -gradeScale, gradeScale))} }));
    }
    if (error) gradeLines.push(h("div", { key: "gradePeak", className: "noodle-limit-mark",
        style: {left: rem(clamp(width * state.gradeStation / state.length - 1, 0, width - 2))} }));
    const summary = typeof limit === "number" ? div("noodle-grade-limit",
        (error ? "Peak " + format(Math.ceil(state.steepest * 100) / 100) + "% · " : "") +
        "Limit " + format(limit) + "%") : null;
    const clear = () => seek(-1);
    const events = { onMouseMove: move, onMouseLeave: clear };
    function extreme(label, value) {
        const i = grades.indexOf(value);
        const show = () => seek(i);
        const title = label === "Min" ? "Minimum grade" : "Maximum grade";
        const at = metres(distances[i]) + (state.mode ? " from the start" : " from A");
        return h("div", { className: "noodle-row noodle-extreme" + (label === "Max" ? " noodle-maximum" : ""),
            onMouseEnter: show, onMouseLeave: clear,
            tabIndex: 0, onFocus: show, onBlur: clear, "aria-label": title + " " + percent(value) + " at " + at,
            ...help("First reached " + at + ". Positive grades climb and negative grades descend.", title) },
            div("noodle-extreme-label", label), div("noodle-extreme-value", percent(value)));
    }
    // Leave both targets in place while probing so changing the readout doesn't end the hover.
    const reading = div("noodle-row noodle-grade-range" + (inspecting ? " noodle-inspecting" : ""),
        extreme("Min", down), extreme("Max", up),
        inspecting ? div("noodle-grade-value", percent(grades[index])) : null);
    return h("div", { className: "noodle-profiles", onMouseLeave: clear },
        plot("elevation", "Elevation", level, z, low - padding, high + padding, index, distances, events, crossing),
        div("noodle-profile-divider"),
        plot("grade", "Grade", reading, grades, -gradeScale, gradeScale, index, distances, events, gradeLines, summary),
        div("noodle-profile-divider"),
        plot("curvature", "Curvature", radius, k, -kScale, kScale, index, distances, events, markers),
        div("noodle-row noodle-distance", div("noodle-from", state.mode ? "Start" : "A"),
            inspecting ? metres(distances[index]) + (state.mode ? " from start" : " from A") : metres(state.length),
            div("noodle-to", state.mode ? "End" : "B")));
}


function roadName(c, i) { return c.names?.[i] || "Choose a road"; }
function description(c, i, spec) {
    if (!i) return "";
    if (c.groups[i] === 4) return (c.back[i] ? "Path · " : "One-way path · ") + metres(c.widths[i]) + " wide";
    if (c.groups[i] === 3) {
        const rails = c.trackCounts?.[i] === 2 ? "Double" : "Single";
        return rails + (c.back[i] ? " · Two-way" : " · One-way") + " · " + metres(c.widths[i]) + " wide";
    }
    let n = c.counts[i], reverse = c.back[i];
    // The catalog lists the larger direction first. Use the live connector
    // or the selected end for an asymmetric road in the Connect picker.
    if (reverse && n !== reverse && spec.id === "road") {
        const forward = i === spec.index ? spec.connectorLanes :
            i === spec.sourceA ? spec.countA : i === spec.sourceB ? spec.countB : 0;
        if (forward === reverse) [n, reverse] = [reverse, n];
    }
    const direction = reverse ? (reverse === n ? lanes(n) + " each way" : n + " out · " + reverse + " back")
        : lanes(n) + " · One-way";
    return direction + " · " + metres(c.widths[i]) + " wide";
}
function fits(c, i, count, back) {
    return c.counts[i] === count && c.back[i] === back ||
        back > 0 && c.counts[i] === back && c.back[i] === count;
}

function connectorHelp(s, c) {
    if (!s.sourceA) return "Match the roads you pick. If they differ, use the one with fewer lanes." +
        (s.savedRoadChoices ? " This also resets your saved highway and street choices." : "");
    if (c.groups[s.sourceA] === 4) return "Continue with the path at A.";
    if (c.groups[s.sourceA] === 3) return s.sourceA === s.sourceB ?
        "Continue with the same track you picked at both ends." : "Use the track at A for the connection.";
    if (s.existingA || s.existingB) return "Continue the lanes that end or begin here with a matching one-way road.";
    const oneWayEnd = end => s["along" + end] === false && !c.back[s["source" + end]];
    const oneWayTip = end => "Use the one-way road at " + end + ". There’s no return lane at that end.";
    if (!s.sourceB && oneWayEnd("A")) return oneWayTip("A");
    if (!s.sourceB) return "Start with the road at A. If the road at B has fewer lanes, use that one.";
    if (s.sourceA === s.sourceB) return "Continue with the road you picked at both A and B.";
    const total = i => c.counts[i] + c.back[i];
    const match = s.suggestedRoad;
    if (match !== s.sourceA && match !== s.sourceB) return "Choose a road that fits both ends.";
    const end = match === s.sourceA ? "A" : "B";
    const other = end === "A" ? s.sourceB : s.sourceA;
    if (c.back[other] && oneWayEnd(end)) return oneWayTip(end);
    if (total(other) === total(match)) return "Both roads have the same number of lanes. Use the road at A.";
    return "Use the road at " + end + " because it has fewer lanes.";
}
function pickerSpec(s, c, id) {
    const road = i => c.groups[i] === 1 || c.groups[i] === 2;
    const pathway = i => c.groups[i] === 4;
    const track = s.sourceA && c.groups[s.sourceA] === 3;
    const path = s.path || s.sourceA && pathway(s.sourceA);
    if (id === "drawRoad") return {
        id, label: "Road, track or path", index: s.drawRoad, choice: s.drawChoice,
        automatic: "Match a snapped end", accept: () => true
    };
    if (id === "road") return {
        id, track, path, label: path ? "Connector path" : track ? "Connector track" : "Connector road",
        index: s.road || (s.suggestedRoad ?? s.sourceA), choice: s.road,
        automatic: "Auto", autoTip: connectorHelp(s, c), autoName: s.suggestedRoad,
        accept: path ? i => pathway(i) && c.back[i] === s.backA : track ? i => c.trackKinds[i] === c.trackKinds[s.sourceA] &&
            c.counts[i] === c.counts[s.sourceA] && c.back[i] === c.back[s.sourceA] : road,
        recommended: [...new Set([track || path ? 0 : c.ramp, s.sourceA, s.sourceB].filter(i => i > 0 && c.names?.[i]))],
        sourceA: s.sourceA, sourceB: s.sourceB, countA: s.countA, countB: s.countB, connectorLanes: s.connectorLanes
    };
    if (id === "firstRoad" || id === "secondRoad") {
        const merge = s.mode === 6, split = s.mode === 1, first = id === "firstRoad";
        const selection = { id, index: s[id], choice: first ? s.firstChoice : s.secondChoice };
        if (s.path) return {
            ...selection, path: true, automatic: "Auto", accept: i => pathway(i) && (!merge || c.back[i] > 0),
            label: merge ? "Merged path" : split ? "Branch path" : first ? "First path" : "Second path",
            autoTip: merge ? "Use the first path type, or a two-way cycle path for opposing bicycle lanes." : "Continue with the original path type."
        };
        if (s.trackKind) return {
            ...selection, track: true, automatic: "Auto",
            label: merge ? "Two-way track" : split ? "Branch track" : first ? "Outbound track" : "Inbound track",
            autoTip: merge ? "Use a double track when available so both directions can run at once." :
                "Use a one-way track of the same kind as the main line.",
            accept: i => c.trackKinds?.[i] === s.trackKind && c.counts[i] === 1 && c.back[i] === (merge ? 1 : 0)
        };
        if (first && merge) return {
            ...selection, label: "Two-way road", automatic: "Match both directions",
            accept: i => road(i) && c.back[i] > 0 && fits(c, i, s.outbound, s.inbound)
        };
        const count = split ? (s.laneAction > 0 ? s.commonLanes : s.throughLanes) : first ? s.outbound : s.inbound;
        return {
            ...selection, automatic: "Match the main road",
            label: split ? (first ? "Main road" : "Ramp road") : (first ? "Outbound road" : "Inbound road"),
            accept: i => road(i) && (split && !first ? c.back[i] === 0 && c.counts[i] <= s.rampLimit
                : fits(c, i, count, split ? s.inbound : 0))
        };
    }
    const end = id.slice(-1);
    return { id, index: s[id], choice: s["choice" + end], label: "Road after " + end,
        automatic: "Match the original road",
        accept: i => road(i) && fits(c, i, s["count" + end] + s["change" + end], s["back" + end]) };
}
function RoadMenu({ spec, catalog: c, close, scrolled }) {
    const [filter, search] = useState("");
    const [group, setGroup] = useState(0);
    const [direction, setDirection] = useState(0);
    const editor = useEditor((element, save) => {
        if (save && matches.length !== 1) return;
        if (!save && filter) {
            search("");
            editor.focus(element);
            return;
        }
        editor.end();
        if (save) matches[0].props.onClick();
        else close();
    });
    const choose = i => {
        if (spec.id === "road") command("road-" + i);
        else set(spec.id, i);
        close();
    };
    const matches = [], counts = [0, 0, 0, 0, 0];
    const drawing = spec.id === "drawRoad";
    const items = drawing ? "roads, tracks and paths" : spec.path ? "paths" : spec.track ? "tracks" : "roads";
    const normalize = text => text.toLowerCase().replace(/[-‐‑]/g, " ").replace(/(\d)\s*m\b/g, "$1 m");
    const words = normalize(filter).trim().split(/\s+/);
    const suggested = spec.recommended || [];
    // A road can be the stock ramp, A and B all at once. Give each
    // unlocked prefab one result across search and recommendations.
    const order = [...suggested];
    for (let i = 1; i < (c.names?.length || 0); ++i) if (!suggested.includes(i)) order.push(i);
    let recommended = 0;
    for (const i of order) {
        if (!spec.accept(i)) continue;
        counts[0]++;
        counts[c.groups[i]]++;
        if (group && c.groups[i] !== group || direction === 1 && c.back[i] || direction === 2 && !c.back[i]) continue;
        const label = roadName(c, i), detail = description(c, i, spec);
        const family = c.groups[i] === 3 ? "track rail " + ({ 1: "train railway", 2: "tram", 4: "subway metro" }[c.trackKinds[i]] || "") :
            c.groups[i] === 4 ? "path pathway" : c.groups[i] === 1 ? "highway" : "street road";
        const search = normalize(label + " " + detail + " " + family +
            (c.custom?.[i] ? " custom road builder" : ""));
        if (!words.every(w => search.includes(w))) continue;
        if (suggested.includes(i)) ++recommended;
        const from = i === spec.sourceA, to = i === spec.sourceB;
        const role = from && to ? "A + B" : from ? "A" : to ? "B" : "";
        const kind = spec.path ? "path" : spec.track ? "track" : "road";
        const tip = from && to ? "Use the " + kind + " at both ends." : role ? "Use the " + kind + " at " + role + "." :
            spec.id === "road" && i === c.ramp ? "A single lane for an exit or an entrance." : detail;
        matches.push(button(div("noodle-row noodle-road-line",
            div("noodle-road-info", div("noodle-road-name", label), div("noodle-secondary", detail)),
            role ? div("noodle-road-end", role) : null),
            () => choose(i), "noodle-list-item" + (spec.choice === i ? " noodle-selected" : ""), false, tip,
            { key: i, "aria-pressed": spec.choice === i, "data-noodle-title": label }));
    }
    return div("noodle-panel noodle-picker",
        div("noodle-row noodle-header", div("noodle-title", spec.label), iconButton("Close", "close", close, "Close the list and keep your selection.")),
        div("noodle-picker-top",
            button(spec.automatic, () => choose(0), "noodle-auto" + (!spec.choice ? " noodle-selected" : ""), false,
                spec.autoTip || (spec.id === "drawRoad" ? "Snap to a road, track or path to continue with its type." :
                    "Match the original road and the number of lanes you need."),
                { "aria-pressed": !spec.choice, "data-noodle-title": spec.autoName ? "Auto · " + roadName(c, spec.autoName) :
                    spec.id === "road" ? "Choose automatically" : spec.automatic }),
            spec.track ? null : h("div", { className: "noodle-row noodle-search-row", ...help(drawing ? "Try tram, two-way or 12 m. Press Enter when one result remains." : "Try a name, a lane count or a width like 12 m. Press Enter when one result remains.") },
                icon("search"), h("input", {
                className: "noodle-search", type: "text", placeholder: drawing ? "Name, direction or width" : "Name, lanes or width", value: filter,
                "aria-label": "Search " + items, onChange: e => search(e.currentTarget.value), onInput: e => search(e.currentTarget.value),
                onFocus: e => editor.focus(e.currentTarget), onBlur: editor.end,
                onKeyDown: editor.keyDown
            }), filter ? button("Clear", () => search(""), "noodle-quiet", false, "Clear the search and keep your filters.") : null),
            spec.track || spec.path ? null : toggle(...(drawing ? ["All", "Highways", "Streets", "Tracks", "Paths"] : ["All", "Highways", "Streets"]).map((name, i) =>
                option(name, () => setGroup(i), i === group, !counts[i] ? "No matching " + name.toLowerCase() + " are unlocked." :
                    ["Show all available " + items + ".", "Show highways, including one-way ramps.",
                        "Show streets and local roads.", "Show train, subway and standalone tram tracks.",
                        "Show available paths."][i], !counts[i]))),
            !spec.track && !spec.path && (spec.id === "road" || drawing) ? toggle(...["Any direction", "One-way", "Two-way"].map((name, i) =>
                option(name, () => setDirection(i), i === direction, ["Show both one-way and two-way options.",
                    "Show routes that carry traffic in one direction.", "Show routes that carry traffic in both directions."][i]))) : null),
        recommended ? div("noodle-recommended", div("noodle-road-heading", "Recommended"),
            ...matches.slice(0, recommended),
            matches.length > recommended ? div("noodle-road-heading", "Other " + items) : null) : null,
        h("div", { className: "noodle-road-list", key: group + "-" + direction + "-" + filter, onScroll: scrolled },
            ...matches.slice(recommended),
            matches.length === 0 ? div("noodle-empty", counts[0] ?
                "No " + items + " match these filters." : spec.path ? "No matching paths are unlocked." :
                spec.track ? "No matching tracks are unlocked." : "No unlocked roads match this lane layout.") : null));
}

// Dragging on the map owns lane selection. Preserve the exact lane readout on hover.
function laneTip(s, end) {
    const exit = end === "A", selected = exit ? s.a : s.b;
    if (!selected) return "";
    const count = s["count" + end], changing = s["existing" + end];
    const range = (lane, total, n) => {
        const first = lane === 1 ? 1 : total - n + 1;
        return first + "–" + (first + n - 1);
    };
    if (changing) {
        const name = changing === 1 ? "Lane " + selected : "Lanes " + range(selected, count, changing);
        return name + (exit ? changing === 1 ? " ends" : " end" : changing === 1 ? " begins" : " begin") + " at " + end + ".";
    }
    const n = s.connectorLanes, merge = !exit && s.alongB && s.changeB && s.mergeLane > 0;
    const total = merge ? count + s.changeB : count;
    const group = n > 1 && (merge ? s.changeB : -s.changeA) === n;
    if (group && (merge || exit && s.alongA))
        return (merge ? "Merge lanes " : "Exit lanes ") + range(merge ? s.mergeLane : selected, total, n) + " of " + total + ".";
    if (merge) return "Merge into lane " + s.mergeLane + " of " + total + ".";
    return end + " uses lane " + selected + " of " + count + ".";
}
function roadControl(s, c, id, open, compact = false) {
    const spec = pickerSpec(s, c, id);
    const index = spec.index, waiting = id === "road" && !s.a && !s.road;
    const name = index ? roadName(c, index) : waiting ? "Automatic" : spec.path ? "Choose a path" :
        spec.track ? "Choose a matching track" : "Choose a matching road";
    const detail = index ? description(c, index, spec) : waiting ? "Match the first pick" : id === "road" && (s.existingA || s.existingB) ?
        lanes(s.existingA || s.existingB) + " · One-way" : "";
    const action = () => open(id);
    const tip = spec.path ? spec.autoTip :
        spec.track ? id === "road" ? "Choose a matching track or use Auto to continue the track at A." : spec.autoTip : id === "road" && s.a ? [laneTip(s, "A"), laneTip(s, "B")].filter(Boolean).join(" ") +
        " Drag A or B to change lanes. Count from the driver’s left." : waiting ?
        "Choose a road or let Auto match your picks. Snap to the network you want to continue." :
        id === "drawRoad" ? "Choose what to draw or match the first end you snap to." :
        "Choose a different road with the same lane layout.";
    const attrs = { "aria-label": "Change " + spec.label, "data-noodle-title": index ? name : spec.label };
    if (compact) return button(div("noodle-row noodle-inline-road",
        compact === "role" ? div("noodle-road-role", spec.label === "Main road" ? spec.label : spec.label.replace(/ (road|track|path)$/, "")) : null,
        div("noodle-road-name", name), icon("right")),
        action, "noodle-road-link noodle-compact" + (!index ? " noodle-missing" : ""), false, tip, attrs);
    return button(div("noodle-row noodle-road-line",
        div("noodle-road-info", div("noodle-row noodle-caption",
            div("noodle-label", id === "road" && !s.road && index ? "Connector · Auto" : spec.label),
            div("noodle-secondary", detail)),
            div("noodle-road-name", name)), icon("down")), action,
        "noodle-road-link" + (!waiting && !index ? " noodle-missing" : ""), false, tip, attrs);
}
function alignment(s) {
    if (!s.existingA && !s.existingB) return null;
    function end(id) {
        if (!s["existing" + id]) return null;
        const delta = s["correction" + id];
        const align = s["align" + id];
        if (!delta) return div("noodle-secondary noodle-aligned", id + " aligned");
        const side = delta < 0 ? "left" : "right";
        const shift = metres(Math.abs(delta));
        return button("Align " + id + " · " + shift, "align" + id, "noodle-quiet" + (align ? " noodle-selected" : ""), false,
            "Shift the narrower section " + shift + " " + side + " to line up the through lanes at " + id +
            ". The whole section moves sideways. Turn this off to leave it in place.",
            { "aria-pressed": !!align });
    }
    return div("noodle-row noodle-choice noodle-alignment", div("noodle-label", "Lane alignment"), end("A"), end("B"));
}

const amount = (n, floor = 16) => [-Math.max(floor, Math.abs(n)), Math.max(floor, Math.abs(n))];
const bounded = (min, max) => ({ min, max, range: [min, max] });
const radiusRange = (min, value, span) => [min, Math.max(min + span, Math.ceil(value * 1.5 / 50) * 50)];
function drawControls(s, c, open) {
    const start = s.tiedStart, end = s.tiedEnd, pinned = end || s.closed;
    const symmetric = s.drawRoad && c.counts?.[s.drawRoad] === c.back?.[s.drawRoad];
    const intersections = s.intersections !== false;
    return stack("noodle-draw",
        roadControl(s, c, "drawRoad", open),
        div("noodle-row noodle-line",
            checkbox("Create intersections", intersections, intersections ? "intersections-off" : "intersections-on",
                s.rail ? "Snap a point onto a track to add a junction. Unmarked crossings stay separate." :
                (s.path ? "Join paths" : "Join roads") + " at the same height, including on bridges and in tunnels. Turn this off to cross without joining. You can still extend an open end.")),
        symmetric ? null : row("Traffic", toggle(
            option("Forward", "forward", !s.reverse, "Traffic travels from the first point to the last."),
            option("Reverse", "reverse", s.reverse, "Traffic travels from the last point to the first."))),
        div("noodle-block",
            div("noodle-row noodle-shape-row", toggle(
                option(named("terrain", "Follow terrain"), "autoGrade", s.autoGrade,
                    "Follow the ground as it rises and falls. Use [ and ] to adjust the next point."),
                option("Grade %", "byGrade", !s.autoGrade && !s.byHeight, "Keep the same slope as you move the points."),
                option("Height m", "byHeight", !s.autoGrade && s.byHeight, "Set how far the route rises or falls from its start."))),
            s.autoGrade || !start || s.byHeight ? stepField(false, s.elevationStep) : null,
            s.autoGrade || !start ? field("height", s.autoGrade ? s.review ? s.path ? "Path elevation" : s.rail ? "Track elevation" : "Road elevation" : "Next elevation" : "Start elevation",
                s.height, { range: amount(s.height, 30), precision: s.elevationStep || 10,
                tip: s.autoGrade ? "Press [ to lower the next point or ] to raise it. During review, all free points move together." :
                    "Height above the ground at the first point. Negative values go underground." }) :
                row("Start elevation", div("noodle-secondary", s.path ? "Matches the path" : s.rail ? "Matches the track" : "Matches the road")),
            s.autoGrade ? null : s.byHeight ? field("rise", pinned ? "Midpoint rise" : "End rise", s.rise,
                { range: amount(s.rise), tip: "Choose how high or low to go relative to the first point. Negative values go downhill." }) :
                field("grade", pinned ? "Initial grade" : "Grade", s.grade, { unit: "%", range: amount(s.grade),
                    tip: "A 4% grade climbs 4 m per 100 m. Use a negative value to go downhill." })));
}
function laneChanges(s, c, open) {
    if (s.path || s.rail || !s.b || !s.alongA && !s.alongB) return null;
    const n = s.connectorLanes;
    function after(id) {
        if (!s["along" + id]) return null;
        const change = s["change" + id] || 0, count = s["count" + id];
        const value = count + change;
        const adjust = v => set("change" + id, v);
        return div("noodle-lane-change", div("noodle-row noodle-choice", badge(id),
            div("noodle-label noodle-lane-result", count + " → " + value),
            toggle(option("Remove", () => adjust(-1), change < 0, "Remove a lane after " + id + ".", count <= 1),
                option("Keep", () => adjust(0), change === 0, "Keep the main road and its lanes at " + id + "."),
                option("Add", () => adjust(1), change > 0, "Add a lane after " + id + ".", count >= c.maxLanes))),
            change ? roadControl(s, c, "after" + id, open, true) : null);
    }
    return div("noodle-block", div("noodle-row noodle-section-title", div("noodle-label", "Main road lanes"),
        button(named("balance", "Balance"), s.balanced ? "keep" : "balance", "noodle-quiet noodle-balance" + (s.balanced ? " noodle-selected" : ""),
            !s.canBalance && !s.balanced, s.balanced ? "The exit and merge follow the connector’s lane count. Turn off to keep the original lanes." : s.canBalance ?
            s.alongA && s.alongB ? "Drop " + lanes(n) + " at the exit and add " + lanes(n) + " at the merge." :
            s.alongA ? "Give the exit " + lanes(n) + " from the main road." : "Add " + lanes(n) + " where traffic joins the main road."
            : "Choose a narrower connector to leave room for through traffic.")),
        after("A"), after("B"));
}


function vertical(s) {
    const middle = !s.mode, crossing = middle && s.loop, rise = s.byHeight;
    const where = crossing ? "at the lower crossing, relative to " + (s.over ? "A" : "B") : middle ? "at the midpoint, relative to A" :
        s.mode === 6 ? "from the average height of the two approaches" : "from the junction to the free end";
    const label = crossing ? (s.over ? "Rise from A" : "Rise from B") : middle ? "Midpoint rise" : "End rise";
    const grade = crossing && !s.over ? "Exit grade" : middle ? "Entry grade" : s.mode === 1 ?
        s.rail || s.path ? "Branch grade" : "Ramp grade" : s.path ? "Path grade" : s.mode === 6 ? s.rail ? "Track grade" : "Road grade" : "Outbound grade";
    return div("noodle-block noodle-elevation",
        row("Elevation", toggle(option("Grade %", "byGrade", !rise, "Keep the same slope when you change the length."),
            option("Height m", "byHeight", rise, "Keep the same height difference " + where + "."))),
        rise ? stepField(false, s.elevationStep) : null,
        rise ? field("rise", label, s.rise, { range: amount(s.rise), tip: "Height change " + where + ". Positive values go up." })
            : field("grade", grade, s.grade, { unit: "%", range: amount(s.grade, 10),
                prefix: middle ? button("Auto", "gradeAuto", "noodle-quiet noodle-fit" + (s.autoGrade ? " noodle-selected" : ""),
                    false, "Recalculate the grade from the selected ends.", { "aria-label": "Automatic grade", "aria-pressed": !!s.autoGrade }) : null,
                restore: middle && s.autoGrade ? () => command("gradeAuto") : null,
                tip: crossing ? (s.over ? "Slope from A to the lower crossing." : "Slope from the lower crossing to B.") +
                    " The road eases into this grade and matches the slope at the join." :
                    s.mode === 1 || s.mode === 2 ? "The junction stays level. The slope starts on the straight section." +
                        (s.onRamp ? " Positive values raise the free end." : "") :
                        "A 4% grade climbs 4 m in 100 m. Use a negative value to go downhill." }));
}
function approachRadius(s, end) {
    const key = "approach" + end;
    const value = s[key];
    if (!(value > 0)) return null;
    const low = Math.max(.01, s.minApproach || 0);
    return field(key, "Bend " + end + " radius", value, {
        min: low, range: radiusRange(low, value, 100),
        ...autoFit(key + "Auto", !s["edited" + end],
            "Fit this bend again and discard your changes to its size and position.", end),
        tip: "Drag the centre marked " + end + " to move this bend. The main circle and the other bend stay in place."
    });
}
function loopControls(s) {
    const lo = Math.max(.01, s.minimumRadius || 0);
    const limit = gradeLimit(s);
    const gap = s.minimumClearance ?? .01;
    const step = s.elevationStep || 10;
    return stack("noodle-loop",
        s.a && s.countA > 1 && !s.alongA && !s.existingA && !s.junctionA ? field("a", "Lane at A", s.a,
            { unit: "", min: 1, max: s.countA, whole: true, tip: "Start on this lane, counting from the driver’s left." }) : null,
        s.b && s.countB > 1 && !s.alongB && !s.existingB && !s.junctionB ? field("b", "Lane at B", s.b,
            { unit: "", min: 1, max: s.countB, whole: true, tip: "Join this lane at the destination, counting from the driver’s left." }) : null,
        row("Loop direction", sideToggle(s.right, side => "Bend " + side + " as you drive from A to B.")),
        row("Return passes", toggle(
            option("Over", "over", s.over, "Climb around the loop and cross over the entry."),
            option("Under", "under", !s.over, "Enter on the upper level and return beneath it."))),
        field("radius", "Loop radius", s.radius, { min: lo, range: radiusRange(lo, s.radius, 120),
            ...autoFit("autoRadius", s.autoRadius, "Fit the loop between A and B and leave room for the climb."),
            tip: "Drag the rim to resize or the centre to move the loop." + (s.minimumRadius > 0 ?
                " The tightest radius that fits here is " + format(lo) + " m." : "") }),
        approachRadius(s, "A"), approachRadius(s, "B"),
        !s.byHeight || !s.b ? stepField(false, step) : null,
        field("clearance", "Clearance", s.clearance, { min: gap, icon: "gap", range: [gap, Math.max(25, s.clearance)],
            precision: 1.25, atFloor: (Math.ceil(s.clearance / step - 1e-8) - 1) * step < gap,
            tip: "Set the vertical gap where the loop crosses itself." }),
        row(s.path ? "Path ends" : s.rail ? "Track ends" : "Road ends", toggle(option("Fixed", "fixed", !s.slide, "Keep both joins exactly where you picked them."),
            option("Allow slide", "slide", s.slide, s.slideTarget > 0 ? "When the ends are less than " + metres(s.slideTarget) +
                " apart, shorten straight approaches to make room for the climb." : "Let the loop start earlier on a straight section to make room for the climb."))),
        s.slide && s.b ? s.shiftA > .001 || s.shiftB > .001 ? div("noodle-row noodle-shifts",
            div("noodle-from", "A moved " + metres(s.shiftA)), div("noodle-to", "B moved " + metres(s.shiftB))) :
            div("noodle-secondary noodle-shifts", s.holdingPicks ? "Original ends kept. The shifted joins didn’t fit." :
                s.slideSpan >= s.slideTarget ? "No slide needed. The joins are " + metres(s.slideSpan) + " apart." :
                s.roomA || s.roomB ? "No slide. These straights can’t spread the joins." :
                "No slide. Neither end has a usable straight.") : null,
        s.exceedsGrade && limit > 0 && (!s.autoRadius || s.centreMoved || Math.abs(s.byHeight ? s.rise : s.grade) > .001)
            ? button(named("center", "Fit to " + format(limit) + "%"), "fitGrade", "noodle-reset-centre", false,
                "Level the lower approach and refit the bends to reduce the slope. Keep A, B and the crossing height.")
            : s.centreMoved ? button(named("center", "Recenter loop"), "centreAuto", "noodle-reset-centre", false,
            "Move the loop back between A and B. Keep its current radius.") : null);
}
function curveEnds(s) {
    if (s.loop || s.straight || !(s.canReverseA || s.canReverseB)) return null;
    function flip(end) {
        if (!s["canReverse" + end]) return null;
        const reversed = !!s["reversed" + end];
        return button("Flip " + end, "reverse" + end, reversed ? "noodle-selected" : "", false,
            "Curve toward the other side of " + end + ". Traffic on the existing network keeps its direction.",
            { "aria-pressed": reversed });
    }
    return div("noodle-row noodle-curve-ends", div("noodle-label", "Approach direction"), flip("A"), flip("B"));
}
function shape(s) {
    return stack("noodle-shape",
        div("noodle-row noodle-shape-row", toggle(
            option(named("curve", "Curve"), "curve", !s.loop && !s.straight, "Follow both lanes through a smooth bend, a U-turn or a 270° ramp around a crossing."),
            option(named("straight", "Straight"), "straight", s.straight, "Join aligned ends directly, or cut straight across between opposite directions."),
            option(named("loop", "Loop"), "loop", s.loop, "Turn back over or under the entry. Drag the circle to adjust the loop."))),
        curveEnds(s),
        s.loop ? loopControls(s) : s.b && !s.straight ?
            field("bend", "Bend", s.bend, { range: amount(s.bend, 60),
                tip: "Drag the middle of the curve. From A to B, negative bends left and positive bends right." }) : null);
}

function advanced(s, c) {
    return stack("noodle-advanced",
        div("noodle-section-title", "Elevation"),
        stepField(true, s.defaultStep),
        div("noodle-block noodle-section-title", "Move"),
        field("reach", "Reach", s.reach || null, {
            min: .01, range: [Math.min(1, s.reach || 1), Math.max(300, s.reach || 0)], precision: 1,
            preset: !s.reach ? "Full stretch" : undefined,
            restore: !s.reach ? () => command("reachFull") : null,
            prefix: button("Full stretch", "reachFull", "noodle-quiet noodle-fit" + (!s.reach ? " noodle-selected" : ""),
                false, "Let nearby nodes follow your drag along the full stretch.", { "aria-pressed": !s.reach }),
            tip: "Enter a distance in metres to limit how far nearby nodes follow your drag. Choose Full stretch to remove the limit." }),
        div("noodle-block noodle-section-title", "Draw, Connect, Merge and Smooth"),
        row("Transition", toggle(
            option("Clothoid", "g2", !s.eased, "Tighten the bend at a steady rate, then ease out the same way."),
            option("Bloss", "g3", s.eased, "Make the start and end of each bend more gradual."))),
        div("noodle-block noodle-section-title", "Connect"),
        field("angle", "Ramp angle", s.angle, {
            unit: "°", min: 0, max: c.maxAngle, range: [0, Math.max(15, s.angle)], precision: c.angleStep,
            preset: s.autoAngle ? "Automatic, " + format(s.angle) + "°" : undefined,
            ...autoFit("angleAuto", s.autoAngle,
                "Give shared lanes room to split. With Anarchy on, a dedicated lane can continue straight into the ramp."),
            tip: "Set how sharply the ramp leaves or joins the road. At 0° it follows the lane before bending away." }),
        s.autoAngle && (s.alongA || s.existingA) && (s.alongB || s.existingB) && s.angleA !== s.angleB
            ? div("noodle-secondary", "A " + s.angleA + "° · B " + s.angleB + "°") : null,
        field("transition", "End transitions", s.transition, { ...bounded(c.minTransition, c.maxTransition), whole: true, precision: 1, unit: "%",
            tip: "Set how much of the bend to use for each transition. At 25%, the first and last quarters ease you into and out of the turn." }),
        field("spiral", "Spiral length", s.spiral, { ...bounded(c.minSpiral, c.maxSpiral), whole: true, precision: 1, unit: "%",
            tip: "Set how gradually the loop tightens. At 50%, a 100 m loop radius gives a 50 m transition." }));
}

function gradeSettings(s, c) {
    function limit(rail) {
        const id = rail ? "maxRail" : "maxRoad";
        const name = rail ? "Rail" : "Roads";
        const action = rail ? "limitRail" : "limitRoads";
        const enabled = !!(s.gradeLimits && s[action]);
        const value = s[id];
        const label = (rail ? "Rail" : "Road") + " grade limit";
        return field(id, name, value, { unit: "%", min: 0, max: c.maxGrade, range: [0, Math.max(rail ? 5 : 12, value)],
            precision: c.gradeStep, prefix: button(enabled ? "On" : "Off", action,
                "noodle-quiet noodle-fit" + (enabled ? " noodle-selected" : ""), !s.gradeLimits,
                !s.gradeLimits ? "Turn on grade limits above to use this setting." :
                enabled ? "Turn off this grade limit." : "Apply this limit to climbs and descents.",
                { "aria-label": label, "aria-pressed": enabled }),
            tip: "Set the steepest climb or descent. A 6% grade rises or falls 6 m over 100 m." });
    }
    return div("noodle-block noodle-grade-settings",
        div("noodle-row noodle-line",
            checkbox("Enable grade limits", s.gradeLimits, "gradeLimits",
                "Block builds that exceed your road or rail limits, even with Anarchy on."),
            div("noodle-flex"),
            iconButton("Reset grade limits", "reset", "gradeDefaults",
                "Turn off limits and restore " + format(c.roadDefault) + "% for roads and " + format(c.railDefault) + "% for rail.")),
        limit(false), limit(true));
}

function slopeControls(s) {
    if (!s.picked || s.placing) return null;
    const crest = s.slopeMode === 1, end = s.slopeMode === 2, fixed = end && s.fromEnd ? "B" : "A";
    const free = s.freeA || s.freeB, inside = s.affectedNodes > 0;
    const cap = !s.byHeight && !!s.limitHeight && (end || crest);
    const z = s.elevation;
    const grade = percent(s.outboundGrade ?? s.grade);
    const readout = crest && s.returnGrade != null ? grade + " → " + percent(s.returnGrade) : grade;
    const summary = !s.profiles && z?.length > 1 && plot("elevation", profileName(s),
        readout, z, Math.min(...z) - .1, Math.max(...z) + .1, -1, s.distances);
    return stack("noodle-slope",
        div("noodle-row noodle-shape-row", toggle(
            option("Fixed ends", "slope-between", !crest && !end, "Keep both end heights. Smooth the slope between them."),
            option("Crest or dip", "slope-crest", crest, inside ? "Add a high or low point. Both ends stay fixed." :
                "Choose a longer stretch with at least one node between the ends.", !inside),
            option("Free end", "slope-end", end, free ? "Keep one end fixed and raise or lower the other." :
                "Select an open end to change its height.", !free))),
        inside ? row("Interior nodes", toggle(
            option("Keep", "nodes-keep", !s.slideNodes, "Change heights only. The high or low point stays on an existing node. This turns off the height limit."),
            option("Slide", "nodes-slide", s.slideNodes, "Slide nodes along the route to place the flat section. Junctions, corners and changes of road type stay in place."))) : null,
        end ? row("Hold in place", toggle(
            option("A", "hold-a", !s.fromEnd, s.freeB ? "Keep A fixed and adjust the height of B." : "B is connected and has to stay fixed.", !s.freeB),
            option("B", "hold-b", s.fromEnd, s.freeA ? "Keep B fixed and adjust the height of A." : "A is connected and has to stay fixed.", !s.freeA))) : null,
        end || crest ? div("noodle-block",
            row("Elevation", toggle(
                option("Grade %", "byGrade", !s.byHeight, "Hold the grade from " + fixed + " along the approach."),
                option("Height m", "byHeight", s.byHeight, "Set the height change from " + fixed + "."))),
            s.byHeight || cap ? stepField(false, s.elevationStep) : null,
            s.byHeight ? field("rise", "Rise from " + fixed, s.rise, { range: amount(s.rise, 25), precision: s.elevationStep || 1.25,
                tip: crest ? "Set a positive rise for a crest or a negative one for a dip, measured from A." :
                    "Raise the open end with a positive value or lower it with a negative one." }) :
                field("grade", crest ? "Approach grade" : "Grade", s.grade, { range: amount(s.grade, 10), unit: "%",
                tip: "Set the slope from " + fixed + (crest ? " to the crest or dip." : " to the open end.") })) : null,
        inside && (end || crest) && !s.byHeight ? row("Height limit", toggle(
            option("Off", "limit-off", !cap, "Keep the chosen grade for the full approach."),
            option(crest ? "Return" : "Hold", "limit-on", cap, crest ?
                "Level off at your limit, then slope back to B." :
                "Level off at your limit and stay flat to the open end."))) : null,
        cap ? field("limit", s.grade < 0 ? "Max drop" : "Max rise", s.heightLimit, {
            range: [.01, Math.max(25, s.heightLimit)], min: .01, precision: .25,
            tip: "Set the height change from " + fixed + " in metres. A short stretch may end before it reaches this height." }) : null,
        cap ? div("noodle-row noodle-limit-readout", div("noodle-label", s.limited ? "Level after" : "Height change"),
            div("noodle-reading", s.limited ? metres(s.levelStart) : signed(s.rise) + " m")) : null,
        crest && !cap && s.peakMax > s.peakMin ? field("peak", "Position", s.peak, { ...bounded(s.peakMin, s.peakMax),
            precision: s.slideNodes ? .1 : .5, tip: "Distance from A to the crest or dip." + (s.slideNodes ? "" : " Choose Slide to move between nodes.") }) : null,
        crest && s.deckLimit > 0 ? field("deck", "Level run", s.deck, { ...bounded(0, s.deckLimit),
            precision: s.slideNodes ? .1 : .5, tip: "Length of the flat section before the return to B." + (s.slideNodes ? "" : " Choose Slide for precise positioning.") }) : null,
        s.easeLimit > 0 ? field("ease", "Ease length", s.ease, { ...bounded(0, s.easeLimit),
            ...autoFit("easeAuto", s.autoEase, "Use a quarter of the available length to ease into the slope at each end."),
            tip: "Use a longer distance for a gentler change in slope. Set 0 for a constant grade." }) : null,
        summary ? h("div", { className: "noodle-block noodle-slope-profile", ...help(crest ?
            "The first grade leads from A to the crest or dip. The second leads back to B." :
            "The profile runs from A to B. A positive grade rises towards B.") }, summary,
            div("noodle-row noodle-distance", div("noodle-from", "A"), div("noodle-to", "B"))) : null);
}

function pickPrompt(s) {
    switch (s.mode || 0) {
        case 0:
            if (!s.a) return "Pick point A on a road, track or path.";
            return "Point A selected. " + (s.path ? "Pick point B on a path." : s.rail ?
                "Pick B on a matching " + (s.backA ? "two-way" : "one-way") + " track." : "Pick the destination lane at B.");
        case 1: return "Pick a point on a road, track or path for the new branch.";
        case 2: return "Pick the open end of a two-way road, track or path to split it.";
        case 5: return s.picked ? "Pick the other end. Leave at least one node between A and B." :
            "Pick two nodes on a road, track or path to smooth the bends between them.";
        case 6:
            if (!s.picked) return "Pick the open end of a one-way road or track, or an open path end.";
            if (s.path) return "Pick an open end on another path.";
            return s.rail ? "Pick a matching one-way track with traffic going the other way." :
                "Pick a one-way road with traffic going the other way.";
        case 7: return s.picked ? "Pick a connected node to set the other end of the slope." :
            "Pick two nodes on a road, track or path to adjust the slope between them.";
        case 8: return s.picked ? "Pick the other end of the stretch to copy." :
            "Pick two nodes on a road, track or path to mark the stretch to copy.";
    }
}

function forkAlignment(s) {
    const divide = s.mode === 2, turn = s.bearing ?? 0, shift = s.across ?? 0;
    return [
        field("bearing", "Turn", turn, {
            unit: "°", icon: "rotate", ...(divide ? bounded(-90, 90) : { range: amount(turn, 45) }),
            tip: divide ? "Turn both arms together. Positive angles turn right as you look away from the junction." :
                "Rotate the two-way section. At 0° it follows the average direction of the two approaches." }),
        field("across", "Side offset", shift, {
            icon: "offset", range: amount(shift, 30),
            tip: divide ? "Shift both arms left or right without changing the gap. Positive values move them right." :
                "Shift the meeting point and the two-way section left or right. Positive values move them right." })
    ];
}

function network(s, c, open) {
    const split = s.mode === 1;
    if (s.mode === 7) return slopeControls(s);
    if (s.mode === 8) return stack("noodle-network",
            row("Side from A", sideToggle(s.right, side => "To the " + side + " when looking from A toward B.")),
            field("gap", "Edge gap", s.gap, { min: s.gapFloor ?? 0, range: [s.gapFloor ?? 0, Math.max(50, s.gap)], precision: .5,
                tip: "Use a negative gap to overlap the edges. Drag across the original to switch sides." }),
            row("Direction", toggle(
                option("Same", "copySame", !s.flipCopy, "Run traffic the same way as the original."),
                option("Opposite", "copyOpposite", s.flipCopy, "Reverse the direction of the copy."))));
    if (s.mode === 5 || s.mode === 6) {
        if (!s.picked || s.placing) return null;
        if (s.mode === 5) return stack("noodle-network",
            field("smoothing", "Smoothing length", s.smoothing, { min: 0, range: [0, Math.max(400, s.smoothing)], precision: 1,
                tip: "Increase this to smooth out longer bends. Set 0 to pass through every node." }),
            field("bend", "Bend", s.bend, { range: amount(s.bend, 60),
                tip: "Move the middle of the curve sideways. Both ends stay in place." }),
            row("Node heights", toggle(option("Keep", "preserve", !s.evenGrade, "Keep each node at its original height."),
                option("Smooth", "even", s.evenGrade, "Ease into a steady slope and match the grade at each connected end."))));
        return stack("noodle-network",
            !s.path && s.outbound && s.inbound ? div("noodle-summary", s.outbound + " outbound · " + s.inbound + " inbound") : null,
            roadControl(s, c, "firstRoad", open),
            field("taper", "Merge length", s.taper, { min: .001, range: [1, Math.max(300, s.taper)],
                tip: "Give the approaches more or less room to curve towards each other." }),
            field("run", "Two-way length", s.run, { min: .001, range: [1, Math.max(300, s.run)],
                tip: "Set how far the two-way section continues past the merge." }),
            ...forkAlignment(s),
            vertical(s));
    }
    const move = s.mode === 3 ? stack("noodle-influence",
        div("noodle-row noodle-shape-row", toggle(
            option("Elastic", "spread", s.spread, "Let nearby nodes follow as you drag. Adjust Stiffness to control how much they move."),
            option(s.selectedNodes > 1 ? "Selection" : "One node", "single", !s.spread && !s.whole, "Move only the selected nodes. Keep their neighbours in place."),
            option(s.path ? "Whole path" : s.rail ? "Whole track" : "Whole road", "whole", s.whole, "Slide an unconnected stretch without changing its shape."))),
        div("noodle-row noodle-selection",
            div("noodle-label", s.selectedNodes ? s.selectedNodes + (s.selectedNodes === 1 ? " node selected" : " nodes selected") :
                s.interiorMove ? "Point between nodes" : "Shift-click to select multiple nodes"),
            s.picked ? button("Clear", "reset", "noodle-quiet", false, "Clear the selection and discard any preview.") : null),
        s.spread ? field("stiffness", "Stiffness", s.stiffness ?? 45, {
            unit: "%", ...bounded(0, 100), precision: 1,
            tip: (s.adjusting || s.canRetune ? "Adjust the last drag. " : "") +
                "Raise stiffness to move fewer nearby nodes. Lower it for a wider, smoother bend." }) : null,
        s.canMark ? row("Corner", toggle(option("Smooth", "corner", !s.corner, "Round off the turn at this node. You can also Alt-click it on the map.", !s.corner),
            option("Sharp", "corner", s.corner, "Allow a sharp turn here. You can also Alt-click the node on the map.", s.corner))) : null) : null;

    const ramp = split ? div("noodle-row noodle-ramp-direction",
        s.path ? toggle(option("Forward", "exit", !s.onRamp, "Branch along the path."),
            option("Reverse", "entry", s.onRamp, "Branch in the opposite direction.")) :
        toggle(option(s.rail ? "Branch off" : "Off-ramp", "exit", !s.onRamp, s.rail ? "Start a one-way track from the main line." : "Leave the main road and continue alongside it."),
            option(s.rail ? "Join" : "On-ramp", "entry", s.onRamp, s.rail ? "Bring a one-way track into the main line." : "Join the outside lane of the main road.")),
        s.picked ? sideToggle(s.right, side => s.rail || s.path ? "Put the branch on the " + side + " as you travel along the main line." :
            "Branch from the driver’s " + side + ". On a two-way road, pick the side carrying the traffic you want.") : null) : null;
    if (!s.picked) return s.mode === 2 ? null : stack("noodle-network", ramp, move);
    if (s.mode === 3 && s.adjusting) return stack("noodle-network", move);
    if (s.mode === 3) return stack("noodle-network", move, div("noodle-block",
        field("along", s.path ? "Along path" : s.rail ? "Along track" : "Along road", s.along, { tip: "Move forward or backward along the original direction." }),
        field("across", "Side offset", s.across, { tip: "Use a negative value to move left or a positive one to move right." }),
        stepField(false, s.elevationStep),
        field("height", "Height change", s.height, { range: amount(s.height),
            tip: "Raise or lower the node relative to its original height." })));
    const n = s.splitLanes, through = s.throughLanes, wide = s.commonLanes;
    const main = s.onRamp ? through + " → " + wide : wide + " → " + through;
    const action = s.rampChange, laneCount = n === 1 ? "a lane" : lanes(n);
    const change = s.onRamp ? "after the merge" : "before the exit";
    const floor = split ? s.gapFloor ?? 0 : 0;
    const first = split && (s.path || s.rail || s.sharedRamp) ? null : roadControl(s, c, "firstRoad", open, "role");
    const second = roadControl(s, c, "secondRoad", open, "role");
    return stack("noodle-network", ramp,
        split ? second : first, split ? first : second,
        s.path || split && s.rail ? null : split ? div("noodle-block noodle-lane-policy",
            field("lanes", "Ramp lanes", n, { min: 1, max: s.rampLimit, whole: true, unit: "",
                restore: () => {
                    set("lanes", n);
                    if (s.firstChoice) set("firstRoad", s.firstChoice);
                    if (s.secondChoice) set("secondRoad", s.secondChoice);
                },
                tip: "Choose how many lanes leave or join the main road. The ramp type updates to match." }),
            s.sharedRamp ? div("noodle-summary", "Shared ramp · Keep both approaches") : div("noodle-row noodle-policy-heading", div("noodle-label", "Main road lanes"), div("noodle-summary", main)),
            s.sharedRamp ? null : div("noodle-row noodle-policy", toggle(
                option("Auto", "ramp-auto", action === 2, "Use a regular road with the right lane count. If none is available, keep the main road and share its outside lane."),
                option("Add " + n, "ramp-add", action === 1, "Widen the main road by " + laneCount + " " + change + "."),
                option("Keep", "ramp-keep", action === 0, "Keep the main road the same width. Through traffic can share the ramp lane."),
                option("Remove " + n, "ramp-remove", action === -1, "Use " + laneCount + " for the ramp by narrowing the main road " +
                    (s.onRamp ? "before the merge." : "after the exit."), s.outbound < 2))))
            : div("noodle-summary", s.outbound + " outbound · " + s.inbound + " inbound"),
        div("noodle-block",
            field("gap", s.path ? "Path gap" : s.rail ? "Track gap" : split ? "Road gap" : "Median gap", s.gap, { min: floor, range: [floor, Math.max(s.gap, 60)],
                prefix: split && !s.rail && !s.path ? button("Tangent", "tangentRamp", "noodle-quiet noodle-fit" + (s.tangentRamp ? " noodle-selected" : ""),
                    false, s.tangentRamp ? "Go back to the gap you set before choosing Tangent." :
                        "Continue straight from the outside lane as the main road bends away. This sets the gap to " + format(s.tangentGap) + " m.",
                        { "aria-pressed": !!s.tangentRamp }) : null,
                tip: s.path ? "Set the gap between the path edges." : s.rail ? "Set the gap between the outer edges of the tracks." : split ? "Set how far the ramp runs from the main road. A negative gap brings their edges closer together." :
                    "Space between the road edges. At zero, the edges touch." }),
            split ? field("rampAngle", "Branch angle", s.rampAngle || 0, {
                ...bounded(0, 90), precision: .5, unit: "°", icon: "rotate",
                tip: "Turn the straight run outwards on the selected side. Use 0° for a parallel branch." }) : null,
            ...(split ? [] : forkAlignment(s)),
            field("taper", split && s.tangentRamp ? "Level length" : "Taper length", s.taper, { min: .001, range: [1, Math.max(s.taper, 300)],
                tip: split && s.tangentRamp ? "Set how far the ramp stays level before the slope starts." : "Allow more distance for a gentler split or merge." }),
            field("run", "Straight run", s.run, { min: 0, range: [0, Math.max(s.run, 300)],
                tip: s.path ? "Set the length of straight path beyond the taper." : s.rail ? "Set the length of straight track beyond the taper." : "Set the length of the straight section beyond the taper." })),
        vertical(s));
}

function examples(inspect, close) {
    const visit = key => () => { close(); command("visit-" + key); };
    const pair = (a, keyA, b, keyB) => div("noodle-row noodle-example-row", button(a, visit(keyA)), button(b, visit(keyB)));
    return div("noodle-block",
        div("noodle-section-title", "Practice roads"),
        div("noodle-secondary noodle-explain", "Load an example to replace this draft."),
        div("noodle-examples",
            pair("One-lane ramp", "ramp", "Balanced ramp", "balance"),
            pair("Lane ends", "ends", "Lane begins", "begins"),
            pair("Loop over", "loop", "Loop under", "under"),
            pair("Curved ends", "curve", "Bridge", "bridge"),
            pair("Straight entry loop", "tangent", "5 → 4 + 1", "five"),
            pair("Off-ramp", "split", "On-ramp", "entry"),
            pair("Add a lane", "entry-mid", "Smooth", "smooth"),
            pair("Merge parallel", "merge", "Merge angled", "angled"),
            pair("Divide", "divide", "Move", "move"),
            pair("Draw", "draw", "Move together", "together"),
            pair("Move a group", "group", "Slide road ends", "slide"),
            pair("Ramp on a bend", "bend-exit", "Parallel copy", "offset"),
            pair("Slope up", "crest", "Slope down", "dip"),
            pair("Road sizes", "types", "Centre", "centre"),
            inspect ? button("Resume test batch", "continueBatch", "noodle-auto") : null));
}

function Markers() {
    const data = JSON.parse(useValue(markers) || "{}");
    if (!data.count && !data.gradeCount) return null;
    return div("noodle-markers", ...(data.before || []).slice(0, data.gradeCount || 0).map((value, i) =>
        h("div", { key: "grade-" + i, className: "noodle-section-grade",
            style: { left: (data.gradeX[i] / 100) + "vw", top: (data.gradeY[i] / 100) + "vh" },
            "aria-label": "Before " + percent(value) + ", after " + percent(data.after[i]) },
            percent(value), div("noodle-new-grade", "→ " + percent(data.after[i])))),
        ...(data.icons || []).slice(0, data.count || 0).map((glyph, i) =>
        h("div", { key: glyph, className: "noodle-pin noodle-pin-" + glyph + (data.hot[i] ? " noodle-hot" : ""),
            style: { left: (data.x[i] / 100) + "vw", top: (data.y[i] / 100) + "vh" } }, icon(glyph))));
}
function QuickOptions({ state: s, history }) {
    const draw = s.mode === 4, snap = !s.mode || s.mode === 1 || s.mode === 3 || draw;
    return div("noodle-quick", div("noodle-row noodle-switches",
        snap ? iconButton("Snap", "snap", "snap", draw ?
            "Snap to roads, tracks and paths, including junctions and tunnel ends." : s.mode === 3 ?
            "Snap to nodes and move in half-metre steps. Turn off to drag freely." :
            "Snap to nearby nodes. Turn off to pick a point between nodes.", s.snap) : null,
        draw ? iconButton("Angles", "angle", "snapAxis", "Snap to straight lines and right angles.", s.snapAxis !== false) : null,
        iconButton("Curvature comb", "comb", "comb", "Longer teeth mark tighter turns. Look for sudden changes to spot a kink.", s.comb),
        iconButton(profileName(s), "profiles", "profiles", "Check height, grade and bends. Hover over a graph, Min or Max to find that spot on the map.", s.profiles),
        iconButton("Underground", "underground", "underground", s.underground ?
            "Return to the surface." : "See and select roads, tracks and paths in tunnels.", s.underground),
        div("noodle-flex"), history));
}

const stepField = (defaults, value) => field(defaults ? "defaultStep" : "step",
    defaults ? "Default step" : "Elevation step", value || 10, {
        min: .001, icon: "step", tip: (defaults ? "Set the starting elevation step for all tools." :
            "Set the height and clearance step. Use [ and ] while drawing.") +
            " Type metres or cycle through 1.25, 2.5, 5 and 10 m." });

function AboutPanel({ close }) {
    const number = useValue(version);
    const link = (label, destination, tip) => button(
        div("noodle-row noodle-about-link", div("noodle-row noodle-label", label,
            destination === "support" ? icon("noodles") : null), icon("right")),
        () => trigger("noodle", "openLink", destination), "noodle-about-button", false, tip,
        { "aria-label": label });
    return div("noodle-panel noodle-inspector noodle-about",
        div("noodle-row noodle-header", div("noodle-title", "About Noodle"),
            iconButton("Close About", "close", close, "Return to the tool.")),
        stack("noodle-content",
            div("noodle-row noodle-about-title", icon(logo),
                div("noodle-label", div("noodle-section-title", "Noodle · Road & Rail Tools"),
                    div("noodle-secondary", "By Akshay Verma")),
                number ? div("noodle-secondary", "v" + number) : null),
            link("Documentation", "guide", "Open the Noodle wiki on GitHub."),
            link("Feedback", "feedback", "Report a bug or suggest an idea on GitHub Issues."),
            div("noodle-block", div("noodle-section-title", "Credits"),
                row("Network Tools", div("noodle-secondary", "Luca Rager · yenyang")),
                row("Network Multitool", div("noodle-secondary", "macsergey")),
                row("Icons", div("noodle-secondary", "Heroicons")))),
        actions(link("Buy me a bowl of noodles", "support", "Open Akshay’s Buy Me a Coffee page.")));
}

function HelpPanel({ state: s, mode, close }) {
    const toggleShortcut = useValue(shortcut);
    const note = [
        "Green arrows show which way traffic can travel on the new connection. " +
            (s.canReverseA || s.canReverseB ? "Use Flip A or Flip B to curve toward the other approach at that end. " : "") +
            (s.rail ? "Match one-way track with one-way track. Double track can also join a shared two-way track of the same kind. Use Underground to pick tunnel ends." :
            "For a loop, drag the rim to resize it or the centre to move it. Brackets around A or B mark the centre of an extra bend."),
        s.path ? "Choose the side of the new path. Change the gap and taper to give the fork more room." :
            s.rail ? "Branch off sends traffic out. Join brings it in. Change the gap and taper to give the switch more room." : "Choose Tangent to continue a lane straight as the road bends away. Add widens the shared section. Remove narrows the section without the ramp. Keep shares the outside lane.",
        (s.path ? "Each arm starts with the original path type." : s.rail ? "The two tracks carry traffic in opposite directions." :
            "A zero gap brings the road edges together.") +
            " Drag the curved arrow to turn both arms or the double chevrons to shift them sideways. Use the gap handle to change their spacing.",
        "Shift-click to add or remove a node. Alt-click a node to switch between sharp and smooth. In Elastic mode, raise Stiffness to move fewer neighbours. Applying a stiffness change after a drag adds a separate undo step. Esc cancels a drag. Ctrl+Z undoes one edit and Ctrl+Y redoes it.",
        (s.path ? "Use Create intersections to join paths at the same height." : s.rail ? "Snap a point to add a track junction. Crossing without a snap keeps the tracks separate." :
            "Check Create intersections to join a road at its side or cross it at the same height. Uncheck it to keep the roads separate.") +
            " Press Enter or click the last point to pause. Choose Extend to keep drawing. Use [ and ] for the next point’s elevation.",
        "Leave a node between A and B. The green line shows the proposed centre. Drag the middle to adjust the bend. Undo and Redo follow your edits across Smooth, Move and Slope.",
        s.path ? "Choose two open path ends. For one-way bicycle paths, choose one incoming and one outgoing end." :
            s.rail ? "Choose one incoming track and one outgoing track of the same kind. Auto uses double track when available." : "Each side keeps its lane count. Use Turn and Side offset to line up the new road with the rest of your network.",
        "Each section shows its current grade → proposed grade from A to B. Zoom in to separate nearby labels. Slide places a crest or dip between nodes. Undo and Redo also cover Move and Smooth.",
        "Click another grey node to move B. The gap is measured between the nearest edges. Switching sides keeps the direction you chose. If an inside corner overlaps, reduce the gap."
    ];
    return div("noodle-panel noodle-inspector",
        div("noodle-row noodle-header", div("noodle-title", "Help · " + modes[mode]), iconButton("Hide help", "close", close, "Close help.")),
        div("noodle-content",
            div("noodle-guide", instructions[mode]), div("noodle-explain", note[mode]),
            div("noodle-block noodle-shortcuts",
                row((mode ? s.picked : s.a) ? "Undo last pick" : "Return to toolbar", div("noodle-secondary", "Right-click")),
                row("Keep draft in toolbar", div("noodle-secondary", "Esc")),
                row("Toggle Noodle", div("noodle-secondary", toggleShortcut || "Unassigned"))),
            s.practice ? examples(s.inspect, close) : null));
}

function Workspace({ state: s, catalog: c }) {
    const [menu, setMenu] = useState("");
    const [tip, setTip] = useState(null);
    const [notice, setNotice] = useState("");
    const mode = s.mode || 0, picked = mode ? s.picked : !!s.a;
    const complete = !!s.historyReview || (mode === 4 ? s.pointCount >= 2 : mode ? picked && !s.placing : !!s.b);
    const plots = s.length > 0 && s.curvature?.length > 1 && s.curvature.length === s.elevation?.length;
    const details = s.advanced;
    const showPlots = plots && !!s.profiles;
    const canBuild = complete && s.canBuild && !s.dragging;
    const apply = s.needsReview || s.historyReview ? "confirm-" + s.reviewRevision : mode === 4 && !s.review ? "buildDraw" : "build";
    const action = s.historyReview ? s.historyReview > 0 ? "Confirm redo" : "Confirm undo" :
        s.needsReview ? "Confirm changes" : mode === 3 ? s.adjusting ? "Apply stiffness" : "Move" :
        mode === 5 ? "Apply smoothing" : mode === 7 ? "Apply slope" : "Build";
    const advisory = s.canBuild && s.routingNote ? div("noodle-move-note", s.routingNote) : null;
    const info = s.error || (s.status && !s.status.startsWith("Built ") ? s.status : "") ||
        (mode ? instructions[mode] : s.a ? s.path ? "Pick a point on a path at B." : s.rail ? s.backA ? "Pick a matching two-way track at B." :
            "Pick a matching one-way track at B." : "Choose the destination lane at B." : instructions[0]);
    const buildTip = s.needsReview ? "Apply the preview, including the extra changes marked in orange." : mode === 4 && !complete ? "Place at least two points." :
        canBuild ? s.routingNote || (mode === 4 && !s.review ? "Build up to the last point you placed." : mode === 8 ? "Build the parallel copy and leave the original in place." : mode === 3 || mode === 5 || mode === 7 ? "Apply the preview as one new undo step." : s.path ? "Build the path shown in the preview." : s.rail ? "Build the track shown in the preview." : "Build the road shown in the preview.") : info;
    useEffect(() => {
        if (!s.status?.startsWith("Built ")) { setNotice(""); return; }
        setNotice(s.status);
        const timer = setTimeout(() => setNotice(""), 2300);
        return () => clearTimeout(timer);
    }, [s.status]);
    useEffect(() => { setMenu(""); setTip(null); }, [mode, picked, complete, s.toolbarOnly]);
    useEffect(() => { setTip(null); }, [s.balanced, s.changeA, s.changeB, s.road, s.byHeight]);
    // Cohtml sometimes receives a key before Unity. Numeric and search
    // fields own their keys. Finishing a drawing never builds it.
    const drawing = mode === 4 && !s.review && !s.dragging && (!menu || menu === "about") && s.pointCount >= 2;
    useEffect(() => {
        function finish(e) {
            if (e.defaultPrevented || e.isComposing || e.repeat ||
                e.ctrlKey || e.altKey || e.metaKey || e.shiftKey || e.target?.isContentEditable ||
                /^(input|textarea|select)$/i.test(e.target?.tagName)) return;
            if (cancelEdit(e)) {
                if (s.toolbarOnly) return;
                e.preventDefault();
                if (menu === "about") { close(); return; }
                // Unity handles pending moves and history reviews before
                // closing a tool. Never forward Escape as a toolbar toggle.
                if (mode !== 3 && !s.moveBusy && !s.historyReview) command("collapse");
                return;
            }
            if (!drawing || !confirmEdit(e) || /^button$/i.test(e.target?.tagName)) return;
            e.preventDefault();
            command("finish");
        }
        document.addEventListener("keydown", finish);
        return () => document.removeEventListener("keydown", finish);
    }, [drawing, mode, menu, s.toolbarOnly, s.moveBusy, s.historyReview]);
    function open(id) { setMenu(menu === id ? "" : id); setTip(null); }
    function close() { setMenu(""); setTip(null); }
    useAboutEscape(menu === "about" && !s.toolbarOnly, close);
    function hover(e) {
        let node = e.target;
        while (node && node !== e.currentTarget) {
            const text = node.getAttribute?.("data-noodle-tip");
            if (text) {
                const rect = node.getBoundingClientRect();
                const panel = node.closest?.(".noodle-panel");
                // Anchor outside the open panels, even when changing tools
                // with the picker open. Leave room above low controls.
                const parent = panel?.parentNode?.querySelector?.(".noodle-picker") ||
                    (panel?.classList?.contains("noodle-tools") ? panel.parentNode?.querySelector?.(".noodle-editor") : panel);
                const bounds = parent?.getBoundingClientRect() || rect;
                const right = bounds.left > window.innerWidth * .5 && !parent?.classList?.contains("noodle-picker");
                const anchor = right ? { left: "auto", right: (window.innerWidth - bounds.left + 12) + "px" } :
                    { left: (bounds.right + 12) + "px" };
                const title = node.getAttribute?.("data-noodle-title");
                const below = rect.top > window.innerHeight * .65 && rect.bottom;
                const top = below ? "auto" : Math.max(8, rect.top) + "px";
                const bottom = below ? Math.max(8, window.innerHeight - rect.bottom) + "px" : "auto";
                if (tip?.text !== text || tip.title !== title || tip.style.top !== top || tip.style.bottom !== bottom ||
                    tip.style.left !== anchor.left || tip.style.right !== anchor.right)
                    setTip({ text, title, style: { ...anchor, top, bottom } });
                return;
            }
            node = node.parentNode;
        }
        setTip(null);
    }
    const shown = tip?.text || notice || (!menu && s.hint) || "";

    const tab = i => {
        const id = modes[i].toLowerCase(), label = modes[i];
        const selected = !s.toolbarOnly && mode === i;
        return button(icon(id), selected ? "collapse" : i === 1 ? "split" : id,
            "noodle-tool" + (selected ? " noodle-selected" : ""), false, instructions[i],
            { "aria-label": label, "aria-pressed": selected, "data-noodle-title": label });
    };
    const workspace = { className: "noodle-workspace", onMouseOver: hover, onMouseMove: hover,
        onMouseLeave: () => setTip(null), onFocus: hover, onBlur: () => setTip(null),
        onWheel: () => setTip(null), onMouseDown: () => setTip(null) };
    const toolbar = h("div", { className: "noodle-panel noodle-tools", role: "toolbar", "aria-label": "Noodle tools",
        "aria-orientation": "vertical" }, ...toolbarOrder.map(tab));
    const tooltip = shown ? h("div", { className: "noodle-tooltip", role: "tooltip", style: tip?.style },
        tip?.title ? div("noodle-tooltip-title", tip.title) : null, shown) : null;
    if (s.toolbarOnly) return h("div", workspace, toolbar, tooltip);
    const prompt = !complete && pickPrompt(s);
    const controls = mode === 4 ? drawControls(s, c, open) : mode ? network(s, c, open) : stack("noodle-connect",
        roadControl(s, c, "road", open), shape(s), alignment(s),
        laneChanges(s, c, open), s.b ? vertical(s) : null);
    const helpOpen = menu === "help", aboutOpen = menu === "about";
    const spec = menu && !helpOpen && !aboutOpen && pickerSpec(s, c, menu);
    const settingsOpen = details && !menu;
    const build = () => button(named(s.needsReview || s.exceedsGrade ? "warning" : mode === 3 ? "move" : "build", action),
        apply, "noodle-build" + (s.needsReview ? " noodle-review" : s.exceedsGrade ? " noodle-over-limit" : ""),
        !canBuild, buildTip, { "aria-label": action === "Move" ? "Apply move" : action });
    const pendingMove = mode === 3 && complete;
    const showBuild = s.historyReview || mode === 4 || complete && (mode !== 3 || !s.dragging && !s.moveBusy);
    // Move, Parallel and Loop expose editable values before a full selection.
    const editable = showBuild || mode === 3 || mode === 8 || !mode && (s.a || s.loop);
    const reset = editable && s.canReset && !s.historyReview && !s.dragging && !s.moveBusy ?
        button("Reset", "resetValues", "", false, "Restore the tool’s default values and keep your selection.") : null;
    const secondary = s.historyReview ? button("Cancel", "cancelHistory", "noodle-quiet", false,
        "Keep the current network and history position.") :
        pendingMove ? button("Cancel", "discardMove", "noodle-quiet", false, "Discard this preview and keep the selection.") :
        mode === 4 && !s.review && s.canClose ? button(named("loop", "Join ends"), "closeRoad", "noodle-quiet", false,
            "Join the last point to the first. You can also click the first point.") :
        mode === 4 && s.review && !s.tiedEnd ? button(s.closed ? "Reopen" : "Extend", "extend", "noodle-quiet", false,
            "Continue drawing from the last point.") : null;
    const note = !s.historyReview && (mode === 3 || mode === 5 || mode === 7) &&
        (s.moveNote || (pendingMove && showBuild && !canBuild && (s.status || s.error) ? info : ""));
    const history = mode === 3 || mode === 5 || mode === 7 ? div("noodle-row",
        ...["Undo", "Redo"].map((label, i) => button(icon(i ? "redo" : "undo"),
            i ? "redoMove" : "undoMove", "noodle-action", pendingMove || s.dragging || s.moveBusy || !(i ? s.canRedo : s.canUndo),
            pendingMove ? "Apply or cancel the preview first." :
            label + " the last " + (i ? "undone " : "") + "Move, Smooth or Slope edit. " + (i ? "Ctrl+Y" : "Ctrl+Z"),
            { "aria-label": label }))) : null;
    return h("div", workspace, toolbar, h(Markers, {}),
        div("noodle-panel noodle-editor",
            div("noodle-row noodle-header",
                button(h(Bowl, { active: true }), () => open("about"), "noodle-quiet noodle-about-toggle", false,
                    "Version, documentation, feedback and credits.", { "aria-label": "About Noodle", "aria-expanded": aboutOpen }),
                div("noodle-title", modes[mode]),
                iconButton("Settings", "advanced", () => { close(); if (!details || settingsOpen) command("advanced"); },
                    "Change defaults and grade limits for all tools.", settingsOpen),
                iconButton("Help", "help", () => open("help"), s.practice ? "See how this tool works or try a practice example." : "See how to use this tool and which shortcuts work here.", helpOpen),
                iconButton("Close", "close", "collapse", "Keep your draft and return to the toolbar. Reopen this tool to continue.")),
            s.historyReview ? null : h(QuickOptions, { state: s, history }),
            s.historyReview ? null : div("noodle-content",
                prompt ? div("noodle-prompt", prompt) : null,
                controls),
            actions(advisory, note && !advisory ? div("noodle-move-note", note) : null,
                showBuild || reset ? div("noodle-row noodle-footer",
                    showBuild ? secondary : null, reset, showBuild ? build() : null) : null)),
        spec ? h(RoadMenu, { key: menu, spec, catalog: c, close, scrolled: () => setTip(null) }) : null,
        aboutOpen ? h(AboutPanel, { close }) : helpOpen ? h(HelpPanel, { state: s, mode, close }) :
            !spec && (details || showPlots) ? div("noodle-panel noodle-inspector" + (details ? "" : " noodle-profile-panel"),
            div("noodle-row noodle-header", div("noodle-title", details ? "Settings" : profileName(s)),
                details ? iconButton("Reset tool settings", "reset", "settingsDefaults",
                    "Reset the tool settings. Your draft and grade limits stay as they are.") : null,
                iconButton("Hide", "close", details ? "advanced" : "profiles", details ? "Close settings and return to the tool." : "Close the profile.")),
            div("noodle-content",
                details ? advanced(s, c) : null,
                details ? gradeSettings(s, c) : null,
                showPlots ? h(Profiles, { state: s, key: s.profileRevision }) : null,
                showPlots && s.loop && s.secondPass > s.firstPass ? div("noodle-row noodle-crossing-summary",
                    div("noodle-pass-key"), div("noodle-label", s.over ? "Return above entry" : "Entry above return"),
                    div("noodle-reading", format(s.clearance) + " m")) : null)) : null,
        tooltip);
}

function Panel() {
    const s = JSON.parse(useValue(preview));
    const c = JSON.parse(useValue(catalog));
    return s.active ? h(Workspace, { state: s, catalog: c }) : null;
}
// Opening the toolbar and choosing a tool can be minutes apart. Each bowl
// gets its own first appearance, even if the game remounts the controls.
const played = new Set();
function Bowl({ active, launcher = false }) {
    const sheet = useRef(null);
    const place = launcher ? "launcher" : "header";
    const still = "url('" + iconHost + logo + ".svg')";
    useEffect(() => {
        const image = sheet.current;
        if (!active || played.has(place) || !image) return;
        const clip = image.parentNode;
        let start, request, width, rowHeight;
        function finish() {
            image.style.opacity = "0";
            clip.style.backgroundImage = still;
        }
        function animate() {
            // Cohtml can lay out a newly mounted button a frame late. Use
            // a clipped image with pixel offsets instead of percentage
            // background positioning on the button.
            if (start === undefined) {
                const bounds = clip.getBoundingClientRect();
                if (!bounds.width || !bounds.height) {
                    request = requestAnimationFrame(animate);
                    return;
                }
                played.add(place);
                width = bounds.width;
                // Export-LogoAnimation packs each 96px frame with a 6px gutter below.
                rowHeight = bounds.height * 102 / 96;
                image.style.width = 12 * width + "px";
                image.style.height = 10 * rowHeight + "px";
                image.style.opacity = "1";
                clip.style.backgroundImage = "none";
                start = Date.now();
            }
            const frame = Math.floor((Date.now() - start) / 20);
            if (frame >= 120) return finish();
            image.style.left = -(frame % 12) * width + "px";
            image.style.top = -Math.floor(frame / 12) * rowHeight + "px";
            request = requestAnimationFrame(animate);
        }
        request = requestAnimationFrame(animate);
        return () => { cancelAnimationFrame(request); finish(); };
    }, [active, place]);
    return h("div", { className: "noodle-icon noodle-icon-logo-small noodle-bowl" + (launcher ? " noodle-launcher-bowl" : ""),
        "aria-hidden": true, style: { backgroundImage: still } },
        h("img", { ref: sheet, className: "noodle-sheet", src: iconHost + "logo-animation.png", alt: "" }));
}
function Launcher() {
    const s = JSON.parse(useValue(preview));
    const ui = window["cs2/ui"];
    const toggleShortcut = useValue(shortcut);
    const title = toggleShortcut ? "Noodle · " + toggleShortcut : "Noodle";
    const bowl = h(Bowl, { key: "launcher", launcher: true, active: !!s.active });
    if (ui?.Button && ui?.Tooltip) return h(ui.Tooltip, { tooltip: title, delayTime: 0, direction: "down" },
        h(ui.Button, { variant: "floating", onSelect: () => command(s.active ? "cancel" : "open"),
            selected: !!s.active, "aria-label": "Noodle" }, bowl));
    return div("noodle-launcher", button(bowl, s.active ? "cancel" : "open", s.active ? "noodle-selected" : "", false,
        title, { "aria-label": "Noodle", "aria-pressed": !!s.active, title }));
}

export const hasCSS = true;
export default function register(registry) {
    registry.append("GameTopLeft", Launcher);
    registry.append("Game", Panel);
}
