// 2026-10-02 (v2): Employee Assessments — the question editor (Views/AssessmentQuestions/Editor.cshtml,
// docs/design/assessments/question-types/8-editor-composite.png). A question = stem + parts. This script
// owns the parts: renders them from window.assessmentEditor.parts, edits them in memory, and writes
// them as JSON into the hidden PartsJson field on submit (Save and «معاينة» both post the same form).
// The server re-validates everything. User text is only ever put in the DOM through textContent/value.
(function () {
    var cfg = window.assessmentEditor;
    var form = document.getElementById('as-ed-form');
    if (!cfg || !form) return;
    var t = cfg.t;
    var parts = (cfg.parts || []).map(normalize);
    if (!parts.length) parts.push(newPart('SingleChoice'));

    var list = form.querySelector('[data-parts]');
    var addBtn = form.querySelector('[data-part-add]');
    var mode = detectMode();

    function fmt(s) { var a = arguments; return String(s || '').replace(/\{(\d)\}/g, function (_, i) { return a[+i + 1]; }); }
    function num(v) { var n = parseFloat(String(v).replace(',', '.')); return isNaN(n) ? 0 : n; }
    function pts(n) { return (Math.round(n * 10) / 10).toString(); }
    function el(tag, cls, text) { var e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; }
    function icon(name, cls) { var i = document.createElement('i'); i.setAttribute('data-lucide', name); i.className = cls || 'w-3.5 h-3.5'; return i; }
    function btn(cls, label, iconName, onClick) {
        var b = el('button', cls); b.type = 'button'; b.setAttribute('aria-label', label); b.title = label;
        if (iconName) b.appendChild(icon(iconName)); b.addEventListener('click', onClick); return b;
    }
    function input(cls, value, onInput, attrs) {
        var i = el(attrs && attrs.textarea ? 'textarea' : 'input', cls);
        if (!(attrs && attrs.textarea)) i.type = (attrs && attrs.type) || 'text';
        i.value = value == null ? '' : value;
        Object.keys(attrs || {}).forEach(function (k) { if (k !== 'textarea' && k !== 'type') i.setAttribute(k, attrs[k]); });
        i.addEventListener('input', function () { onInput(i.value); });
        return i;
    }

    function newPart(type) {
        var p = { type: type, prompt: '', promptEn: '', points: 1, isRedLine: false, numericAnswer: null, numericTolerance: 0, unit: '', unitEn: '',
                  modelAnswer: '', modelAnswerEn: '', maxChars: 3000, choicePoints: null, options: [], rubric: [] };
        return retype(p, type);
    }
    function normalize(p) {
        p.options = p.options || []; p.rubric = p.rubric || [];
        if (p.points == null) p.points = 1;
        return p;
    }
    // Make a part's fields fit its type (keeps what still makes sense).
    function retype(p, type) {
        var wasChoice = ['SingleChoice', 'MultipleChoice', 'ChoiceWithJustification'].indexOf(p.type) >= 0;
        p.type = type;
        if (type === 'TrueFalse') {
            var trueOk = p.options.length === 2 && p.options[0].isCorrect;
            p.options = [{ text: t.trueText, isCorrect: trueOk }, { text: t.falseText, isCorrect: !trueOk && p.options.length === 2 && p.options[1].isCorrect }];
            if (!p.options[0].isCorrect && !p.options[1].isCorrect) p.options[0].isCorrect = true;
        } else if (type === 'SingleChoice' || type === 'MultipleChoice' || type === 'ChoiceWithJustification') {
            if (!wasChoice || p.options.length < 2) p.options = [{ text: '', isCorrect: true }, { text: '' }, { text: '' }];
            if (type !== 'MultipleChoice') { var seen = false; p.options.forEach(function (o) { o.isCorrect = !!o.isCorrect && !seen; if (o.isCorrect) seen = true; }); }
            if (type === 'ChoiceWithJustification' && p.choicePoints == null) p.choicePoints = 1;
        } else {
            p.options = [];
        }
        if ((type === 'Written' || type === 'ChoiceWithJustification') && !p.rubric.length)
            p.rubric = [{ text: '', points: type === 'Written' ? p.points : 1 }];
        if (type !== 'Written' && type !== 'ChoiceWithJustification') p.rubric = [];
        syncPoints(p);
        return p;
    }
    function syncPoints(p) {
        if (p.type === 'ChoiceWithJustification')
            p.points = num(p.choicePoints) + p.rubric.reduce(function (s, r) { return s + num(r.points); }, 0);
    }

    function detectMode() {
        if (parts.length && parts.every(function (p) { return p.type === 'TrueFalse'; })) return 'tf';
        if (parts.length === 1) {
            var ty = parts[0].type;
            if (ty === 'SingleChoice' || ty === 'MultipleChoice') return 'choice';
            if (ty === 'Numeric') return 'numeric';
            if (ty === 'Written') return 'written';
        }
        return 'composite';
    }

    function setMode(m) {
        if (m === mode) return;
        if (m !== 'composite' && m !== 'tf' && parts.length > 1) {
            if (!confirm(t.confirmSimple)) return;
            parts = parts.slice(0, 1);
        }
        var target = { choice: 'SingleChoice', tf: 'TrueFalse', numeric: 'Numeric', written: 'Written' }[m];
        if (m === 'tf') parts.forEach(function (p) { retype(p, 'TrueFalse'); });
        else if (target) retype(parts[0], target);
        mode = m;
        render();
    }

    // ------------------------------------------------------------ render
    function render() {
        form.querySelectorAll('[data-mode]').forEach(function (b) {
            var on = b.dataset.mode === mode;
            b.classList.toggle('on', on); b.setAttribute('aria-checked', on ? 'true' : 'false');
        });
        var stemLabel = form.querySelector('[data-stem-label]');
        stemLabel.textContent = mode === 'composite' ? stemLabel.dataset.shared : mode === 'tf' && parts.length > 1 ? stemLabel.dataset.tf : stemLabel.dataset.single;
        var title = form.querySelector('[data-parts-title]');
        title.textContent = mode === 'tf' ? title.dataset.statements : mode === 'composite' ? title.dataset.parts : title.dataset.answer;

        list.innerHTML = '';
        parts.forEach(function (p, i) { list.appendChild(renderPart(p, i)); });

        var canAdd = mode === 'composite' || mode === 'tf';
        addBtn.classList.toggle('hidden', !canAdd || parts.length >= 10);
        form.querySelector('[data-part-add-text]').textContent = mode === 'tf' ? t.addStatement : t.addPart;

        renderSide();
        if (window.lucide) lucide.createIcons();
    }

    function renderPart(p, i) {
        var multi = parts.length > 1;
        var li = el('li', 'as-ed-part' + (p.isRedLine ? ' redline' : ''));

        // ---- header: label, prompt, type, points, move/remove ----
        var head = el('div', 'flex items-start gap-2');
        if (multi) head.appendChild(el('span', 'as-ed-label', cfg.letters[i] || String(i + 1)));
        var promptBox = el('div', 'flex-1 min-w-0 space-y-1');
        var promptPlaceholder = mode === 'tf' ? t.statement : multi ? t.prompt : t.promptOptional;
        promptBox.appendChild(input('as-ed-prompt', p.prompt, function (v) { p.prompt = v; renderSide(); }, { textarea: true, rows: p.type === 'Written' ? 3 : 1, maxlength: 2000, placeholder: promptPlaceholder, 'aria-label': promptPlaceholder }));
        promptBox.appendChild(input('as-ed-prompt-en', p.promptEn, function (v) { p.promptEn = v; }, { maxlength: 2000, dir: 'ltr', placeholder: t.english, 'aria-label': t.english }));
        head.appendChild(promptBox);

        var meta = el('div', 'flex flex-col items-end gap-2 shrink-0');
        if (mode === 'composite') {
            var sel = el('select', 'as-ed-typesel'); sel.setAttribute('aria-label', t.type);
            Object.keys(cfg.types).forEach(function (k) { var o = el('option', null, cfg.types[k]); o.value = k; o.selected = k === p.type; sel.appendChild(o); });
            sel.addEventListener('change', function () { retype(p, sel.value); render(); });
            meta.appendChild(sel);
        }
        var chip = el('label', 'as-ed-points');
        var pin = input('', p.points, function (v) { p.points = num(v); renderSide(); refreshRubricSum(li, p); }, { type: 'number', min: '0.5', max: '100', step: '0.5', 'aria-label': t.points });
        pin.disabled = p.type === 'ChoiceWithJustification';
        chip.appendChild(pin); chip.appendChild(el('span', null, t.points));
        meta.appendChild(chip);
        if (multi) {
            var tools = el('div', 'flex items-center');
            tools.appendChild(btn('as-icon-btn', t.up, 'chevron-up', function () { if (i > 0) { parts.splice(i - 1, 0, parts.splice(i, 1)[0]); render(); } }));
            tools.appendChild(btn('as-icon-btn', t.down, 'chevron-down', function () { if (i < parts.length - 1) { parts.splice(i + 1, 0, parts.splice(i, 1)[0]); render(); } }));
            tools.appendChild(btn('as-icon-btn', t.removePart, 'trash-2', function () { parts.splice(i, 1); render(); }));
            meta.appendChild(tools);
        }
        head.appendChild(meta);
        li.appendChild(head);

        // ---- body by type ----
        var body = el('div', 'mt-3 space-y-3');
        if (p.type === 'TrueFalse') body.appendChild(renderTrueFalse(p));
        if (p.type === 'SingleChoice' || p.type === 'MultipleChoice' || p.type === 'ChoiceWithJustification') body.appendChild(renderOptions(p));
        if (p.type === 'Numeric') body.appendChild(renderNumeric(p));
        if (p.type === 'Written' || p.type === 'ChoiceWithJustification') body.appendChild(renderRubric(p, li));
        li.appendChild(body);
        return li;
    }

    function renderTrueFalse(p) {
        var row = el('div', 'flex items-center gap-2 flex-wrap');
        row.appendChild(el('span', 'text-xs text-[rgb(var(--rgb-text-muted))]', t.tfCorrect));
        [0, 1].forEach(function (k) {
            var b = el('button', 'as-ed-tf' + (p.options[k] && p.options[k].isCorrect ? ' on' : ''), k === 0 ? t.trueText : t.falseText);
            b.type = 'button'; b.setAttribute('aria-pressed', p.options[k] && p.options[k].isCorrect ? 'true' : 'false');
            b.addEventListener('click', function () { p.options[0].isCorrect = k === 0; p.options[1].isCorrect = k === 1; render(); });
            row.appendChild(b);
        });
        return row;
    }

    function renderOptions(p) {
        var box = el('div', 'space-y-2');
        var single = p.type !== 'MultipleChoice';
        p.options.forEach(function (o, j) {
            var row = el('div', 'as-opt' + (o.isCorrect ? ' on' : ''));
            var c = el('button', 'as-circle' + (single ? '' : ' square')); c.type = 'button';
            c.setAttribute('aria-pressed', o.isCorrect ? 'true' : 'false'); c.setAttribute('aria-label', t.markCorrect); c.title = t.markCorrect;
            c.addEventListener('click', function () {
                if (single) p.options.forEach(function (x, k) { x.isCorrect = k === j; });
                else o.isCorrect = !o.isCorrect;
                render();
            });
            row.appendChild(c);
            row.appendChild(el('span', 'as-opt-letter', cfg.letters[j] || String(j + 1)));
            var texts = el('div', 'flex-1 min-w-0 space-y-1');
            texts.appendChild(input('as-opt-input', o.text, function (v) { o.text = v; }, { maxlength: 500, placeholder: t.option, 'aria-label': t.option }));
            texts.appendChild(input('as-opt-input text-[11px] opacity-80', o.textEn, function (v) { o.textEn = v; }, { maxlength: 500, dir: 'ltr', placeholder: t.english, 'aria-label': t.english }));
            row.appendChild(texts);
            row.appendChild(el('span', 'as-opt-ok', t.correct));
            row.appendChild(btn('as-icon-btn', t.remove, 'x', function () { if (p.options.length > 2) { p.options.splice(j, 1); render(); } }));
            box.appendChild(row);
        });
        var foot = el('div', 'flex flex-wrap items-center justify-between gap-2');
        var add = el('button', 'text-sm font-bold text-[rgb(var(--rgb-accent-text))] inline-flex items-center gap-1'); add.type = 'button';
        add.appendChild(icon('plus', 'w-4 h-4')); add.appendChild(document.createTextNode(' ' + t.addOption));
        add.addEventListener('click', function () { if (p.options.length < 8) { p.options.push({ text: '' }); render(); } });
        foot.appendChild(add);
        if (p.type !== 'ChoiceWithJustification') {
            var sw = el('label', 'flex items-center gap-2 text-xs text-[rgb(var(--rgb-text-muted))] cursor-pointer');
            var cb = el('input', 'as-switch'); cb.type = 'checkbox'; cb.checked = p.type === 'MultipleChoice';
            cb.addEventListener('change', function () { retype(p, cb.checked ? 'MultipleChoice' : 'SingleChoice'); render(); });
            sw.appendChild(cb); sw.appendChild(el('span', null, t.multi));
            foot.appendChild(sw);
        } else {
            var cp = el('label', 'as-ed-points');
            cp.appendChild(el('span', null, t.choicePoints));
            cp.appendChild(input('', p.choicePoints, function (v) { p.choicePoints = num(v); syncPoints(p); render(); }, { type: 'number', min: '0.5', max: '100', step: '0.5', 'aria-label': t.choicePoints }));
            foot.appendChild(cp);
        }
        box.appendChild(foot);
        return box;
    }

    function renderNumeric(p) {
        var grid = el('div', 'grid sm:grid-cols-3 gap-2');
        function field(label, value, onInput, attrs) {
            var wrap = el('label', 'block');
            wrap.appendChild(el('span', 'as-label', label));
            wrap.appendChild(input('as-input', value, onInput, attrs));
            return wrap;
        }
        grid.appendChild(field(t.answer, p.numericAnswer, function (v) { p.numericAnswer = v === '' ? null : num(v); }, { type: 'number', step: 'any', dir: 'ltr' }));
        grid.appendChild(field(t.tolerance, p.numericTolerance, function (v) { p.numericTolerance = num(v); }, { type: 'number', step: 'any', min: '0', dir: 'ltr' }));
        var unit = field(t.unit, p.unit, function (v) { p.unit = v; }, { maxlength: 50 });
        unit.appendChild(input('as-input mt-1 text-xs', p.unitEn, function (v) { p.unitEn = v; }, { maxlength: 50, dir: 'ltr', placeholder: t.unitEn, 'aria-label': t.unitEn }));
        grid.appendChild(unit);
        return grid;
    }

    function rubricTotal(p) { return p.rubric.reduce(function (s, r) { return s + num(r.points); }, 0); }
    function refreshRubricSum(li, p) {
        var s = li.querySelector('[data-rubric-sum]'); if (!s) return;
        var total = rubricTotal(p);
        if (p.type === 'ChoiceWithJustification') { s.textContent = fmt(t.rubricSumCwj, pts(total)); s.classList.remove('bad'); }
        else { s.textContent = fmt(t.rubricSum, pts(total), pts(p.points)); s.classList.toggle('bad', Math.abs(total - p.points) > 0.001); }
    }

    function renderRubric(p, li) {
        var box = el('div', 'space-y-2');
        var head = el('div', 'flex items-center justify-between gap-2');
        head.appendChild(el('span', 'text-xs font-bold text-[rgb(var(--rgb-violet))]', p.type === 'ChoiceWithJustification' ? t.justification + ' · ' + t.rubric : t.rubric));
        var sum = el('span', 'as-ed-sum'); sum.dataset.rubricSum = ''; head.appendChild(sum);
        box.appendChild(head);
        p.rubric.forEach(function (r, j) {
            var row = el('div', 'as-ed-rubric');
            var main = el('div', 'flex items-center gap-2');
            main.appendChild(input('as-opt-input flex-1', r.text, function (v) { r.text = v; }, { maxlength: 500, placeholder: t.rubricItem, 'aria-label': t.rubricItem }));
            var rp = input('as-ed-rubric-pts', r.points, function (v) { r.points = num(v); syncPoints(p); refreshRubricSum(li, p); renderSide(); if (p.type === 'ChoiceWithJustification') li.querySelector('.as-ed-points input').value = p.points; },
                { type: 'number', min: '0.5', max: '100', step: '0.5', 'aria-label': t.points, dir: 'ltr' });
            main.appendChild(rp);
            main.appendChild(btn('as-icon-btn', t.remove, 'x', function () { if (p.rubric.length > 1) { p.rubric.splice(j, 1); syncPoints(p); render(); } }));
            row.appendChild(main);
            row.appendChild(input('as-opt-input text-[11px] opacity-80', r.textEn, function (v) { r.textEn = v; }, { maxlength: 500, dir: 'ltr', placeholder: t.english, 'aria-label': t.english }));
            row.appendChild(input('as-ed-rubric-model', r.modelAnswer, function (v) { r.modelAnswer = v; }, { textarea: true, rows: 1, maxlength: 2000, placeholder: t.rubricModel, 'aria-label': t.rubricModel }));
            box.appendChild(row);
        });
        var foot = el('div', 'flex flex-wrap items-center justify-between gap-2');
        var add = el('button', 'text-sm font-bold text-[rgb(var(--rgb-accent-text))] inline-flex items-center gap-1'); add.type = 'button';
        add.appendChild(icon('plus', 'w-4 h-4')); add.appendChild(document.createTextNode(' ' + t.addRubric));
        add.addEventListener('click', function () { if (p.rubric.length < 10) { p.rubric.push({ text: '', points: 1 }); syncPoints(p); render(); } });
        foot.appendChild(add);
        var mc = el('label', 'flex items-center gap-2 text-xs text-[rgb(var(--rgb-text-muted))]');
        mc.appendChild(el('span', null, t.maxChars));
        mc.appendChild(input('as-ed-rubric-pts', p.maxChars, function (v) { p.maxChars = Math.round(num(v)); }, { type: 'number', min: '50', max: '10000', step: '50', dir: 'ltr', 'aria-label': t.maxChars }));
        foot.appendChild(mc);
        box.appendChild(foot);
        setTimeout(function () { refreshRubricSum(li, p); });
        return box;
    }

    // ------------------------------------------------------------ side cards
    function renderSide() {
        parts.forEach(syncPoints);
        var total = parts.reduce(function (s, p) { return s + num(p.points); }, 0);
        document.querySelector('[data-total]').textContent = pts(total);
        document.querySelector('[data-total-formula]').textContent = parts.length > 1
            ? fmt(t.partSum, parts.map(function (p) { return pts(num(p.points)); }).join(' + '))
            : '';

        var rl = document.querySelector('[data-redline-list]'); rl.innerHTML = '';
        parts.forEach(function (p, i) {
            var item = el('li');
            var lab = el('label', 'flex items-center gap-3 cursor-pointer');
            var cb = el('input', 'as-switch danger'); cb.type = 'checkbox'; cb.checked = !!p.isRedLine;
            cb.addEventListener('change', function () { p.isRedLine = cb.checked; render(); });
            lab.appendChild(cb);
            lab.appendChild(el('span', 'text-xs leading-relaxed text-[rgb(var(--rgb-text-secondary))]',
                parts.length > 1 ? fmt(t.redLinePart, cfg.letters[i] || i + 1) : t.redLineSingle));
            item.appendChild(lab);
            rl.appendChild(item);
        });
        document.querySelector('[data-redline-card]').classList.toggle('on', parts.some(function (p) { return p.isRedLine; }));

        var ml = document.querySelector('[data-model-list]'); ml.innerHTML = '';
        var manual = parts.filter(function (p) { return p.type === 'Written' || p.type === 'ChoiceWithJustification'; });
        if (!manual.length) { ml.appendChild(el('p', 'text-xs text-[rgb(var(--rgb-text-faint))]', t.noModel)); return; }
        parts.forEach(function (p, i) {
            if (p.type !== 'Written' && p.type !== 'ChoiceWithJustification') return;
            var wrap = el('label', 'block');
            wrap.appendChild(el('span', 'as-label', parts.length > 1 ? fmt(t.modelAnswer, cfg.letters[i] || i + 1) : t.modelAnswerSingle));
            wrap.appendChild(input('as-input text-sm', p.modelAnswer, function (v) { p.modelAnswer = v; }, { textarea: true, rows: 3, maxlength: 4000 }));
            wrap.appendChild(input('as-input mt-1 text-xs', p.modelAnswerEn, function (v) { p.modelAnswerEn = v; }, { maxlength: 4000, dir: 'ltr', placeholder: t.english }));
            ml.appendChild(wrap);
        });
    }

    // ------------------------------------------------------------ events
    form.querySelectorAll('[data-mode]').forEach(function (b) { b.addEventListener('click', function () { setMode(b.dataset.mode); }); });
    addBtn.addEventListener('click', function () {
        parts.push(newPart(mode === 'tf' ? 'TrueFalse' : 'Written'));
        render();
        var last = list.lastElementChild; if (last) { var f = last.querySelector('textarea, input'); if (f) f.focus(); }
    });

    // image tile → reveal the uploader
    var imgBlock = form.querySelector('[data-image-block]');
    form.querySelector('[data-image-tile]').addEventListener('click', function () {
        imgBlock.classList.remove('hidden');
        this.setAttribute('aria-pressed', 'true'); this.classList.add('on');
        imgBlock.scrollIntoView({ behavior: 'smooth', block: 'center' });
    });
    if (!imgBlock.classList.contains('hidden')) form.querySelector('[data-image-tile]').classList.add('on');
    var img = form.querySelector('[data-image-input]');
    img.addEventListener('change', function () {
        var f = img.files && img.files[0], pv = form.querySelector('[data-image-preview]');
        form.querySelector('[data-image-label]').textContent = f ? f.name : '';
        if (f) { pv.src = URL.createObjectURL(f); pv.classList.remove('hidden'); } else { pv.classList.add('hidden'); }
    });
    var drop = form.querySelector('.as-drop');
    ['dragover', 'dragenter'].forEach(function (ev) { drop.addEventListener(ev, function (e) { e.preventDefault(); drop.classList.add('over'); }); });
    ['dragleave', 'drop'].forEach(function (ev) { drop.addEventListener(ev, function () { drop.classList.remove('over'); }); });
    drop.addEventListener('drop', function (e) {
        e.preventDefault();
        if (e.dataTransfer.files.length) { img.files = e.dataTransfer.files; img.dispatchEvent(new Event('change')); }
    });

    form.addEventListener('submit', function () {
        parts.forEach(syncPoints);
        form.querySelector('[data-parts-json]').value = JSON.stringify(parts);
    });

    render();
})();
