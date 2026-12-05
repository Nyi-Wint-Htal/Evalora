// Question Create/Edit form behaviour. The form works without this script
// (every section is visible and posts); with it, only the selected format's
// section is shown, and correct-answer controls of other formats are
// disabled so that exactly one correct-answer field is submitted.
(() => {
    "use strict";
    const form = document.querySelector("[data-question-editor]");
    if (!form) return;
    const $$ = (sel, ctx = form) => Array.from(ctx.querySelectorAll(sel));
    const labels = {
        MultipleChoice: "Multiple choice", MultipleSelect: "Multiple select", TrueFalse: "True / False",
        FillInTheBlank: "Fill in the blank", Matching: "Matching", SentenceOrdering: "Sentence ordering", ShortAnswer: "Short answer"
    };

    const currentType = () => form.querySelector("[data-question-type-choice]:checked")?.value || "MultipleChoice";

    function applyType() {
        const type = currentType();
        $$("[data-type-section]").forEach(section => {
            section.hidden = !section.dataset.typeSection.split(" ").includes(type);
        });
        $$("[data-type-only]").forEach(el => { el.hidden = el.dataset.typeOnly !== type; });
        $$("[data-correct-for]").forEach(input => { input.disabled = input.dataset.correctFor !== type; });
        updatePreview();
    }

    // ---- Dynamic rows (options, accepted answers, matching pairs, ordering items) ----
    // Option letters match the server: A–Z, then AA, AB…
    const letter = i => { let s = ""; for (let n = i; n >= 0; n = Math.floor(n / 26) - 1) s = String.fromCharCode(65 + n % 26) + s; return s; };

    function reindex(container) {
        $$(".option-row", container).forEach((row, i) => {
            const L = letter(i);
            const text = row.querySelector(".option-text");
            text.name = "Input.OptionTexts[" + i + "]";
            text.id = "Input_OptionTexts_" + i + "_";
            text.placeholder = "Option " + L;
            const label = row.querySelector(".option-label");
            label.htmlFor = text.id;
            label.textContent = "Option " + L;
            row.querySelector(".ev-option-letter").textContent = L;
            // The correct-answer controls post the option's position, so they move with it.
            row.querySelectorAll("[data-correct-for]").forEach(c => { c.value = String(i); });
            row.querySelectorAll(".option-correct-label").forEach(s => { s.textContent = " (option " + L + ")"; });
            row.querySelector(".ev-remove-row")?.setAttribute("aria-label", "Remove option " + L);
        });
        $$(".answer-row", container).forEach((row, i) => {
            const text = row.querySelector(".answer-text");
            text.name = "Input.AcceptedAnswers[" + i + "]";
            text.id = "Input_AcceptedAnswers_" + i + "_";
            text.placeholder = i === 0 ? "Main answer" : "Alternative (optional)";
            const label = row.querySelector(".answer-label");
            label.htmlFor = text.id;
            label.textContent = "Accepted answer " + (i + 1);
            row.querySelector(".ev-remove-row")?.setAttribute("aria-label", "Remove accepted answer " + (i + 1));
        });
        $$(".matching-row", container).forEach((row, i) => {
            const left = row.querySelector(".matching-left");
            const right = row.querySelector(".matching-right");
            left.name = "Input.MatchingLeftItems[" + i + "]";
            right.name = "Input.MatchingRightItems[" + i + "]";
            left.setAttribute("aria-label", "Item " + (i + 1));
            right.setAttribute("aria-label", "Matching answer " + (i + 1));
            row.querySelector(".ev-remove-row")?.setAttribute("aria-label", "Remove pair " + (i + 1));
        });
        $$(".extra-row", container).forEach((row, i) => {
            const item = row.querySelector(".matching-extra");
            item.name = "Input.MatchingExtraItems[" + i + "]";
            item.setAttribute("aria-label", "Extra answer " + (i + 1));
            row.querySelector(".ev-remove-row")?.setAttribute("aria-label", "Remove extra answer " + (i + 1));
        });
        $$(".ordering-row", container).forEach((row, i) => {
            const item = row.querySelector(".ordering-item");
            item.name = "Input.OrderingItems[" + i + "]";
            item.setAttribute("aria-label", "Item in position " + (i + 1));
            row.querySelector(".ev-remove-row")?.setAttribute("aria-label", "Remove item " + (i + 1));
        });
    }

    form.addEventListener("click", e => {
        const add = e.target.closest("[data-add-row]");
        if (add) {
            const container = form.querySelector(add.dataset.addRow);
            // A list that can be empty gives its row markup in a <template>.
            const source = add.dataset.rowTemplate
                ? form.querySelector(add.dataset.rowTemplate)?.content.firstElementChild
                : container?.lastElementChild;
            if (!container || !source) return;
            const row = source.cloneNode(true);
            row.querySelectorAll("input").forEach(i => {
                if (i.type === "radio" || i.type === "checkbox") i.checked = false;
                else i.value = "";
                i.removeAttribute("aria-invalid");
            });
            row.querySelectorAll(".field-validation-error, .ev-error-text").forEach(e => e.remove());
            container.appendChild(row);
            reindex(container);
            row.querySelector("input:not([type=radio]):not([type=checkbox])")?.focus();
            applyType();
            return;
        }
        const remove = e.target.closest(".ev-remove-row");
        if (remove) {
            const row = remove.closest(".option-row, .answer-row, .matching-row, .extra-row, .ordering-row");
            const container = row.parentElement;
            if (container.children.length <= (parseInt(container.dataset.minRows, 10) || 0)) {
                if (window.Evalora?.toast) window.Evalora.toast(container.dataset.minMessage, "warning");
                else alert(container.dataset.minMessage);
                return;
            }
            const next = row.nextElementSibling || row.previousElementSibling;
            row.remove();
            reindex(container);
            next?.querySelector("input:not([type=radio]):not([type=checkbox])")?.focus();
            updatePreview();
        }
    });

    // ---- Live student preview (text only; never marks the correct answer) ----
    const preview = document.getElementById("questionPreview");
    const el = (tag, cls, text) => {
        const n = document.createElement(tag);
        if (cls) n.className = cls;
        if (text != null) n.textContent = text;
        return n;
    };
    const values = sel => $$(sel).map(i => i.value.trim()).filter(Boolean);
    const sorted = list => [...list].sort((a, b) => a.localeCompare(b));

    function updatePreview() {
        if (!preview) return;
        const type = currentType();
        preview.querySelector("[data-preview-type]").textContent = labels[type] || type;
        const text = form.querySelector("[name='Input.Text']")?.value.trim();
        const q = preview.querySelector("[data-preview-text]");
        // Same layout as students see (QuestionTextLayout): paragraphs before the last form the passage.
        const paragraphs = (text || "").replace(/\r\n?/g, "\n").split(/\n\s*\n/).map(p => p.trim()).filter(Boolean);
        const prompt = paragraphs.pop() || "";
        const shared = preview.querySelector("[data-preview-shared]");
        const chosen = form.querySelector("[data-passage-picker]")?.selectedOptions[0];
        if (shared) {
            const has = !!(chosen && chosen.value);
            shared.replaceChildren();
            if (has) {
                if (chosen.dataset.title) shared.append(el("p", "ev-passage-title", chosen.dataset.title));
                (chosen.dataset.text || "").split(/\n\s*\n/).map(p => p.trim()).filter(Boolean)
                    .forEach(p => shared.append(el("p", null, p)));
            }
            shared.hidden = !has;
        }
        const passage = preview.querySelector("[data-preview-passage]");
        if (passage) {
            passage.replaceChildren(...paragraphs.map(p => el("p", null, p)));
            passage.hidden = paragraphs.length === 0;
        }
        q.textContent = prompt || "Your question will appear here.";
        q.classList.toggle("ev-muted", !text);
        q.classList.toggle("is-long", paragraphs.length > 0 || prompt.length > 280 || prompt.includes("\n"));
        const area = preview.querySelector("[data-preview-answers]");
        area.replaceChildren();
        const placeholder = msg => area.append(el("p", "ev-hint", msg));

        if (type === "MultipleChoice" || type === "MultipleSelect" || type === "TrueFalse") {
            const opts = type === "TrueFalse" ? ["True", "False"] : values("[name^='Input.OptionTexts[']");
            if (!opts.length) return placeholder("Answer options will appear here.");
            const wrap = el("div", "ev-options");
            opts.forEach(o => {
                const label = el("label", "ev-option");
                const input = el("input");
                input.type = type === "MultipleSelect" ? "checkbox" : "radio";
                input.name = "previewOnly";
                input.tabIndex = -1;
                label.append(input, el("span", "", o));
                wrap.append(label);
            });
            area.append(wrap);
        } else if (type === "FillInTheBlank") {
            const input = el("input", "ev-input");
            input.placeholder = "Type your answer";
            input.tabIndex = -1;
            input.readOnly = true;
            area.append(input);
        } else if (type === "ShortAnswer") {
            const box = el("textarea", "ev-textarea");
            box.placeholder = "Students write their answer here";
            box.rows = 4;
            box.tabIndex = -1;
            box.readOnly = true;
            box.setAttribute("aria-label", "Student answer (preview)");
            area.append(box);
        } else if (type === "Matching") {
            const left = values(".matching-left");
            const right = values(".matching-right").concat(values(".matching-extra"));
            if (!left.length) return placeholder("Matching pairs will appear here.");
            const wrap = el("div", "ev-match");
            left.forEach(l => {
                const row = el("div", "ev-match-row");
                const sel = el("select", "ev-select");
                sel.tabIndex = -1;
                sel.setAttribute("aria-label", "Answer for " + l);
                sel.append(el("option", "", "Select an answer"));
                sorted(right).forEach(r => sel.append(el("option", "", r)));
                row.append(el("span", "ev-match-left", l), sel);
                wrap.append(row);
            });
            area.append(wrap);
        } else if (type === "SentenceOrdering") {
            const items = values(".ordering-item");
            if (!items.length) return placeholder("Items will appear here, shuffled for each student.");
            const wrap = el("div", "ev-match");
            sorted(items).forEach(it => {
                const row = el("div", "ev-match-row ev-order-row");
                const sel = el("select", "ev-select");
                sel.tabIndex = -1;
                sel.setAttribute("aria-label", "Position of " + it);
                sel.append(el("option", "", "Position"));
                row.append(el("span", "ev-match-left", it), sel);
                wrap.append(row);
            });
            area.append(wrap);
        }
    }

    // Reading passage: the question takes the passage's subject and level.
    const picker = form.querySelector("[data-passage-picker]");
    function applyPassage() {
        if (!picker) return;
        const chosen = picker.selectedOptions[0];
        const on = !!(chosen && chosen.value);
        const subject = form.querySelector("[name='Input.SubjectId']");
        const level = form.querySelector("[name='Input.LevelId']");
        if (on) {
            if (subject) subject.value = chosen.dataset.subject;
            if (level) level.value = chosen.dataset.level;
        }
        [subject, level].forEach(s => { if (s) s.disabled = on; });
        const lock = form.querySelector("[data-passage-lock]");
        if (lock) lock.hidden = !on;
        updatePreview();
    }
    // Disabled selects are not posted; re-enable them on submit (the server uses the passage's anyway).
    form.addEventListener("submit", () => form.querySelectorAll("[name='Input.SubjectId'], [name='Input.LevelId']").forEach(s => s.disabled = false));

    form.addEventListener("change", e => {
        if (e.target.matches("[data-question-type-choice]")) applyType();
        if (e.target.matches("[data-passage-picker]")) applyPassage();
    });
    let frame = 0;
    form.addEventListener("input", () => { cancelAnimationFrame(frame); frame = requestAnimationFrame(updatePreview); });
    applyType();
    applyPassage();
})();
