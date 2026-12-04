// Evalora UI behaviour (progressive enhancement). Every page works without
// this file: content is visible by default, forms post normally, and links
// navigate. Nothing here touches assessment answers or submission.
(() => {
    "use strict";

    const root = document.documentElement;
    const $ = (sel, ctx = document) => ctx.querySelector(sel);
    const $$ = (sel, ctx = document) => Array.from(ctx.querySelectorAll(sel));
    const store = {
        get(key) { try { return localStorage.getItem(key); } catch (_) { return null; } },
        set(key, value) { try { localStorage.setItem(key, value); } catch (_) { /* private mode */ } }
    };
    const desktop = window.matchMedia("(min-width: 1024px)");
    const darkQuery = window.matchMedia("(prefers-color-scheme: dark)");

    // ------------------------------------------------------------------
    // Theme: light | dark | system (stored per browser).
    // ------------------------------------------------------------------
    function applyTheme(pref) {
        const resolved = pref === "dark" || (pref === "system" && darkQuery.matches) ? "dark" : "light";
        root.dataset.theme = resolved;
        root.dataset.bsTheme = resolved;
        root.dataset.themePref = pref;
        $$("[data-theme-choice]").forEach(btn =>
            btn.setAttribute("aria-pressed", String(btn.dataset.themeChoice === pref)));
        $$("[data-theme-toggle]").forEach(btn => {
            const next = resolved === "dark" ? "light" : "dark";
            btn.setAttribute("aria-label", `Switch to ${next} theme`);
            btn.dataset.tooltip = `Switch to ${next} theme`;
        });
    }

    applyTheme(store.get("evalora-theme") || "system");
    darkQuery.addEventListener?.("change", () => {
        if ((store.get("evalora-theme") || "system") === "system") applyTheme("system");
    });

    // Signed-in staff: the theme is also saved to the account, so it follows
    // them to other devices. Failure is harmless (the browser keeps it).
    const themeSaveUrl = $('meta[name="ev-theme-save"]')?.content;
    const csrf = $('meta[name="ev-csrf"]')?.content;
    function saveTheme(pref) {
        store.set("evalora-theme", pref);
        applyTheme(pref);
        if (!themeSaveUrl || !csrf) return;
        fetch(themeSaveUrl, {
            method: "POST",
            credentials: "same-origin",
            headers: { "RequestVerificationToken": csrf, "Content-Type": "application/x-www-form-urlencoded" },
            body: "theme=" + encodeURIComponent(pref)
        }).catch(() => { /* offline: kept locally */ });
    }

    document.addEventListener("click", e => {
        const choice = e.target.closest("[data-theme-choice]");
        if (choice) {
            saveTheme(choice.dataset.themeChoice);
            return;
        }
        const toggle = e.target.closest("[data-theme-toggle]");
        if (toggle) {
            saveTheme(root.dataset.theme === "dark" ? "light" : "dark");
        }
    });
    // Preferences page: preview the theme as soon as a radio is chosen.
    document.addEventListener("change", e => {
        const radio = e.target.closest("[data-theme-radio]");
        if (radio && radio.checked) { store.set("evalora-theme", radio.value); applyTheme(radio.value); }
    });

    // ------------------------------------------------------------------
    // Sidebar: collapse on desktop, drawer on tablet/phone.
    // ------------------------------------------------------------------
    const shell = $(".ev-shell");
    const sidebar = $("#ev-sidebar");
    const scrim = $("#ev-scrim");
    let lastDrawerTrigger = null;

    function setCollapsed(collapsed) {
        root.dataset.sidebar = collapsed ? "collapsed" : "expanded";
        store.set("evalora-sidebar", root.dataset.sidebar);
        $$("[data-sidebar-collapse]").forEach(btn => {
            btn.setAttribute("aria-expanded", String(!collapsed));
            btn.setAttribute("aria-label", collapsed ? "Expand sidebar" : "Collapse sidebar");
        });
    }

    function inertOutsideDrawer(on) {
        $$(".ev-main-col, .ev-skip-link").forEach(el => {
            if (on) el.setAttribute("inert", ""); else el.removeAttribute("inert");
        });
    }

    function openDrawer(trigger) {
        if (!sidebar) return;
        lastDrawerTrigger = trigger || document.activeElement;
        root.dataset.drawer = "open";
        sidebar.setAttribute("role", "dialog");
        sidebar.setAttribute("aria-modal", "true");
        sidebar.setAttribute("aria-label", "Navigation");
        if (scrim) scrim.hidden = false;
        inertOutsideDrawer(true);
        $$("[data-drawer-open]").forEach(b => b.setAttribute("aria-expanded", "true"));
        (sidebar.querySelector("[aria-current='page']") || sidebar.querySelector("a, button"))?.focus();
    }

    function closeDrawer() {
        if (root.dataset.drawer !== "open") return;
        delete root.dataset.drawer;
        sidebar?.removeAttribute("role");
        sidebar?.removeAttribute("aria-modal");
        if (scrim) scrim.hidden = true;
        inertOutsideDrawer(false);
        $$("[data-drawer-open]").forEach(b => b.setAttribute("aria-expanded", "false"));
        lastDrawerTrigger?.focus?.();
    }

    if (shell) {
        requestAnimationFrame(() => shell.classList.add("is-animated"));
        document.addEventListener("click", e => {
            if (e.target.closest("[data-sidebar-collapse]")) setCollapsed(root.dataset.sidebar !== "collapsed");
            if (e.target.closest("[data-drawer-open]")) openDrawer(e.target.closest("[data-drawer-open]"));
            if (e.target.closest("[data-drawer-close]") || e.target === scrim) closeDrawer();
        });
        setCollapsed(root.dataset.sidebar === "collapsed");
        desktop.addEventListener?.("change", () => closeDrawer());
        sidebar?.addEventListener("keydown", e => {
            if (root.dataset.drawer !== "open" || e.key !== "Tab") return;
            const focusables = $$("a[href], button:not([disabled])", sidebar).filter(el => el.offsetParent !== null);
            if (!focusables.length) return;
            const first = focusables[0], last = focusables[focusables.length - 1];
            if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
            else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
        });
    }

    // ------------------------------------------------------------------
    // Tooltips: [data-tooltip] on hover/focus. In the collapsed sidebar the
    // label is hidden, so links there show their label as a tooltip.
    // ------------------------------------------------------------------
    let tip = null;
    function showTip(el) {
        let text = el.dataset.tooltip;
        if (!text && el.matches(".ev-sb-link")) {
            if (!(desktop.matches && root.dataset.sidebar === "collapsed")) return;
            text = el.querySelector(".ev-sb-label")?.textContent.trim();
        }
        if (!text) return;
        hideTip();
        tip = document.createElement("div");
        tip.className = "ev-tooltip";
        tip.setAttribute("role", "tooltip");
        tip.id = "ev-tooltip";
        tip.textContent = text;
        document.body.appendChild(tip);
        const r = el.getBoundingClientRect();
        const t = tip.getBoundingClientRect();
        if (el.matches(".ev-sb-link, .ev-sb-brand")) {
            tip.style.left = `${r.right + 12}px`;
            tip.style.top = `${r.top + r.height / 2 - t.height / 2}px`;
        } else {
            const left = Math.min(Math.max(8, r.left + r.width / 2 - t.width / 2), window.innerWidth - t.width - 8);
            tip.style.left = `${left}px`;
            tip.style.top = `${r.bottom + 8}px`;
        }
    }
    function hideTip() { tip?.remove(); tip = null; }
    document.addEventListener("pointerover", e => {
        const el = e.target.closest("[data-tooltip], .ev-sb-link");
        if (el && e.pointerType !== "touch") showTip(el);
    });
    document.addEventListener("pointerout", e => { if (e.target.closest("[data-tooltip], .ev-sb-link")) hideTip(); });
    document.addEventListener("focusin", e => {
        const el = e.target.closest("[data-tooltip], .ev-sb-link");
        if (el && el.matches(":focus-visible")) showTip(el); else hideTip();
    });
    document.addEventListener("focusout", hideTip);
    window.addEventListener("scroll", hideTip, { passive: true });

    // ------------------------------------------------------------------
    // Menus: <button data-menu-button aria-controls="id"> + <div class="ev-menu" id hidden>
    // ------------------------------------------------------------------
    let openMenu = null;
    function closeMenu(returnFocus) {
        if (!openMenu) return;
        openMenu.menu.hidden = true;
        openMenu.button.setAttribute("aria-expanded", "false");
        if (returnFocus) openMenu.button.focus();
        openMenu = null;
    }
    function menuItems(menu) {
        return $$(".ev-menu-item, form > button, [data-theme-choice]", menu).filter(el => !el.disabled);
    }
    document.addEventListener("click", e => {
        const button = e.target.closest("[data-menu-button]");
        if (button) {
            const menu = document.getElementById(button.getAttribute("aria-controls"));
            if (!menu) return;
            const wasOpen = openMenu && openMenu.menu === menu;
            closeMenu(false);
            if (!wasOpen) {
                menu.hidden = false;
                button.setAttribute("aria-expanded", "true");
                openMenu = { menu, button };
                // Open upward when there is no room below.
                const r = menu.getBoundingClientRect();
                menu.classList.toggle("drop-up", r.bottom > window.innerHeight - 8 && button.getBoundingClientRect().top > r.height + 16);
                if (e.detail === 0) menuItems(menu)[0]?.focus();
            }
            return;
        }
        if (openMenu && !openMenu.menu.contains(e.target)) closeMenu(false);
    });
    document.addEventListener("keydown", e => {
        if (e.key === "Escape") {
            hideTip();
            if (openMenu) { closeMenu(true); return; }
            closeDrawer();
        }
        if (openMenu && (e.key === "ArrowDown" || e.key === "ArrowUp")) {
            const items = menuItems(openMenu.menu);
            if (!items.length) return;
            e.preventDefault();
            const i = items.indexOf(document.activeElement);
            const next = e.key === "ArrowDown" ? (i + 1) % items.length : (i - 1 + items.length) % items.length;
            items[next].focus();
        }
        // "/" focuses the header search, like most dashboards.
        if (e.key === "/" && !e.target.closest("input, textarea, select, [contenteditable]")) {
            const search = $("[data-global-search]");
            if (search && search.offsetParent !== null) { e.preventDefault(); search.focus(); }
        }
    });

    // ------------------------------------------------------------------
    // Toasts
    // ------------------------------------------------------------------
    function toast(message, kind = "success") {
        let host = $(".ev-toasts");
        if (!host) {
            host = document.createElement("div");
            host.className = "ev-toasts";
            host.setAttribute("role", "status");
            host.setAttribute("aria-live", "polite");
            document.body.appendChild(host);
        }
        const icon = kind === "error" ? "circle-alert" : kind === "warning" ? "triangle-alert" : "circle-check";
        const sprite = $("meta[name='ev-sprite']")?.content || "/icons/lucide.svg";
        const el = document.createElement("div");
        el.className = `ev-toast is-${kind}`;
        el.innerHTML = `<svg class="ev-icon" aria-hidden="true"><use href="${sprite}#${icon}"></use></svg><span class="ev-toast-msg"></span>` +
            `<button type="button" class="ev-icon-btn" aria-label="Dismiss"><svg class="ev-icon sm" aria-hidden="true"><use href="${sprite}#x"></use></svg></button>`;
        el.querySelector(".ev-toast-msg").textContent = message;
        const dismiss = () => { el.classList.add("is-leaving"); setTimeout(() => el.remove(), 220); };
        el.querySelector("button").addEventListener("click", dismiss);
        host.appendChild(el);
        setTimeout(dismiss, kind === "error" ? 8000 : 4500);
    }
    window.Evalora = Object.assign(window.Evalora || {}, { toast });
    $$("[data-toast]").forEach(el => toast(el.dataset.toast, el.dataset.toastKind || "success"));

    // ------------------------------------------------------------------
    // Copy to clipboard: <button data-copy="#inputId"> or data-copy-text
    // ------------------------------------------------------------------
    document.addEventListener("click", async e => {
        const btn = e.target.closest("[data-copy], [data-copy-text]");
        if (!btn) return;
        const target = btn.dataset.copy ? $(btn.dataset.copy) : null;
        const text = btn.dataset.copyText ?? (target ? (target.value ?? target.textContent) : "");
        try {
            await navigator.clipboard.writeText(text.trim());
            toast(btn.dataset.copyMessage || "Copied to clipboard");
        } catch (_) {
            if (target?.select) { target.focus(); target.select(); }
            toast("Press Ctrl+C (or ⌘C) to copy", "warning");
        }
    });

    // ------------------------------------------------------------------
    // Confirmation dialogs for forms: <form data-confirm="Message"
    //   data-confirm-title="..." data-confirm-action="Delete" data-confirm-tone="danger">
    // Falls back to window.confirm where <dialog> is unsupported.
    // ------------------------------------------------------------------
    const confirmDialog = $("#ev-confirm");
    document.addEventListener("submit", e => {
        const form = e.target;
        if (!(form instanceof HTMLFormElement) || !form.dataset.confirm) return;
        if (form.dataset.confirmed === "true") { delete form.dataset.confirmed; return; }
        e.preventDefault();
        const submitter = e.submitter;
        if (!confirmDialog || typeof confirmDialog.showModal !== "function") {
            if (window.confirm(form.dataset.confirm)) { form.dataset.confirmed = "true"; form.requestSubmit(submitter); }
            return;
        }
        const tone = form.dataset.confirmTone || "primary";
        $("#ev-confirm-title").textContent = form.dataset.confirmTitle || "Are you sure?";
        $("#ev-confirm-message").textContent = form.dataset.confirm;
        const ok = $("#ev-confirm-ok");
        ok.textContent = form.dataset.confirmAction || "Confirm";
        ok.className = "ev-btn " + (tone === "danger" ? "ev-btn-danger" : "ev-btn-primary");
        const icon = $("#ev-confirm-icon");
        icon.className = "ev-dialog-icon" + (tone === "danger" ? " tone-danger" : tone === "warning" ? " tone-warning" : "");
        icon.querySelector("use")?.setAttribute("href", ($("meta[name='ev-sprite']")?.content || "/icons/lucide.svg") +
            "#" + (tone === "danger" ? "triangle-alert" : form.dataset.confirmIcon || "circle-help"));
        confirmDialog.returnValue = "";
        confirmDialog.showModal();
        $("#ev-confirm-cancel").focus();
        confirmDialog.addEventListener("close", function onClose() {
            confirmDialog.removeEventListener("close", onClose);
            if (confirmDialog.returnValue === "ok") {
                form.dataset.confirmed = "true";
                form.requestSubmit(submitter && submitter.form === form ? submitter : undefined);
            }
        });
    });

    // Show a busy state on primary buttons of normal (non-confirm) forms,
    // which also prevents double submission of admin forms.
    document.addEventListener("submit", e => {
        if (e.defaultPrevented) return;
        const form = e.target;
        if (!(form instanceof HTMLFormElement) || form.hasAttribute("data-no-busy")) return;
        const btn = e.submitter;
        if (btn && btn.matches(".ev-btn") && !btn.matches(".ev-btn-quiet")) {
            setTimeout(() => { btn.classList.add("is-busy"); btn.setAttribute("aria-busy", "true"); }, 0);
        }
    });
    window.addEventListener("pageshow", ev => {
        if (ev.persisted) $$(".ev-btn.is-busy").forEach(b => { b.classList.remove("is-busy"); b.removeAttribute("aria-busy"); });
    });

    // ------------------------------------------------------------------
    // Tabs: [role=tablist] > [role=tab][aria-controls]
    // ------------------------------------------------------------------
    $$("[role='tablist'][data-tabs]").forEach(list => {
        const tabs = $$("[role='tab']", list);
        const select = tab => {
            tabs.forEach(t => {
                const on = t === tab;
                t.setAttribute("aria-selected", String(on));
                t.tabIndex = on ? 0 : -1;
                const panel = document.getElementById(t.getAttribute("aria-controls"));
                if (panel) panel.hidden = !on;
            });
        };
        tabs.forEach(t => {
            t.addEventListener("click", () => select(t));
            t.addEventListener("keydown", e => {
                const i = tabs.indexOf(t);
                let n = null;
                if (e.key === "ArrowRight") n = tabs[(i + 1) % tabs.length];
                if (e.key === "ArrowLeft") n = tabs[(i - 1 + tabs.length) % tabs.length];
                if (e.key === "Home") n = tabs[0];
                if (e.key === "End") n = tabs[tabs.length - 1];
                if (n) { e.preventDefault(); select(n); n.focus(); }
            });
        });
        select(tabs.find(t => t.getAttribute("aria-selected") === "true") || tabs[0]);
    });

    // ------------------------------------------------------------------
    // Client-side list filter: inputs with data-filter="#tableOrListId"
    // filter rows/items by data-search text and data-status.
    // ------------------------------------------------------------------
    $$("[data-filter-scope]").forEach(scope => {
        const target = $(scope.dataset.filterScope);
        if (!target) return;
        const text = $("[data-filter-text]", scope);
        const statusButtons = $$("[data-filter-status]", scope);
        const emptySel = scope.dataset.filterEmpty || target.dataset.filterEmpty;
        const empty = emptySel ? $(emptySel) : null;
        const counter = $("[data-filter-count]", scope);
        const noun = counter?.dataset.filterNoun || "";
        let status = scope.dataset.filterInitial || "all";
        const apply = () => {
            const q = (text?.value || "").trim().toLowerCase();
            let shown = 0;
            $$("[data-search]", target).forEach(row => {
                const okText = !q || row.dataset.search.toLowerCase().includes(q);
                const okStatus = status === "all" || row.dataset.status === status;
                row.hidden = !(okText && okStatus);
                if (!row.hidden) shown++;
            });
            if (empty) empty.hidden = shown !== 0;
            if (counter) counter.textContent = noun ? `${shown} ${noun}` : String(shown);
            const wrap = target.closest(".ev-table-wrap");
            if (wrap) wrap.hidden = shown === 0;
        };
        text?.addEventListener("input", apply);
        statusButtons.forEach(b => b.addEventListener("click", () => {
            status = b.dataset.filterStatus;
            statusButtons.forEach(x => x.setAttribute("aria-pressed", String(x === b)));
            apply();
        }));
        apply();
    });

    // ------------------------------------------------------------------
    // Password visibility toggle: <button data-password-toggle="#id">
    // ------------------------------------------------------------------
    document.addEventListener("click", e => {
        const btn = e.target.closest("[data-password-toggle]");
        if (!btn) return;
        const input = $(btn.dataset.passwordToggle);
        if (!input) return;
        const show = input.type === "password";
        input.type = show ? "text" : "password";
        btn.setAttribute("aria-pressed", String(show));
        btn.setAttribute("aria-label", show ? "Hide password" : "Show password");
        const use = btn.querySelector("use");
        if (use) use.setAttribute("href", use.getAttribute("href").replace(/#.*$/, show ? "#eye-off" : "#eye"));
    });

    // ------------------------------------------------------------------
    // Busy state: <button type="submit" data-busy-label="Starting…">.
    // Runs after validation (which cancels the event when invalid) and
    // ignores a second click while the request is under way.
    // ------------------------------------------------------------------
    document.addEventListener("submit", e => {
        if (e.defaultPrevented) return;
        const btn = e.target.querySelector("button[data-busy-label]");
        if (!btn) return;
        if (btn.getAttribute("aria-busy") === "true") { e.preventDefault(); return; }
        btn.setAttribute("aria-busy", "true");
        const label = document.createElement("span");
        label.textContent = btn.dataset.busyLabel;
        btn.replaceChildren(label);
    });
    // Restore a page shown again from the back/forward cache.
    window.addEventListener("pageshow", e => {
        if (!e.persisted) return;
        if (document.querySelector("button[data-busy-label][aria-busy='true']")) window.location.reload();
    });

    // Field errors: expose them to assistive tech. Each validation message
    // (server-rendered or added by client validation) marks its field
    // aria-invalid and is linked to it with aria-describedby.
    const syncFieldErrors = () => {
        $$("[data-valmsg-for]").forEach((msg, i) => {
            const field = document.querySelector(`[name="${CSS.escape(msg.dataset.valmsgFor)}"]`);
            if (!field) return;
            if (!msg.id) msg.id = "err-" + (field.id || "f" + i);
            const ids = (field.getAttribute("aria-describedby") || "").split(/\s+/).filter(Boolean);
            const hasError = msg.textContent.trim().length > 0;
            if (hasError && !ids.includes(msg.id)) {
                ids.push(msg.id);
                field.setAttribute("aria-describedby", ids.join(" "));
            }
            if (hasError) field.setAttribute("aria-invalid", "true");
            else if (field.getAttribute("aria-invalid") === "true") field.setAttribute("aria-invalid", "false");
        });
    };
    syncFieldErrors();
    if ($$("[data-valmsg-for]").length) {
        new MutationObserver(syncFieldErrors).observe(document.body, { subtree: true, childList: true, characterData: true });
    }

    // ------------------------------------------------------------------
    // Single-use links keep their token in the URL fragment (never sent to
    // the server or logged). Copy it into the form, then remove it from the
    // address bar and history.
    // ------------------------------------------------------------------
    $$("[data-fragment-form]").forEach(form => {
        const params = new URLSearchParams(location.hash.replace(/^#/, ""));
        $$("[data-fragment-key]", form).forEach(input => {
            const value = params.get(input.dataset.fragmentKey);
            if (value) input.value = value;
        });
        $$("[data-fragment-show]", form).forEach(el => {
            const value = params.get(el.dataset.fragmentShow);
            if (value) { el.textContent = value; el.hidden = false; }
        });
        if (location.hash) history.replaceState(null, "", location.pathname + location.search);
        if ($$("[data-fragment-key]", form).some(input => !input.value)) {
            form.hidden = true;
            const missing = form.parentElement.querySelector("[data-fragment-missing]");
            if (missing) missing.hidden = false;
        } else if (form.hasAttribute("data-fragment-autosubmit")) {
            // Only looks the link up; nothing is changed until the person submits the next form.
            form.submit();
        }
    });

    // ------------------------------------------------------------------
    // Username availability while typing: <input data-username-check="url">
    // ------------------------------------------------------------------
    $$("[data-username-check]").forEach(input => {
        const status = document.getElementById((input.getAttribute("aria-describedby") || "").split(/\s+/).find(id => id.endsWith("-status")) || "");
        if (!status) return;
        const initial = input.value;
        let timer = 0, seq = 0;
        input.addEventListener("input", () => {
            clearTimeout(timer);
            status.textContent = "";
            status.dataset.state = "";
            const value = input.value.trim();
            if (!value || value === initial) return;
            timer = setTimeout(async () => {
                const mine = ++seq;
                status.dataset.state = "checking";
                status.textContent = "Checking…";
                try {
                    const url = new URL(input.dataset.usernameCheck, location.href);
                    url.searchParams.set("value", value);
                    const res = await fetch(url, { credentials: "same-origin", headers: { "Accept": "application/json" } });
                    if (mine !== seq) return;
                    if (!res.ok) { status.textContent = ""; status.dataset.state = ""; return; }
                    const data = await res.json();
                    status.dataset.state = data.available ? "ok" : "bad";
                    status.textContent = data.message;
                } catch (_) {
                    if (mine === seq) { status.textContent = ""; status.dataset.state = ""; }
                }
            }, 400);
        });
    });

    // ------------------------------------------------------------------
    // New-password checklist: <input data-password-meter="#rules-id">
    // The server enforces the same rules; this only gives early feedback.
    // ------------------------------------------------------------------
    $$("[data-password-meter]").forEach(input => {
        const box = $(input.dataset.passwordMeter);
        if (!box) return;
        const meter = $("[data-meter]", box);
        const fill = $(".ev-pw-meter-fill", box);
        const label = $("[data-meter-label]", box);
        const rules = {
            length: v => v.length >= 8,
            upper: v => /[A-Z]/.test(v),
            lower: v => /[a-z]/.test(v),
            digit: v => /[0-9]/.test(v)
        };
        const update = () => {
            const v = input.value;
            let met = 0;
            $$("[data-rule]", box).forEach(li => {
                const ok = rules[li.dataset.rule]?.(v) ?? false;
                li.dataset.met = String(ok);
                if (ok) met++;
            });
            if (!meter) return;
            meter.hidden = v.length === 0;
            // Strength: the four rules, plus length and character variety beyond them.
            let score = met;
            if (met === 4 && v.length >= 12) score++;
            if (met === 4 && /[^A-Za-z0-9]/.test(v)) score++;
            const levels = ["Too weak", "Too weak", "Weak", "Weak", "Fair", "Good", "Strong"];
            const pct = Math.round(score / 6 * 100);
            fill.style.width = pct + "%";
            meter.dataset.level = score >= 5 ? "strong" : score === 4 ? "fair" : "weak";
            label.textContent = "Strength: " + levels[score] + (met < 4 ? " (requirements not met yet)" : "");
        };
        input.addEventListener("input", update);
        update();
    });

    // Bring a settings status message into view and focus after a save.
    const status = $("[data-autofocus-status]");
    if (status) status.focus({ preventScroll: false });

    // Forms with alternative sections: <input data-mode-radio value="x"> shows
    // <fieldset data-mode-show="x"> and disables the others so they aren't posted.
    $$("[data-mode-form]").forEach(form => {
        const sync = () => {
            const mode = $("[data-mode-radio]:checked", form)?.value;
            $$("[data-mode-show]", form).forEach(section => {
                const on = section.dataset.modeShow === mode;
                section.hidden = !on;
                section.disabled = !on;
            });
        };
        form.addEventListener("change", e => { if (e.target.matches("[data-mode-radio]")) sync(); });
        sync();
    });

    // Filters that apply as soon as they change: <select data-autosubmit>,
    // <input type="date|month" data-autosubmit>. Dates wait briefly so typing
    // a date segment by segment doesn't reload the page part-way through.
    // GET filter forms: leave empty fields out of the URL.
    $$("form[data-clean-get]").forEach(form => {
        form.addEventListener("submit", () => {
            const off = $$("input[name], select[name]", form).filter(el => !el.disabled && el.value === "");
            off.forEach(el => { el.disabled = true; });
            // Re-enable if the page is shown again from the back/forward cache.
            setTimeout(() => off.forEach(el => { el.disabled = false; }), 0);
        });
    });

    // <details data-open-wide>: open on wider screens, folded on phones.
    $$("details[data-open-wide]").forEach(d => {
        const wide = window.matchMedia("(min-width: 600px)");
        const sync = () => { d.open = wide.matches; };
        sync();
        wide.addEventListener?.("change", sync);
    });

    $$("[data-autosubmit]").forEach(el => {
        let timer;
        el.addEventListener("change", () => {
            const form = el.form;
            if (!form) return;
            clearTimeout(timer);
            if (el.tagName === "SELECT") { form.requestSubmit(); return; }
            const year = parseInt((el.value || "").slice(0, 4), 10);
            if (!el.value || !(year >= 2000 && year <= 2200)) return;
            timer = setTimeout(() => form.requestSubmit(), 700);
        });
    });
    // Teacher class list: Manage panels, search, and #class-N links.
    $$("[data-class-list]").forEach(list => {
        const setOpen = (row, open) => {
            const btn = $("[data-class-toggle]", row);
            const panel = btn && document.getElementById(btn.getAttribute("aria-controls"));
            if (!panel) return;
            btn.setAttribute("aria-expanded", String(open));
            panel.hidden = !open;
        };
        $$("[data-class-toggle]", list).forEach(btn => btn.addEventListener("click", () => {
            setOpen(btn.closest("[data-class-row]"), btn.getAttribute("aria-expanded") !== "true");
        }));

        const reveal = () => {
            const m = /^#class-(\d+)$/.exec(location.hash);
            const row = m && document.getElementById("class-" + m[1]);
            if (!row || !list.contains(row)) return;
            const fold = row.closest("[data-class-inactive]");
            if (fold) fold.open = true;
            setOpen(row, true);
            row.scrollIntoView({ block: "start" });
        };
        reveal();
        window.addEventListener("hashchange", reveal);

        const search = $("[data-class-search]", list);
        if (!search) return;
        const rows = $$("[data-class-row]", list);
        const empty = $("[data-class-search-empty]", list);
        const status = $("[data-class-search-status]", list);
        const fold = $("[data-class-inactive]", list);
        const squash = t => t.toLowerCase().replace(/[^\p{L}\p{N}]/gu, "");
        search.addEventListener("input", () => {
            const q = squash(search.value);
            let shown = 0;
            rows.forEach(r => {
                const hit = !q || squash(r.dataset.classText || "").includes(q);
                r.hidden = !hit;
                if (hit) shown++;
            });
            $$(".ev-class-rows", list).forEach(ul => { ul.hidden = !$$("[data-class-row]", ul).some(r => !r.hidden); });
            if (fold) {
                const any = $$("[data-class-row]", fold).some(r => !r.hidden);
                fold.hidden = !any;
                if (q && any) fold.open = true;
            }
            empty.hidden = shown > 0;
            status.textContent = q ? `${shown} ${shown === 1 ? "class" : "classes"} found` : "";
        });
    });
})();
