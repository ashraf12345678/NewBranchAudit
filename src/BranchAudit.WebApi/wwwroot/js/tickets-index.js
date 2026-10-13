// 2026-10-13: Tickets page («التذاكر») — every filter without a page reload. Server-rendered partials, no framework.
//  • ONE filter state = the <form id="tk-filter"> (+ the top-bar search / period that join it with form="tk-filter").
//  • A change → fetch Tickets/Results (table part) and, only when period / city / branch changed, Tickets/Stats
//    (header + cards + charts) → swap them in. history.replaceState keeps the URL in sync (Back leaves the page).
//  • An AbortController cancels the previous request; on error the old results stay with «إعادة المحاولة»;
//    401 / a redirect (expired session) shows the session banner instead of a broken partial.
//  • Links inside the partials are real Tickets/Index URLs: data-tk-nav = "load this URL's filter in place";
//    data-tk-apply = a JSON patch of the filter (cards, donut). Without JS they simply navigate.
(function () {
    'use strict';
    var page = document.getElementById('tk-page');
    var form = document.getElementById('tk-filter');
    if (!page || !form) return;

    var resultsEl = document.getElementById('tk-results');
    var statsEl = document.getElementById('tk-stats');
    var errorEl = document.getElementById('tk-error');
    var sessionEl = document.getElementById('tk-session');
    var drawer = document.getElementById('tk-drawer');
    var drawerBody = drawer ? drawer.querySelector('[data-tk-drawer-body]') : null;
    // an ancestor of <main> creates a containing block for position:fixed — the panel lives under <body> so it covers
    // the whole window (top bar and sidebar included)
    if (drawer && drawer.parentElement !== document.body) document.body.appendChild(drawer);
    var urls = { index: page.dataset.indexUrl, results: page.dataset.resultsUrl, stats: page.dataset.statsUrl, preview: page.dataset.previewUrl };
    var text = window.tkText || {};
    var reduced = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    var STATS_KEYS = ['range', 'city', 'branch'];
    var DEFAULTS = { range: 'month', page: '1' };

    page.classList.add('tk-js');

    function icons(root) { if (window.lucide) window.lucide.createIcons(root ? { root: root } : undefined); }
    function controls() { return Array.prototype.slice.call(form.elements); }
    function control(name) { return controls().filter(function (el) { return el.name === name; }); }

    // ---------- state <-> form ----------
    function stateParams() {
        var p = new URLSearchParams();
        new FormData(form).forEach(function (value, key) {
            var v = String(value).trim();
            if (!v || DEFAULTS[key] === v) return;
            p.append(key, v);
        });
        return p;
    }

    function writeState(p) {
        controls().forEach(function (el) {
            if (!el.name) return;
            var values = p.getAll(el.name);
            if (el.type === 'radio') {
                var wanted = values.length ? values[0] : (DEFAULTS[el.name] || '');
                el.checked = el.value === wanted;
            } else if (el.type === 'checkbox') {
                el.checked = values.indexOf(el.value) !== -1;
            } else if (el.tagName === 'SELECT' || el.type === 'search' || el.type === 'date' || el.type === 'hidden' || el.type === 'text') {
                el.value = values.length ? values[0] : (el.name === 'page' ? '1' : '');
            }
        });
        syncUi();
    }

    function statsKey(p) { return STATS_KEYS.map(function (k) { return k + '=' + (p.get(k) || ''); }).join('&'); }

    function patchState(patch) {
        var p = stateParams();
        Object.keys(patch).forEach(function (key) {
            p.delete(key);
            var v = patch[key];
            (Array.isArray(v) ? v : v == null ? [] : [v]).forEach(function (x) { p.append(key, String(x)); });
        });
        p.delete('page');
        writeState(p);
    }

    // ---------- UI that mirrors the state ----------
    var tabs = form.querySelector('.tk-tabs');
    var pill = tabs ? tabs.querySelector('.tk-tab-pill') : null;
    function movePill() {
        if (!pill) return;
        var on = tabs.querySelector('.tk-tab.on');
        if (!on) { pill.style.opacity = '0'; return; }
        tabs.classList.add('has-pill');
        pill.style.opacity = '1';
        pill.style.left = on.offsetLeft + 'px';
        pill.style.width = on.offsetWidth + 'px';
    }

    function narrowBranches() {
        var city = (control('city')[0] || {}).value || '';
        var branch = control('branch')[0];
        if (!branch) return;
        Array.prototype.forEach.call(branch.options, function (o) {
            if (!o.value) return;
            o.hidden = !!city && (o.dataset.city || '') !== city;
        });
        if (branch.selectedOptions[0] && branch.selectedOptions[0].hidden) branch.value = '';
    }

    function syncUi() {
        controls().forEach(function (el) {
            if (el.type !== 'radio' && el.type !== 'checkbox') return;
            var label = el.closest('label');
            if (label && (label.classList.contains('tk-tab') || label.classList.contains('tk-toggle') || label.classList.contains('topbar-tab')))
                label.classList.toggle('on', el.checked);
        });
        narrowBranches();
        var from = control('from')[0], to = control('to')[0];
        if (from && to) { to.min = from.value || ''; from.max = to.value || ''; }
        movePill();
    }

    // ---------- loading ----------
    var ctrl = null;
    var lastStatsKey = statsKey(stateParams());

    function request(url, signal) {
        return fetch(url, {
            headers: { 'X-Requested-With': 'XMLHttpRequest', 'Accept': 'text/html' },
            credentials: 'same-origin',
            redirect: 'manual',
            signal: signal
        }).then(function (res) {
            if (res.type === 'opaqueredirect' || res.status === 401) { var e = new Error('session'); e.session = true; throw e; }
            if (res.status === 403) { var f = new Error('forbidden'); f.forbidden = true; throw f; }
            if (!res.ok) throw new Error('HTTP ' + res.status);
            return res.text();
        });
    }

    function setLoading(el, on) {
        if (!el) return;
        el.classList.toggle('is-loading', on);
        el.setAttribute('aria-busy', on ? 'true' : 'false');
    }

    function load(force) {
        var p = stateParams();
        var qs = p.toString();
        try { history.replaceState(history.state, '', urls.index + (qs ? '?' + qs : '')); } catch (e) { /* ignore */ }

        if (ctrl) ctrl.abort();
        ctrl = new AbortController();
        var signal = ctrl.signal;
        var key = statsKey(p);
        var needStats = force || key !== lastStatsKey;

        setLoading(resultsEl, true);
        if (needStats) setLoading(statsEl, true);
        var jobs = [request(urls.results + (qs ? '?' + qs : ''), signal).then(function (html) { if (!signal.aborted) swapResults(html); })];
        if (needStats)
            jobs.push(request(urls.stats + (qs ? '?' + qs : ''), signal).then(function (html) {
                if (signal.aborted) return;
                swapStats(html);
                lastStatsKey = key;
            }));

        Promise.all(jobs).then(function () {
            if (signal.aborted) return;
            errorEl.classList.add('hidden');
            sessionEl.classList.add('hidden');
        }).catch(function (err) {
            if (signal.aborted || (err && err.name === 'AbortError')) return;
            if (err && err.session) sessionEl.classList.remove('hidden');
            else errorEl.classList.remove('hidden');
        }).then(function () {
            if (signal.aborted) return;
            setLoading(resultsEl, false);
            setLoading(statsEl, false);
        });
    }

    function swapResults(html) {
        resultsEl.innerHTML = html;
        var countsEl = resultsEl.querySelector('[data-tk-counts]');
        if (countsEl) {
            try {
                var counts = JSON.parse(countsEl.textContent);
                form.querySelectorAll('[data-tk-count]').forEach(function (el) {
                    var v = counts[el.dataset.tkCount];
                    el.textContent = v == null ? '0' : v;
                });
            } catch (e) { /* keep the old counts */ }
        }
        // the page may have been clamped by the server (fewer pages now)
        var on = resultsEl.querySelector('.tk-pager-links a.on');
        var pageInput = control('page')[0];
        if (pageInput) pageInput.value = on ? on.textContent.trim() : '1';
        icons(resultsEl);
        if (!reduced) {
            var section = resultsEl.querySelector('.tk-results');
            if (section) section.classList.add('tk-enter');
        }
        movePill();
    }

    function swapStats(html) {
        var tpl = document.createElement('template');
        tpl.innerHTML = html;
        tpl.content.querySelectorAll('[data-tk-swap]').forEach(function (fresh) {
            var old = statsEl.querySelector('[data-tk-swap="' + fresh.dataset.tkSwap + '"]');
            if (old) old.replaceWith(fresh);
            else statsEl.appendChild(fresh);
        });
        icons(statsEl);
        charts.update(readChartData());
    }

    // ---------- events ----------
    var searchTimer = null;
    function onControlChange(e) {
        var el = e.target;
        if (!el || el.form !== form || !el.name) return;
        if (el.name === 'q') return; // handled by the debounced input listener
        if (el.name === 'city') narrowBranches();
        var pageInput = control('page')[0];
        if (pageInput && el.name !== 'page') pageInput.value = '1';
        syncUi();
        load(false);
    }
    document.addEventListener('change', onControlChange);

    document.addEventListener('input', function (e) {
        var el = e.target;
        if (!el || el.form !== form || el.name !== 'q') return;
        clearTimeout(searchTimer);
        searchTimer = setTimeout(function () {
            var pageInput = control('page')[0];
            if (pageInput) pageInput.value = '1';
            load(false);
        }, 300);
    });

    form.addEventListener('submit', function (e) {
        e.preventDefault();
        clearTimeout(searchTimer);
        load(false);
    });

    document.addEventListener('keydown', function (e) {
        if (e.key === '/' && !e.ctrlKey && !e.metaKey && !e.altKey) {
            var t = e.target;
            var typing = t && (t.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(t.tagName));
            if (typing) return;
            var search = document.querySelector('[data-tk-search]');
            if (search) { e.preventDefault(); search.focus(); search.select(); }
            return;
        }
        if (e.key === 'Escape' && drawer && !drawer.hidden) {
            // a modal opened from the panel closes first (its own handler); only close the panel when none is open
            if (document.querySelector('#resolve-ticket-overlay.flex, #reject-ticket-overlay.flex, .lbx:not([hidden])')) return;
            closePreview();
            return;
        }
        if (e.key === 'Enter' && e.target && e.target.matches && e.target.matches('tr[data-tk-row]')) {
            e.preventDefault();
            openPreview(e.target.dataset.tkRow);
        }
    });

    document.addEventListener('click', function (e) {
        if (e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
        var t = e.target;

        var nav = t.closest('a[data-tk-nav]');
        if (nav && page.contains(nav)) {
            e.preventDefault();
            writeState(new URL(nav.href, location.href).searchParams);
            load(false);
            return;
        }
        var apply = t.closest('[data-tk-apply]');
        if (apply && page.contains(apply)) {
            e.preventDefault();
            try { patchState(JSON.parse(apply.getAttribute('data-tk-apply'))); } catch (err) { return; }
            load(false);
            form.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth', block: 'start' });
            return;
        }
        if (t.closest('[data-tk-retry]')) {
            e.preventDefault();
            load(true);
            return;
        }
        if (t.closest('[data-tk-filters-toggle]')) {
            var open = form.classList.toggle('tk-filters-open');
            t.closest('[data-tk-filters-toggle]').setAttribute('aria-expanded', open ? 'true' : 'false');
            return;
        }
        if (t.closest('[data-tk-drawer-close]')) {
            closePreview();
            return;
        }
        var row = t.closest('tr[data-tk-row]');
        if (row && resultsEl.contains(row) && !t.closest('a, button, form, input, select, label')) {
            openPreview(row.dataset.tkRow);
        }
    });

    // every POST from this page (row, panel, modals) returns to the current filtered list
    document.addEventListener('submit', function (e) {
        var f = e.target;
        if (!f || f === form || !f.querySelectorAll) return;
        f.querySelectorAll('input.js-return-url').forEach(function (i) { i.value = location.pathname + location.search; });
    }, true);

    window.addEventListener('resize', movePill);

    // ---------- side panel ----------
    var previewCtrl = null, lastFocus = null, closeTimer = null;
    function openPreview(id) {
        if (!drawer || !id) return;
        clearTimeout(closeTimer);
        lastFocus = document.activeElement;
        drawerBody.innerHTML = '<div class="tk-drawer-loading" aria-label="' + (text.loading || '') + '"><span></span><span></span><span></span></div>';
        drawer.hidden = false;
        requestAnimationFrame(function () { requestAnimationFrame(function () { drawer.classList.add('open'); }); });
        drawer.querySelector('.tk-drawer-panel').focus();

        if (previewCtrl) previewCtrl.abort();
        previewCtrl = new AbortController();
        var signal = previewCtrl.signal;
        request(urls.preview + encodeURIComponent(id), signal).then(function (html) {
            if (signal.aborted) return;
            drawerBody.innerHTML = html;
            drawerBody.querySelectorAll('input.js-return-url').forEach(function (i) { i.value = location.pathname + location.search; });
            icons(drawerBody);
            var close = drawerBody.querySelector('[data-tk-drawer-close]');
            if (close) close.focus();
        }).catch(function (err) {
            if (signal.aborted || (err && err.name === 'AbortError')) return;
            if (err && err.session) { closePreview(); sessionEl.classList.remove('hidden'); return; }
            var msg = err && err.forbidden ? text.forbidden : text.previewError;
            drawerBody.innerHTML = '';
            var box = document.createElement('div');
            box.className = 'tk-drawer-loading';
            var p = document.createElement('p');
            p.className = 'tk-muted';
            p.textContent = msg || '';
            var btn = document.createElement('button');
            btn.type = 'button';
            btn.className = 'tk-btn tk-btn-ghost';
            btn.setAttribute('data-tk-drawer-close', '');
            btn.textContent = text.close || '×';
            box.appendChild(p);
            box.appendChild(btn);
            drawerBody.appendChild(box);
        });
    }

    function closePreview() {
        if (!drawer || drawer.hidden) return;
        if (previewCtrl) previewCtrl.abort();
        drawer.classList.remove('open');
        closeTimer = setTimeout(function () { drawer.hidden = true; drawerBody.innerHTML = ''; }, reduced ? 0 : 280);
        if (lastFocus && lastFocus.focus) lastFocus.focus();
    }

    // ---------- charts (Chart.js 4, same CDN as the other homes) — updated in place, never rebuilt ----------
    function readChartData() {
        var el = statsEl.querySelector('[data-tk-swap="data"]');
        if (!el) return null;
        try { return JSON.parse(el.textContent); } catch (e) { return null; }
    }

    var charts = (function () {
        var trend = null, donut = null, data = null;
        function token(name, alpha) {
            var v = getComputedStyle(document.documentElement).getPropertyValue(name).trim().split(/\s+/).join(',');
            return alpha == null ? 'rgb(' + v + ')' : 'rgba(' + v + ',' + alpha + ')';
        }
        function rtl() { return document.documentElement.dir === 'rtl'; }
        function sliceValues(d) { return d.total > 0 ? d.slices.map(function (s) { return s.count; }) : [1]; }
        function sliceColors(d) { return d.total > 0 ? d.slices.map(function (s) { return token(s.tone); }) : [token('--rgb-surface-3')]; }

        function build() {
            if (typeof Chart === 'undefined' || !data) return;
            Chart.defaults.font.family = getComputedStyle(document.body).fontFamily;
            var anim = reduced ? false : { duration: 700 };
            var trendCanvas = document.getElementById('tk-trend');
            if (trendCanvas && !trend) {
                trend = new Chart(trendCanvas, {
                    type: 'line', // root type (the overdue set overrides it with 'bar') — without it the x axis is linear
                    data: { labels: data.labels, datasets: [] },
                    options: {
                        maintainAspectRatio: false, animation: anim, interaction: { mode: 'index', intersect: false },
                        plugins: { legend: { display: false }, tooltip: { rtl: rtl() } },
                        scales: {
                            // newest week on the start side: right in RTL, left in LTR (same as the executive trend)
                            x: { reverse: !rtl(), grid: { display: false }, border: { display: false }, ticks: { maxTicksLimit: 5, autoSkip: true, maxRotation: 0, font: { size: 10 } } },
                            y: { position: rtl() ? 'left' : 'right', beginAtZero: true, border: { display: false }, ticks: { precision: 0, maxTicksLimit: 4, font: { size: 10 } } }
                        }
                    }
                });
                setTrendData(); recolor();
            }
            var donutCanvas = document.getElementById('tk-donut');
            if (donutCanvas && !donut) {
                donut = new Chart(donutCanvas, {
                    type: 'doughnut',
                    data: { labels: [], datasets: [{ data: [], borderWidth: 2, hoverOffset: 4 }] },
                    options: {
                        maintainAspectRatio: false, cutout: '68%', animation: reduced ? false : { animateRotate: true, duration: 700 },
                        plugins: { legend: { display: false }, tooltip: { rtl: rtl(), enabled: true, filter: function () { return data && data.total > 0; } } },
                        onClick: function (evt, elements) {
                            if (!elements.length || !data || data.total === 0) return;
                            var slice = data.slices[elements[0].index];
                            if (!slice) return;
                            patchState({ status: slice.status });
                            load(false);
                        },
                        onHover: function (evt, elements) { evt.native.target.style.cursor = elements.length && data && data.total > 0 ? 'pointer' : 'default'; }
                    }
                });
                setDonutData(); recolor();
            }
        }
        function setTrendData() {
            if (!trend) return;
            trend.data.labels = data.labels;
            var sets = [
                { key: 'overdue', type: 'bar', label: data.text.overdue, data: data.overdue, order: 3, barThickness: 4, borderRadius: 2 },
                { key: 'opened', type: 'line', label: data.text.opened, data: data.opened, order: 1, fill: true, cubicInterpolationMode: 'monotone', borderWidth: 2.2, pointRadius: 0, pointHoverRadius: 4 },
                { key: 'closed', type: 'line', label: data.text.closed, data: data.closed, order: 2, fill: false, cubicInterpolationMode: 'monotone', borderWidth: 2.2, pointRadius: 0, pointHoverRadius: 4 }
            ];
            if (trend.data.datasets.length !== sets.length) trend.data.datasets = sets;
            else sets.forEach(function (s, i) { trend.data.datasets[i].data = s.data; trend.data.datasets[i].label = s.label; });
        }
        function setDonutData() {
            if (!donut) return;
            donut.data.labels = data.slices.map(function (s) { return s.label; });
            donut.data.datasets[0].data = sliceValues(data);
            donut.data.datasets[0].backgroundColor = sliceColors(data);
        }
        function recolor() {
            if (trend) {
                var ctx = trend.ctx;
                var fill = ctx.createLinearGradient(0, 0, 0, 240);
                fill.addColorStop(0, token('--rgb-chart-1', .22));
                fill.addColorStop(1, token('--rgb-chart-1', 0));
                var ds = trend.data.datasets;
                ds[0].backgroundColor = token('--rgb-danger', .35);
                ds[1].borderColor = token('--rgb-chart-1'); ds[1].backgroundColor = fill; ds[1].pointBackgroundColor = token('--rgb-chart-1');
                ds[2].borderColor = token('--rgb-navy-chart'); ds[2].pointBackgroundColor = token('--rgb-navy-chart');
                trend.options.scales.x.ticks.color = token('--rgb-text-muted');
                trend.options.scales.y.ticks.color = token('--rgb-text-faint');
                trend.options.scales.y.grid = { color: token('--rgb-border') };
            }
            if (donut) {
                donut.data.datasets[0].backgroundColor = sliceColors(data);
                donut.data.datasets[0].borderColor = token('--rgb-surface');
            }
        }
        return {
            init: function (d) { data = d; build(); },
            update: function (d) {
                if (!d) return;
                data = d;
                if (!trend && !donut) { build(); return; }
                setTrendData(); setDonutData(); recolor();
                if (trend) trend.update();
                if (donut) donut.update();
            },
            theme: function () {
                if (!data) return;
                recolor();
                if (trend) trend.update('none');
                if (donut) donut.update('none');
            }
        };
    })();

    charts.init(readChartData());
    document.addEventListener('raqib:themechange', function () { charts.theme(); });
    if (document.fonts && document.fonts.ready) document.fonts.ready.then(function () { charts.theme(); movePill(); });

    // ---------- numbers count up on first load only ----------
    if (!reduced) {
        statsEl.querySelectorAll('[data-countup]').forEach(function (el) {
            var target = parseInt(el.dataset.countup, 10);
            if (!(target > 0)) return;
            var start = null, duration = 700;
            function step(ts) {
                if (start === null) start = ts;
                var k = Math.min(1, (ts - start) / duration);
                el.textContent = String(Math.round(target * (1 - Math.pow(1 - k, 3))));
                if (k < 1) requestAnimationFrame(step);
                else el.textContent = String(target);
            }
            el.textContent = '0';
            requestAnimationFrame(step);
        });
    }

    syncUi();
})();
