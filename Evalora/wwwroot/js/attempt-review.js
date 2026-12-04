// Attempt review: in-place grade changes and the delete-submission dialog.
// Everything also works without this script (plain form posts and
// ?confirm=delete); this only avoids full page reloads.
(() => {
    "use strict";
    const $ = (s, r = document) => r.querySelector(s);
    const live = $("#review-live");
    const announce = msg => { if (!live) return; live.textContent = ""; setTimeout(() => { live.textContent = msg; }, 30); };

    // ---------------- Grade editor ----------------
    // Picking Correct/Incorrect suggests full or zero points; any other
    // value the reviewer typed is left alone.
    document.addEventListener("change", e => {
        const radio = e.target;
        if (!(radio instanceof HTMLInputElement) || radio.name !== "verdict") return;
        const form = radio.closest("[data-grade-form]");
        const points = form?.querySelector("input[name='points']");
        if (!points) return;
        const max = points.max;
        if (radio.value === "correct" && Number(points.value || 0) === 0) points.value = max;
        if (radio.value === "incorrect" && points.value === max) points.value = "0";
    });

    document.addEventListener("click", e => {
        const cancel = e.target.closest?.("[data-grade-cancel]");
        if (!cancel) return;
        const details = cancel.closest("[data-grade]");
        cancel.closest("form")?.reset();
        details.querySelector(".ev-error-text")?.remove();
        details.open = false;
        details.querySelector("summary")?.focus();
    });

    document.addEventListener("submit", async e => {
        const form = e.target;
        if (!(form instanceof HTMLFormElement) || !form.matches("[data-grade-form]")) return;
        if (form.dataset.native === "true") return;
        e.preventDefault();
        const submitter = e.submitter;
        const card = form.closest("[data-review-card]");
        // A button's formAction falls back to the page URL when it has no
        // formaction attribute, so only use it when one is set.
        const action = submitter?.hasAttribute("formaction") ? submitter.formAction : form.action;
        let response;
        try {
            response = await fetch(action, {
                method: "POST",
                body: new FormData(form, submitter),
                headers: { "X-Evalora-Fragment": "review" },
                credentials: "same-origin"
            });
        } catch {
            response = null;
        }
        if (!response || (response.status !== 200 && response.status !== 422)) {
            // Session expired, antiforgery or network trouble: let the
            // browser post the form normally so the server explains.
            form.dataset.native = "true";
            form.requestSubmit(submitter && submitter.form === form ? submitter : undefined);
            return;
        }
        const html = await response.text();
        const tpl = document.createElement("template");
        tpl.innerHTML = html;
        const summary = tpl.content.querySelector("#review-summary");
        if (summary) $("#review-summary")?.replaceWith(summary);
        const fresh = tpl.content.querySelector("[data-review-card]");
        if (fresh && card) {
            card.replaceWith(fresh);
            if (response.status === 422) {
                fresh.querySelector("input[aria-invalid='true'], input[name='points']")?.focus();
                announce(fresh.querySelector(".ev-error-text")?.textContent || "The grade wasn't saved.");
            } else {
                fresh.querySelector("[data-grade] summary")?.focus();
                const q = fresh.querySelector(".ev-q-num")?.textContent || "";
                const pts = fresh.querySelector(".ev-review-points")?.textContent.trim() || "";
                const score = $("#review-summary [data-summary='score']")?.textContent.replace(/\s+/g, " ").trim() || "";
                announce(`${fresh.querySelector(".ev-review-saved")?.textContent.trim() || "Saved."} ${q}: ${pts}. Score ${score}.`);
            }
        }
    });

    // ---------------- Delete dialog ----------------
    const dialog = $("#delete-dialog");
    if (!dialog) return;
    const confirmBox = $("[data-delete-confirm]", dialog);
    const submit = $("[data-delete-submit]", dialog);
    const sync = () => { submit.disabled = !confirmBox.checked; };

    const open = () => {
        if (dialog.open) dialog.close();
        confirmBox.checked = false;
        sync();
        if (typeof dialog.showModal === "function") dialog.showModal(); else dialog.setAttribute("open", "");
        $("[data-dialog-cancel]", dialog)?.focus();
    };

    document.addEventListener("click", e => {
        const trigger = e.target.closest?.("[data-dialog-open='delete-dialog']");
        if (!trigger) return;
        e.preventDefault();
        open();
    });

    confirmBox.addEventListener("change", sync);
    dialog.addEventListener("close", () => {
        confirmBox.checked = false;
        sync();
        const url = new URL(location.href);
        if (url.searchParams.get("confirm") === "delete") {
            url.searchParams.delete("confirm");
            url.hash = "";
            history.replaceState(null, "", url);
        }
        $("[data-dialog-open='delete-dialog']")?.focus();
    });
    $("form", dialog).addEventListener("submit", e => {
        if (e.submitter?.hasAttribute("data-dialog-cancel")) return;
        if (!confirmBox.checked) { e.preventDefault(); confirmBox.focus(); return; }
        // One request only; the server also handles repeats safely.
        setTimeout(() => { submit.disabled = true; submit.classList.add("is-busy"); submit.setAttribute("aria-busy", "true"); }, 0);
    });

    // Opened by ?confirm=delete (no-script fallback): make it modal.
    if (dialog.hasAttribute("open")) open(); else sync();
})();
