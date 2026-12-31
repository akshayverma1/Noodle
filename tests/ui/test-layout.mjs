// Optional real-browser measurements. Run node tools/panel-lab.mjs --check-layout.
// The shell, sample catalogue and React bindings are supplied by the local lab.
export async function checkPicker(catalog, state, render) {
    const tick = () => new Promise(resolve => setTimeout(resolve, 80));
    const one = selector => document.querySelector(selector);
    const all = selector => Array.from(document.querySelectorAll(selector));
    const buttons = (group = "all") => all(".noodle-picker .noodle-" + group + " .noodle-list-item");
    const button = label => all(".noodle-picker button").find(el => el.textContent === label);
    const rect = el => el.getBoundingClientRect();
    function check(ok, message) { if (!ok) throw new Error(message); }
    function fits(el) { check(el.scrollWidth <= el.clientWidth + 1, el.innerText + " overflows its box"); }
    async function click(el) { el.click(); await tick(); }
    const change = name => click(one('[aria-label="Change ' + name + '"]'));
    const spacing = new Set();
    function checkControlEdges() {
        const rem = parseFloat(getComputedStyle(document.documentElement).fontSize);
        function edge(actual, target, name) {
            if (Math.abs(actual - target) > .25) spacing.add(name + " by " + ((actual - target) / rem).toFixed(1) + " rem");
        }
        const quick = one(".noodle-quick"), box = rect(quick), panel = rect(one(".noodle-editor"));
        check(!one(".noodle-editor .noodle-content > .noodle-distance"), "Duplicate length in the main panel");
        check(one(".noodle-header .noodle-icon-logo-small") && one(".noodle-launcher .noodle-icon-logo-small"),
            "Launcher and panel should share the small logo");
        const switches = one(".noodle-switches");
        const border = getComputedStyle(quick);
        check(border.borderBottomStyle === "solid" && parseFloat(border.borderBottomWidth) >= 1, "Missing divider");
        edge(box.left, panel.left, "Divider left");
        edge(box.right, panel.right, "Divider right");
        edge(rect(switches).top - box.top, box.bottom - parseFloat(border.borderBottomWidth) - rect(switches).bottom,
            "Quick row vertical padding");
        edge(panel.right - rect(switches).right, 14 * rem, "Right panel padding");
        for (const b of switches.querySelectorAll("button")) {
            edge(rect(b).width, 32 * rem, "Quick button width");
            if (b.previousElementSibling?.matches("button"))
                edge(rect(b).left - rect(b.previousElementSibling).right, 4 * rem, "Quick button gap");
        }
        const redo = switches.querySelector('[aria-label="Redo"]');
        if (redo) edge(rect(redo).right, rect(switches).right, "History right edge");
        edge(rect(switches.firstElementChild).left, rect(switches).left, "First quick button");
        edge(rect(switches).right, rect(switches.lastElementChild).right, "Last quick button");
        if (!one(".noodle-editor .noodle-content")) {
            check(state.mode >= 5 && !state.picked && one(".noodle-points .noodle-pending"), "Missing tool controls");
            fits(one(".noodle-points"));
            return;
        }
        const content = rect(one(".noodle-editor .noodle-content"));
        if (!state.mode && !state.historyReview && one(".noodle-connect")) {
            const choices = all(".noodle-connect .noodle-shape-row button");
            check(choices.map(b => b.textContent).join("|") === "Best fit|Curve|Straight|Loop", "Missing Connect shape");
            for (const b of choices) {
                const label = rect(b.querySelector("span")), box = rect(b);
                check(label.width > 0 && label.left >= box.left - 1 && label.right <= box.right + 1 &&
                    box.left >= content.left - 1 && box.right <= content.right + 1, "Clipped shape " + b.textContent);
            }
        }
        edge(rect(switches).left - content.left, 14 * rem, "Left panel padding");
        const first = one(".noodle-editor .noodle-content > :first-child");
        edge(rect(first).top - content.top, 14 * rem, "Top inset in tool " + state.mode);
        for (const track of all(".noodle-track")) {
            const label = rect(track.parentElement), rail = rect(track.querySelector(".noodle-rail"));
            edge(rail.left, label.left, "Slider start");
            edge(rail.right, label.right, "Slider end");
        }
        for (const group of all(".noodle-editor .noodle-stack, .noodle-editor .noodle-block")) {
            if (!group.firstElementChild) continue;
            const style = getComputedStyle(group);
            edge(rect(group.firstElementChild).top - rect(group).top,
                parseFloat(style.paddingTop) + parseFloat(style.borderTopWidth), "Leading margin in " + group.className);
            if (group.classList.contains("noodle-block") && group.previousElementSibling)
                edge(rect(group).top - rect(group.previousElementSibling).bottom, parseFloat(style.paddingTop),
                    "Divider spacing in " + group.className);
        }
        const prompt = one(".noodle-editor .noodle-prompt");
        if (prompt) {
            check(getComputedStyle(prompt).backgroundColor === "rgba(0, 0, 0, 0)" &&
                getComputedStyle(prompt).color === "rgb(186, 206, 224)", "Instruction should read as secondary text");
            if (prompt.nextElementSibling)
                edge(rect(prompt.nextElementSibling).top - rect(prompt).bottom, 8 * rem, "Gap below instruction");
            else edge(content.bottom - rect(prompt).bottom, 14 * rem, "Prompt bottom inset");
            check(!one(".noodle-editor .noodle-actions"), "Empty action bar in tool " + state.mode);
        }
        const selector = one(".noodle-connect > .noodle-road-link, .noodle-draw > .noodle-road-link");
        for (const tray of all(".noodle-lane-change .noodle-toggle, .noodle-node-tools .noodle-toggle")) {
            edge(rect(tray.firstElementChild).left - rect(tray).left,
                rect(tray).right - rect(tray.lastElementChild).right, "Uneven control insets");
            Array.from(tray.children).forEach(fits);
        }
        if (selector) {
            edge(rect(selector).top - (prompt ? rect(prompt).bottom : content.top),
                (prompt ? 8 : 14) * rem, "Road selector inset");
            const next = selector.nextElementSibling;
            check(!next.classList.contains("noodle-block"), "Unexpected divider after selector");
            edge(rect(next).top - rect(selector).bottom, 8 * rem, "Gap after road selector");
        }
        for (const el of all(".noodle-editor .noodle-shape-row, .noodle-editor .noodle-ramp-direction, .noodle-editor .noodle-policy")) {
            edge(rect(el).left, rect(switches).left, "Left edge in tool " + state.mode);
            edge(rect(el).right, rect(switches).right, "Right edge in tool " + state.mode);
        }
        for (const group of all(".noodle-toggle")) {
            const box = rect(group), row = group.parentElement;
            edge(rect(group.firstElementChild).left - box.left, 2 * rem, "First segment " + group.firstElementChild.textContent);
            edge(box.right - rect(group.lastElementChild).right, 2 * rem, "Last segment " + group.lastElementChild.textContent);
            if (row.matches(".noodle-shape-row, .noodle-policy, .noodle-ramp-direction, .noodle-choice")) {
                edge(rect(row.firstElementChild).left, rect(row).left, "Left edge " + row.firstElementChild.textContent);
                edge(rect(row).right, rect(row.lastElementChild).right, "Right edge " + row.lastElementChild.textContent);
            }
        }
    }

    Object.assign(state, { road: 0, sourceA: 6, sourceB: 9, suggestedRoad: 6, alongA: false, alongB: false,
        backA: 2, backB: 2, changeA: 0, changeB: 0, balanced: false, connectorLanes: 2 });
    const existing = catalog.groups.filter(group => group === 1 || group === 2).length;
    for (let i = existing + 1; i <= 120; ++i) {
        catalog.names.push("Highway " + i);
        catalog.widths.push(12);
        catalog.groups.push(1);
        catalog.counts.push(2);
        catalog.back.push(0);
        catalog.custom.push(true);
    }
    render();
    await tick();
    await document.fonts.ready;
    checkControlEdges();
    const fill = el => getComputedStyle(el).backgroundColor;
    const secondary = fill(one(".noodle-editor .noodle-road-link"));
    await click(one('[aria-label="About Noodle"]'));
    const about = one(".noodle-about");
    check(about && rect(about).bottom <= innerHeight && rect(about).left > rect(one(".noodle-editor")).right,
        "About should fit beside the editor");
    all(".noodle-about .noodle-row").forEach(fits);
    check(about.querySelector(".noodle-actions button").textContent === "Buy me a bowl of noodles" &&
        about.querySelector(".noodle-actions .noodle-icon-noodles"), "Missing support link or bowl icon");
    await click(one('[aria-label="Close About"]'));
    check(!one(".noodle-about"), "Close About");
    const swap = one(".noodle-points .noodle-fit");
    check(swap?.textContent === "Switch" && fill(swap) === secondary && all(".noodle-footer button").length === 1 &&
        one(".noodle-footer .noodle-build"), "Expected a compact Switch in the selection row and Build in the footer");
    state.canReset = true;
    render();
    await tick();
    all(".noodle-footer button").forEach(fits);
    const reset = one(".noodle-footer button"), build = one(".noodle-footer .noodle-build");
    const size = parseFloat(getComputedStyle(document.documentElement).fontSize);
    check(reset.textContent === "Reset" && fill(reset) === secondary && rect(reset).width < 70 * size &&
        Math.abs(rect(build).left - rect(reset).right - 8 * size) < .25 &&
        Math.abs(rect(build).right - rect(one(".noodle-footer")).right) < .25 &&
        fill(build) === "rgb(17, 120, 93)", "Reset should fit the label and leave the rest for Build");
    fits(reset);
    state.canReset = false;
    const increments = all('.noodle-editor .noodle-increment[aria-disabled="false"]');
    check(secondary === "rgb(41, 65, 84)" && increments.length >= 2 && increments.every(el => fill(el) === secondary),
        "Enabled plus and minus buttons should match the road picker");
    function checkPointBadges(pendingId) {
        for (const badge of all(".noodle-points .noodle-badge")) {
            const id = badge.getAttribute("aria-label"), glyph = badge.firstElementChild;
            const selected = id === "A" ? "rgb(110, 216, 255)" : "rgb(255, 182, 96)";
            check(getComputedStyle(glyph).maskImage.includes("/" + id.toLowerCase() + ".svg") &&
                fill(glyph) === "rgb(20, 40, 58)" && fill(badge) === (id === pendingId ? "rgb(152, 173, 189)" : selected),
                "Wrong endpoint icon or colour for " + id);
        }
    }
    const endpoints = { a: state.a, b: state.b, snap: state.snap };
    for (const a of [0, 1]) {
        Object.assign(state, { a, b: 0, snap: !!a });
        render();
        await tick();
        checkControlEdges();
        check(fill(one('.noodle-switches [aria-label="Snap"]')) === (state.snap ? "rgb(20, 123, 168)" : secondary),
            "Snap should use the secondary fill when off and the selected fill when on");
        const prompt = one(".noodle-points");
        const instruction = Array.from(prompt.children, el =>
            el.querySelector(".noodle-badge")?.getAttribute("aria-label") ||
            el.getAttribute("aria-label") || el.textContent).filter(Boolean).join(" ");
        check(instruction === (a ? "A Pick point B" : "Pick point A on a road, track or path."), "Missing Connect instruction");
        checkPointBadges(a ? "B" : "A");
        fits(prompt);
    }
    Object.assign(state, endpoints);
    render();
    await tick();
    const ends = rect(one(".noodle-points")), centre = rect(one(".noodle-points .noodle-fit"));
    check(all(".noodle-points .noodle-point-line").length === 2 &&
        Math.abs(centre.left + centre.right - ends.left - ends.right) < 1, "Switch should be centred between A and B");
    for (const id of ["A", "B"]) {
        const select = () => one('.noodle-points [aria-label="Reselect ' + id + '"]');
        const left = rect(select()).left;
        await click(select());
        check(select().querySelector(".noodle-pending") && Math.abs(rect(select()).left - left) < 1 &&
            !one(".noodle-points .noodle-fit"), "Repicking should keep the active point in place");
        checkPointBadges(id);
        fits(one(".noodle-points"));
        await click(select());
        check(one(".noodle-points .noodle-fit"), "Cancelling reselection should restore Switch");
        checkPointBadges();
    }
    check(!one('[aria-label="Elevation step"]'), "Unexpected elevation step in Connect grade mode");
    const control = rect(one(".noodle-road-link"));
    check(rect(one(".noodle-road-link .noodle-caption")).top >= control.top &&
        rect(one(".noodle-road-line .noodle-road-name")).bottom <= control.bottom + 1, "Auto caption clipped");
    await change("Connector road");
    checkControlEdges();
    const picker = one(".noodle-picker"), box = rect(picker), rows = buttons();
    check(box.right <= innerWidth + 1 && box.bottom <= innerHeight + 1 &&
        box.left >= rect(one(".noodle-editor")).right, "Picker outside the viewport or covering the editor");
    check(rows.length === 120 && !button("Next") && !button("Previous"), "Roads split across pages");
    const input = one(".noodle-search"), lens = rect(one(".noodle-search-box .noodle-icon"));
    check(lens.left > rect(input).left && lens.right < rect(input).left + parseFloat(getComputedStyle(input).paddingLeft) &&
        lens.top > rect(input).top && lens.bottom < rect(input).bottom, "Search icon should sit inside the input");
    const first = ["Oak Avenue", "Four-Lane Two-Way Highway", "One-Lane One-Way Highway"];
    const shown = [...buttons("recommended"), ...buttons("favourites")];
    first.forEach((name, i) => {
        const row = shown[i], star = row.nextElementSibling, ends = row.querySelector(".noodle-road-end");
        check(row.innerText.includes(name) && rect(row).bottom <= box.bottom, "Missing recommendation " + name);
        check(star.matches(".noodle-favourite") && rect(star).right < box.right, "Star outside the picker");
        const saved = star.getAttribute("aria-pressed") === "true";
        const glyph = star.firstElementChild;
        if (ends) check(rect(ends).right <= rect(star).left + .25 &&
            Math.abs(rect(glyph).left - rect(ends).right - 6 * size) < .25,
            "Keep one small gap between the endpoint badge and star");
        check(getComputedStyle(glyph).maskImage.includes(saved ? "/starFilled.svg" : "/star.svg") &&
            (!saved || fill(glyph) === "rgb(255, 203, 98)"), "Missing favourites icon or fill");
        check(fill(row) === "rgba(0, 0, 0, 0)" && fill(star) === fill(row) &&
            fill(row.parentElement) !== fill(row) && rect(row).right === rect(star).left,
            "The star and the network name should share one continuous background");
        fits(row.querySelector(".noodle-secondary"));
        fits(row.querySelector(".noodle-road-name"));
    });
    await click(shown[0].nextElementSibling);
    check(buttons("favourites").length === 2 && buttons().length === 120 &&
        buttons("recommended")[0].nextElementSibling.getAttribute("aria-pressed") === "true",
        "Starring A should keep the picker open and update both lists");
    await click(buttons("favourites")[1].nextElementSibling);
    check(buttons("favourites").length === 1, "Unstarring should remove just the favourite");
    const list = one(".noodle-road-list"), pinned = one(".noodle-recommended"), before = rect(pinned);
    check(list.scrollHeight > list.clientHeight && list.clientHeight > 2 * rect(rows[0]).height, "No scroll space");
    rows[3].dispatchEvent(new MouseEvent("mouseover", { bubbles: true }));
    await tick();
    const tip = rect(one(".noodle-tooltip"));
    check(tip.left >= box.right && tip.right <= innerWidth + 1, "Tooltip obscures the list or clips");
    for (const y of [43, list.scrollHeight]) {
        list.scrollTop = y;
        list.dispatchEvent(new Event("scroll"));
        await tick();
        check(list.scrollTop > 0 && !one(".noodle-tooltip"), "List did not scroll or left an old tooltip");
        check(rect(pinned).top === before.top && rect(pinned).bottom === before.bottom &&
            rect(picker).height === box.height, "Scrolling moved Recommended or resized the picker");
    }
    check(rect(rows.at(-1)).bottom <= rect(list).bottom + 1, "Last item clipped");
    await click(button("Streets"));
    check(buttons().length === 2, "Street filter");
    await click(button("All"));
    check(one(".noodle-road-list").scrollTop === 0, "Old scroll position after filtering");
    await click(buttons("favourites")[0]);
    check(state.road === 1 && !one(".noodle-picker"), "One-lane recommendation");
    await change("Connector road");
    await click(button("Auto"));
    check(state.road === 0, "Restore Auto");

    Object.assign(state, { rail: true, sourceA: 11, sourceB: 12, suggestedRoad: 11, countA: 1,
        countB: 1, connectorLanes: 1, backA: 1, backB: 1 });
    render();
    await tick();
    await change("Connector track");
    check(buttons().length === 3 && !button("Highways"), "Train recommendations");
    fits(one('[aria-label="Search tracks"]'));
    fits(one(".noodle-road-link .noodle-caption"));
    check(rect(buttons()[2]).bottom <= rect(one(".noodle-picker")).bottom, "Track choices clipped");
    await click(buttons("favourites")[0]);
    check(state.road === 12, "Select a track");
    Object.assign(state, { mode: 4, rail: false, placing: true, autoGrade: true, canReset: true, needsReview: true });
    render();
    await tick();
    check(all(".noodle-footer button").length === 3, "Draw footer should fit Join ends, Reset and Confirm changes");
    fits(one(".noodle-footer"));
    all(".noodle-footer button").forEach(fits);
    Object.assign(state, { canReset: false, needsReview: false });
    const step = one('[aria-label="Elevation step"]');
    check(step?.tagName === "INPUT" && step.closest(".noodle-field").previousElementSibling.matches(".noodle-shape-row"),
        "Draw step should immediately follow the elevation modes");
    async function checkMark(label) {
        const control = () => one('[role="checkbox"][aria-label="' + label + '"]');
        const box = () => rect(control().querySelector(".noodle-check"));
        const bounds = box(), row = rect(control());
        const mark = control().querySelector(".noodle-icon-check");
        // Keyboard focus shares the transparent row and white outline with hover.
        control().focus({ preventScroll: true });
        check(getComputedStyle(control()).backgroundColor === "rgba(0, 0, 0, 0)" &&
            getComputedStyle(control()).color === "rgb(255, 255, 255)" &&
            getComputedStyle(control().querySelector(".noodle-check")).borderTopColor === "rgb(255, 255, 255)",
            label + " should highlight its label and outline only");
        control().blur();
        check(mark && getComputedStyle(mark).backgroundImage.includes("/check.svg"), label + " has no check icon");
        const image = new Image();
        image.src = getComputedStyle(mark).backgroundImage.slice(5, -2);
        await image.decode();
        const center = (a, b) => Math.abs((a.left + a.right - b.left - b.right) / 2) < .25 &&
            Math.abs((a.top + a.bottom - b.top - b.bottom) / 2) < .25;
        check(center(bounds, rect(mark)), label + " tick is off centre");
        await click(control());
        check(control().getAttribute("aria-checked") === "false" && !control().querySelector(".noodle-icon-check"),
            label + " shows an unchecked tick");
        check(center(bounds, box()) && Math.abs(row.width - rect(control()).width) < .25, label + " moved on toggle");
        await click(control());
        check(center(bounds, rect(control().querySelector(".noodle-icon-check"))), label + " moved on recheck");
    }
    await checkMark("Create intersections");
    Object.assign(state, { advanced: true, gradeLimits: true, autoAngle: true, angle: 0, reach: 0,
        roadBuilderAvailable: true, autoCreateRoads: true });
    render();
    await tick();
    checkControlEdges();
    await checkMark("Enable grade limits");
    fits(one('[aria-label="Automatically create roads with Road Builder"]'));
    const setting = one(".noodle-road-builder"), note = rect(setting.querySelector(".noodle-secondary"));
    const checkbox = rect(setting.querySelector(".noodle-check"));
    check(note.left > checkbox.right && note.top - checkbox.bottom < rect(setting.nextElementSibling).top - note.bottom,
        "Road Builder note should sit under its label and closer to its checkbox than to Ramp angle");
    check(rect(setting.nextElementSibling).top - note.bottom + parseFloat(getComputedStyle(setting.lastElementChild).paddingBottom)
        >= 19.9 * size, "Missing space after the Road Builder note");
    for (const [label, shown] of [["Reach", "∞"], ["Ramp angle", "0"]]) {
        const field = one('input[aria-label="' + label + '"]');
        const unit = field.parentElement.querySelector(".noodle-unit");
        check(field.value === shown && getComputedStyle(field).color === "rgb(151, 174, 191)" &&
            getComputedStyle(unit).color === getComputedStyle(field).color, label + " preset should be muted");
    }
    Object.assign(state, { advanced: false, gradeLimits: false });
    render();
    await tick();
    await change("Road, track or path");
    for (const name of ["All", "Highways", "Streets", "Tracks", "Paths"]) fits(button(name));
    await click(button("Tracks"));
    check(buttons().length === 8, "Track filter");
    await click(buttons()[6]);
    check(state.drawRoad === 16 && state.rail, "Draw a subway track");
    fits(one(".noodle-road-link .noodle-caption"));
    for (const [mode, label, count] of [[1, "Branch track", 3], [2, "Outbound track", 1], [6, "Two-way track", 2]]) {
        Object.assign(state, { mode, trackKind: 4, picked: true, rail: true, placing: false, firstRoad: mode === 2 ? 15 : 16,
            secondRoad: 15, firstChoice: 0, secondChoice: 0, outbound: 1, inbound: 1, bearing: 0 });
        render();
        await tick();
        const editor = one(".noodle-editor");
        check(rect(editor).bottom <= innerHeight + 1 && rect(editor).left >= 0, label + " off screen");
        all(".noodle-editor .noodle-toggle button").forEach(fits);
        check(!one(".noodle-lane-policy") && !editor.innerText.includes("Tangent"), "Road controls on track");
        await change(label);
        check(buttons().length === count, label + " choices");
        await click(buttons()[0]);
    }
    for (const picked of [false, true]) {
        Object.assign(state, { mode: 1, trackKind: 0, picked, rail: false, placing: false, onRamp: false,
            rampChange: 2, laneAction: 0, commonLanes: 2, throughLanes: 2, rampLimit: 2,
            splitLanes: 1, outbound: 2, inbound: 1, firstRoad: 6, secondRoad: 1 });
        render();
        await tick();
        checkControlEdges();
        const row = rect(one(".noodle-ramp-direction"));
        const groups = all(".noodle-ramp-direction .noodle-toggle").map(rect);
        check(groups.length === (picked ? 2 : 1) && Math.abs(groups[0].left - row.left) < 1 &&
            Math.abs(groups.at(-1).right - row.right) < 1, "Ramp controls have uneven margins");
        const choices = all(".noodle-ramp-direction button");
        choices.forEach(fits);
        check(Math.abs(rect(choices[0]).width - rect(choices[1]).width) < 1, "Ramp direction widths");
        if (picked) {
            const links = all(".noodle-network .noodle-road-link");
            check(links.length === 2 && links[0].getAttribute("aria-label") === "Change Ramp road" &&
                links[1].getAttribute("aria-label") === "Change Main road", "Ramp road should come first");
            check(links.every(el => fill(el) === secondary), "Compact road pickers should use the same fill");
            check(fill(one('[aria-label="Decrease Ramp lanes"]')) === "rgb(38, 58, 75)",
                "Disabled minus button should keep the disabled fill");
            const line = one('[data-noodle-title="Road gap"] .noodle-line');
            const gap = line.querySelector(".noodle-icon-gap"), tangent = line.querySelector(".noodle-fit");
            check(gap && tangent && rect(gap).right < rect(tangent).left &&
                getComputedStyle(gap).backgroundImage.includes("/gap.svg"), "Road gap icon or Tangent missing");
            fits(line);
            fits(tangent);
        }
    }
    for (const mode of [2, 3, 5, 6, 7, 8]) {
        Object.assign(state, { mode, rail: false, picked: false, selectedNodes: 0, placing: false, slopeMode: 1 });
        render();
        await tick();
        checkControlEdges();
        const before = mode === 3 && rect(one(".noodle-influence .noodle-field"));
        Object.assign(state, { picked: true, placing: mode === 3, selectedNodes: 1 });
        if (mode === 7) Object.assign(state, { affectedNodes: 0, changeNodes: true, peak: 40, peakMin: .1, peakMax: 79.9,
            deck: 0, deckLimit: 39.9, levelStart: 40, returnLength: 80,
            easeIn: catalog.defaultEase, easeOut: catalog.defaultEase, byHeight: true, rise: 2 });
        render();
        await tick();
        checkControlEdges();
        if (mode === 5 || mode === 7 || mode === 8) {
            const nodes = one(".noodle-slope .noodle-choice, .noodle-network .noodle-choice");
            check(nodes?.textContent === "NodesKeepChange", "Missing node choices in tool " + mode);
            fits(nodes);
        }
        if (mode === 7) {
            const snap = () => one('.noodle-switches [aria-label="Snap"]');
            const wasOn = state.snap;
            await click(snap());
            check(state.snap !== wasOn && snap().getAttribute("aria-pressed") === String(state.snap),
                "Slope Snap button should toggle and show its new state");
            all(".noodle-slope .noodle-option").forEach(fits);
            for (const label of ["Position", "Level run", "Ease in", "Ease out"])
                check(rect(one('.noodle-slope .noodle-track[aria-label="' + label + '"]')).width > 0,
                    "Missing " + label + " slider on a single section");
            for (const label of ["Ease in", "Ease out"]) {
                const row = one('.noodle-slope .noodle-field[data-noodle-title="' + label + '"]');
                fits(row);
                fits(row.querySelector(".noodle-line"));
                check(row.querySelector(".noodle-unit").textContent === "%" && row.querySelector("input").value === "20",
                    "Incorrect " + label + " percentage");
                check(row.querySelector(".noodle-secondary").textContent === "8 / 16 m", "Missing " + label + " distances");
            }
            // Keep the two metre readings beside the label even on long routes.
            Object.assign(state, { levelStart: 4599.5, returnLength: 4449.5 });
            render();
            await tick();
            for (const line of all(".noodle-slope .noodle-line")) {
                const reading = line.querySelector(".noodle-secondary");
                if (!reading) continue;
                const caption = document.createRange(), distance = document.createRange();
                caption.selectNodeContents(line.querySelector(".noodle-label"));
                distance.selectNodeContents(reading);
                check(caption.getClientRects().length === 1 && distance.getClientRects().length === 1 &&
                    rect(distance).left - rect(caption).right >= 4 * parseFloat(getComputedStyle(document.documentElement).fontSize),
                    "Crowded slope distances in " + line.textContent);
            }
        }
        if (mode === 3) {
            check(Math.abs(rect(one(".noodle-influence .noodle-field")).top - before.top) < .25,
                "Selecting a node shifted Stiffness");
            check(one(".noodle-influence + .noodle-block .noodle-field"), "Missing divider before offsets");
        }
        if (mode === 5) {
            state.mixedWidths = true;
            for (let i = 0; i < 4; i++) {
                state.alignment = i;
                render();
                await tick();
                checkControlEdges();
                const tray = one(".noodle-network .noodle-quad");
                check(tray && tray.children.length === 4, "Missing lane alignment options");
                fits(tray.parentElement);
                for (const option of tray.children) {
                    fits(option);
                    check(Math.abs(rect(option).width - rect(tray.firstElementChild).width) < .25, "Uneven lane alignment options");
                }
            }
            state.mixedWidths = false;
        }
        if (mode === 8) {
            for (const flipCopy of [false, true]) {
                Object.assign(state, { flipCopy, right: flipCopy });
                render();
                await tick();
                checkControlEdges();
                const pairs = all(".noodle-network .noodle-choice .noodle-toggle");
                check(pairs.length === 3, "Missing Parallel nodes, side or direction");
                for (const pair of pairs) {
                    const [left, right] = pair.children;
                    fits(left);
                    fits(right);
                    check(Math.abs(rect(left).width - rect(right).width) < .25 &&
                        Math.abs(rect(pair).right - rect(one(".noodle-switches")).right) < .25 &&
                        Math.abs(rect(pair).left - rect(pairs[0]).left) < .25,
                        "Uneven Parallel selector " + pair.textContent);
                }
            }
        }
    }
    state.placing = false;
    for (const [balanced, countA] of [[false, 3], [true, 3], [false, 1]]) {
        Object.assign(state, { mode: 0, alongA: true, balanced, canBalance: countA > 1, countA, connectorLanes: 1, loop: false });
        render();
        await tick();
        checkControlEdges();
        const content = one(".noodle-balance .noodle-named");
        check(content && getComputedStyle(content.querySelector("span")).color === "rgb(255, 255, 255)" &&
            getComputedStyle(content.querySelector(".noodle-icon")).opacity === "1", "Balance icon and label differ");
    }
    state.alongA = false;
    // A loop can be flat at both ends and still have a steep climb and
    // descent. Uneven stations must line up across the plots and the map.
    Object.assign(state, { mode: 0, rail: false, sourceA: 6, sourceB: 9, loop: true, profiles: true,
        gradeLimits: true, exceedsGrade: true, gradeStation: 190, steepest: 10.32, firstPass: 50, secondPass: 145,
        profileRevision: 1, length: 200, curvature: [0, .01, .02, .01, 0], elevation: [24, 25, 32, 25, 24],
        distances: [0, 15, 105, 190, 200], grades: [0, 7.3, 0, -10.32, 0] });
    render();
    await tick();
    checkControlEdges();
    const profile = one(".noodle-profiles"), limits = all(".noodle-extreme");
    check(profile && rect(profile).bottom <= innerHeight && rect(profile).right <= innerWidth, "Profile clipped");
    check(getComputedStyle(profile).backgroundColor === "rgba(0, 0, 0, 0)", "Profile has a nested background");
    const profilePanel = one(".noodle-profile-panel");
    check(fill(profilePanel) === fill(one(".noodle-editor")) &&
        fill(profilePanel.querySelector(".noodle-header")) === fill(one(".noodle-editor .noodle-header")),
        "The profile and main panels should use the same fill");
    fits(profile.parentElement);
    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize);
    const inset = getComputedStyle(one(".noodle-editor .noodle-content"));
    const chart = rect(profile.querySelector(".noodle-grid"));
    check(Math.abs(chart.left - rect(profilePanel).left - parseFloat(inset.paddingLeft)) < .25 &&
        Math.abs(rect(profilePanel).right - chart.right - parseFloat(inset.paddingRight)) < .25 &&
        Math.abs(rect(profile).top - rect(profile.parentElement).top - parseFloat(inset.paddingTop)) < .25 &&
        getComputedStyle(profile.parentElement).paddingBottom === inset.paddingBottom, "Profile and editor insets differ");
    const dividers = all(".noodle-profiles .noodle-profile-divider");
    check(dividers.length === 2 && dividers.every(line => {
        const box = rect(line), above = rect(line.previousElementSibling), below = rect(line.nextElementSibling);
        return box.height >= 1 && Math.abs(box.left - rect(profilePanel).left) < .25 &&
            Math.abs(box.right - rect(profilePanel).right) < .25 &&
            Math.abs(box.top - above.bottom - 14 * rem) < .25 && Math.abs(below.top - box.bottom - 14 * rem) < .25 &&
            getComputedStyle(line).backgroundColor === "rgb(87, 121, 145)";
    }), "Profile dividers should reach both panel edges with 14rem above and below");
    const gradeHeading = one(".noodle-grade .noodle-plot-heading");
    check(limits.length === 2 && limits.every(el => gradeHeading.contains(el)), "Grade range outside heading");
    for (const [el, name, value] of [[limits[0], "Min", "-10.32%"], [limits[1], "Max", "+7.3%"]]) {
        const label = el.querySelector(".noodle-extreme-label"), number = el.querySelector(".noodle-extreme-value");
        check(label.textContent === name && number.textContent === value, "Loop grade range");
        check(Math.abs(rect(label).top - rect(number).top) < 1 &&
            Math.abs(rect(number).left - rect(label).right - 4 * rem) < .25, "Grade label and value should be inline");
    }
    check(Math.abs(rect(limits[1]).left - rect(limits[0]).right - 14 * rem) < .25 &&
        Math.abs(rect(limits[0]).top - rect(limits[1]).top) < 1, "Grade range needs space between Min and Max");
    all(".noodle-profiles .noodle-row").forEach(fits);
    function checkGrade(value) {
        const reading = one(".noodle-grade .noodle-grade-value");
        check(reading?.textContent === value && limits.every(el => getComputedStyle(el).color === "rgba(0, 0, 0, 0)" &&
            getComputedStyle(el.querySelector(".noodle-extreme-value")).color === "rgba(0, 0, 0, 0)"),
            "Grade probe did not replace the range");
        check(rect(reading).right <= rect(gradeHeading).right + 1 && rect(reading).bottom <= rect(gradeHeading).bottom + 1,
            "Grade probe outside heading");
    }
    for (const [el, sample] of [[limits[0], 3], [limits[1], 1]]) {
        el.dispatchEvent(new MouseEvent("mouseover", { bubbles: true }));
        await tick();
        check(state.cursor === sample && all(".noodle-probe").length === 3, "Hovering grade did not locate the sample");
        checkGrade(sample === 3 ? "-10.32%" : "+7.3%");
        for (const probe of all(".noodle-probe")) {
            const grid = rect(probe.parentNode), marker = rect(probe);
            const x = grid.left + grid.width * state.distances[sample] / state.length;
            check(Math.abs((marker.left + marker.right) / 2 - x) < 1, "Probe does not line up with the grade");
        }
        el.dispatchEvent(new MouseEvent("mouseout", { bubbles: true }));
        await tick();
        check(state.cursor === -1 && !one(".noodle-probe"), "Grade probe left behind");
        check(!one(".noodle-grade-value") && limits.every(el => getComputedStyle(el).color !== "rgba(0, 0, 0, 0)"),
            "Grade range did not return after hover");
    }
    const grid = one(".noodle-grade .noodle-grid");
    grid.dispatchEvent(new MouseEvent("mousemove", { bubbles: true, clientX: rect(grid).left + .08 * rect(grid).width }));
    await tick();
    check(state.cursor === 1, "Graph selected the wrong distance");
    checkGrade("+7.3%");
    state.profileRevision++;
    render();
    await tick();
    check(!one(".noodle-probe"), "Probe retained across different paths");
    check(!spacing.size, Array.from(spacing).join(", "));
    return innerWidth + " x " + innerHeight + " with About, Reset, aligned controls, 120 roads, 8 tracks and loop grade markers";
}
