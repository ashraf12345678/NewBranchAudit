// 2026-10-21: «المبيعات اليومية» / «ملخص المبيعات» — every filter without a page reload (the Tickets pattern,
// wwwroot/js/tickets-index.js): ONE filter state = the query string of <form id="sl-filter"> (selects / date / hidden
// channel + app). Tabs, chips, shift segments and prev/next are real Index links (data-sl-nav): we load their query
// in place. A change → fetch {Results}?{query} → swap #sl-body → history.replaceState. An AbortController cancels the
// previous request; on error the old body stays with «إعادة المحاولة»; 401 / a redirect (expired session) shows the
// session banner. After a swap «sales:swapped» is fired (the summary charts redraw).
(function () {
    'use strict';
    var page = document.getElementById('sl-page');
    if (!page) return;
    var urls = { index: page.dataset.indexUrl, results: page.dataset.resultsUrl };
    var errorEl = document.getElementById('sl-error');
    var sessionEl = document.getElementById('sl-session');
    var ctrl = null;
    var lastQuery = location.search.replace(/^\?/, '');

    function icons(root) { if (window.lucide) window.lucide.createIcons(root ? { root: root } : undefined); }
    function body() { return document.getElementById('sl-body'); }
    function form() { return document.getElementById('sl-filter'); }

    function formQuery() {
        var p = new URLSearchParams();
        new FormData(form()).forEach(function (value, key) {
            var v = String(value).trim();
            if (v) p.append(key, v);
        });
        return p.toString();
    }

    function load(query) {
        lastQuery = query;
        try { history.replaceState(history.state, '', urls.index + (query ? '?' + query : '')); } catch (e) { /* ignore */ }
        if (ctrl) ctrl.abort();
        ctrl = new AbortController();
        var signal = ctrl.signal;
        var focusId = document.activeElement && document.activeElement.id;
        var focusName = document.activeElement && document.activeElement.name;
        var b = body();
        b.classList.add('is-loading');
        b.setAttribute('aria-busy', 'true');

        fetch(urls.results + (query ? '?' + query : ''), {
            headers: { 'X-Requested-With': 'XMLHttpRequest', 'Accept': 'text/html' },
            credentials: 'same-origin', redirect: 'manual', signal: signal
        }).then(function (res) {
            if (res.type === 'opaqueredirect' || res.status === 401) { var e = new Error('session'); e.session = true; throw e; }
            if (!res.ok) throw new Error('HTTP ' + res.status);
            return res.text();
        }).then(function (html) {
            if (signal.aborted) return;
            var tpl = document.createElement('template');
            tpl.innerHTML = html;
            var fresh = tpl.content.getElementById('sl-body');
            if (!fresh) throw new Error('bad partial');
            body().replaceWith(fresh);
            icons(fresh);
            errorEl.classList.add('hidden');
            sessionEl.classList.add('hidden');
            var again = (focusId && document.getElementById(focusId))
                || (focusName && form() && form().querySelector('[name="' + focusName + '"]'));
            if (again && again.focus) again.focus({ preventScroll: true });
            document.dispatchEvent(new CustomEvent('sales:swapped'));
        }).catch(function (err) {
            if (signal.aborted || (err && err.name === 'AbortError')) return;
            if (err && err.session) sessionEl.classList.remove('hidden');
            else errorEl.classList.remove('hidden');
            var cur = body();
            cur.classList.remove('is-loading');
            cur.removeAttribute('aria-busy');
        });
    }

    document.addEventListener('change', function (e) {
        var el = e.target;
        if (!el || !el.form || el.form.id !== 'sl-filter' || !el.name) return;
        if (el.name === 'br') return; // the branches multi-select applies when its panel closes (below)
        // a branch change resets the cashier (cashiers belong to one branch)
        if (el.name === 'branch') {
            var cashier = el.form.querySelector('[name="cashier"]');
            if (cashier) cashier.value = '';
        }
        if (el.name === 'range') {
            var custom = el.value === 'custom';
            el.form.querySelectorAll('[data-sl-custom]').forEach(function (x) { x.classList.toggle('hidden', !custom); });
            el.form.querySelectorAll('[name="range"]').forEach(function (r) { var l = r.closest('label'); if (l) l.classList.toggle('on', r.checked); });
            if (custom) return; // wait for the two dates
        }
        if ((el.name === 'from' || el.name === 'to')) {
            var f = el.form.querySelector('[name="from"]'), t = el.form.querySelector('[name="to"]');
            if (!f.value || !t.value) return;
        }
        load(formQuery());
    });

    document.addEventListener('submit', function (e) {
        if (e.target && e.target.id === 'sl-filter') { e.preventDefault(); load(formQuery()); }
    });

    document.addEventListener('click', function (e) {
        if (e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
        var nav = e.target.closest('a[data-sl-nav]');
        if (nav && page.contains(nav)) {
            e.preventDefault();
            load(new URL(nav.href, location.href).search.replace(/^\?/, ''));
            return;
        }
        if (e.target.closest('[data-sl-retry]')) { e.preventDefault(); load(lastQuery); }
    });

    // multi-select «الفروع» (summary): a <details> of checkboxes — applied when it closes
    document.addEventListener('toggle', function (e) {
        var d = e.target;
        if (d && d.matches && d.matches('details[data-sl-multi]') && !d.open) {
            var q = formQuery();
            if (q !== lastQuery) load(q);
        }
    }, true);
})();
