// Optional real-browser measurements. Run node tools/panel-lab.mjs --check-layout.
// The shell, sample catalogue and React bindings are supplied by the local lab.
export async function checkPicker(catalog, state, render) {
    const tick = () => new Promise(resolve => setTimeout(resolve, 80));
    const one = selector => document.querySelector(selector);
    const all = selector => Array.from(document.querySelectorAll(selector));
    const buttons = () => all(".noodle-picker .noodle-list-item");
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
        const switches = one(".noodle-switches");
        edge(rect(switches.firstElementChild).left, rect(switches).left, "First quick button");
        edge(rect(switches).right, rect(switches.lastElementChild).right, "Last quick button");
        const content = rect(one(".noodle-editor .noodle-content"));
        edge(rect(switches).left - content.left, 14 * rem, "Left panel padding");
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
    await click(one('[aria-label="Elevation step"]'));
    checkControlEdges();
    await click(one('[aria-label="Elevation step"]'));
    const control = rect(one(".noodle-road-link"));
    check(rect(one(".noodle-road-link .noodle-caption")).top >= control.top &&
        rect(one(".noodle-road-line .noodle-road-name")).bottom <= control.bottom + 1, "Auto caption clipped");
    await change("Connector road");
    checkControlEdges();
    const picker = one(".noodle-picker"), box = rect(picker), rows = buttons();
    check(box.right <= innerWidth + 1 && box.bottom <= innerHeight + 1 &&
        box.left >= rect(one(".noodle-editor")).right, "Picker outside the viewport or covering the editor");
    check(rows.length === 120 && !button("Next") && !button("Previous"), "Roads split across pages");
    const first = ["One-Lane One-Way Highway", "Oak Avenue", "Four-Lane Two-Way Highway"];
    first.forEach((name, i) => {
        check(rows[i].innerText.includes(name) && rect(rows[i]).bottom <= box.bottom, "Missing recommendation " + name);
        fits(rows[i].querySelector(".noodle-secondary"));
        fits(rows[i].querySelector(".noodle-road-name"));
    });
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
    await click(buttons()[0]);
    check(state.road === 1 && !one(".noodle-picker"), "One-lane recommendation");
    await change("Connector road");
    await click(button("Auto"));
    check(state.road === 0, "Restore Auto");

    Object.assign(state, { rail: true, sourceA: 11, sourceB: 12, suggestedRoad: 11, countA: 1,
        countB: 1, connectorLanes: 1, backA: 1, backB: 1 });
    render();
    await tick();
    await change("Connector track");
    check(buttons().length === 2 && !button("Highways"), "Train recommendations");
    fits(one(".noodle-road-link .noodle-caption"));
    check(rect(buttons()[1]).bottom <= rect(one(".noodle-picker")).bottom, "Track choices clipped");
    await click(buttons()[1]);
    check(state.road === 12, "Select a track");
    Object.assign(state, { mode: 4, rail: false, placing: true });
    render();
    await tick();
    async function checkMark(label) {
        const control = () => one('[role="checkbox"][aria-label="' + label + '"]');
        const box = () => rect(control().querySelector(".noodle-check"));
        const bounds = box(), row = rect(control());
        const mark = control().querySelector(".noodle-icon-check");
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
    Object.assign(state, { advanced: true, gradeLimits: true });
    render();
    await tick();
    checkControlEdges();
    await checkMark("Enable grade limits");
    Object.assign(state, { advanced: false, gradeLimits: false });
    render();
    await tick();
    await change("Road or track");
    for (const name of ["All", "Highways", "Streets", "Tracks"]) fits(button(name));
    await click(button("Tracks"));
    check(buttons().length === 8, "Track filter");
    await click(buttons()[6]);
    check(state.drawRoad === 16 && state.rail, "Draw a subway track");
    fits(one(".noodle-road-link .noodle-caption"));
    for (const [mode, label, count] of [[1, "Branch track", 1], [2, "Outbound track", 1], [6, "Two-way track", 2]]) {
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
    }
    for (const mode of [2, 3, 5, 6, 7, 8]) {
        Object.assign(state, { mode, rail: false, picked: true, placing: mode === 3, slopeMode: 1, freeA: true, freeB: true });
        render();
        await tick();
        checkControlEdges();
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
    check(limits[0].textContent === "Min -10.32%" && limits[1].textContent === "Max +7.3%", "Loop grade range");
    check(rect(limits[0]).right < rect(limits[1]).left && rect(limits[0]).bottom <= rect(one(".noodle-curvature")).top,
        "Grade range overlaps another label");
    all(".noodle-profiles .noodle-row").forEach(fits);
    for (const [el, sample] of [[limits[0], 3], [limits[1], 1]]) {
        el.dispatchEvent(new MouseEvent("mouseover", { bubbles: true }));
        await tick();
        check(state.cursor === sample && all(".noodle-probe").length === 3, "Hovering grade did not locate the sample");
        for (const probe of all(".noodle-probe")) {
            const grid = rect(probe.parentNode), marker = rect(probe);
            const x = grid.left + grid.width * state.distances[sample] / state.length;
            check(Math.abs((marker.left + marker.right) / 2 - x) < 1, "Probe does not line up with the grade");
        }
        el.dispatchEvent(new MouseEvent("mouseout", { bubbles: true }));
        await tick();
        check(state.cursor === -1 && !one(".noodle-probe"), "Grade probe left behind");
    }
    const grid = one(".noodle-grade .noodle-grid");
    grid.dispatchEvent(new MouseEvent("mousemove", { bubbles: true, clientX: rect(grid).left + .08 * rect(grid).width }));
    await tick();
    check(state.cursor === 1, "Graph selected the wrong distance");
    state.profileRevision++;
    render();
    await tick();
    check(!one(".noodle-probe"), "Probe retained across different paths");
    check(!spacing.size, Array.from(spacing).join(", "));
    return innerWidth + " x " + innerHeight + " with centred checkboxes, aligned controls, 120 roads, 8 tracks and loop grade markers";
}
