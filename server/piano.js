"use strict";
const byId = id => document.getElementById(id);
const fmt = (n, digits = 0) => n.toLocaleString("en-GB", {maximumFractionDigits: digits});
const gbPair = (value, total) => fmt(value / 1e9, 2) + " / " + fmt(total / 1e9, 2) + " GB";
const stamp = t => new Date(t * 1000).toLocaleString("en-GB", {day:"2-digit", month:"2-digit", hour:"2-digit", minute:"2-digit"});
function rows(id, values, empty, columns) {
    const body = byId(id);
    body.replaceChildren();
    for (const data of values) {
        const row = body.insertRow();
        if (id === "players") row.dataset.rank = data[0];
        for (const value of data) row.insertCell().textContent = value;
    }
    if (!values.length) {
        const cell = body.insertRow().insertCell();
        cell.colSpan = columns;
        cell.textContent = empty;
    }
}
function iconAction(icon, label, action) {
    const paths = {
        download:"M12 3v12m-5-5 5 5 5-5M4 16v5h16v-5",
        exclude:"M4 4h16v4H4zM6 8v12h12V8M9 12h6",
        restore:"M4 5v6h6M4 11a8 8 0 1 1 1 7",
        blacklist:"M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0M6 6l12 12",
        delete:"M3 6h18M9 6V3h6v3M6 6l1 15h10l1-15M10 10v7m4-7v7",
        show:"M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12Zm13 0a3 3 0 1 1-6 0 3 3 0 1 1 6 0",
        hide:"m3 3 18 18M9 5.5c7-2 13 6.5 13 6.5s-1 2-4 4M6 7c-2 2-4 5-4 5s5 9 14 6",
        rank:"m12 3 3 6 6 1-4.5 4.5 1 6-5.5-3-5.5 3 1-6L3 10l6-1z",
        unrank:"m12 3 3 6 6 1-4.5 4.5 1 6-5.5-3-5.5 3 1-6L3 10l6-1zM3 3l18 18",
        replace:"M4 8h15l-4-4M20 16H5l4 4", media:"M3 5h18v14H3zM6 15l4-5 4 4 2-2 3 4"
    };
    const el = document.createElement(typeof action === "string" ? "a" : "button");
    if (typeof action === "string") el.href = action;
    else { el.type = "button"; el.onclick = action; }
    el.className = "icon-action icon-" + icon;
    el.title = label;
    el.setAttribute("aria-label",label);
    const svg = document.createElementNS("http://www.w3.org/2000/svg","svg");
    svg.setAttribute("viewBox","0 0 24 24");
    svg.setAttribute("aria-hidden","true");
    const path = document.createElementNS(svg.namespaceURI,"path");
    path.setAttribute("d",paths[icon]);
    svg.append(path);
    el.append(svg);
    return el;
}

function renderSet(body, group, manage, opened, manageSet) {
    const row = body.insertRow();
    row.className = "set-summary";
    const toggle = document.createElement("button");
    toggle.type = "button";
    toggle.className = "set-toggle";
    toggle.textContent = group.title;
    const title = row.insertCell();
    title.append(toggle);
    if (group.artist) {
        const artist = document.createElement("small");
        artist.textContent = group.artist;
        title.append(artist);
    }
    if (manageSet) {
        const total = group.charts.length;
        const ranked = group.charts.filter(chart => chart.ranked).length;
        const visible = group.charts.filter(chart => !chart.hidden).length;
        const status = document.createElement("small");
        status.className = "set-status";
        status.textContent = [
            ranked === total ? "Ranked" : ranked === 0 ? "Unranked" : ranked + " of " + total + " ranked",
            visible === total ? "Public" : visible === 0 ? "Hidden" : visible + " of " + total + " public"
        ].join(" · ");
        title.append(status);
    }
    row.insertCell().textContent = fmt(group.charts.length);
    row.insertCell().textContent = fmt(group.players);
    const download = row.insertCell();
    if (group.download) download.append(iconAction("download","Download " + group.title + " (.osz)", "/v1/"+group.download));
    else download.textContent = "—";

    const detail = body.insertRow();
    detail.className = "set-detail";
    const cell = detail.insertCell();
    cell.colSpan = row.cells.length;
    if (manageSet) manageSet(cell, group);
    const table = document.createElement("table");
    table.setAttribute("aria-label",group.title + " difficulties");
    const nameOf = chart => chart.title !== group.title && chart.difficulty
        ? chart.title + " · " + chart.difficulty : chart.difficulty || chart.title;
    const columns = [
        ["Difficulty", nameOf], ["Stars", c => c.stars], ["Rank", c => c.ranked ? "Ranked" : "Unranked"],
        ["Players", c => c.players], ["Upvotes", c => c.votes[0]], ["Downvotes", c => c.votes[1]]
    ];
    if (manage) columns.push(["Visibility", c => c.hidden ? "Hidden" : "Public"], ["Downloads", c => c.downloads], ["Actions"]);
    else columns.push(["Download", c => Boolean(c.origin)]);

    const collator = new Intl.Collator(undefined, {numeric:true, sensitivity:"base"});
    const head = table.createTHead().insertRow();
    const entries = table.createTBody();
    const chartRows = [];
    let sortedBy = "Stars";
    let direction = 1;
    function sortRows() {
        const value = columns.find(([label]) => label === sortedBy)[1];
        chartRows.sort((a, b) => {
            const left = value(a.chart), right = value(b.chart);
            if ((left == null) !== (right == null)) return left == null ? 1 : -1;
            const order = typeof left === "string" ? collator.compare(left, right) : Number(left) - Number(right);
            return direction * order || collator.compare(a.name, b.name);
        });
        for (const {entry} of chartRows) entries.append(entry);
        for (const th of head.cells) {
            if (th.textContent === sortedBy) th.setAttribute("aria-sort", direction === 1 ? "ascending" : "descending");
            else th.removeAttribute("aria-sort");
        }
    }
    for (const [label, value] of columns) {
        const th = document.createElement("th");
        th.scope = "col";
        if (value) {
            const button = document.createElement("button");
            button.type = "button";
            button.textContent = label;
            button.onclick = () => {
                direction = sortedBy === label ? -direction : 1;
                sortedBy = label;
                sortRows();
            };
            th.append(button);
        } else th.textContent = label;
        head.append(th);
    }
    for (const chart of group.charts) {
        const entry = entries.insertRow();
        const name = nameOf(chart);
        chartRows.push({chart, entry, name});
        for (const value of [name,chart.stars == null ? "Unrated" : fmt(chart.stars,2)+" ★",
            chart.ranked ? "Ranked" : "Unranked",fmt(chart.players),...chart.votes.map(n=>fmt(n))])
            entry.insertCell().textContent = value;
        if (manage) {
            entry.insertCell().textContent = chart.hidden ? "Hidden" : "Public";
            entry.insertCell().textContent = fmt(chart.downloads);
            manage(entry.insertCell(),chart);
        } else {
            const link = entry.insertCell();
            if (chart.origin) link.append(iconAction("download","Download " + name + " (.osz)", "/v1/song-packs/"+chart.revision+".osz"));
            else link.textContent = "—";
        }
    }
    sortRows();
    cell.append(table);
    const expand = open => {
        detail.hidden = !open;
        toggle.setAttribute("aria-expanded",String(open));
        if (opened) { if (open) opened.add(group.key); else opened.delete(group.key); }
    };
    expand(opened?.has(group.key) || false);
    row.onclick = e => { if (!e.target.closest("a,select,button") || toggle.contains(e.target)) expand(detail.hidden); };
}

