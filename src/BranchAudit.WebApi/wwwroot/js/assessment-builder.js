// 2026-10-02 (v2): Employee Assessments — the exam builder (Views/Assessments/Builder.cshtml).
// Sections (fixed picks with search + drag/up-down, random rules = count × category × points value),
// result bands, the summary card (questions, total points per section and overall, pass mark as
// "X of N", category mix bar, skill-type composition) and the live warnings (bands not covering 0–100,
// pass mark vs bands). On submit the whole structure goes to StructureJson; the server validates it
// again. The picker data has no answers. When locked (attempts exist) everything here is read-only.
(function () {
    var cfg = window.assessmentBuilder;
    var form = document.getElementById('as-builder');
    if (!cfg || !form) return;
    var t = cfg.t, locked = cfg.locked;
    var state = cfg.structure || { sections: [], bands: [] };
    state.sections = (state.sections || []).map(function (s) { s.fixedQuestionIds = s.fixedQuestionIds || []; s.rules = s.rules || []; return s; });
    state.bands = state.bands || [];
    var byId = {}; cfg.bank.forEach(function (q) { byId[q.id] = q; });
    var catById = {}; cfg.cats.forEach(function (c) { catById[c.id] = c; });
    var tones = ['--rgb-accent', '--rgb-info', '--rgb-danger', '--rgb-warning', '--rgb-violet', '--rgb-gold', '--rgb-text-faint'];
    var openSearch = {}; // section index → search panel open
    var dragSrc = null;

    function fmt(s) { var a = arguments; return String(s || '').replace(/\{(\d)\}/g, function (_, i) { return a[+i + 1]; }); }
    function num(v) { var n = parseFloat(String(v).replace(',', '.')); return isNaN(n) ? 0 : n; }
    function pts(n) { return (Math.round(n * 10) / 10).toString(); }
    function key(p) { return pts(num(p)); }
    function el(tag, cls, text) { var e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; }
    function icon(name, cls) { var i = document.createElement('i'); i.setAttribute('data-lucide', name); i.className = cls || 'w-3.5 h-3.5'; return i; }
    function iconBtn(label, iconName, onClick) {
        var b = el('button', 'as-icon-btn'); b.type = 'button'; b.setAttribute('aria-label', label); b.title = label;
        b.appendChild(icon(iconName)); b.addEventListener('click', onClick); b.disabled = locked; return b;
    }
    function field(cls, value, onChange, attrs) {
        var i = el('input', cls); i.type = (attrs && attrs.type) || 'text'; i.value = value == null ? '' : value; i.disabled = locked;
        Object.keys(attrs || {}).forEach(function (k) { if (k !== 'type') i.setAttribute(k, attrs[k]); });
        i.addEventListener('input', function () { onChange(i.value); });
        return i;
    }
    function refreshIcons() { if (window.lucide) lucide.createIcons(); }

    // ------------------------------------------------------------ maths
    function available(catId, points) { var c = catById[catId]; return c && c.available ? (c.available[key(points)] || 0) : 0; }
    function sectionMax(s) {
        var m = 0;
        s.fixedQuestionIds.forEach(function (id) { var q = byId[id]; if (q && q.active) m += num(q.points); });
        s.rules.forEach(function (r) { m += Math.max(0, r.count) * num(r.questionPoints); });
        return m;
    }
    function sectionCount(s) {
        return s.fixedQuestionIds.filter(function (id) { return byId[id] && byId[id].active; }).length
            + s.rules.reduce(function (n, r) { return n + Math.max(0, r.count); }, 0);
    }
    function usedIds() { var u = {}; state.sections.forEach(function (s, i) { s.fixedQuestionIds.forEach(function (id) { u[id] = i; }); }); return u; }

    // ------------------------------------------------------------ sections
    var sectionsEl = form.querySelector('[data-sections]');
    function renderSections() {
        sectionsEl.innerHTML = '';
        state.sections.forEach(function (s, i) { sectionsEl.appendChild(renderSection(s, i)); });
        refreshIcons(); summary();
    }

    function renderSection(s, i) {
        var li = el('li', 'as-sec');
        var head = el('div', 'flex flex-wrap items-start gap-3');
        head.appendChild(el('span', 'as-sec-num', String(i + 1)));
        var names = el('div', 'flex-1 min-w-[180px] space-y-1');
        names.appendChild(field('as-sec-name', s.name, function (v) { s.name = v; summary(); }, { maxlength: 200, placeholder: t.sectionName, 'aria-label': t.sectionName }));
        names.appendChild(field('as-opt-input text-[11px] opacity-80', s.nameEn, function (v) { s.nameEn = v; }, { maxlength: 200, dir: 'ltr', placeholder: t.sectionNameEn, 'aria-label': t.sectionNameEn }));
        head.appendChild(names);
        var min = el('label', 'as-sec-min');
        min.appendChild(el('span', null, t.minPercent));
        min.appendChild(field('', s.passPercent, function (v) { s.passPercent = v === '' ? null : Math.round(num(v)); }, { type: 'number', min: '1', max: '100', placeholder: t.minHint, dir: 'ltr' }));
        head.appendChild(min);
        var maxChip = el('span', 'as-sec-max', fmt(t.sectionMax, pts(sectionMax(s)))); maxChip.dataset.secMax = i;
        head.appendChild(maxChip);
        if (!locked) {
            var tools = el('div', 'flex items-center');
            tools.appendChild(iconBtn(t.up, 'chevron-up', function () { if (i > 0) { state.sections.splice(i - 1, 0, state.sections.splice(i, 1)[0]); renderSections(); } }));
            tools.appendChild(iconBtn(t.down, 'chevron-down', function () { if (i < state.sections.length - 1) { state.sections.splice(i + 1, 0, state.sections.splice(i, 1)[0]); renderSections(); } }));
            tools.appendChild(iconBtn(t.removeSection, 'trash-2', function () { state.sections.splice(i, 1); renderSections(); }));
            head.appendChild(tools);
        }
        li.appendChild(head);

        // ---- fixed picks ----
        var fixedList = el('ol', 'space-y-2 mt-3');
        s.fixedQuestionIds.forEach(function (id, j) {
            var q = byId[id]; if (!q) return;
            var row = el('li', 'as-pick' + (q.active ? '' : ' opacity-60'));
            row.draggable = !locked; row.dataset.id = id;
            var grip = el('span', 'as-pick-grip'); grip.appendChild(icon('grip-vertical')); row.appendChild(grip);
            row.appendChild(el('span', 'as-pick-num', String(j + 1)));
            var body = el('div', 'flex-1 min-w-0');
            var meta = el('div', 'flex flex-wrap items-center gap-2 text-[11px] text-[rgb(var(--rgb-text-faint))]');
            var ref = el('span', 'font-bold text-[rgb(var(--rgb-accent-text))]', q.reference); ref.dir = 'ltr'; meta.appendChild(ref);
            meta.appendChild(el('span', null, q.category + ' · ' + q.kind));
            if (q.redLine) meta.appendChild(el('span', 'text-[rgb(var(--rgb-danger-text))] font-bold', '● ' + t.redLine));
            if (!q.active) meta.appendChild(el('span', 'text-[rgb(var(--rgb-danger-text))]', t.inactive));
            body.appendChild(meta);
            body.appendChild(el('div', 'text-sm font-semibold text-[rgb(var(--rgb-text-heading))] break-words line-clamp-2', q.text));
            row.appendChild(body);
            var p = el('span', 'as-sec-pts', pts(num(q.points))); p.dir = 'ltr'; row.appendChild(p);
            if (!locked) {
                row.appendChild(iconBtn(t.up, 'chevron-up', function () { if (j > 0) { s.fixedQuestionIds.splice(j - 1, 0, s.fixedQuestionIds.splice(j, 1)[0]); renderSections(); } }));
                row.appendChild(iconBtn(t.down, 'chevron-down', function () { if (j < s.fixedQuestionIds.length - 1) { s.fixedQuestionIds.splice(j + 1, 0, s.fixedQuestionIds.splice(j, 1)[0]); renderSections(); } }));
                row.appendChild(iconBtn(t.remove, 'x', function () { s.fixedQuestionIds.splice(j, 1); renderSections(); }));
            }
            fixedList.appendChild(row);
        });
        // drag to reorder inside the section
        fixedList.addEventListener('dragstart', function (e) { dragSrc = e.target.closest('li'); if (dragSrc) dragSrc.classList.add('dragging'); });
        fixedList.addEventListener('dragend', function () { if (dragSrc) dragSrc.classList.remove('dragging'); dragSrc = null; });
        fixedList.addEventListener('dragover', function (e) {
            if (!dragSrc || dragSrc.parentElement !== fixedList) return; e.preventDefault();
            var over = e.target.closest('li'); if (!over || over === dragSrc) return;
            var r = over.getBoundingClientRect();
            fixedList.insertBefore(dragSrc, (e.clientY - r.top) > r.height / 2 ? over.nextSibling : over);
        });
        fixedList.addEventListener('drop', function (e) {
            if (!dragSrc) return; e.preventDefault();
            s.fixedQuestionIds = Array.prototype.map.call(fixedList.children, function (x) { return +x.dataset.id; });
            renderSections();
        });
        li.appendChild(fixedList);

        // ---- random rules ----
        var rules = el('ol', 'space-y-2 mt-2');
        s.rules.forEach(function (r, j) {
            var row = el('li', 'as-rule flex-wrap');
            var count = field('as-rule-count', r.count, function (v) { r.count = Math.round(num(v)); refreshRule(); summary(); }, { type: 'number', min: '1', max: '200', 'aria-label': t.questionsFrom });
            row.appendChild(count);
            row.appendChild(el('span', 'text-sm text-[rgb(var(--rgb-text-muted))]', t.questionsFrom));
            var sel = el('select', 'as-rule-cat'); sel.disabled = locked; sel.setAttribute('aria-label', t.questionsFrom);
            cfg.cats.forEach(function (c) {
                if (!c.active && c.id !== r.categoryId) return;
                var o = el('option', null, c.name); o.value = c.id; if (c.id === r.categoryId) o.selected = true; sel.appendChild(o);
            });
            sel.addEventListener('change', function () {
                r.categoryId = +sel.value;
                var keys = Object.keys((catById[r.categoryId] || {}).available || {});
                if (keys.length && keys.indexOf(key(r.questionPoints)) < 0) r.questionPoints = num(keys[0]);
                renderSections();
            });
            row.appendChild(sel);
            row.appendChild(el('span', 'text-sm text-[rgb(var(--rgb-text-muted))]', t.worth));
            var ps = el('select', 'as-rule-cat'); ps.disabled = locked; ps.setAttribute('aria-label', t.worth);
            var avail = (catById[r.categoryId] || {}).available || {};
            var keys = Object.keys(avail);
            if (keys.indexOf(key(r.questionPoints)) < 0) keys.push(key(r.questionPoints));
            keys.sort(function (a, b) { return num(a) - num(b); }).forEach(function (k) {
                var o = el('option', null, k); o.value = k; o.dir = 'ltr'; if (k === key(r.questionPoints)) o.selected = true; ps.appendChild(o);
            });
            ps.addEventListener('change', function () { r.questionPoints = num(ps.value); renderSections(); });
            row.appendChild(ps);
            var a = el('span', 'ms-auto text-xs');
            function refreshRule() {
                var n = available(r.categoryId, r.questionPoints);
                a.className = 'ms-auto text-xs ' + (r.count > n ? 'text-[rgb(var(--rgb-danger-text))] font-bold' : 'text-[rgb(var(--rgb-text-faint))]');
                a.textContent = fmt(t.available, n) + (r.count > n ? ' · ' + t.tooMany : '');
                var chip = sectionsEl.querySelector('[data-sec-max="' + i + '"]'); if (chip) chip.textContent = fmt(t.sectionMax, pts(sectionMax(s)));
            }
            refreshRule();
            row.appendChild(a);
            if (!locked) row.appendChild(iconBtn(t.remove, 'trash-2', function () { s.rules.splice(j, 1); renderSections(); }));
            rules.appendChild(row);
        });
        li.appendChild(rules);

        if (!s.fixedQuestionIds.length && !s.rules.length)
            li.appendChild(el('div', 'bh-empty !py-3 mt-2', t.empty));

        // ---- add buttons + bank search ----
        if (!locked) {
            var actions = el('div', 'flex flex-wrap items-center gap-3 mt-3');
            var addQ = el('button', 'text-sm font-bold text-[rgb(var(--rgb-accent-text))] inline-flex items-center gap-1'); addQ.type = 'button';
            addQ.appendChild(icon('list-plus', 'w-4 h-4')); addQ.appendChild(document.createTextNode(' ' + t.addFromBank));
            addQ.setAttribute('aria-expanded', openSearch[i] ? 'true' : 'false');
            addQ.addEventListener('click', function () { openSearch[i] = !openSearch[i]; renderSections(); if (openSearch[i]) { var f = sectionsEl.children[i].querySelector('[data-bank-search]'); if (f) f.focus(); } });
            actions.appendChild(addQ);
            var addR = el('button', 'text-sm font-bold text-[rgb(var(--rgb-accent-text))] inline-flex items-center gap-1'); addR.type = 'button';
            addR.appendChild(icon('shuffle', 'w-4 h-4')); addR.appendChild(document.createTextNode(' ' + t.addRule));
            addR.addEventListener('click', function () {
                var used = s.rules.map(function (r) { return r.categoryId + '|' + key(r.questionPoints); });
                var pick = null;
                cfg.cats.some(function (c) {
                    if (!c.active) return false;
                    return Object.keys(c.available || {}).some(function (k) { if (used.indexOf(c.id + '|' + k) < 0) { pick = { categoryId: c.id, questionPoints: num(k), count: Math.min(3, c.available[k]) || 1 }; return true; } return false; });
                });
                if (pick) { s.rules.push(pick); renderSections(); }
            });
            actions.appendChild(addR);
            li.appendChild(actions);

            if (openSearch[i]) li.appendChild(renderSearch(s));
        }
        return li;
    }

    function renderSearch(s) {
        var box = el('div', 'rounded-xl border border-dashed border-[rgb(var(--rgb-border-strong))] p-3 space-y-2 mt-3');
        var wrap = el('div', 'relative');
        var ic = icon('search', 'w-4 h-4 absolute top-1/2 -translate-y-1/2 start-3 text-[rgb(var(--rgb-text-faint))] pointer-events-none');
        wrap.appendChild(ic);
        var search = el('input', 'as-input ps-9'); search.type = 'search'; search.placeholder = t.search; search.setAttribute('aria-label', t.search); search.dataset.bankSearch = '';
        search.addEventListener('keydown', function (e) { if (e.key === 'Enter') e.preventDefault(); });
        wrap.appendChild(search);
        box.appendChild(wrap);
        var results = el('ul', 'max-h-64 overflow-y-auto divide-y divide-[rgb(var(--rgb-border))]');
        box.appendChild(results);
        function draw() {
            var term = (search.value || '').trim().toLowerCase();
            var used = usedIds();
            results.innerHTML = '';
            var shown = cfg.bank.filter(function (q) {
                return q.active && (!term || (q.text + ' ' + q.reference + ' ' + q.category + ' ' + q.kind).toLowerCase().indexOf(term) >= 0);
            }).slice(0, 60);
            if (!shown.length) { results.appendChild(el('li', 'py-3 text-center text-xs text-[rgb(var(--rgb-text-faint))]', t.noResults)); return; }
            shown.forEach(function (q) {
                var inThis = s.fixedQuestionIds.indexOf(q.id) >= 0, elsewhere = !inThis && used[q.id] != null;
                var li = el('li', 'flex items-center gap-3 py-2');
                var body = el('div', 'flex-1 min-w-0');
                var meta = el('div', 'flex items-center gap-2 text-[11px] text-[rgb(var(--rgb-text-faint))]');
                var ref = el('span', 'font-bold', q.reference); ref.dir = 'ltr'; meta.appendChild(ref);
                meta.appendChild(el('span', null, q.category + ' · ' + q.kind + ' · ' + pts(num(q.points))));
                if (q.redLine) meta.appendChild(el('span', 'text-[rgb(var(--rgb-danger-text))]', '●'));
                body.appendChild(meta); body.appendChild(el('div', 'text-[13px] text-[rgb(var(--rgb-text-secondary))] truncate', q.text));
                li.appendChild(body);
                var b = el('button', 'bh-btn bh-btn-ghost' + (inThis || elsewhere ? ' opacity-60' : ''), inThis ? t.added : elsewhere ? t.usedElsewhere : t.add);
                b.type = 'button'; b.disabled = inThis || elsewhere;
                b.addEventListener('click', function () { s.fixedQuestionIds.push(q.id); var term2 = search.value; renderSections(); var f = sectionsEl.querySelector('[data-bank-search]'); if (f) { f.value = term2; f.dispatchEvent(new Event('input')); f.focus(); } });
                li.appendChild(b);
                results.appendChild(li);
            });
        }
        search.addEventListener('input', draw);
        draw();
        return box;
    }

    var addSection = form.querySelector('[data-section-add]');
    if (addSection) addSection.addEventListener('click', function () {
        state.sections.push({ name: fmt(t.sectionN, state.sections.length + 1), nameEn: '', passPercent: null, fixedQuestionIds: [], rules: [] });
        openSearch[state.sections.length - 1] = true;
        renderSections();
        var last = sectionsEl.lastElementChild; if (last) last.querySelector('.as-sec-name').focus();
    });

    // ------------------------------------------------------------ bands
    var bandsEl = form.querySelector('[data-bands]');
    function renderBands() {
        bandsEl.innerHTML = '';
        state.bands.forEach(function (b, i) {
            var li = el('li', 'as-band');
            li.style.setProperty('--tone', 'var(--rgb-' + ({ Success: 'success', Info: 'info', Warning: 'warning', Danger: 'danger' }[b.tone] || 'success') + ')');
            var range = el('div', 'flex items-center gap-1.5 text-xs text-[rgb(var(--rgb-text-muted))]');
            range.appendChild(el('span', null, t.bandFrom));
            range.appendChild(field('as-band-num', b.minPercent, function (v) { b.minPercent = Math.round(num(v)); warnings(); }, { type: 'number', min: '0', max: '100', dir: 'ltr', 'aria-label': t.bandFrom }));
            range.appendChild(el('span', null, t.bandTo));
            range.appendChild(field('as-band-num', b.maxPercent, function (v) { b.maxPercent = Math.round(num(v)); warnings(); }, { type: 'number', min: '0', max: '100', dir: 'ltr', 'aria-label': t.bandTo }));
            li.appendChild(range);
            var texts = el('div', 'flex-1 min-w-[200px] space-y-1');
            texts.appendChild(field('as-sec-name !text-sm', b.label, function (v) { b.label = v; warnings(); }, { maxlength: 100, placeholder: t.bandLabel, 'aria-label': t.bandLabel }));
            texts.appendChild(field('as-opt-input text-[11px] opacity-80', b.labelEn, function (v) { b.labelEn = v; }, { maxlength: 100, dir: 'ltr', placeholder: t.sectionNameEn, 'aria-label': t.sectionNameEn }));
            texts.appendChild(field('as-opt-input text-xs', b.description, function (v) { b.description = v; }, { maxlength: 500, placeholder: t.bandDesc, 'aria-label': t.bandDesc }));
            li.appendChild(texts);
            var side = el('div', 'flex flex-col items-end gap-2');
            var tone = el('select', 'as-rule-cat !text-xs'); tone.disabled = locked; tone.setAttribute('aria-label', t.bandTone);
            Object.keys(cfg.tones).forEach(function (k) { var o = el('option', null, cfg.tones[k]); o.value = k; o.selected = k === b.tone; tone.appendChild(o); });
            tone.addEventListener('change', function () { b.tone = tone.value; renderBands(); });
            side.appendChild(tone);
            var rt = el('label', 'flex items-center gap-2 text-[11px] text-[rgb(var(--rgb-text-muted))] cursor-pointer');
            var cb = el('input', 'as-switch danger'); cb.type = 'checkbox'; cb.checked = !!b.requiresRetake; cb.disabled = locked;
            cb.addEventListener('change', function () { b.requiresRetake = cb.checked; warnings(); });
            rt.appendChild(cb); rt.appendChild(el('span', null, t.bandRetake));
            side.appendChild(rt);
            if (!locked) side.appendChild(iconBtn(t.bandRemove, 'trash-2', function () { state.bands.splice(i, 1); renderBands(); }));
            li.appendChild(side);
            bandsEl.appendChild(li);
        });
        refreshIcons(); warnings();
    }
    var addBand = form.querySelector('[data-band-add]');
    if (addBand) addBand.addEventListener('click', function () { state.bands.push({ minPercent: 0, maxPercent: 0, label: '', tone: 'Info', requiresRetake: false }); renderBands(); });

    // ------------------------------------------------------------ warnings (bands)
    function warnings() {
        var pass = Math.round(num(form.querySelector('[name="PassingPercent"]').value));
        var out = [];
        var bands = state.bands.slice().sort(function (a, b) { return a.minPercent - b.minPercent; });
        if (bands.length) {
            if (bands[0].minPercent !== 0) out.push(t.bandStart);
            for (var i = 1; i < bands.length; i++) {
                var exp = bands[i - 1].maxPercent + 1;
                if (bands[i].minPercent > exp) out.push(fmt(t.bandGap, exp));
                else if (bands[i].minPercent < exp) out.push(fmt(t.bandOverlap, bands[i].minPercent));
            }
            if (Math.max.apply(null, bands.map(function (b) { return b.maxPercent; })) !== 100) out.push(t.bandEnd);
        }
        bands.forEach(function (b) {
            var label = b.label || '—';
            if (!b.requiresRetake && b.minPercent < pass) out.push(fmt(t.warnNoRetake, pass, label, b.minPercent, b.maxPercent, Math.min(b.maxPercent, pass - 1)));
            else if (b.requiresRetake && b.maxPercent >= pass) out.push(fmt(t.warnRetake, label, Math.max(b.minPercent, pass), b.maxPercent, pass));
        });
        var box = document.querySelector('[data-warnings]'), ul = document.querySelector('[data-warnings-list]');
        ul.innerHTML = '';
        out.forEach(function (w) { ul.appendChild(el('li', null, w)); });
        box.classList.toggle('hidden', out.length === 0);
    }

    // ------------------------------------------------------------ summary
    function summary() {
        var total = 0, count = 0, mix = {}, order = [], skill = {};
        function addMix(name, n) { if (!(name in mix)) { mix[name] = 0; order.push(name); } mix[name] += n; }
        function addSkill(k, p) { skill[k] = (skill[k] || 0) + p; }
        state.sections.forEach(function (s) {
            total += sectionMax(s); count += sectionCount(s);
            s.fixedQuestionIds.forEach(function (id) { var q = byId[id]; if (q && q.active) { addMix(q.category, 1); addSkill(q.skill, num(q.points)); } });
            s.rules.forEach(function (r) {
                var c = catById[r.categoryId]; if (!c) return;
                addMix(c.name, Math.max(0, r.count));
                var sk = (c.skills || {})[key(r.questionPoints)]; if (sk) addSkill(sk, Math.max(0, r.count) * num(r.questionPoints));
            });
        });
        var pass = num(form.querySelector('[name="PassingPercent"]').value);
        var time = form.querySelector('[data-sum-time]').value;
        var attempts = form.querySelector('[data-sum-attempts]').value || 1;
        function out(k) { return document.querySelector('[data-sum-out="' + k + '"]'); }
        out('count').textContent = count;
        out('max').textContent = pts(total);
        out('max2').textContent = pts(total);
        out('time').textContent = time ? fmt(t.minutes, time) : t.noLimit;
        out('pass').textContent = fmt(t.passOf, pass, pts(Math.ceil(pass * total / 100 * 2) / 2), pts(total));
        out('attempts').textContent = attempts;

        var secs = document.querySelector('[data-sum-sections]'); secs.innerHTML = '';
        state.sections.forEach(function (s, i) {
            var li = el('li', 'flex items-center justify-between gap-2');
            li.appendChild(el('span', 'as-sum-muted truncate', (i + 1) + '. ' + (s.name || '—')));
            var b = el('b', null, pts(sectionMax(s)) + (s.passPercent ? ' · ≥' + s.passPercent + '%' : '')); b.dir = 'ltr';
            li.appendChild(b); secs.appendChild(li);
        });

        var bar = document.querySelector('[data-sum-mix]'), legend = document.querySelector('[data-sum-legend]');
        bar.innerHTML = ''; legend.innerHTML = '';
        order.forEach(function (n, i) {
            if (!mix[n]) return;
            var tone = tones[i % tones.length];
            var sp = el('span'); sp.style.flexGrow = mix[n]; sp.style.background = 'rgb(var(' + tone + '))'; bar.appendChild(sp);
            var li = el('li', 'flex items-center gap-1'); var dot = el('span', 'w-2 h-2 rounded-full inline-block'); dot.style.background = 'rgb(var(' + tone + '))';
            li.appendChild(dot); li.appendChild(el('span', null, n + ' ' + mix[n])); legend.appendChild(li);
        });

        var skillTotal = Object.keys(skill).reduce(function (s, k) { return s + skill[k]; }, 0);
        document.querySelector('[data-sum-skills]').textContent = skillTotal
            ? t.skillsMix + ' ' + Object.keys(cfg.skills).filter(function (k) { return skill[k]; })
                .map(function (k) { return cfg.skills[k] + ' ' + Math.round(skill[k] * 100 / skillTotal) + '%'; }).join(' · ')
            : '';
        warnings();
    }
    ['data-sum-pass', 'data-sum-time', 'data-sum-attempts'].forEach(function (a) {
        var i = form.querySelector('[' + a + ']'); if (i) i.addEventListener('input', summary);
    });

    // ------------------------------------------------------------ submit
    form.addEventListener('submit', function () {
        form.querySelector('[data-structure-json]').value = JSON.stringify({
            sections: state.sections.map(function (s) {
                return {
                    name: s.name, nameEn: s.nameEn, passPercent: s.passPercent || null,
                    fixedQuestionIds: s.fixedQuestionIds,
                    rules: s.rules.map(function (r) { return { categoryId: r.categoryId, count: Math.max(0, Math.round(num(r.count))), questionPoints: num(r.questionPoints) }; })
                };
            }),
            bands: state.bands.map(function (b) {
                return { minPercent: Math.round(num(b.minPercent)), maxPercent: Math.round(num(b.maxPercent)), label: b.label, labelEn: b.labelEn,
                         description: b.description, descriptionEn: b.descriptionEn, tone: b.tone || 'Success', requiresRetake: !!b.requiresRetake };
            })
        });
    });

    renderSections();
    renderBands();
})();
