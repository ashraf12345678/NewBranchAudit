// 2026-10-02: Employee Assessments — the exam-taking page (Views/MyAssessments/Exam.cshtml).
// One question per screen, navigator grid grouped by section (bottom sheet on phones), flag for review,
// server-synced countdown, auto-save of every change with an offline queue (localStorage) and retry,
// and the submit dialog. v2: answers are saved per PART (options / number / written text); numbers are
// checked here and normalized again on the server; the scratch calculator is never sent anywhere.
// Correct answers never reach this page; the server grades. In preview mode nothing is saved.
(function () {
    var root = document.querySelector('[data-exam]');
    if (!root) return;
    var t = window.examText || {};
    var preview = root.dataset.preview === '1';
    var attemptId = root.dataset.attempt;
    var saveUrl = root.dataset.saveUrl, statusUrl = root.dataset.statusUrl, token = root.dataset.token;
    var questions = Array.prototype.slice.call(root.querySelectorAll('[data-q]'));
    var cells = Array.prototype.slice.call(root.querySelectorAll('[data-goto]'));
    var total = questions.length;
    var current = Math.max(0, questions.findIndex(function (q) { return !q.hidden; }));
    var reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    var storeKey = 'exam-pending-' + attemptId;
    var submitting = false;

    function fmt(s) { var a = arguments; return String(s || '').replace(/\{(\d)\}/g, function (_, i) { return a[+i + 1]; }); }

    // ------------------------------------------------------------ numbers (same rules as AssessmentScoring.ParseNumber)
    function normalizeNumber(raw) {
        var s = String(raw || '').trim();
        if (!s) return '';
        s = s.replace(/[٠-٩]/g, function (c) { return String(c.charCodeAt(0) - 0x0660); })
             .replace(/[۰-۹]/g, function (c) { return String(c.charCodeAt(0) - 0x06F0); })
             .replace(/[,٫]/g, '.').replace(/[٬\s‎‏؜]/g, '').replace(/[−–]/g, '-');
        return /^[-+]?(\d+\.?\d*|\.\d+)$/.test(s) ? s : null;
    }

    // ------------------------------------------------------------ state helpers
    function parts(q) { return Array.prototype.slice.call(q.querySelectorAll('[data-part]')); }
    function partAnswer(p) {
        var type = p.dataset.type, a = {};
        var opts = p.querySelectorAll('[data-opt]');
        if (opts.length) a.optionIds = Array.prototype.slice.call(opts).filter(function (i) { return i.checked; }).map(function (i) { return +i.value; });
        var n = p.querySelector('[data-numeric]'); if (n) a.numeric = n.value;
        var w = p.querySelector('[data-written]'); if (w) a.written = w.value;
        a.type = type;
        return a;
    }
    function partAnswered(p) {
        var a = partAnswer(p);
        if (a.type === 'Numeric') return !!(a.numeric && a.numeric.trim());
        if (a.type === 'Written') return !!(a.written && a.written.trim());
        if (a.type === 'ChoiceWithJustification') return (a.optionIds || []).length > 0 || !!(a.written && a.written.trim());
        return (a.optionIds || []).length > 0;
    }
    function isAnswered(q) { var ps = parts(q); return ps.length > 0 && ps.every(partAnswered); }
    function isPartial(q) { return parts(q).some(partAnswered); }
    function isFlagged(q) { return q.dataset.flag === '1'; }

    function refreshCounts() {
        var answered = questions.filter(isAnswered).length;
        var flagged = questions.filter(isFlagged).length;
        root.querySelectorAll('[data-count="answered"]').forEach(function (e) { e.textContent = answered; });
        root.querySelectorAll('[data-count="flagged"]').forEach(function (e) { e.textContent = flagged; });
        root.querySelectorAll('[data-count="left"]').forEach(function (e) { e.textContent = total - answered; });
        var bar = root.querySelector('[data-progress]');
        if (bar) bar.style.width = (total ? Math.round(answered * 100 / total) : 0) + '%';
        var pb = bar && bar.parentElement; if (pb) pb.setAttribute('aria-valuenow', answered);
        cells.forEach(function (c) {
            var i = +c.dataset.goto, q = questions[i];
            var full = isAnswered(q);
            c.classList.toggle('answered', full);
            c.classList.toggle('partial', !full && isPartial(q));
            c.classList.toggle('flagged', isFlagged(q));
            c.classList.toggle('current', i === current);
            c.setAttribute('aria-current', i === current ? 'step' : 'false');
        });
    }

    function show(i, focus) {
        if (i < 0 || i >= total) return;
        questions[current].hidden = true;
        current = i;
        var q = questions[current];
        q.hidden = false;
        if (!reduceMotion) { q.classList.remove('as-ex-enter'); void q.offsetWidth; q.classList.add('as-ex-enter'); }
        root.querySelector('[data-prev]').disabled = current === 0;
        root.querySelector('[data-next]').disabled = current === total - 1;
        refreshCounts();
        if (focus) { var h = q.querySelector('h1'); if (h) { h.tabIndex = -1; h.focus({ preventScroll: true }); } }
        window.scrollTo({ top: 0, behavior: reduceMotion ? 'auto' : 'smooth' });
        queue(q, null, { currentIndex: current });
    }

    // ------------------------------------------------------------ saving (with offline queue)
    // pending: "qid:pid" → { questionId, partId?, optionIds?, numeric?, written?, flagged?, currentIndex? }
    var pending = {};
    try { pending = JSON.parse(localStorage.getItem(storeKey) || '{}') || {}; } catch (e) { pending = {}; }
    var retryTimer = null;

    function persist() { try { localStorage.setItem(storeKey, JSON.stringify(pending)); } catch (e) { } }
    function setSaveState(state) {
        var box = root.querySelector('[data-save-state]'); if (!box || preview) return;
        box.classList.toggle('offline', state === 'offline');
        var text = box.querySelector('[data-save-text]');
        if (text) text.textContent = state === 'saving' ? t.saving : state === 'offline' ? t.offline : t.saved;
    }

    function queue(q, part, extra) {
        if (preview) return;
        var qid = +q.dataset.qid;
        var k = qid + ':' + (part ? part.dataset.part : '');
        var item = pending[k] || { questionId: qid };
        if (part) {
            item.partId = +part.dataset.part;
            var a = partAnswer(part);
            if (a.optionIds) item.optionIds = a.optionIds;
            if (a.numeric != null) { var nn = normalizeNumber(a.numeric); if (nn === null) return; item.numeric = nn; }
            if (a.written != null) item.written = a.written;
        }
        if (extra) Object.keys(extra).forEach(function (x) { item[x] = extra[x]; });
        pending[k] = item;
        persist();
        flush();
    }

    // Saves run one at a time on a promise chain, so a submit can wait for the one in flight.
    var chain = Promise.resolve(true);
    function flush() {
        if (preview) return Promise.resolve(true);
        chain = chain.then(runFlush, runFlush);
        return chain;
    }
    function runFlush() {
        if (submitting) return Promise.resolve(true);
        var keys = Object.keys(pending);
        if (!keys.length) { setSaveState('saved'); return Promise.resolve(true); }
        setSaveState('saving');
        var k = keys[0], item = pending[k];
        return fetch(saveUrl, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token, 'X-Requested-With': 'fetch' },
            body: JSON.stringify(item),
            credentials: 'same-origin'
        }).then(function (r) {
            return r.json().catch(function () { return {}; }).then(function (data) { return { ok: r.ok, status: r.status, data: data }; });
        }).then(function (res) {
            if (res.data && res.data.redirect) { clearPending(); submitting = true; window.location.href = res.data.redirect; return false; }
            if (!res.ok && !(res.status >= 400 && res.status < 500)) throw new Error('save failed');
            // ok, or a 4xx = refused for good (not a network problem) → drop it instead of looping
            if (res.ok && res.data && typeof res.data.remainingSeconds === 'number') syncTimer(res.data.remainingSeconds);
            if (pending[k] === item) delete pending[k];
            persist();
            return runFlush();
        }).catch(function () {
            setSaveState('offline');
            clearTimeout(retryTimer);
            retryTimer = setTimeout(flush, 5000);
            return false;
        });
    }
    function clearPending() { pending = {}; try { localStorage.removeItem(storeKey); } catch (e) { } }
    window.addEventListener('online', flush);

    // ------------------------------------------------------------ UI sync
    function paintChoices(part) {
        part.querySelectorAll('[data-opt]').forEach(function (i) {
            var lab = i.closest('label'); if (lab) lab.classList.toggle('on', i.checked);
        });
    }
    function countWords(area) {
        var box = area.closest('.as-ex-written'); if (!box) return;
        var text = area.value.trim();
        var words = text ? text.split(/\s+/).length : 0;
        var w = box.querySelector('[data-word-count]'); if (w) w.textContent = fmt(t.words, words);
        var c = box.querySelector('[data-char-count]'); if (c) c.textContent = area.value.length + ' / ' + area.maxLength;
    }

    // Re-apply answers queued on this device (e.g. saved offline, then the page was reloaded).
    Object.keys(pending).forEach(function (k) {
        var item = pending[k];
        var q = root.querySelector('[data-qid="' + item.questionId + '"]');
        if (!q || !item) return;
        if (item.partId) {
            var p = q.querySelector('[data-part="' + item.partId + '"]');
            if (p) {
                if (item.optionIds) p.querySelectorAll('[data-opt]').forEach(function (i) { i.checked = item.optionIds.indexOf(+i.value) >= 0; });
                var n = p.querySelector('[data-numeric]'); if (n && item.numeric != null) n.value = item.numeric;
                var w = p.querySelector('[data-written]'); if (w && item.written != null) w.value = item.written;
                paintChoices(p);
            }
        }
        if (item.flagged != null) setFlag(q, item.flagged, true);
    });
    root.querySelectorAll('[data-written]').forEach(countWords);

    // ------------------------------------------------------------ interactions
    function setFlag(q, on, silent) {
        q.dataset.flag = on ? '1' : '0';
        var b = q.querySelector('[data-flag-btn]');
        b.classList.toggle('on', on); b.setAttribute('aria-pressed', on ? 'true' : 'false');
        refreshCounts();
        if (!silent) queue(q, null, { flagged: on });
    }
    var writeTimers = {};
    root.addEventListener('change', function (e) {
        var part = e.target.closest('[data-part]'); if (!part) return;
        var q = e.target.closest('[data-q]');
        if (e.target.matches('[data-opt]')) { paintChoices(part); refreshCounts(); queue(q, part); }
        if (e.target.matches('[data-numeric]')) checkNumber(e.target, part, q, true);
        if (e.target.matches('[data-written]')) { clearTimeout(writeTimers[part.dataset.part]); refreshCounts(); queue(q, part); }
    });
    root.addEventListener('input', function (e) {
        var part = e.target.closest('[data-part]');
        if (e.target.matches('[data-written]') && part) {
            countWords(e.target);
            refreshCounts();
            var q = e.target.closest('[data-q]');
            clearTimeout(writeTimers[part.dataset.part]);
            writeTimers[part.dataset.part] = setTimeout(function () { queue(q, part); }, 900);
        }
        if (e.target.matches('[data-numeric]') && part) checkNumber(e.target, part, e.target.closest('[data-q]'), false);
        if (e.target.matches('[data-calc-input]')) calc(e.target);
    });
    function checkNumber(input, part, q, save) {
        var ok = normalizeNumber(input.value) !== null;
        input.classList.toggle('bad', !ok);
        var hint = part.querySelector('[data-num-hint]');
        if (hint) { hint.classList.toggle('bad', !ok); if (!ok) hint.lastChild.textContent = ' ' + t.badNumber; }
        refreshCounts();
        if (ok && save) queue(q, part);
    }
    root.addEventListener('click', function (e) {
        var f = e.target.closest('[data-flag-btn]');
        if (f) { var q = f.closest('[data-q]'); setFlag(q, !isFlagged(q)); return; }
        var g = e.target.closest('[data-goto]');
        if (g) { show(+g.dataset.goto, true); closeSheet(); return; }
        if (e.target.closest('[data-prev]')) { show(current - 1, true); return; }
        if (e.target.closest('[data-next]')) { show(current + 1, true); return; }
    });
    document.addEventListener('keydown', function (e) {
        if (e.target.matches('input[type=text], textarea')) return;
        var rtl = document.documentElement.dir === 'rtl';
        if (e.key === (rtl ? 'ArrowLeft' : 'ArrowRight') && e.altKey) show(current + 1, true);
        if (e.key === (rtl ? 'ArrowRight' : 'ArrowLeft') && e.altKey) show(current - 1, true);
        if (e.key === 'Escape') { closeSheet(); closeSubmit(); }
    });

    // ------------------------------------------------------------ scratch calculator (client only, never saved/sent)
    function calc(input) {
        var out = input.parentElement.querySelector('[data-calc-out]');
        var expr = String(input.value || '').replace(/[٠-٩]/g, function (c) { return String(c.charCodeAt(0) - 0x0660); })
            .replace(/[×xX]/g, '*').replace(/÷/g, '/').replace(/[,٫]/g, '.');
        if (!expr.trim() || !/^[\d+\-*/().\s%]+$/.test(expr)) { out.textContent = ''; return; }
        try {
            var v = evaluate(expr);
            out.textContent = isFinite(v) ? '= ' + (Math.round(v * 10000) / 10000) : '';
        } catch (err) { out.textContent = ''; }
    }
    // tiny recursive-descent evaluator (+ - * / parentheses), no eval()
    function evaluate(s) {
        var pos = 0; s = s.replace(/\s+/g, '');
        function peek() { return s[pos]; }
        function number() { var m = /^\d*\.?\d+(?:%)?/.exec(s.slice(pos)) || /^\d+\.?/.exec(s.slice(pos)); if (!m) throw 0; pos += m[0].length; var v = parseFloat(m[0]); return m[0].slice(-1) === '%' ? v / 100 : v; }
        function factor() {
            if (peek() === '-') { pos++; return -factor(); }
            if (peek() === '+') { pos++; return factor(); }
            if (peek() === '(') { pos++; var v = expr(); if (peek() !== ')') throw 0; pos++; return v; }
            return number();
        }
        function term() { var v = factor(); while (peek() === '*' || peek() === '/') { var o = s[pos++]; var r = factor(); v = o === '*' ? v * r : v / r; } return v; }
        function expr() { var v = term(); while (peek() === '+' || peek() === '-') { var o = s[pos++]; var r = term(); v = o === '+' ? v + r : v - r; } return v; }
        var result = expr(); if (pos !== s.length) throw 0; return result;
    }

    // ------------------------------------------------------------ navigator bottom sheet (phones)
    var sheet = root.querySelector('[data-sheet]'), backdrop = root.querySelector('[data-sheet-backdrop]');
    function openSheet() { if (!sheet) return; sheet.classList.add('open'); backdrop.hidden = false; var c = sheet.querySelector('.current'); if (c) c.focus(); }
    function closeSheet() { if (!sheet) return; sheet.classList.remove('open'); if (backdrop) backdrop.hidden = true; }
    var sheetBtn = root.querySelector('[data-sheet-open]');
    if (sheetBtn) sheetBtn.addEventListener('click', openSheet);
    root.querySelectorAll('[data-sheet-close]').forEach(function (b) { b.addEventListener('click', closeSheet); });
    if (backdrop) backdrop.addEventListener('click', closeSheet);

    // ------------------------------------------------------------ timer (display; the server enforces the deadline)
    var timerBox = root.querySelector('[data-timer]'), timerText = root.querySelector('[data-timer-text]');
    var endAt = null, tick = null;
    function syncTimer(seconds) {
        if (!timerBox) return;
        endAt = performance.now() + seconds * 1000;
        if (!tick) { tick = setInterval(render, 500); }
        render();
    }
    function render() {
        var left = Math.max(0, Math.round((endAt - performance.now()) / 1000));
        var h = Math.floor(left / 3600), m = Math.floor((left % 3600) / 60), s = left % 60;
        timerText.textContent = (h ? h + ':' + String(m).padStart(2, '0') : String(m).padStart(2, '0')) + ':' + String(s).padStart(2, '0');
        timerBox.classList.toggle('low', left <= 60);
        if (left <= 0) {
            clearInterval(tick); tick = null;
            if (!preview) { timerText.textContent = '00:00'; if (window.showToast) showToast(t.timeUp, 'info'); doSubmit(true); }
        }
    }
    if (root.dataset.remaining !== '') syncTimer(+root.dataset.remaining);

    // Re-sync with the server every minute (and when the tab comes back): drift, sleep, other tabs.
    function pollStatus() {
        if (preview || submitting || !statusUrl) return;
        fetch(statusUrl, { credentials: 'same-origin', headers: { 'X-Requested-With': 'fetch' } })
            .then(function (r) { return r.ok ? r.json() : null; })
            .then(function (d) {
                if (!d) return;
                if (d.redirect) { clearPending(); window.location.href = d.redirect; return; }
                if (typeof d.remainingSeconds === 'number') syncTimer(d.remainingSeconds);
            }).catch(function () { });
    }
    if (!preview) {
        setInterval(pollStatus, 60000);
        document.addEventListener('visibilitychange', function () { if (!document.hidden) { pollStatus(); flush(); } });
    }

    // ------------------------------------------------------------ submit
    var dialog = document.querySelector('[data-submit-dialog]');
    function unansweredParts() {
        return questions.reduce(function (n, q) { return n + parts(q).filter(function (p) { return !partAnswered(p); }).length; }, 0);
    }
    function openSubmit() {
        if (!dialog) return;
        var left = unansweredParts();
        dialog.querySelector('[data-submit-text]').textContent = left > 0 ? fmt(t.unanswered, left) : t.allAnswered;
        dialog.classList.remove('hidden'); dialog.classList.add('flex');
        dialog.querySelector('[data-submit-cancel]').focus();
    }
    function closeSubmit() { if (dialog) { dialog.classList.add('hidden'); dialog.classList.remove('flex'); } }
    function doSubmit(auto) {
        if (submitting) return;
        var form = document.getElementById('as-ex-submit');
        if (!form) return;
        // written answers still waiting for their debounce go into the queue first
        Object.keys(writeTimers).forEach(function (pid) {
            clearTimeout(writeTimers[pid]);
            var p = root.querySelector('[data-part="' + pid + '"]'); if (p) queue(p.closest('[data-q]'), p);
        });
        writeTimers = {};
        // send what's still queued first; on time-up submit anyway (the server grades what it has)
        flush().then(function (ok) {
            if (!ok && !auto && Object.keys(pending).length) { if (window.showToast) showToast(t.submitFailed, 'error'); var c = dialog && dialog.querySelector('[data-submit-confirm]'); if (c) c.disabled = false; return; }
            submitting = true;
            clearPending();
            form.querySelector('[data-auto]').value = auto ? 'true' : 'false';
            form.submit();
        });
    }
    root.querySelectorAll('[data-submit-open]').forEach(function (b) { b.addEventListener('click', openSubmit); });
    if (dialog) {
        dialog.querySelector('[data-submit-cancel]').addEventListener('click', closeSubmit);
        dialog.querySelector('[data-submit-confirm]').addEventListener('click', function () { this.disabled = true; doSubmit(false); });
        dialog.addEventListener('click', function (e) { if (e.target === dialog) closeSubmit(); });
    }

    if (total) {
        root.querySelector('[data-prev]').disabled = current === 0;
        root.querySelector('[data-next]').disabled = current === total - 1;
    }
    refreshCounts();
    if (Object.keys(pending).length) flush();
})();