async function read(url) {
    const response = await fetch(new URL(url, location.origin));
    if (!response.ok) throw new Error("Request failed (HTTP " + response.status + ")");
    return response.json();
}
// The local sprite has 26 rows (first letter) and 26 columns (second letter).
function countryFlag(code) {
    const icon = document.createElement("span");
    icon.className = "country-flag";
    icon.setAttribute("aria-hidden", "true");
    const position = i => (code.charCodeAt(i) - 65) * 100 / 25;
    icon.style.backgroundPosition = `${position(1)}% ${position(0)}%`;
    return icon;
}

async function rankings() {
    const params = new URLSearchParams(location.search);
    byId("username").value = params.get("username") || "";
    const page = Number(params.get("page") || 1);
    try {
        const result = await read("/v1/rankings?" + params);
        const names = typeof Intl.DisplayNames === "function" ? new Intl.DisplayNames(["en"], {type:"region"}) : null;
        const selectedCountry = (params.get("country") || "").toUpperCase();
        for (const country of new Set([...result.countries, selectedCountry].filter(Boolean))) {
            if (/^[A-Z]{2}$/.test(country))
                byId("country").add(new Option(names?.of(country) || country, country));
        }
        byId("country").value = selectedCountry;
        byId("keys").value = params.get("keys") || "";
        rows("players", result.rows.map(([rank,name,country,pp]) => [rank,name,country || "—",fmt(pp,2)]),
            "No players match these filters.",4);
        for (const [index, entry] of result.rows.entries()) {
            byId("players").rows[index].cells[1].style.color = result.nameColors?.[entry[1]] || "";
            const country = entry[2];
            if (!/^[A-Z]{2}$/.test(country)) continue;
            const cell = byId("players").rows[index].cells[2];
            cell.prepend(countryFlag(country));
            cell.title = names?.of(country) || country;
        }
        byId("status").textContent = "Page " + page;
        byId("prev").disabled = page <= 1;
        byId("next").disabled = !result.more;
    } catch (error) { byId("status").textContent = error.message; }
    function navigate(page) {
        const query = new URLSearchParams();
        for (const key of ["country","keys","username"]) if (byId(key).value) query.set(key,byId(key).value);
        if (page > 1) query.set("page",page);
        location.href = "/rankings" + (query.size ? "?" + query : "");
    }
    byId("filters").onsubmit = event => {
        event.preventDefault();
        navigate(1);
    };
    byId("country").onchange = byId("keys").onchange = () => navigate(1);
    byId("prev").onclick = () => navigate(page-1);
    byId("next").onclick = () => navigate(page+1);
}
function plot(history, start, end) {
    const canvas = byId("chart");
    canvas.width = canvas.clientWidth * devicePixelRatio;
    canvas.height = canvas.clientHeight * devicePixelRatio;
    const ctx = canvas.getContext("2d");
    const theme = getComputedStyle(canvas);
    const colour = name => theme.getPropertyValue(name).trim();
    const x = t => (t-start)/(end-start)*canvas.width;
    const y = n => (100-n)/100*(canvas.height-4)+2;
    for (const level of [0,50,100]) {
        ctx.fillStyle = colour("--grid");
        ctx.fillRect(0,y(level),canvas.width,1);
        ctx.fillStyle = colour("--muted");
        ctx.fillText(level+"%",2,Math.min(canvas.height-2,Math.max(10,y(level)-2)));
    }
    for (const [index,color] of [[1,colour("--cyan")],[2,colour("--lavender")]]) {
        ctx.strokeStyle = ctx.fillStyle = color;
        ctx.lineWidth = 2*devicePixelRatio;
        let previous = null;
        ctx.beginPath();
        for (const point of history) {
            if (point[index] == null) continue;
            const px=x(point[0]), py=y(point[index]);
            if (previous === null || point[0]-previous > Math.max(90,(end-start)/80)) ctx.moveTo(px,py);
            else ctx.lineTo(px,py);
            ctx.fillRect(px-1,py-1,2,2);
            previous=point[0];
        }
        ctx.stroke();
    }
    byId("start").textContent=stamp(start);
    byId("end").textContent=stamp(end);
}
// Stored traffic buckets use the original service category names.
const categoryNames = new Map([
    ["Score-Upload", "Score uploads"], ["Spielerprofile", "Player profiles"],
    ["Map-Ranglisten", "Chart rankings"], ["Rangliste", "Rankings"],
    ["Replays", "Replays"], ["Live-Zuschauen", "Live requests (legacy aggregate)"], ["Sonstige", "Other"]
]);
const categoryName = kind => categoryNames.get(kind) || kind;

