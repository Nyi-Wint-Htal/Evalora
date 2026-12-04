// Assessment-taking page.
//
// The page is one <form> holding every question. Without JavaScript all
// questions are shown in order and the form posts normally. This script:
//   * keeps the hidden Answers[id] JSON fields in sync with the inputs,
//   * autosaves (debounced on change, every 15 s, with retry/backoff),
//   * restores autosaved answers after a reload or resume,
//   * runs the countdown against the server deadline and submits
//     automatically, without asking, when time runs out,
//   * shows one question at a time with a navigator and a review step,
//   * asks for confirmation (in-page dialog) before a manual submission,
//   * prevents a second submission once one has been sent.
// The answer-key never reaches the browser; nothing here grades answers.
(function () {
    "use strict";

    const form = document.getElementById("assessmentForm");
    if (!form) return;

    const button = document.getElementById("submitButton");
    const submitLabel = button.querySelector("[data-submit-label]") || button;
    const autoSubmitFlag = document.getElementById("autoSubmitFlag");
    const timer = document.getElementById("assessmentTimer");
    const timerDisplay = document.getElementById("timerDisplay");
    const saveProgressUrl = form.dataset.saveUrl;
    const saveStatus = document.getElementById("saveStatus");
    const saveStatusText = saveStatus ? saveStatus.querySelector(".ev-save-text") : null;
    const saveAlert = document.getElementById("saveAlert");
    const saveAlertText = document.getElementById("saveAlertText");
    const announcer = document.getElementById("examAnnouncer");
    const confirmDialog = document.getElementById("exam-confirm");
    const confirmMessage = document.getElementById("exam-confirm-message");

    const cards = Array.from(form.querySelectorAll("[data-question-id]"));
    const reviewStep = document.getElementById("exam-review");

    let isAutoSubmitting = false;
    let saveInProgress = false;
    let pendingSave = Promise.resolve();
    let submitConfirmed = false;

    const announce = message => {
        if (!announcer) return;
        announcer.textContent = "";
        window.setTimeout(() => { announcer.textContent = message; }, 50);
    };
    const toast = (message, kind) => {
        if (window.Evalora && typeof window.Evalora.toast === "function") window.Evalora.toast(message, kind);
    };

    // ------------------------------------------------------------------
    // Answers: restore from the server's autosave, and serialise to JSON.
    // ------------------------------------------------------------------
    function restoreAnswers() {
        for (const card of cards) {
            const type = card.dataset.questionType;
            const hidden = card.querySelector(".answer-json");
            if (!hidden || !hidden.value) continue;

            try {
                const answer = JSON.parse(hidden.value);
                if (type === "MultipleChoice" || type === "TrueFalse") {
                    const selected = card.querySelectorAll(".single-answer");
                    selected.forEach(input => input.checked = input.value === answer);
                } else if (type === "MultipleSelect" && Array.isArray(answer)) {
                    const selected = new Set(answer);
                    card.querySelectorAll(".multi-answer").forEach(input => {
                        input.checked = selected.has(input.value);
                    });
                } else if (type === "FillInTheBlank" && typeof answer === "string") {
                    const input = card.querySelector(".single-text-answer");
                    if (input) input.value = answer;
                } else if (type === "Matching" && answer && answer.pairs) {
                    card.querySelectorAll(".matching-row").forEach(row => {
                        const select = row.querySelector(".matching-answer");
                        if (select) select.value = answer.pairs[row.dataset.left] ?? "";
                    });
                } else if (type === "SentenceOrdering" && Array.isArray(answer)) {
                    const ordered = new Map(answer.map((item, index) => [item, index + 1]));
                    card.querySelectorAll(".ordering-row").forEach(row => {
                        const select = row.querySelector(".ordering-position");
                        if (select) select.value = ordered.get(row.dataset.item) ?? "";
                    });
                }
            } catch (_) {
                // Ignore a malformed saved answer and allow the student to answer again.
            }
        }
    }

    function syncAnswers() {
        for (const card of cards) {
            const type = card.dataset.questionType;
            const hidden = card.querySelector(".answer-json");
            let answer;

            switch (type) {
                case "MultipleChoice":
                case "TrueFalse": {
                    const selected = card.querySelector(".single-answer:checked");
                    answer = selected ? selected.value : "";
                    break;
                }
                case "MultipleSelect":
                    answer = Array.from(card.querySelectorAll(".multi-answer:checked"))
                        .map(input => input.value);
                    break;
                case "FillInTheBlank":
                    answer = card.querySelector(".single-text-answer")?.value ?? "";
                    break;
                case "Matching": {
                    const pairs = {};
                    for (const row of card.querySelectorAll(".matching-row")) {
                        const right = row.querySelector(".matching-answer").value;
                        if (right !== "") pairs[row.dataset.left] = right;
                    }
                    answer = { pairs };
                    break;
                }
                case "SentenceOrdering": {
                    const rows = Array.from(card.querySelectorAll(".ordering-row"));
                    const positions = rows.map(row => ({
                        item: row.dataset.item,
                        position: Number(row.querySelector(".ordering-position").value)
                    }));
                    const selectedPositions = positions
                        .filter(x => Number.isInteger(x.position) && x.position > 0)
                        .map(x => x.position);
                    const complete = positions.every(x => x.position > 0) &&
                        new Set(selectedPositions).size === positions.length;
                    answer = complete
                        ? positions.sort((a, b) => a.position - b.position).map(x => x.item)
                        : [];
                    break;
                }
                default:
                    answer = "";
            }
            hidden.value = JSON.stringify(answer);
        }
    }

    // How complete a question's answer is: "done", "partial" or "empty".
    // Presentation only; the server decides what is correct.
    function answerState(card) {
        switch (card.dataset.questionType) {
            case "MultipleChoice":
            case "TrueFalse":
                return card.querySelector(".single-answer:checked") ? "done" : "empty";
            case "MultipleSelect":
                return card.querySelector(".multi-answer:checked") ? "done" : "empty";
            case "FillInTheBlank":
                return (card.querySelector(".single-text-answer")?.value || "").trim() ? "done" : "empty";
            case "Matching": {
                const selects = Array.from(card.querySelectorAll(".matching-answer"));
                const filled = selects.filter(s => s.value !== "").length;
                return filled === 0 ? "empty" : filled === selects.length ? "done" : "partial";
            }
            case "SentenceOrdering": {
                const values = Array.from(card.querySelectorAll(".ordering-position")).map(s => s.value).filter(Boolean);
                const count = card.querySelectorAll(".ordering-position").length;
                if (values.length === 0) return "empty";
                return values.length === count && new Set(values).size === count ? "done" : "partial";
            }
            default:
                return "empty";
        }
    }

    // ------------------------------------------------------------------
    // Autosave status (header indicator + explanatory alert).
    // ------------------------------------------------------------------
    // kind: undefined (saved), "saving", "alert-warning", "alert-danger".
    function showSaveStatus(message, kind) {
        if (!saveStatus) return;
        const state = kind === "alert-danger" ? "error"
            : kind === "alert-warning" ? "warning"
            : kind === "saving" ? "saving" : "saved";
        saveStatus.dataset.state = state;
        saveStatus.title = message;
        if (saveStatusText) {
            saveStatusText.textContent = state === "saved" ? "Saved " + new Date().toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
                : state === "saving" ? "Saving…"
                : state === "warning" ? "Not saved yet"
                : "Can't save";
        }
        if (saveAlert && saveAlertText) {
            const show = state === "warning" || state === "error";
            saveAlert.hidden = !show;
            if (show) {
                saveAlertText.textContent = message;
                saveAlert.classList.toggle("ev-alert-error", state === "error");
                saveAlert.classList.toggle("ev-alert-warning", state === "warning");
            }
        }
    }

    const sleep = ms => new Promise(resolve => window.setTimeout(resolve, ms));
    let autosaveStopped = false;

    // Autosave runs for every assessment (timed and untimed) so
    // answers survive a closed tab or a server restart.
    async function saveProgress() {
        if (!saveProgressUrl || autosaveStopped || saveInProgress || isAutoSubmitting || button.disabled) return;
        if (timer && Date.now() >= Date.parse(timer.dataset.deadline)) return;

        syncAnswers();
        saveInProgress = true;
        if (saveStatus && saveStatus.dataset.state !== "warning") showSaveStatus("Saving your answers…", "saving");
        pendingSave = (async function () {
            try {
                // Retry with backoff: the server may be waking up
                // (cold start) or the connection may drop briefly.
                for (let attempt = 0; attempt < 4; attempt++) {
                    let response;
                    try {
                        response = await fetch(saveProgressUrl, {
                            method: "POST",
                            body: new FormData(form),
                            credentials: "same-origin",
                            headers: { "X-Requested-With": "XMLHttpRequest" }
                        });
                    } catch (_) {
                        response = null;
                    }

                    if (response && response.ok) {
                        showSaveStatus("All answers saved at " + new Date().toLocaleTimeString() + ".");
                        return;
                    }
                    if (response && response.status === 409) {
                        autosaveStopped = true;
                        if (timer) submitAutomatically();
                        return;
                    }
                    if (response && (response.status === 403 || response.status === 404)) {
                        autosaveStopped = true;
                        showSaveStatus(
                            "This attempt is no longer open in this browser. Your answers can't be saved here. " +
                            "Reload the page for instructions.", "alert-danger");
                        return;
                    }

                    showSaveStatus("Connection problem — retrying to save your answers…", "alert-warning");
                    await sleep(2000 * Math.pow(2, attempt));
                }
                showSaveStatus(
                    "Your latest answers could not be saved yet. Keep this page open; " +
                    "they will be sent again shortly and when you submit.", "alert-warning");
            } finally {
                saveInProgress = false;
            }
        })();
        await pendingSave;
    }

    // Restore the most recently autosaved answers after a refresh/resume.
    restoreAnswers();

    function scheduleSave() {
        // Save shortly after the student changes an answer.
        window.clearTimeout(form._answerSaveTimer);
        form._answerSaveTimer = window.setTimeout(saveProgress, 1200);
    }
    form.addEventListener("input", scheduleSave);
    form.addEventListener("change", scheduleSave);

    // ------------------------------------------------------------------
    // Submission.
    // ------------------------------------------------------------------
    function closeOverlays() {
        if (confirmDialog && confirmDialog.open) confirmDialog.close("auto");
        setSheet(false);
    }

    function submitAutomatically() {
        if (isAutoSubmitting) return;
        isAutoSubmitting = true;
        autoSubmitFlag.value = "true";
        closeOverlays();
        if (timer) timer.dataset.state = "expired";
        announce("Time is up. Submitting your answers automatically.");
        if (saveStatusText) saveStatusText.textContent = "Submitting…";
        (async function () {
            await pendingSave;
            syncAnswers();
            form.requestSubmit();
        })();
    }

    function unansweredNumbers() {
        return cards
            .map((card, i) => ({ n: i + 1, state: answerState(card) }))
            .filter(x => x.state !== "done");
    }

    function openConfirm() {
        const missing = unansweredNumbers();
        const text = missing.length === 0
            ? "You have answered every question. You won't be able to change your answers after submitting."
            : (missing.length === 1 ? "Question " + missing[0].n + " is" : "Questions " + missing.map(x => x.n).join(", ") + " are") +
              " not fully answered. You won't be able to change your answers after submitting.";

        if (!confirmDialog || typeof confirmDialog.showModal !== "function") {
            // Very old browsers: fall back to the native confirmation.
            if (window.confirm(text + "\n\nSubmit now?")) {
                submitConfirmed = true;
                form.requestSubmit(button);
            }
            return;
        }
        confirmMessage.textContent = text;
        confirmDialog.returnValue = "";
        confirmDialog.showModal();
        document.getElementById("exam-confirm-cancel")?.focus();
    }

    if (confirmDialog) {
        confirmDialog.addEventListener("close", () => {
            if (confirmDialog.returnValue === "submit" && !isAutoSubmitting) {
                submitConfirmed = true;
                form.requestSubmit(button);
            } else if (!isAutoSubmitting) {
                button.focus();
            }
        });
    }

    form.addEventListener("submit", function (event) {
        syncAnswers();

        if (button.disabled) {
            event.preventDefault();
            return;
        }

        if (!isAutoSubmitting && !submitConfirmed) {
            event.preventDefault();
            openConfirm();
            return;
        }

        button.disabled = true;
        button.setAttribute("aria-busy", "true");
        submitLabel.textContent = isAutoSubmitting ? "Time expired — submitting…" : "Submitting…";
        window.clearTimeout(form._answerSaveTimer);
    });

    // Enter in a typed answer moves on instead of submitting the form.
    form.addEventListener("keydown", event => {
        if (event.key === "Enter" && event.target.matches(".single-text-answer")) {
            event.preventDefault();
            go(current + 1);
        }
    });

    // ------------------------------------------------------------------
    // Timer (counts down to the server-side deadline).
    // ------------------------------------------------------------------
    if (timer && timerDisplay) {
        const deadline = Date.parse(timer.dataset.deadline);
        let warnedFive = false;
        let warnedOne = false;

        function updateTimer() {
            const remainingMs = Math.max(0, deadline - Date.now());
            const totalSeconds = Math.ceil(remainingMs / 1000);
            const hours = Math.floor(totalSeconds / 3600);
            const minutes = Math.floor((totalSeconds % 3600) / 60);
            const seconds = totalSeconds % 60;

            timerDisplay.textContent =
                (hours > 0 ? String(hours).padStart(2, "0") + ":" : "") +
                String(minutes).padStart(2, "0") + ":" +
                String(seconds).padStart(2, "0");
            timerDisplay.setAttribute("aria-label",
                (hours ? hours + " hours " : "") + minutes + " minutes " + seconds + " seconds remaining");

            if (totalSeconds <= 300 && totalSeconds > 60 && !warnedFive) {
                warnedFive = true;
                timer.dataset.state = "warning";
                announce("5 minutes or less remaining. Your answers are being saved.");
                toast("5 minutes left. Your answers are being saved.", "warning");
            }

            if (totalSeconds <= 60 && totalSeconds > 0 && !warnedOne) {
                warnedOne = true;
                timer.dataset.state = "danger";
                announce("1 minute or less remaining. Please finish your answer.");
                toast("1 minute left. Your answers will be submitted automatically.", "error");
            }

            if (remainingMs <= 0 && !isAutoSubmitting) {
                // Let an in-flight autosave finish before the final
                // submission to avoid racing two writes to the same answers.
                submitAutomatically();
            }
        }

        updateTimer();
        window.setInterval(updateTimer, 1000);
    }

    // Periodic autosave while the page is open (also for untimed tests).
    window.setInterval(saveProgress, 15000);

    // ------------------------------------------------------------------
    // One question per screen, navigator and review step.
    // ------------------------------------------------------------------
    const steps = cards.concat(reviewStep ? [reviewStep] : []);
    const bar = form.querySelector(".ev-exam-bar");
    const nav = document.getElementById("exam-navigator");
    const prevBtn = form.querySelector("[data-exam-prev]");
    const nextBtn = form.querySelector("[data-exam-next]");
    const nextLabel = form.querySelector("[data-exam-next-label]");
    const positionLabel = form.querySelector("[data-exam-position]");
    const sheetBtn = form.querySelector("[data-exam-sheet]");
    const scrim = document.querySelector(".ev-exam-scrim");
    const gotoButtons = Array.from(form.querySelectorAll(".ev-qbtn"));
    const answeredLabel = form.querySelector("[data-exam-answered]");
    const progressBar = form.querySelector("[data-exam-progress]");
    const reviewList = form.querySelector("[data-review-list]");
    const reviewSummary = form.querySelector("[data-review-summary]");
    const journey = form.querySelector("[data-exam-journey]");
    const journeyText = journey?.querySelector("[data-quest-text]");
    const storageKey = "evalora.exam." + (form.dataset.attempt || "") + ".step";
    const stateText = { done: ", answered", partial: ", partly answered", empty: ", not answered" };
    const total = cards.length;
    let current = 0;

    if (total === 0) return;

    form.classList.add("is-paged");
    if (bar) bar.hidden = false;
    if (nav) nav.hidden = false;
    if (journey) journey.hidden = false;

    function refreshStatus() {
        let answered = 0;
        cards.forEach((card, i) => {
            const state = answerState(card);
            if (state === "done") answered++;
            const btn = gotoButtons[i];
            if (btn) {
                btn.dataset.state = state;
                const sr = btn.querySelector("[data-exam-state-text]");
                if (sr) sr.textContent = stateText[state];
            }
            const warning = card.querySelector("[data-order-warning]");
            if (warning) {
                const values = Array.from(card.querySelectorAll(".ordering-position")).map(s => s.value).filter(Boolean);
                warning.hidden = new Set(values).size === values.length;
            }
        });
        if (answeredLabel) answeredLabel.textContent = String(answered);
        if (progressBar) progressBar.style.width = Math.round(answered / total * 100) + "%";
        if (journey) {
            // Purely visual progress: counts answered questions, never correctness.
            const pct = Math.round(answered / total * 100);
            journey.style.setProperty("--answered", pct + "%");
            journey.querySelectorAll("[data-at]").forEach(stone =>
                stone.classList.toggle("is-reached", pct >= parseInt(stone.dataset.at, 10)));
            if (journeyText) {
                journeyText.textContent = answered === 0 ? "Let's go! " + total + " questions ahead"
                    : answered === total ? "All " + total + " answered. Great work!"
                    : pct >= 50 ? answered + " of " + total + " answered. Over halfway!"
                    : answered + " of " + total + " answered. Keep going!";
            }
        }
        return answered;
    }

    function renderReview() {
        if (!reviewList) return;
        const missing = unansweredNumbers();
        reviewList.replaceChildren();
        reviewList.hidden = missing.length === 0;
        if (reviewSummary) {
            reviewSummary.textContent = missing.length === 0
                ? "You've answered all " + total + " questions. Check your answers, then submit."
                : "You've answered " + (total - missing.length) + " of " + total + " questions. You can still go back to:";
        }
        missing.forEach(m => {
            const li = document.createElement("li");
            const b = document.createElement("button");
            b.type = "button";
            b.className = "ev-review-jump";
            b.dataset.examGoto = String(m.n - 1);
            b.textContent = "Question " + m.n + (m.state === "partial" ? " · partly answered" : "");
            b.setAttribute("aria-label", "Question " + m.n + (m.state === "partial" ? ", partly answered" : ", not answered"));
            li.append(b);
            reviewList.append(li);
        });
    }

    function go(index, focus = true) {
        const last = steps.length - 1;
        index = Math.max(0, Math.min(last, index));
        current = index;
        steps.forEach((step, i) => { step.hidden = i !== index; });
        const onReview = steps[index] === reviewStep;

        gotoButtons.forEach((btn, i) => {
            const isCurrent = i === index;
            btn.classList.toggle("is-current", isCurrent);
            if (isCurrent) btn.setAttribute("aria-current", "step"); else btn.removeAttribute("aria-current");
        });
        if (prevBtn) prevBtn.disabled = index === 0;
        if (nextBtn) {
            nextBtn.hidden = onReview;
            if (nextLabel) nextLabel.textContent = index === last - 1 ? "Review" : "Next";
        }
        if (positionLabel) positionLabel.textContent = onReview ? "Review" : (index + 1) + " / " + total;
        if (journey) journey.style.setProperty("--position", (onReview ? 100 : Math.round(index / Math.max(1, total - 1) * 100)) + "%");
        if (onReview) renderReview();
        try { sessionStorage.setItem(storageKey, String(index)); } catch (_) { /* private mode */ }

        if (focus) {
            const heading = steps[index].querySelector("h2[tabindex]");
            if (heading) heading.focus({ preventScroll: true });
            const top = form.getBoundingClientRect().top + window.scrollY - 88;
            if (window.scrollY > top) window.scrollTo({ top: Math.max(0, top), behavior: "auto" });
            announce(onReview ? "Review and submit" : "Question " + (index + 1) + " of " + total);
        }
    }

    // Small screens: the navigator is a bottom sheet.
    function setSheet(open) {
        if (!nav || !sheetBtn) return;
        nav.classList.toggle("is-open", open);
        sheetBtn.setAttribute("aria-expanded", String(open));
        if (scrim) scrim.hidden = !open;
        document.body.classList.toggle("ev-sheet-open", open);
        if (open) nav.querySelector(".ev-qbtn.is-current, .ev-qbtn")?.focus();
    }

    document.addEventListener("click", event => {
        const target = event.target.closest("[data-exam-goto], [data-exam-prev], [data-exam-next], [data-exam-sheet], [data-exam-sheet-close]");
        if (!target || isAutoSubmitting) return;
        if (target.matches("[data-exam-prev]")) go(current - 1);
        else if (target.matches("[data-exam-next]")) go(current + 1);
        else if (target.matches("[data-exam-sheet]")) setSheet(!nav.classList.contains("is-open"));
        else if (target.matches("[data-exam-sheet-close]")) { setSheet(false); sheetBtn?.focus(); }
        else {
            const value = target.dataset.examGoto;
            setSheet(false);
            go(value === "review" ? steps.length - 1 : parseInt(value, 10));
        }
    });

    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && nav && nav.classList.contains("is-open")) {
            setSheet(false);
            sheetBtn?.focus();
        }
    });

    form.addEventListener("input", refreshStatus);
    form.addEventListener("change", refreshStatus);

    refreshStatus();
    let start = 0;
    try { start = parseInt(sessionStorage.getItem(storageKey) || "0", 10) || 0; } catch (_) { /* private mode */ }
    go(start, false);
})();
