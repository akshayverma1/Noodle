// Observe the real component tree in test-panel. Computed fields such as
// s["back" + end] and dynamic map icons are invisible to a plain text search.
import { readFileSync, readdirSync } from "node:fs";

const folder = new URL("../../src/Noodle.Mod/", import.meta.url);
const read = file => readFileSync(new URL(file, folder), "utf8");
const ui = read("ConnectUISystem.cs");
const classes = new Set(), commands = new Set(), bindings = new Set();
const reads = { PanelState: new Set(), PanelCatalog: new Set() };

export function observe(type, props) {
    if (props?.className) for (const name of props.className.split(/\s+/)) classes.add(name);
    if (type?.name !== "Workspace") return;
    for (const [prop, fields] of [["state", reads.PanelState], ["catalog", reads.PanelCatalog]]) {
        props[prop] = new Proxy(props[prop], {
            get(target, key) {
                if (typeof key === "string") fields.add(key);
                return target[key];
            }
        });
    }
}

export function binding(kind, name, value) {
    bindings.add(kind + ":" + name);
    if (name === "command") commands.add(value);
}

function missing(title, expected, observed) {
    const absent = [...expected].filter(key => !observed.has(key));
    if (absent.length) console.log("  " + title + " — " + absent.sort().join(", "));
}

export function report() {
    console.log("Panel coverage including Smoke. Unseen items may need an additional test.");
    // The registered components also read the payload before creating Workspace.
    // These reads (including the visibility guard) happen outside its proxy.
    for (const [, body] of read("Noodle.mjs").matchAll(/function (?:Launcher|Panel)\(\) \{([\s\S]*?)\n\}/g))
        for (const [, key] of body.matchAll(/\bs\.(\w+)/g)) reads.PanelState.add(key);
    for (const [name, observed] of Object.entries(reads)) {
        const body = ui.split("struct " + name)[1].split("}")[0];
        const fields = new Set([...body.matchAll(/public \w+(?:\[\])? ([\w, ]+);/g)]
            .flatMap(match => match[1].split(/,\s*/)));
        console.log("  " + name + " — " + fields.size + " fields, " + observed.size + " distinct reads");
        missing("Unexercised fields", fields, observed);
        missing("Reads without a C# field", observed, fields);
    }
    const registered = new Set([...ui.matchAll(/new (Value|Trigger)Binding<\w+>\("noodle", "(\w+)"/g)]
        .map(([, kind, key]) => kind + ":" + key));
    missing("Unexercised bindings", registered, bindings);
    missing("Unregistered bindings", bindings, registered);

    const icons = new Set(readdirSync(new URL("Icons/", folder)).filter(file => file.endsWith(".svg"))
        .map(file => file.slice(0, -4)));
    const glyphs = new Set([...classes].filter(x => x.startsWith("noodle-icon-")).map(x => x.slice(12)));
    const handles = read("MapHandles.cs").match(/Symbols\s*=\s*\{([^}]+)\}/)[1];
    for (const [, glyph] of handles.matchAll(/"([\w-]+)"/g)) glyphs.add(glyph);
    missing("Unexercised icons", icons, glyphs);
    missing("Missing icons", glyphs, icons);
    const css = new Set([...read("Noodle.css").matchAll(/\.(noodle-[\w-]+)/g)].map(m => m[1]));
    missing("Unexercised CSS classes", css, classes);

    // This is a spelling check, not proof that the current mode accepts the command.
    const literals = new Set(readdirSync(folder).filter(file => file.endsWith(".cs"))
        .flatMap(file => [...read(file).matchAll(/"([^"\n]*)"/g)].map(m => m[1])));
    const keys = new Set([...commands].map(cmd => cmd.replace(/^set-(\w+):.*$/, "$1")
        .replace(/^(visit-|road-|favourite-|confirm-).+$/, "$1")));
    console.log("  Observed " + bindings.size + " bindings, " + keys.size + " command keys and " + glyphs.size + " icons");
    missing("Commands without a matching C# literal", keys, literals);
}