function backupFailure(run) {
    if (run?.result === "Interrupted") return "No completion recorded";
    if (run?.result !== "Failed") return "";
    return run.reason || "Reason unavailable";
}

function showBackups(report) {
    const now = Date.now() / 1000;
    const history = report?.runs || [];
    const latest = history[0];
    const warnings = [];
    if (!report) warnings.push("Backup monitoring is unavailable.");
    if (report && now - report.checked > 180) warnings.push("Backup monitoring has stopped updating.");
    if (report && !report.lastUpload) warnings.push("No confirmed backup upload recorded.");
    if (report?.lastUpload && now - report.lastUpload >= 4 * 3600) warnings.push("No confirmed backup upload in four hours.");
    const failure = backupFailure(latest);
    if (failure) warnings.push("The latest backup run " + latest.result.toLowerCase() +
        (latest.snapshot ? " after upload. " : ". ") + failure + ".");
    const status = byId("backup-status");
    const last = report?.lastUpload ? "Last confirmed upload · " + stamp(report.lastUpload) : "";
    status.textContent = [...warnings, last].filter(Boolean).join(" ");
    status.classList.toggle("backup-warning", warnings.length > 0);
    const body = byId("backup-history");
    const headers = body.closest("table").tHead.rows[0].cells;
    rows("backup-history", history.map(run => {
        const reason = backupFailure(run);
        return [
            new Date(run.start * 1000).toISOString().slice(0,19).replace("T"," "),
            run.duration == null ? "—" : fmt(run.duration, 1) + " s",
            Number.isFinite(run.peakMemoryBytes) && run.peakMemoryBytes >= 0
                ? fmt(run.peakMemoryBytes / 1048576, 1) + " MiB" : "—",
            run.snapshot || "Unconfirmed", run.result,
            reason && run.snapshot ? "After upload · " + reason : reason || "—"
        ];
    }), report ? "No backup runs recorded yet." : "History unavailable.", headers.length);
    history.forEach((run, index) => {
        const cells = body.rows[index].cells;
        for (const cell of cells) cell.dataset.label = headers[cell.cellIndex].textContent;
        if (backupFailure(run)) cells[cells.length - 1].classList.add("backup-warning");
    });
}

