// Evalora onboarding tours.
//
// Reads the tours for the signed-in user from <script id="ev-tour-data">
// (rendered by Pages/Shared/_TourData.cshtml) and shows a spotlight over the
// real page element with an instruction card beside it. A tour can span pages:
// the current step is kept in sessionStorage while the next page loads.
//
// Modes:
//   "full" - a whole tour. Finish or Skip is recorded on the server.
//   "page" - only the steps for the current page ("Guide to this page",
//            "Show me"). Nothing is recorded.
//
// The background is made inert while a card is open, Escape always ends the
// tour, and the Skip control is always on top, so nobody gets stuck.
(() => {
    "use strict";
    const dataEl = document.getElementById("ev-tour-data");
    if (!dataEl) return;
    let cfg;
    try { cfg = JSON.parse(dataEl.textContent); } catch { return; }
    if (!cfg || !Array.isArray(cfg.tours) || !cfg.tours.length) return;

    const STORE = "evalora-tour";
    const reduceMotion = window.matchMedia ? matchMedia("(prefers-reduced-motion: reduce)") : { matches: false };
    const norm = p => (p || "/").replace(/\/+$/, "").toLowerCase() || "/";
    const pathOf = url => norm(new URL(url, location.origin).pathname);
    const here = norm(location.pathname);
    const csrf = document.querySelector('meta[name="ev-csrf"]')?.content;
    const findTour = key => cfg.tours.find(t => t.key === key);
    const onThisPage = step => !step.url || pathOf(step.url) === here;

    let run = null;      // { tour, index, mode }
    let ui = null;       // DOM nodes
    let target = null;   // highlighted element (or null)
    let lastFocus = null;
    let raf = 0;

    // -------------------------------------------------------------- storage
    function save(state) { try { sessionStorage.setItem(STORE, JSON.stringify(state)); } catch { } }
    function load() { try { return JSON.parse(sessionStorage.getItem(STORE) || "null"); } catch { return null; } }
    function forget() { try { sessionStorage.removeItem(STORE); } catch { } }

    // --------------------------------------------------------------- server
    function record(tour, outcome) {
        if (!cfg.record || !csrf) return;
        tour.status = outcome === "completed" || tour.status === "completed" ? "completed" : "skipped";
        const body = new URLSearchParams({ tour: tour.key, outcome });
        fetch(cfg.record, {
            method: "POST",
            credentials: "same-origin",
            keepalive: true,
            headers: { "RequestVerificationToken": csrf, "Content-Type": "application/x-www-form-urlencoded" },
            body
        }).catch(() => { });
        updateHelpPage();
    }

    // -------------------------------------------------------------- targets
    function visible(el) {
        if (!el || !el.isConnected || el.closest("[hidden], dialog:not([open])")) return false;
        const r = el.getBoundingClientRect();
        if (r.width < 2 || r.height < 2) return false;
        // Off-canvas (the closed phone drawer) counts as hidden.
        if (r.right <= 0 || r.left >= window.innerWidth) return false;
        const cs = getComputedStyle(el);
        return cs.visibility !== "hidden" && cs.display !== "none" && Number(cs.opacity) > 0;
    }
    function findTarget(step) {
        for (const sel of step.targets || []) {
            let list;
            try { list = document.querySelectorAll(sel); } catch { continue; }
            for (const el of list) if (visible(el)) return el;
        }
        return null;
    }

    // ------------------------------------------------------------------- UI
    function build() {
        const root = document.createElement("div");
        root.className = "ev-tour";
        root.innerHTML = `
            <div class="ev-tour-blocker"></div>
            <div class="ev-tour-spot" aria-hidden="true"></div>
            <section class="ev-tour-card" role="dialog" aria-modal="true" aria-labelledby="ev-tour-title" aria-describedby="ev-tour-count ev-tour-body" tabindex="-1">
                <div class="ev-tour-head">
                    <p class="ev-tour-count" id="ev-tour-count"></p>
                    <button type="button" class="ev-icon-btn ev-tour-x" data-tour-act="skip" aria-label="Close tour">
                        <svg class="ev-icon" aria-hidden="true"><use href="${spriteHref("x")}"></use></svg>
                    </button>
                </div>
                <h2 class="ev-tour-title" id="ev-tour-title"></h2>
                <p class="ev-tour-body" id="ev-tour-body"></p>
                <p class="ev-tour-note" hidden>This part isn't on screen right now, so here's what it does.</p>
                <div class="ev-tour-bar" aria-hidden="true"><span></span></div>
                <div class="ev-tour-actions">
                    <button type="button" class="ev-btn ev-btn-quiet ev-btn-sm ev-tour-skip" data-tour-act="skip">Skip tour</button>
                    <span class="ev-tour-spacer"></span>
                    <button type="button" class="ev-btn ev-btn-secondary ev-btn-sm" data-tour-act="back">Back</button>
                    <button type="button" class="ev-btn ev-btn-primary ev-btn-sm" data-tour-act="next">Next</button>
                </div>
            </section>
            <div class="sr-only" role="status" aria-live="polite"></div>`;
        document.body.appendChild(root);
        const q = s => root.querySelector(s);
        ui = {
            root, blocker: q(".ev-tour-blocker"), spot: q(".ev-tour-spot"), card: q(".ev-tour-card"),
            count: q(".ev-tour-count"), title: q(".ev-tour-title"), body: q(".ev-tour-body"),
            note: q(".ev-tour-note"), bar: q(".ev-tour-bar span"), live: q('[role="status"]'),
            skip: q(".ev-tour-skip"), x: q(".ev-tour-x"),
            back: q('[data-tour-act="back"]'), next: q('[data-tour-act="next"]')
        };
        root.addEventListener("click", e => {
            const act = e.target.closest("[data-tour-act]")?.dataset.tourAct;
            if (act === "next") go(1);
            else if (act === "back") go(-1);
            else if (act === "skip") end(false);
        });
    }
    function spriteHref(name) {
        const sprite = document.querySelector('meta[name="ev-sprite"]')?.content || "/icons/lucide.svg";
        return `${sprite}#${name}`;
    }

    // Keep the rest of the page out of the way while a card is open.
    function setBackgroundInert(on) {
        for (const el of document.body.children) {
            if (el === ui?.root || el.tagName === "SCRIPT") continue;
            if (on) { if (!el.inert) { el.inert = true; el.dataset.tourInert = ""; } }
            else if ("tourInert" in el.dataset) { el.inert = false; delete el.dataset.tourInert; }
        }
    }

    // ------------------------------------------------------------ lifecycle
    function start(key, index = 0, mode = "full") {
        const tour = findTour(key);
        if (!tour || !tour.steps.length) return;
        index = Math.max(0, Math.min(index, tour.steps.length - 1));
        const step = tour.steps[index];
        if (!onThisPage(step)) {
            save({ key, index, mode, expect: pathOf(step.url) });
            location.assign(step.url);
            return;
        }
        // Close the phone drawer or an open menu first.
        if (document.documentElement.dataset.drawer === "open") document.querySelector("[data-drawer-close]")?.click();
        document.querySelectorAll(".ev-menu:not([hidden])").forEach(m => {
            m.hidden = true;
            document.querySelector(`[aria-controls="${m.id}"]`)?.setAttribute("aria-expanded", "false");
        });
        if (!ui) build();
        if (!run) lastFocus = document.activeElement;
        run = { tour, index, mode };
        save({ key, index, mode, expect: here });
        ui.root.hidden = false;
        document.documentElement.classList.add("ev-touring");
        setBackgroundInert(true);
        window.addEventListener("resize", schedule, { passive: true });
        window.addEventListener("scroll", schedule, { passive: true, capture: true });
        show();
    }

    // Steps a "page" run may show: the consecutive ones on this page.
    function pageRange() {
        const steps = run.tour.steps;
        let first = run.index, last = run.index;
        while (first > 0 && steps[first - 1].url && onThisPage(steps[first - 1])) first--;
        while (last < steps.length - 1 && steps[last + 1].url && onThisPage(steps[last + 1])) last++;
        return [first, last];
    }

    function show() {
        const { tour, index, mode } = run;
        const step = tour.steps[index];
        const total = tour.steps.length;
        let pos = index + 1, count = total, isFirst = index === 0, isLast = index === total - 1;
        if (mode === "page") {
            const [first, last] = pageRange();
            pos = index - first + 1; count = last - first + 1; isFirst = index === first; isLast = index === last;
        }
        ui.count.textContent = mode === "page" ? `${tour.title.replace(/ tour$/i, "")} · ${pos} of ${count}` : `Step ${pos} of ${count}`;
        ui.title.textContent = step.title;
        ui.body.textContent = step.body;
        ui.bar.style.width = `${Math.round(pos / count * 100)}%`;
        ui.back.hidden = isFirst;
        ui.next.textContent = isLast ? (mode === "page" ? "Done" : "Finish") : "Next";
        ui.skip.textContent = mode === "page" ? "Close" : "Skip tour";
        ui.x.setAttribute("aria-label", mode === "page" ? "Close guide" : "Skip tour");
        ui.live.textContent = `${ui.count.textContent}: ${step.title}`;

        target = findTarget(step);
        ui.note.hidden = !!target || !(step.targets && step.targets.length);
        ui.card.classList.remove("is-placed");
        if (target) {
            bringIntoView(target).then(() => { if (run && target) { place(); ui.card.classList.add("is-placed"); } });
        } else {
            place();
            ui.card.classList.add("is-placed");
        }
        ui.card.focus({ preventScroll: true });
    }

    function go(delta) {
        if (!run) return;
        const { tour, mode } = run;
        const nextIndex = run.index + delta;
        if (mode === "page") {
            const [first, last] = pageRange();
            if (nextIndex > last) return end(true);
            if (nextIndex < first) return;
        }
        if (nextIndex >= tour.steps.length) return end(true);
        if (nextIndex < 0) return;
        const step = tour.steps[nextIndex];
        if (!onThisPage(step)) {
            save({ key: tour.key, index: nextIndex, mode, expect: pathOf(step.url) });
            ui.next.disabled = ui.back.disabled = true;
            ui.next.textContent = "Opening…";
            location.assign(step.url);
            return;
        }
        run.index = nextIndex;
        save({ key: tour.key, index: nextIndex, mode, expect: here });
        show();
    }

    function end(finished) {
        if (!run) return;
        const { tour, mode } = run;
        if (mode === "full") record(tour, finished ? "completed" : "skipped");
        run = null;
        target = null;
        forget();
        ui.root.hidden = true;
        document.documentElement.classList.remove("ev-touring");
        setBackgroundInert(false);
        window.removeEventListener("resize", schedule);
        window.removeEventListener("scroll", schedule, { capture: true });
        // Return focus where it was; a closed menu's item hands over to its button.
        let back = lastFocus && lastFocus.isConnected && lastFocus !== document.body ? lastFocus : null;
        const menu = back?.closest(".ev-menu");
        if (menu) back = document.querySelector(`[aria-controls="${menu.id}"]`);
        back?.focus?.({ preventScroll: true });
        if (!document.activeElement || document.activeElement === document.body) document.getElementById("main")?.focus({ preventScroll: true });
        lastFocus = null;
    }

    // ------------------------------------------------------------ geometry
    const M = 12, GAP = 16, PAD = 8;
    const clamp = (v, lo, hi) => Math.max(lo, Math.min(v, Math.max(lo, hi)));
    const topInset = () => Math.max(0, document.querySelector(".ev-topbar")?.getBoundingClientRect().bottom || 0);
    // The visible band between the sticky header and the phone bottom bar,
    // unless the element itself lives in one of them.
    function bandFor(el, vh) {
        let top = 4, bottom = vh - 4;
        if (el && !el.closest(".ev-topbar")) top = Math.max(top, topInset());
        const nav = document.querySelector(".ev-bottom-nav");
        if (el && nav && !el.closest(".ev-bottom-nav") && visible(nav)) bottom = Math.min(bottom, nav.getBoundingClientRect().top);
        return { top, bottom };
    }
    function spotRect(r, vw, vh, el) {
        const band = bandFor(el, vh);
        const top = Math.max(r.top - PAD, band.top), bottom = Math.min(r.bottom + PAD, band.bottom);
        return {
            left: Math.max(r.left - PAD, 4), top,
            right: Math.min(r.right + PAD, vw - 4), bottom: Math.max(bottom, top)
        };
    }
    function overlapArea(a, b) {
        const w = Math.min(a.right, b.right) - Math.max(a.left, b.left);
        const h = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
        return w > 0 && h > 0 ? w * h : 0;
    }
    // Where the card goes: beside the element if any side is clear, otherwise
    // at the bottom so the top of a tall element (its heading) stays visible.
    function bestPlacement(s, cw, ch, vw, vh) {
        const maxL = vw - cw - M, maxT = vh - ch - M;
        const at = (left, top) => {
            left = clamp(left, M, maxL); top = clamp(top, M, maxT);
            return { left, top, area: overlapArea(s, { left, top, right: left + cw, bottom: top + ch }) };
        };
        if (vw < 640) {
            // Phones: a sheet docked at the bottom, or the top when only that is clear.
            const bottom = at(M, maxT), top = at(M, M);
            return bottom.area === 0 || top.area > 0 ? bottom : top;
        }
        const cx = (s.left + s.right) / 2 - cw / 2, cy = (s.top + s.bottom) / 2 - ch / 2;
        const options = [
            at(cx, s.bottom + GAP), at(cx, s.top - GAP - ch), at(s.right + GAP, cy), at(s.left - GAP - cw, cy),
            at(maxL, maxT), at(M, maxT), at(maxL, M), at(M, M)
        ];
        return options.find(o => o.area === 0) || options[4];
    }

    // Scroll only when the element is off screen or the card would hide it;
    // then line its top up under the header so the card fits below it.
    function bringIntoView(el) {
        const vw = document.documentElement.clientWidth, vh = window.innerHeight;
        const r = el.getBoundingClientRect();
        const top = topInset() + M;
        const visibleNow = r.top >= top && r.bottom <= bandFor(el, vh).bottom - M;
        if (visibleNow && bestPlacement(spotRect(r, vw, vh, el), ui.card.offsetWidth, ui.card.offsetHeight, vw, vh).area === 0) return Promise.resolve();
        el.style.scrollMarginTop = `${top + PAD}px`;
        el.scrollIntoView({ block: "start", inline: "nearest", behavior: reduceMotion.matches ? "auto" : "smooth" });
        // Wait until scrolling settles (or give up after a moment).
        return new Promise(resolve => {
            let last = NaN, still = 0, frames = 0;
            const tick = () => {
                const now = el.getBoundingClientRect().top;
                still = Math.abs(now - last) < 0.5 ? still + 1 : 0;
                last = now;
                if (still >= 3 || ++frames > 60) { el.style.scrollMarginTop = ""; resolve(); }
                else requestAnimationFrame(tick);
            };
            requestAnimationFrame(tick);
        });
    }

    function schedule() {
        if (!run || raf) return;
        raf = requestAnimationFrame(() => { raf = 0; if (run) place(); });
    }

    function place() {
        const vw = document.documentElement.clientWidth, vh = window.innerHeight;
        const card = ui.card;
        if (target && !target.isConnected) target = findTarget(run.tour.steps[run.index]);

        if (!target) {
            ui.spot.hidden = true;
            ui.blocker.classList.add("is-dim");
            card.classList.add("is-center");
            card.style.left = card.style.top = "";
            return;
        }
        ui.blocker.classList.remove("is-dim");
        card.classList.remove("is-center");

        const s = spotRect(target.getBoundingClientRect(), vw, vh, target);
        ui.spot.hidden = false;
        Object.assign(ui.spot.style, {
            left: `${s.left}px`, top: `${s.top}px`,
            width: `${Math.max(s.right - s.left, 0)}px`, height: `${Math.max(s.bottom - s.top, 0)}px`
        });
        const best = bestPlacement(s, card.offsetWidth, card.offsetHeight, vw, vh);
        card.style.left = `${Math.round(best.left)}px`;
        card.style.top = `${Math.round(best.top)}px`;
    }

    // ------------------------------------------------------------ keyboard
    document.addEventListener("keydown", e => {
        if (!run) return;
        if (e.key === "Escape") {
            e.preventDefault();
            e.stopImmediatePropagation();
            end(false);
            return;
        }
        if (!ui.card.contains(document.activeElement)) {
            // Focus escaped (it shouldn't, the page is inert): bring it back.
            if (e.key === "Tab") { e.preventDefault(); ui.card.focus(); }
            return;
        }
        if (e.key === "ArrowRight" && !e.target.closest("input, textarea, select")) { e.preventDefault(); go(1); }
        else if (e.key === "ArrowLeft" && !e.target.closest("input, textarea, select")) { e.preventDefault(); if (!ui.back.hidden) go(-1); }
        else if (e.key === "Tab") {
            // Keep Tab inside the card.
            const items = [...ui.card.querySelectorAll("button:not([hidden]):not([disabled])")];
            if (!items.length) return;
            const i = items.indexOf(document.activeElement);
            if (e.shiftKey && (i <= 0)) { e.preventDefault(); items[items.length - 1].focus(); }
            else if (!e.shiftKey && i === items.length - 1) { e.preventDefault(); items[0].focus(); }
            else if (i === -1) { e.preventDefault(); items[e.shiftKey ? items.length - 1 : 0].focus(); }
        }
    }, true);

    // ------------------------------------------------------- launch points
    function pageStep() {
        for (const tour of cfg.tours) {
            const i = tour.steps.findIndex(s => s.url && onThisPage(s));
            if (i >= 0) return { key: tour.key, index: i };
        }
        return null;
    }

    document.addEventListener("click", e => {
        const startBtn = e.target.closest("[data-tour-start]");
        if (startBtn) {
            e.preventDefault();
            const step = startBtn.dataset.tourStep;
            if (step != null) start(startBtn.dataset.tourStart, Number(step) || 0, "page");
            else start(startBtn.dataset.tourStart, 0, "full");
            return;
        }
        if (e.target.closest("[data-tour-here]")) {
            e.preventDefault();
            const p = pageStep();
            if (p) start(p.key, p.index, "page");
        }
    });

    function updateHelpPage() {
        for (const tour of cfg.tours) {
            const card = document.querySelector(`[data-tour-card="${tour.key}"]`);
            const stamp = card?.querySelector("[data-tour-status]");
            if (!stamp || tour.status === "new") continue;
            const done = tour.status === "completed";
            stamp.dataset.tourStatus = tour.status;
            stamp.className = `ev-stamp ${done ? "is-open" : "is-draft"}`;
            stamp.textContent = done ? "Completed" : "Skipped";
        }
    }

    function init() {
        document.querySelectorAll("[data-tour-start]").forEach(b => { b.disabled = false; });
        const here = document.querySelector("[data-tour-here]");
        if (here) here.hidden = !pageStep();

        // Continue a tour that moved to this page.
        const saved = load();
        if (saved) {
            forget();
            const tour = findTour(saved.key);
            if (tour && saved.expect === norm(location.pathname) && tour.steps[saved.index]) {
                start(saved.key, saved.index, saved.mode === "page" ? "page" : "full");
                return;
            }
        }
        // First visit: start the user's tour on its first page.
        if (cfg.auto) start(cfg.auto, 0, "full");
    }

    if (document.readyState === "complete") init();
    else window.addEventListener("load", init, { once: true });
})();
