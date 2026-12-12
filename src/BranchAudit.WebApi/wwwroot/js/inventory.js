// 2026-11-22: Inventory («المخزن»), phase 1 — progressive enhancement only. Every page works as a plain form without
// this file; the server re-checks every rule (StockRequestService / StockRequestRules).
//   • steppers − [n] +            (basket, inbox panel, receipt)
//   • basket: search, section chips, live «سلة الطلب», «طلب إضافي» note
//   • inbox: row click → swap the side panel (StockInbox/Panel) without a reload
//   • receipt: per-line status (مطابق / فرق n / جزئي / تالف), summary counts, photo hint, button label
(function () {
    'use strict';

    var text = {};
    try { text = JSON.parse((document.getElementById('inv-text') || {}).textContent || '{}'); } catch (e) { text = {}; }
    function fmt(s, a) { return String(s || '').replace('{0}', a); }
    function num(v) { var n = parseFloat(String(v).replace(',', '.')); return isFinite(n) ? n : 0; }
    function show(n) { return String(Math.round(n * 1000) / 1000); }

    // ------------------------------------------------------------------ steppers
    function initSteppers(root) {
        root.querySelectorAll('[data-inv-stepper]').forEach(function (st) {
            if (st.dataset.invReady) return;
            st.dataset.invReady = '1';
            var input = st.querySelector('input');
            var max = st.dataset.max !== undefined ? num(st.dataset.max) : null;
            function sync() {
                var v = num(input.value);
                st.classList.toggle('is-on', v > 0);
                st.classList.toggle('is-bad', v < 0 || (max !== null && v > max));
                input.dispatchEvent(new CustomEvent('inv:qty', { bubbles: true }));
            }
            st.querySelectorAll('[data-step]').forEach(function (b) {
                b.addEventListener('click', function () {
                    var v = Math.max(0, num(input.value) + num(b.dataset.step));
                    if (max !== null) v = Math.min(v, max);
                    input.value = show(v);
                    sync();
                });
            });
            input.addEventListener('input', sync);
            input.addEventListener('change', sync);
        });
    }
    initSteppers(document);

    // ------------------------------------------------------------------ basket («طلب بضاعة»)
    var basket = document.querySelector('[data-inv-basket]');
    if (basket) {
        var rows = Array.prototype.slice.call(basket.querySelectorAll('[data-inv-item]'));
        var list = basket.querySelector('[data-inv-basket-list]');
        var count = basket.querySelector('[data-inv-basket-count]');
        var search = basket.querySelector('[data-inv-search]');
        var noResults = basket.querySelector('[data-inv-noresults]');
        var section = 'all';

        function renderBasket() {
            var picked = rows.filter(function (r) { return num(r.querySelector('input').value) > 0; });
            rows.forEach(function (r) { r.classList.toggle('is-picked', num(r.querySelector('input').value) > 0); });
            count.textContent = fmt(text.items, picked.length);
            list.textContent = '';
            if (picked.length === 0) {
                var p = document.createElement('p');
                p.className = 'inv-muted text-sm';
                p.textContent = text.empty || '';
                list.appendChild(p);
                return;
            }
            picked.forEach(function (r) {
                var div = document.createElement('div');
                var dt = document.createElement('dt');
                dt.textContent = r.dataset.name;
                var dd = document.createElement('dd');
                dd.textContent = show(num(r.querySelector('input').value)) + ' ';
                var uom = document.createElement('span');
                uom.className = 'inv-ltr';
                uom.textContent = r.dataset.uom;
                dd.appendChild(uom);
                div.appendChild(dt);
                div.appendChild(dd);
                list.appendChild(div);
            });
        }

        function filter() {
            var q = (search.value || '').trim().toLowerCase();
            var visibleSections = {};
            var any = false;
            rows.forEach(function (r) {
                var ok = (section === 'all' || r.dataset.section === section) && (!q || r.dataset.search.indexOf(q) >= 0);
                r.hidden = !ok;
                if (ok) { visibleSections[r.dataset.section] = true; any = true; }
            });
            basket.querySelectorAll('[data-inv-section-row]').forEach(function (h) { h.hidden = !visibleSections[h.dataset.invSectionRow]; });
            if (noResults) noResults.hidden = any;
        }

        basket.addEventListener('inv:qty', renderBasket);
        search.addEventListener('input', filter);
        basket.querySelectorAll('[data-inv-section]').forEach(function (chip) {
            chip.addEventListener('click', function () {
                section = chip.dataset.invSection;
                basket.querySelectorAll('[data-inv-section]').forEach(function (c) { c.classList.toggle('is-on', c === chip); });
                filter();
            });
        });

        // 2026-11-28 (phase 2): «أضف كل الأصناف تحت الحد» — one line per item below its branch minimum, qty = enough to
        // reach it (data-suggest, computed on the server); an item already in the basket keeps the quantity typed.
        var addBelow = basket.querySelector('[data-inv-add-below]');
        if (addBelow) {
            addBelow.addEventListener('click', function () {
                rows.forEach(function (r) {
                    var s = num(r.dataset.suggest || '0');
                    var input = r.querySelector('input');
                    if (s > 0 && num(input.value) <= 0) {
                        input.value = show(s);
                        input.dispatchEvent(new Event('input', { bubbles: true }));
                    }
                });
                renderBasket();
            });
        }

        // «طلب إضافي» = same day: show the note, and default «مطلوب وصوله قبل» to today when empty.
        var extraNote = basket.querySelector('[data-inv-extra-note]');
        var needed = basket.querySelector('[data-inv-needed]');
        basket.querySelectorAll('[data-inv-kind]').forEach(function (radio) {
            radio.addEventListener('change', function () {
                var extra = radio.checked && radio.value === 'Extra';
                if (radio.checked) extraNote.hidden = !extra;
                if (extra && needed && !needed.value) needed.value = needed.dataset.today;
            });
        });
    }

    // ------------------------------------------------------------------ inbox («طلبات الفروع»)
    var inbox = document.querySelector('[data-inv-inbox]');
    if (inbox) {
        var panel = document.getElementById('inv-panel');
        var controller = null;
        inbox.addEventListener('click', function (e) {
            var row = e.target.closest('[data-inv-row]');
            if (!row || e.ctrlKey || e.metaKey || e.shiftKey || e.button === 1) return;
            var link = row.querySelector('[data-inv-row-link]');
            e.preventDefault();
            if (controller) controller.abort();
            controller = new AbortController();
            var id = row.dataset.invRow;
            fetch(inbox.dataset.panelUrl + '?id=' + encodeURIComponent(id), { headers: { 'X-Requested-With': 'XMLHttpRequest' }, signal: controller.signal, credentials: 'same-origin' })
                .then(function (res) {
                    if (res.redirected || res.status === 401) { window.location.href = link.href; return null; }
                    if (!res.ok) throw new Error(res.status);
                    return res.text();
                })
                .then(function (html) {
                    if (html === null) return;
                    panel.innerHTML = html;
                    inbox.querySelectorAll('[data-inv-row]').forEach(function (r) { r.classList.toggle('is-selected', r === row); });
                    initSteppers(panel);
                    if (window.lucide && window.lucide.createIcons) window.lucide.createIcons();
                    if (history.replaceState) history.replaceState(null, '', link.href);
                })
                .catch(function (err) { if (err && err.name !== 'AbortError') window.location.href = link.href; });
        });
    }

    // ------------------------------------------------------------------ receipt («استلام الطلب»)
    var receive = document.querySelector('[data-inv-receive]');
    if (receive) {
        var lines = Array.prototype.slice.call(receive.querySelectorAll('[data-inv-recv]'));
        var photos = receive.querySelector('[data-inv-photos]');
        var photoHint = receive.querySelector('[data-inv-photo-hint]');
        var photoCount = receive.querySelector('[data-inv-photo-count]');
        var submit = receive.querySelector('[data-inv-recv-submit]');
        var sumMatch = receive.querySelector('[data-inv-sum-match]');
        var sumDiff = receive.querySelector('[data-inv-sum-diff]');

        function refresh() {
            var diffs = 0;
            lines.forEach(function (tr) {
                var sent = num(tr.dataset.sent), requested = num(tr.dataset.requested);
                var got = num(tr.querySelector('input[type=number]').value);
                var damaged = tr.querySelector('[data-inv-damaged]').checked;
                var pill = tr.querySelector('[data-inv-recv-status]');
                var note = tr.querySelector('.inv-recv-note .inv-input');
                var cls = 'inv-tone-success', label = text.match;
                if (damaged || got !== sent) {
                    diffs++;
                    cls = 'inv-tone-danger';
                    label = got !== sent ? fmt(text.diff, show(Math.abs(sent - got))) : text.damaged;
                } else if (sent < requested) {
                    cls = 'inv-tone-warning';
                    label = text.partial;
                }
                pill.className = 'inv-pill ' + cls;
                pill.textContent = label;
                note.classList.toggle('is-bad', cls === 'inv-tone-danger');
            });
            sumMatch.textContent = lines.length - diffs;
            sumDiff.textContent = diffs;
            submit.classList.toggle('inv-btn-primary', diffs === 0);
            submit.classList.toggle('inv-btn-danger', diffs > 0);
            submit.querySelector('span').textContent = diffs > 0 ? text.confirmDiff : text.confirm;
            photoHint.classList.toggle('inv-danger-text', diffs > 0 && !(photos.files && photos.files.length));
        }

        receive.addEventListener('inv:qty', refresh);
        receive.querySelectorAll('[data-inv-damaged]').forEach(function (c) { c.addEventListener('change', refresh); });
        photos.addEventListener('change', function () {
            photoCount.textContent = photos.files && photos.files.length ? '✓ ' + photos.files.length : '';
            refresh();
        });
        refresh();
    }
})();