function admin() {
    let report, generation=0, active;
    const titles = {overview:"Server overview", backups:"Backups", players:"Players and scores", warnings:"Converted map status warnings",
        maps:"Native maps", uploads:"Score-only uploads", traffic:"Traffic and request logs", access:"Admin access"};
    const durations = {"1h":3600,"24h":86400,"7d":604800};
    let logGeneration = 0, cursors = [0], last = 0, proxySnapshot;
    const versionLabel = raw => raw?.split("+")[0] || "Unreported";
    async function logs() {
        const request = ++logGeneration;
        if (!report || active !== "traffic") return;
        const proxy = byId("source").value === "proxy";
        const kind = byId("area").value;
        byId("level").disabled = !proxy;
        if (!proxy) byId("level").value = "error";
        const errors = byId("level").value === "error";
        byId("area").disabled = proxy;
        const page = cursors.length;
        byId("log-page").textContent = "Page " + page;
        byId("log-newest").disabled = page === 1;
        byId("log-older").disabled = true;
        byId("log-note").textContent = "";
        byId("log-versions").textContent = "";
        if (proxy) {
            if (page === 1) proxySnapshot = report.proxy;
            const entries = (proxySnapshot || []).filter(e => !errors || e[2] >= 400);
            const start = (page - 1) * 15;
            rows("events", entries.slice(start,start+15).map(([t,k,status,ms]) => [stamp(t),k,status,fmt(ms)+" ms","—","—","—","—"]),
                proxySnapshot == null ? "The Nginx log is unavailable." : "No matching proxy requests.", 8);
            byId("log-older").disabled = start + 15 >= entries.length;
            return;
        }
        const params = new URLSearchParams({view:"requests",window:byId("window").value,kind,
            errors:errors ? "1" : "0",before:String(cursors.at(-1))});
        try {
            const data = await read("/admin/data?" + params);
            if (request !== logGeneration || active !== "traffic") return;
            rows("events", data.rows.map(([,t,k,status,ms,method,route,reason,client,server]) =>
                [stamp(t),categoryName(k),status,fmt(ms,1)+" ms",method+" "+route,reason || "—",versionLabel(client),server?.startsWith("piano-") ? "Unversioned" : versionLabel(server)]),
                "No matching service errors. Successful requests are counted in aggregate only.",8);
            const expected = data.expected ? versionLabel(data.expected) : "Unavailable";
            byId("log-versions").textContent = "Expected client " + expected + " · Running server " + versionLabel(data.serverVersion);
            for (const [index, entry] of data.rows.entries()) {
                const [clientCell, serverCell] = [...byId("events").rows[index].cells].slice(-2);
                clientCell.title = entry[8] || "";
                serverCell.title = entry[9] || "";
                if (!entry[8]) continue;
                const label = document.createElement("small");
                label.className = "client-status";
                label.textContent = data.statuses[entry[8]];
                if (["Outdated", "Different build"].includes(label.textContent)) label.classList.add("attention");
                clientCell.append(label);
            }
            last = data.rows.at(-1)?.[0] || 0;
            byId("log-older").disabled = !data.more;
            if (data.legacy)
                byId("log-note").textContent = fmt(data.legacy) + " earlier requests in this selection have totals only. Their details were never stored.";
        } catch (error) {
            if (request === logGeneration) rows("events",[],error.message,8);
        }
    }
    function resetLog() { cursors = [0]; return logs(); }
    byId("log-newest").onclick = () => { if (cursors.length > 1) cursors.pop(); logs(); };
    byId("log-older").onclick = () => { cursors.push(last); logs(); };
    byId("purge-traffic").onclick = async () => {
        if (!confirm("Clear all seven days of Piano service traffic counts and request details?")) return;
        const button = byId("purge-traffic");
        button.disabled = true;
        try {
            const response = await fetch("/admin/data", {method:"POST",headers:{"Content-Type":"application/json","X-Piano-Admin":"1"},
                body:JSON.stringify({action:"purge-traffic"})});
            if (!response.ok) throw new Error("Could not clear traffic (HTTP " + response.status + ").");
            cursors = [0];
            byId("area").replaceChildren(new Option("All categories",""));
            await refresh();
        } catch (error) { byId("status").textContent = error.message; }
        finally { button.disabled = false; }
    };
    async function refresh() {
        if (!["overview", "traffic", "backups"].includes(active)) return;
        const version=++generation, windowName=byId("window").value;
        try {
            const data=await read("/admin/data?window="+windowName);
            if (version!==generation) return;
            if (active === "backups") { showBackups(data.backups); return; }
            report=data;
            byId("score-count").textContent = fmt(data.inventory.scores);
            byId("user-count").textContent = fmt(data.inventory.users);
            byId("replay-count").textContent = fmt(data.inventory.replays);
            const seconds=durations[windowName];
            if (data.latest) {
                const [t,cpu,ram,capacity,free,disk,db]=data.latest;
                byId("status").textContent="Last sample · "+stamp(t);
                byId("cpu").textContent=cpu==null ? "Sampling…" : fmt(cpu,1)+" %";
                byId("ram").textContent=gbPair(ram, capacity);
                byId("disk").textContent=gbPair(free, disk);
                byId("db").textContent=fmt(db / 1e6, 1)+" MB";
                if (active === "overview") plot(data.history,t-seconds,t);
            } else byId("status").textContent="Waiting for the first host sample.";
            rows("traffic",data.traffic.map(([kind,n,errors,bytes,ms])=>[categoryName(kind),fmt(n),fmt(n*60/seconds,2),fmt(errors),fmt(bytes/1024,1)+" KiB",fmt(ms,1)+" ms"]),
                "No requests in this time range.",6);
            const area = byId("area");
            for (const [kind] of data.traffic) {
                if (![...area.options].some(o => o.value === kind)) area.add(new Option(categoryName(kind), kind));
            }
            data.traffic.forEach(([kind,,errors], index) => {
                if (!errors) return;
                const button = document.createElement("button");
                button.textContent = fmt(errors);
                button.setAttribute("aria-label", "Show errors for " + categoryName(kind));
                button.onclick = () => {
                    byId("source").value = "service";
                    area.value = kind;
                    byId("level").value = "error";
                    resetLog();
                    byId("events").scrollIntoView({block:"center"});
                };
                byId("traffic").rows[index].cells[3].replaceChildren(button);
            });
            logs();
        } catch (error) { if (version===generation) {
                if (active === "backups") showBackups(null);
                else byId("status").textContent=error.message;
            } }
    }
    byId("window").onchange=()=>{ cursors=[0]; ++logGeneration; refresh(); };
    byId("area").onchange=byId("source").onchange=byId("level").onchange=resetLog;
    const passwordForm = byId("password-form");
    passwordForm.onsubmit = async event => {
        event.preventDefault();
        const status = byId("password-status");
        const newPassword = byId("new-password").value;
        if (newPassword !== byId("confirm-password").value) {
            status.textContent = "The new passwords do not match.";
            byId("confirm-password").focus();
            return;
        }
        const button = passwordForm.querySelector("button");
        button.disabled = true;
        try {
            const response = await fetch("/admin/data", {
                method: "POST", headers: {"Content-Type":"application/json", "X-Piano-Admin":"1"},
                body: JSON.stringify({action:"change-password", current:byId("current-password").value, new:newPassword})
            });
            if (!response.ok) throw new Error(await response.json().catch(() => "Password update failed."));
            passwordForm.reset();
            status.textContent = "Password updated. Use the new password at the next sign-in prompt.";
        } catch (error) { status.textContent = error.message; }
        finally { button.disabled = false; }
    };
    const loadView = setupModeration();
    function navigate() {
        const tab = location.hash.slice(1);
        ++generation;
        active = Object.hasOwn(titles,tab) ? tab : "overview";
        byId("admin-heading").textContent = document.title = titles[active];
        byId("moderation-status").textContent = "";
        for (const panel of document.querySelectorAll("[data-panel]")) panel.hidden = !panel.dataset.panel.split(" ").includes(active);
        for (const link of document.querySelectorAll(".admin-nav a")) {
            if (link.hash === "#" + active) link.setAttribute("aria-current","page");
            else link.removeAttribute("aria-current");
        }
        if (["overview", "traffic", "backups"].includes(active)) refresh();
        else if (active !== "access") loadView(active === "players" ? "users" : active);
    }
    window.addEventListener("hashchange",navigate);
    navigate();
    setInterval(()=>{if (!document.hidden) { refresh(); if (active === "warnings") loadView("warnings"); }},30000);
}
if (!byId("filters")) admin();
else {
    const page = location.pathname.slice(1) || "overview";
    byId("public-overview").hidden = page !== "overview";
    byId("public-masthead").hidden = page === "overview";
    byId("ranking-panel").hidden = page !== "rankings";
    byId("overview-link").removeAttribute("aria-current");
    byId(page + "-link").setAttribute("aria-current", "page");
    if (page === "overview") publicOverview();
    else if (page === "maps") publicMaps();
    else if (page === "releases") publicReleases();
    else {
        document.title = "Rankings · osu!piano";
        rankings();
    }
}

