// 2026-11-28: Inventory phase 2 — «جرد اليوم». Progressive enhancement: filters (section / search / «له حركة»), the
// live Closing / Variance of a row (mirror of Application/Inventory/BranchInventoryFormula — the server recomputes and
// its answer replaces these numbers), per-row save (JSON + RequestVerificationToken header → BranchInventory/SaveEntry,
// like SaveGradeItem), retries, and the session keep-alive + expired-session banner of Audits/Create.
(function () {
    'use strict';
    var sheet = document.querySelector('[data-bi-sheet]');
    if (!sheet) return;
    var cfg = {};
    try { cfg = JSON.parse(document.getElementById('bi-config').textContent || '{}'); } catch (e) { cfg = {}; }
    var text = cfg.text || {};
    var tokenInput = sheet.querySelector('input[name="__RequestVerificationToken"]');
    var rows = Array.prototype.slice.call(sheet.querySelectorAll('[data-bi-row]'));

    function num(v) { var n = parseFloat(String(v == null ? '' : v).replace(',', '.')); return isFinite(n) ? n : 0; }
    function round3(n) { return Math.round(n * 1000) / 1000; }
    function show(n) {
        n = round3(n);
        return (n < 0 ? '−' : '') + Math.abs(n).toLocaleString('en-US', { maximumFractionDigits: 3 });
    }
    function signed(n) { n = round3(n); return n > 0 ? '+' + show(n) : show(n); }
    function fmt(s, a) { return String(s || '').replace('{0}', a); }

    // ------------------------------------------------------------------ filters
    var search = sheet.querySelector('[data-bi-search]');
    var activeOnly = sheet.querySelector('[data-bi-active]');
    var noResults = sheet.querySelector('[data-bi-noresults]');
    var section = 'all';
    function filter() {
        var q = (search && search.value || '').trim().toLowerCase();
        var only = activeOnly && activeOnly.checked;
        var visible = {};
        var any = false;
        rows.forEach(function (r) {
            var ok = (section === 'all' || r.dataset.section === section) && (!q || r.dataset.search.indexOf(q) >= 0)
                && (!only || r.dataset.active === '1');
            r.hidden = !ok;
            var warn = sheet.querySelector('[data-bi-warn="' + r.dataset.item + '"]');
            if (warn && !ok) warn.hidden = true;
            if (ok) { visible[r.dataset.section] = true; any = true; }
        });
        sheet.querySelectorAll('[data-bi-section-row]').forEach(function (h) { h.hidden = !visible[h.dataset.biSectionRow]; });
        if (noResults) noResults.hidden = any;
    }
    if (search) search.addEventListener('input', filter);
    if (activeOnly) activeOnly.addEventListener('change', filter);
    sheet.querySelectorAll('[data-bi-section]').forEach(function (chip) {
        chip.addEventListener('click', function () {
            section = chip.dataset.biSection;
            sheet.querySelectorAll('[data-bi-section]').forEach(function (c) { c.classList.toggle('is-on', c === chip); });
            filter();
        });
    });

    if (!cfg.saveUrl || !sheet.querySelector('[data-f]')) return; // read-only day

    // ------------------------------------------------------------------ live row figures
    function value(row, f) { var el = row.querySelector('[data-f="' + f + '"]'); return el ? el.value : ''; }
    function figures(row) {
        var out = ['Sales', 'WastageOverStock', 'WastageOverProduction', 'ExternalDamage', 'InternalDamage', 'TransferQty']
            .reduce(function (s, f) { return s + num(value(row, f)); }, 0);
        // 2026-12-01 (phase 4): − SalesFromRecipes (read-only, data-recipe) — mirror of BranchInventoryFormula.Closing
        var closing = num(row.dataset.opening) + num(row.dataset.received) - out - num(row.dataset.recipe);
        var c = value(row, 'CountedQty');
        return { closing: closing, variance: c === '' ? null : num(c) - closing };
    }
    function paint(row, closing, variance) {
        var cl = row.querySelector('[data-bi-closing]');
        var va = row.querySelector('[data-bi-variance]');
        cl.firstElementChild.textContent = show(closing);
        cl.classList.toggle('inv-danger-text', closing < 0);
        va.firstElementChild.textContent = variance == null ? '—' : signed(variance);
        var hasVar = variance != null && round3(variance) !== 0;
        va.classList.toggle('inv-danger-text', hasVar);
        row.classList.toggle('is-low', hasVar);
        var neg = row.querySelector('[data-bi-negative]');
        if (neg) neg.classList.toggle('hidden', closing >= 0);
        row.dataset.active = (closing !== 0 || variance != null || row.querySelector('[data-f]') && hasInput(row)) ? '1' : row.dataset.active;
    }
    function hasInput(row) {
        return Array.prototype.some.call(row.querySelectorAll('[data-f]'), function (el) {
            return el.type === 'checkbox' ? el.checked : el.value !== '' && el.value !== '0';
        });
    }
    function kpis() {
        var counted = 0, variance = 0, uncounted = 0;
        rows.forEach(function (r) {
            var c = value(r, 'CountedQty');
            var f = figures(r);
            if (c !== '') counted++;
            else if (r.dataset.active === '1') uncounted++;
            if (f.variance != null && round3(f.variance) !== 0) variance++;
        });
        var kc = sheet.querySelector('[data-bi-kpi-counted]'); if (kc) kc.textContent = counted;
        var kv = sheet.querySelector('[data-bi-kpi-variance]'); if (kv) kv.textContent = variance;
        var wrap = sheet.querySelector('[data-bi-uncounted-wrap]');
        if (wrap) {
            wrap.hidden = uncounted === 0;
            var t = wrap.querySelector('[data-bi-uncounted-text]');
            if (t) t.textContent = fmt(text.uncounted, uncounted);
        }
    }

    // ------------------------------------------------------------------ save
    var pending = {};      // itemId → timer
    var inFlight = {};     // itemId → true
    var dirty = {};        // itemId → true (changed again while saving)
    function state(row, cls, msg) {
        var el = row.querySelector('[data-bi-state]');
        if (!el) return;
        el.className = 'bi-state ' + cls;
        el.textContent = msg || '';
    }
    function payload(row) {
        function n(f) { var v = value(row, f); return v === '' ? null : num(v); }
        var target = value(row, 'TransferToBranchId');
        var neg = row.querySelector('[data-f="NegativeConfirmed"]');
        return {
            BranchId: cfg.branchId, Date: cfg.date, ItemId: parseInt(row.dataset.item, 10),
            Sales: n('Sales'), WastageOverStock: n('WastageOverStock'), WastageOverProduction: n('WastageOverProduction'),
            ExternalDamage: n('ExternalDamage'), InternalDamage: n('InternalDamage'), TransferQty: n('TransferQty'),
            TransferToBranchId: target === '' ? null : parseInt(target, 10), CountedQty: n('CountedQty'),
            WastageReason: value(row, 'WastageReason'), Note: value(row, 'Note'), NegativeConfirmed: !!(neg && neg.checked)
        };
    }
    function warn(row, list) {
        var w = sheet.querySelector('[data-bi-warn="' + row.dataset.item + '"]');
        if (!w) return;
        w.querySelector('[data-bi-warn-text]').textContent = (list || []).join(' · ');
        w.hidden = !list || list.length === 0 || row.hidden;
    }
    function save(row, attempt) {
        var id = row.dataset.item;
        if (inFlight[id]) { dirty[id] = true; return; }
        inFlight[id] = true;
        state(row, 'is-saving', text.saving);
        fetch(cfg.saveUrl, {
            method: 'POST', credentials: 'same-origin', redirect: 'manual', cache: 'no-store',
            headers: {
                'Content-Type': 'application/json', 'Accept': 'application/json', 'X-Requested-With': 'XMLHttpRequest',
                'RequestVerificationToken': tokenInput ? tokenInput.value : ''
            },
            body: JSON.stringify(payload(row))
        }).then(function (res) {
            if (res.status === 401 || res.type === 'opaqueredirect') { showSession('expired'); throw new Error('session'); }
            return res.json().then(function (data) { return { status: res.status, data: data }; }, function () { return { status: res.status, data: null }; });
        }).then(function (r) {
            inFlight[id] = false;
            if (r.status === 200 && r.data && r.data.ok) {
                paint(row, r.data.closing, r.data.variance);
                warn(row, r.data.warnings);
                state(row, 'is-saved', fmt(text.saved, r.data.savedAt || ''));
                kpis();
            } else if (r.status === 409 && (attempt || 0) < 2) {
                setTimeout(function () { save(row, (attempt || 0) + 1); }, 600);
            } else {
                state(row, 'is-error', (r.data && r.data.error) || text.failed);
                if (r.status === 403) showSession('forbidden');
            }
            if (dirty[id]) { dirty[id] = false; save(row); }
        }).catch(function (err) {
            inFlight[id] = false;
            state(row, 'is-error', text.failed);
            if (!err || err.message !== 'session') {
                showSession('unreachable');
                retryLater(row);
            }
        });
    }
    var retryQueue = [];
    function retryLater(row) { if (retryQueue.indexOf(row) < 0) retryQueue.push(row); }
    function flushRetries() { var q = retryQueue; retryQueue = []; q.forEach(function (r) { save(r); }); }

    function schedule(row, delay) {
        var id = row.dataset.item;
        clearTimeout(pending[id]);
        pending[id] = setTimeout(function () { pending[id] = null; save(row); }, delay);
    }
    rows.forEach(function (row) {
        row.querySelectorAll('[data-f]').forEach(function (el) {
            el.addEventListener('input', function () {
                var f = figures(row);
                paint(row, f.closing, f.variance);
                state(row, 'is-dirty', '•');
                if (el.tagName !== 'SELECT' && el.type !== 'checkbox') schedule(row, 1200);
            });
            el.addEventListener('change', function () { kpis(); schedule(row, 150); });
        });
    });

    // a closing form submitted while rows are still saving: wait until they are done
    var closeForm = sheet.querySelector('[data-bi-close]');
    if (closeForm) {
        closeForm.addEventListener('submit', function (e) {
            var busy = Object.keys(pending).some(function (k) { return pending[k]; }) || Object.keys(inFlight).some(function (k) { return inFlight[k]; });
            if (!busy) return;
            e.preventDefault();
            Object.keys(pending).forEach(function (k) { clearTimeout(pending[k]); pending[k] = null; });
            rows.forEach(function (r) { if (r.querySelector('[data-bi-state].is-dirty')) save(r); });
            var tries = 0;
            (function wait() {
                if (Object.keys(inFlight).some(function (k) { return inFlight[k]; }) && tries++ < 40) { setTimeout(wait, 250); return; }
                closeForm.submit();
            })();
        });
    }

    // ------------------------------------------------------------------ session keep-alive (Audits/Create pattern)
    var banner = document.getElementById('bi-session-banner');
    function showSession(s) {
        if (!banner) return;
        if (s === 'ok') { banner.classList.add('hidden'); return; }
        banner.querySelector('[data-session-text]').textContent = s === 'unreachable' ? text.unreachable : s === 'forbidden' ? text.forbidden : text.sessionExpired;
        banner.querySelector('[data-session-login]').classList.toggle('hidden', s === 'unreachable');
        banner.classList.remove('hidden');
    }
    function ping() {
        return fetch(cfg.keepAliveUrl, {
            credentials: 'same-origin', cache: 'no-store', redirect: 'manual',
            headers: { 'X-Requested-With': 'XMLHttpRequest', 'Accept': 'application/json' }
        }).then(function (res) {
            if (res.status === 401 || res.type === 'opaqueredirect') return 'expired';
            if (res.status === 403) return 'forbidden';
            if (!res.ok) return 'unreachable';
            return res.json().then(function (d) {
                if (d && d.token) document.querySelectorAll('input[name="__RequestVerificationToken"]').forEach(function (t) { t.value = d.token; });
                return 'ok';
            }, function () { return 'unreachable'; });
        }, function () { return 'unreachable'; }).then(function (s) {
            showSession(s);
            if (s === 'ok') flushRetries();
            return s;
        });
    }
    setInterval(ping, 4 * 60 * 1000);
    document.addEventListener('visibilitychange', function () { if (!document.hidden) ping(); });
    window.addEventListener('online', ping);
    window.addEventListener('beforeunload', function (e) {
        var busy = Object.keys(inFlight).some(function (k) { return inFlight[k]; }) || retryQueue.length > 0
            || Object.keys(pending).some(function (k) { return pending[k]; });
        if (busy) { e.preventDefault(); e.returnValue = ''; }
    });
})();