function publicOverview() {
    const menu = byId("overview-menu");
    const narrow = window.matchMedia("(max-width: 700px)");
    function sizeMenu() {
        if (narrow.matches) menu.setAttribute("popover", "auto");
        else menu.removeAttribute("popover");
    }
    narrow.addEventListener("change", sizeMenu);
    sizeMenu();
    menu.addEventListener("click", event => {
        if (event.target.closest("a") && menu.matches(":popover-open")) menu.hidePopover();
    });
    const previews = document.querySelectorAll("#public-overview video[data-src]");
    const handVideo = byId("hand-preview");
    const playButton = document.querySelector(".hand-player button");
    playButton.onclick = () => {
        playButton.hidden = true;
        handVideo.controls = true;
        handVideo.focus({preventScroll:true});
        handVideo.play().catch(() => {
            // Leave native controls available if the browser blocks playback.
        });
    };
    const pages = Array.from(document.querySelectorAll(".project-index a"));
    const steps = Array.from(document.querySelectorAll(".lesson [data-step]"));
    let downloadChecked = false;
    function navigate(event) {
        const pedal = location.hash === "#guide-pedal" ? byId("guide-pedal") : null;
        const preview = location.hash === "#hand-preview" ? handVideo.closest(".hand-preview") : null;
        const step = pedal?.closest("[data-step]") || steps.find(panel => panel.dataset.step === location.hash) || steps[0];
        const current = pages.find(link => link.hash === (preview ? "#features" : location.hash))
            || (step !== steps[0] ? pages.find(link => link.hash === "#guide") : pages[0]);
        for (const link of pages) {
            byId(link.hash.slice(1)).hidden = link !== current;
            if (link === current) link.setAttribute("aria-current", "page");
            else link.removeAttribute("aria-current");
        }
        steps.forEach(panel => panel.hidden = panel !== step);
        if (current.hash === "#guide" && step === steps[0] && !downloadChecked) {
            downloadChecked = true;
            read("/v1/releases/latest").then(({latest}) => {
                if (latest?.download) byId("guide-download").href = latest.download;
            }).catch(() => { downloadChecked = false; });
        }
        for (const video of previews) {
            if (video.closest(".spread").hidden) video.pause();
            else if (!video.hasAttribute("src")) {
                video.poster = video.dataset.poster;
                video.src = video.dataset.src;
            }
        }
        document.title = (current === pages[0] ? "Overview" : current.textContent) + " · osu!piano";
        if (event) {
            const heading = current.hash === "#guide"
                ? pedal || step.querySelector("h2")
                : preview || byId(current.hash.slice(1)).querySelector("h1");
            heading.tabIndex = -1;
            heading.focus({preventScroll:true});
        }
        if (preview) preview.scrollIntoView();
        else if (pedal) pedal.scrollIntoView();
        else window.scrollTo(0, 0);
    }
    window.addEventListener("hashchange", navigate);
    navigate();
}

async function publicReleases() {
    byId("public-releases").hidden = false;
    byId("public-heading").textContent = document.title = "Ruleset releases";
    document.querySelector(".headline p").textContent = "Copy the released DLL into your osu! rulesets folder, then restart lazer.";
    byId("release-status").textContent = "Checking releases…";
    try {
        const {releases,latest} = await read("/v1/releases");
        rows("release-list",releases.map(r => [r.tag, r.prerelease ? "Prerelease" : "Stable", r.published.slice(0,10),"",""]),
            "No downloadable builds have been published yet.",5);
        releases.forEach((r,i) => {
            const cells = byId("release-list").rows[i].cells;
            for (const [index,text,url] of [[3,r.filename,r.download],[4,"Release notes",r.notes]]) {
                const link = document.createElement("a");
                link.className = "download"; link.textContent = text; link.href = url; cells[index].append(link);
            }
        });
        byId("release-status").textContent = latest ? "Latest stable release · " + latest.tag : "";
    } catch { byId("release-status").textContent = "Release information is temporarily unavailable."; }
}

async function publicMaps() {
    byId("public-maps").hidden = false;
    byId("public-heading").textContent = document.title = "Native maps";
    document.querySelector(".headline p").textContent = "Open a beatmap to see its difficulties, or download the whole set.";
    const params = new URLSearchParams(location.search);
    const page = Number(params.get("page") || 1);
    byId("map-query").value = params.get("search") || "";
    const rank = byId("map-rank"), low = byId("min-stars"), high = byId("max-stars");
    rank.value = params.get("status") || "";
    let ceiling = Math.max(10, Math.ceil(Number(params.get("min")) || 0) + 1, Math.ceil(Number(params.get("max")) || 0) + 1);
    low.max = high.max = ceiling;
    low.value = params.get("min") || 0;
    high.value = params.get("max") || ceiling;
    function showRange() {
        byId("star-values").textContent = low.value + " – " + (Number(high.value) === ceiling ? "Any" : high.value) + " ★";
        low.style.zIndex = Number(high.value) === ceiling && low.value === high.value ? 2 : 0;
        const track = low.parentElement;
        track.style.setProperty("--start", (100 * low.value / ceiling) + "%");
        track.style.setProperty("--end", (100 * high.value / ceiling) + "%");
    }
    low.oninput = () => { low.value = Math.min(+low.value, +high.value); showRange(); };
    high.oninput = () => { high.value = Math.max(+high.value, +low.value); showRange(); };
    showRange();
    function navigate(n) {
        const q = new URLSearchParams();
        if (byId("map-query").value.trim()) q.set("search",byId("map-query").value.trim());
        if (rank.value) q.set("status",rank.value);
        if (+low.value > 0) q.set("min",low.value);
        if (+high.value < ceiling) q.set("max",high.value);
        if (n > 1) q.set("page",n);
        location.href = "/maps" + (q.size ? "?" + q : "");
    }
    byId("map-search").onsubmit = e => {e.preventDefault(); navigate(1);};
    rank.onchange = () => navigate(1);
    byId("map-prev").onclick = () => navigate(page-1);
    byId("map-next").onclick = () => navigate(page+1);
    try {
        params.set("group","sets");
        const data = await read("/v1/native-maps?" + params);
        ceiling = Math.max(ceiling, Math.ceil(data.highestStars || 0) + 1);
        low.max = high.max = ceiling;
        high.value = params.get("max") || ceiling;
        showRange();
        const body = byId("public-map-rows");
        body.replaceChildren();
        data.rows.forEach(group => renderSet(body,group));
        if (!data.rows.length) rows("public-map-rows",[],"No beatmaps match these filters.",4);
        byId("map-status").textContent = "Page " + page;
        byId("map-prev").disabled = page <= 1;
        byId("map-next").disabled = !data.more;
    } catch (error) { byId("map-status").textContent = error.message; }
}

function setupModeration() {
    let owner = "", search = "", replacement = null, saving = false;
    let scoreSort = "played-desc";
    const pages = {users: 1, scores: 1, maps: 1, uploads: 1, warnings: 1};
    const requests = {users: 0, scores: 0, maps: 0, uploads: 0, warnings: 0};
    const status = byId("moderation-status");
    const chartFile = byId("chart-file");
    const chartDrop = byId("chart-drop");
    const mapsPanel = chartDrop.closest("[data-panel]");

    function showChartSelection() {
        byId("chart-name").textContent = chartFile.files[0]?.name ||
            (replacement ? "Drop a replacement difficulty here" : "Drop a song or song pack here");
    }
    function selectChart(files) {
        const file = files[0];
        let error = "";
        if (files.length !== 1) error = "Choose one file at a time.";
        else if (replacement && !/\.osu$/i.test(file.name)) error = "Choose an .osu file to replace a difficulty.";
        else if (!/\.os[uz]$/i.test(file.name)) error = "Choose an .osu difficulty or an .osz song pack.";
        else if (!file.size) error = "Choose a non-empty file.";
        else if (/\.osu$/i.test(file.name) && file.size > 16 * 1024 ** 2) error = "A difficulty may be up to 16 MiB.";
        else if (file.size > 1024 ** 3) error = "A song pack may be up to 1 GiB.";
        if (error) chartFile.value = "";
        else if (files !== chartFile.files) chartFile.files = files;
        status.textContent = error;
        showChartSelection();
    }
    chartFile.onchange = () => selectChart(chartFile.files);
    // Keep dropped files on the same form and confirmation path as picked files.
    document.addEventListener("dragover", event => {
        if (mapsPanel.hidden || !event.dataTransfer.types.includes("Files")) return;
        event.preventDefault();
        event.dataTransfer.dropEffect = saving ? "none" : "copy";
        chartDrop.classList.toggle("dragging", !saving);
    });
    document.addEventListener("dragleave", event => {
        if (!event.relatedTarget) chartDrop.classList.remove("dragging");
    });
    document.addEventListener("drop", event => {
        chartDrop.classList.remove("dragging");
        if (mapsPanel.hidden || !event.dataTransfer.types.includes("Files")) return;
        event.preventDefault();
        if (saving) return;
        selectChart(event.dataTransfer.files);
        (chartFile.files.length ? chartDrop : status).scrollIntoView({block:"nearest"});
    });
    function button(text, click) {
        const element = document.createElement("button");
        element.type = "button";
        element.textContent = text;
        element.onclick = click;
        return element;
    }
    function chooseMap(hash, title) {
        replacement = hash;
        byId("rank-submit").textContent = hash ? "Replace " + title : "Upload";
        byId("rank-choice").hidden = !!hash;
        chartFile.accept = hash ? ".osu" : ".osu,.osz";
        chartFile.value = "";
        byId("pack-hint").hidden = !!hash;
        showChartSelection();
        byId("cancel-replace").hidden = !hash;
        byId("replacement-help").hidden = !hash;
        if (hash) chartFile.focus();
    }
    async function submit(data, message) {
        if (saving) return false;
        saving = true;
        try {
            const response = await fetch(new URL("/admin/data", location.origin), {
                method: "POST", headers: {"Content-Type": "application/json", "X-Piano-Admin": "1"},
                body: JSON.stringify(data)
            });
            if (!response.ok) {
                const reason = await response.json().catch(() => null);
                throw new Error(typeof reason === "string" ? reason : "Request failed (HTTP " + response.status + ")");
            }
            status.textContent = message;
        } catch (error) { status.textContent = error.message; return false; }
        finally { saving = false; }
        if (data.action === "erase-player" && owner === data.owner) {
            owner = "";
            requests.scores++;
            byId("player-tools").hidden = true;
        }
        if (data.action.endsWith("-upload")) await load("uploads");
        else if (data.action.includes("map") || data.action === "attach-package") await load("maps");
        else if (data.action.endsWith("report")) await load("warnings");
        else await Promise.all([load("users"),owner ? load("scores") : null]);
        return true;
    }
    function selectPlayer(name, alias, color) {
        owner = name;
        byId("score-query").value = "";
        byId("score-scope").value = "";
        byId("player-tools").hidden = false;
        byId("manage-name").textContent = "Manage " + name;
        byId("alias-input").value = alias || "";
        byId("custom-name-color").checked = !!color;
        byId("name-color").disabled = !color;
        byId("name-color").value = color || "#ffffff";
        load("scores", 1);
    }
    const openedSets = new Set();
    function setActions(cell, group) {
        const bar = document.createElement("fieldset");
        bar.className = "set-controls";
        const legend = document.createElement("legend");
        legend.textContent = "Entire beatmapset";
        bar.append(legend);
        cell.append(bar);
        const revisions = group.charts.map(c => c.revision);
        const scope = group.title + " (" + revisions.length + (revisions.length === 1 ? " difficulty)" : " difficulties)");
        const target = {set:group.key, revisions};
        const actions = document.createElement("div");
        actions.className = "map-actions";
        bar.append(actions);
        for (const hidden of [false, true]) {
            if (group.charts.every(c => c.hidden === hidden)) continue;
            const verb = hidden ? "Deactivate" : "Activate";
            actions.append(iconAction(hidden ? "hide" : "show", verb + " entire beatmapset", () => {
                if (confirm(verb + " " + scope + " in the catalogue?"))
                    submit({...target, action:hidden ? "hide-map" : "show-map"}, "Beatmap visibility updated.");
            }));
        }
        for (const ranked of [true, false]) {
            if (group.charts.every(c => c.ranked === ranked)) continue;
            const verb = ranked ? "Rank" : "Unrank";
            actions.append(iconAction(ranked ? "rank" : "unrank", verb + " entire beatmapset", () => {
                if (confirm(verb + " " + scope + " and recalculate PP?"))
                    submit({...target, action:"set-map-rank", ranked}, "Beatmap rank status updated.");
            }));
        }
        actions.append(iconAction("delete", "Delete entire beatmapset", () => {
            if (confirm("Delete " + scope + " from the catalogue? All its downloads will be removed and its scores will earn 0 PP."))
                submit({...target, action:"delete-map"}, "Beatmap deleted from the catalogue.");
        }));
    }
    function mapActions(cell, chart) {
        const {revision:hash,title,difficulty,ranked,hidden,origin} = chart;
        const label = [title,difficulty].filter(Boolean).join(" · ");
        const bar = document.createElement("div");
        bar.className = "map-actions";
        cell.append(bar);
        bar.append(iconAction(hidden ? "show" : "hide",hidden ? "Activate" : "Deactivate", () =>
            submit({action:hidden ? "show-map" : "hide-map",map:hash},hidden ? "Map is public." : "Map hidden from the website and client.")),
            iconAction(ranked ? "unrank" : "rank",ranked ? "Unrank" : "Rank", () => {
                if (confirm((ranked ? "Unrank " : "Rank ")+label+" and recalculate PP?"))
                    submit({action:"set-map-rank",map:hash,ranked:!ranked},"Rank status updated.");
            }));
        if (!origin || origin === "Reconstructed preview")
            bar.append(iconAction("media","Add original audio and artwork from an OSZ",() => selectPackage(hash)));
        if (ranked) bar.append(iconAction("replace","Rank a new .osu file and unrank this difficulty",() => chooseMap(hash,label)));
        bar.append(iconAction("delete","Delete difficulty",() => {
            if (confirm("Delete "+label+" from the catalogue and remove its download? Its existing scores will earn 0 PP."))
                submit({action:"delete-map",map:hash},"Map deleted from the catalogue.");
        }));
    }
    function draw(view, result) {
        const body = byId(view + "-list");
        body.replaceChildren();
        for (const entry of result.rows) {
            if (view === "maps") { renderSet(body,entry,mapActions,openedSets,setActions); continue; }
            const row = body.insertRow();
            function cell(value) { row.insertCell().textContent = value; }
            if (view === "users") {
                const [name, alias, count, userId, blocked, disputed, color] = entry;
                cell(userId ? name + " (#" + userId + ")" : name); cell(alias || "—");
                if (color) row.cells[alias ? 1 : 0].style.color = color;
                cell(fmt(count));
                cell(fmt(disputed)); cell(blocked ? "Blocked" : userId ? "Allowed" : "No account ID");
                const actions = row.insertCell();
                actions.append(button("Manage", () => selectPlayer(name, alias, color)));
                if (userId) actions.append(button("Erase data…", () => {
                    const id = prompt("Confirm ownership of the osu! account before erasing data. A Discord name or public profile link alone is insufficient. " +
                        "Enter the verified numeric osu! ID to permanently erase " + name +
                        "’s profile, scores, replays, votes and moderation records. This cannot be undone.");
                    if (id === null) return;
                    if (id.trim() !== String(userId)) {
                        status.textContent = "ID mismatch. No data erased.";
                        return;
                    }
                    if (confirm("Erase all Piano player data for " + name + " (#" + userId + ")?"))
                        submit({action:"erase-player", owner:name, value:userId}, "Player data erased from the live database.");
                }));
                if (userId) actions.append(button(blocked ? "Unblock uploads" : "Block uploads", () => {
                    const verb = blocked ? "Allow" : "Block";
                    if (confirm(verb + " new score submissions from " + name + " (#" + userId + ")?"))
                        submit({action:blocked ? "unblock-uploads" : "block-uploads", owner:name, value:userId}, "Upload permission updated.");
                }));
            } else if (view === "scores") {
                const [id, title, difficulty, total, date, replay, accuracy, pp] = entry;
                const player = owner;
                cell([title, difficulty].filter(Boolean).join(" · ")); cell(fmt(total));
                cell(fmt(accuracy * 100,2) + "%"); cell(fmt(pp,2));
                cell(new Date(date).toLocaleString("en-GB")); cell(replay ? "Stored" : "—");
                row.title = id;
                row.insertCell().append(button("Purge", () => {
                    if (confirm("Permanently purge " + player + "’s " + fmt(total) + " score on " + title + "?"))
                        submit({action:"purge-score", owner:player, value:id}, "Score purged.");
                }));
            } else if (view === "uploads") {
                const [hash,title,difficulty,artist,state,count] = entry;
                cell([title,artist,difficulty].filter(Boolean).join(" · ") || "Unknown title");
                cell(hash.slice(0,12));
                row.title = hash;
                cell(fmt(count));
                const actions = row.insertCell();
                const change = (action,message) => submit({action:action+"-upload",map:hash},message);
                if (!state) actions.append(iconAction("exclude","Exclude from review", () => change("exclude","Excluded from review.")));
                else actions.append(iconAction("restore",state === "blacklisted" ? "Remove blacklist" : "Restore to review",
                    () => change("restore","Review status cleared.")));
                if (state !== "blacklisted") actions.append(iconAction("blacklist","Blacklist", () => change("blacklist","New submissions blocked.")));
                if (count) actions.append(iconAction("delete","Delete scores", () => {
                    if (confirm("Permanently delete all " + fmt(count) + " scores and replays for this revision?"))
                        change("delete","Scores deleted.");
                }));
            } else if (view === "warnings") {
                const [id, hash, title, difficulty, stored, source, reported, userId, name, count, last] = entry;
                const statusName = value => value ? "Ranked" : "Unranked";
                cell([title, difficulty, hash.slice(0,12)].filter(Boolean).join(" · "));
                row.title = hash;
                cell(statusName(stored) + " · " + source); cell(statusName(reported));
                cell((name || "Account") + " (#" + userId + ")"); cell(fmt(count)); cell(last);
                row.insertCell().append(button("Accept change", () => {
                    if (confirm("Set this revision to " + statusName(reported) + " and recalculate PP for its scores?"))
                        submit({action:"accept-report",warning:id}, "Status updated.");
                }), button("Keep status", () => submit({action:"dismiss-report",warning:id}, "Report reviewed.")));

            }
        }
        if (!result.rows.length) {
            const empty = body.insertRow().insertCell();
            empty.colSpan = body.closest("table").tHead.rows[0].cells.length;
            empty.textContent = "No " + (view === "maps" ? "native maps" : view) + " found.";
        }
        const pager = byId(view + "-pages");
        pager.replaceChildren();
        if (view === "maps" || view === "uploads") {
            const prev = button("Previous", () => load(view,pages[view]-1));
            const next = button("Next", () => load(view,pages[view]+1));
            prev.disabled = pages[view] === 1;
            next.disabled = !result.more;
            const current = document.createElement("span");
            current.textContent = "Page " + pages[view];
            pager.append(prev,current,next);
            return;
        }
        if (pages[view] > 1) pager.append(button("Previous", () => load(view,pages[view]-1)));
        if (result.more) pager.append(button("Next", () => load(view,pages[view]+1)));
    }
    async function load(view, page = pages[view]) {
        pages[view] = page;
        const request = ++requests[view];
        byId(view + "-list").replaceChildren();
        byId(view + "-pages").replaceChildren();
        try {
            const query = new URLSearchParams({view, page, search:view === "scores" ? owner : search});
            if (view === "scores") {
                query.set("term",byId("score-query").value.trim());
                query.set("scope",byId("score-scope").value);
                query.set("sort",scoreSort);
            } else if (view === "uploads") {
                query.set("search",byId("uploads-name").value.trim());
                query.set("scope",byId("upload-scope").value);
            } else if (view === "maps") {
                query.set("group","sets");
                query.set("search",byId("maps-name").value.trim());
                query.set("scope",byId("admin-map-status").value);
            } else if (view === "users") {
                query.set("scope",byId("user-scope").value);
                query.set("sort",byId("user-sort").value);
            }
            const result = await read("/admin/data?" + query);
            if (request !== requests[view]) return;
            if (!result.rows.length && page > 1) return load(view,page-1);
            draw(view,result);
        } catch (error) { status.textContent = error.message; }
    }
    byId("owner-search").onsubmit = e => { e.preventDefault();
        search = byId("owner-query").value.trim();
        owner = "";
        requests.scores++;
        byId("player-tools").hidden = true;
        load("users",1); };
    byId("custom-name-color").onchange = e => { byId("name-color").disabled = !e.target.checked; };
    byId("alias-form").onsubmit = e => {
        e.preventDefault();
        const alias = byId("alias-input").value.trim();
        const nameColor = byId("custom-name-color").checked ? byId("name-color").value : null;
        if (confirm("Save public name settings for " + owner + " as " + (alias || owner) + "?"))
            submit({action:"alias",owner,value:alias,nameColor}, "Public name settings saved.");
    };
    byId("purge-player").onclick = () => {
        if (confirm("Permanently purge every score and stored replay for " + owner + "?"))
            submit({action:"purge-user",owner}, "Player scores purged.");
    };
    for (const view of ["maps","uploads"]) {
        let timer;
        byId(view+"-name").oninput = () => {
            clearTimeout(timer);
            timer = setTimeout(() => load(view,1),180);
        };
    }
    byId("upload-scope").onchange = () => load("uploads",1);
    byId("admin-map-status").onchange = () => load("maps",1);
    byId("cancel-replace").onclick = () => chooseMap(null);
    byId("chart-form").onsubmit = async e => {
        e.preventDefault();
        const file = chartFile.files[0], previous = replacement;
        if (!file || saving) return;
        if (previous && !confirm("Replace the selected revision with " + file.name + "? The previous revision will earn 0 PP.")) return;
        if (!previous && /\.osz$/i.test(file.name) && !confirm("Publish " + file.name + " as " + (byId("upload-rank").value === "rank" ? "ranked" : "unranked") + "? This replaces any pack with the same filename.")) return;
        if (await uploadFile(file, previous ? "replace" : byId("upload-rank").value, previous)) chooseMap(null);
    };
    byId("score-search").onsubmit = e => {e.preventDefault(); load("scores",1);};
    for (const id of ["user-scope","user-sort"]) byId(id).onchange = () => byId("owner-search").requestSubmit();
    byId("score-scope").onchange = () => load("scores",1);
    const scoreHeaders = byId("player-scores").querySelectorAll("th button");
    for (const header of scoreHeaders) {
        header.onclick = () => {
            const column = header.dataset.sort;
            let direction = column === "title" ? "asc" : "desc";
            if (scoreSort.startsWith(column + "-")) direction = scoreSort.endsWith("-asc") ? "desc" : "asc";
            scoreSort = column + "-" + direction;
            for (const other of scoreHeaders) other.parentElement.removeAttribute("aria-sort");
            header.parentElement.setAttribute("aria-sort", direction === "asc" ? "ascending" : "descending");
            load("scores",1);
        };
    }
    async function uploadFile(file, action, revision) {
        if (saving) return;
        saving = true;
        chartFile.disabled = byId("rank-submit").disabled = true;
        status.textContent = "Uploading " + file.name + "…";
        try {
            const headers = {"Content-Type":"application/octet-stream", "X-Piano-Admin":"1", "X-Piano-Filename":encodeURIComponent(file.name)};
            headers["X-Piano-Action"] = action;
            if (revision) headers["X-Piano-Revision"] = revision;
            const options = {method:"POST", headers, body:file};
            let response = await fetch("/admin/package", options);
            if (response.status === 404) response = await fetch("/admin/data", options);
            if (!response.ok) throw new Error(await response.json().catch(() => "Upload failed (HTTP " + response.status + ")."));
            const result = await response.json();
            status.textContent = action === "attach" ? "Original download attached." : result.message;
            await load("maps");
            return true;
        } catch (error) { status.textContent = error.message; }
        finally {
            saving = false;
            chartFile.disabled = byId("rank-submit").disabled = false;
        }
    }
    function selectPackage(hash) {
        const input = byId("package-file");
        input.value = "";
        input.onchange = () => {
            if (input.files[0]) uploadFile(input.files[0], "attach", hash);
        };
        input.click();
    }
    return load;
}
