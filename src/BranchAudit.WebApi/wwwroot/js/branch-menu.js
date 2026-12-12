// 2026-11-28: «منيو الفرع» — client-side filter chips (no reload), live «سعر مخصص» / ±X% highlight on the price inputs,
// the row look when «يُباع» is switched, and the unsaved-changes guard. The server decides everything on save
// (BranchMenuService: ±X% asks for confirmation, never blocks); this only previews it. Band rule mirrors
// RecipeCosting.IsOutsideWarnBand: |branch − hq| ÷ hq × 100 > X (any different price when hq = 0).
(function () {
    'use strict';
    var page = document.querySelector('[data-bm-page]');
    if (!page) return;
    var form = document.getElementById('bm-form');
    var warn = parseFloat(page.getAttribute('data-warn')) || 0;
    var dirty = false, submitting = false;

    function num(v) { var n = parseFloat(String(v || '').replace(',', '.')); return isFinite(n) ? n : null; }

    function outside(hq, p) {
        if (p == null) return false;
        if (hq > 0) return Math.abs((p - hq) / hq * 100) > warn;
        return p !== hq;
    }

    function refreshPrice(inp) {
        var hq = num(inp.getAttribute('data-hq')) || 0;
        var p = num(inp.value);
        var custom = p != null && Math.abs(p - hq) > 0.0001;
        inp.classList.toggle('is-custom', custom);
        inp.classList.toggle('is-outside', custom && outside(hq, p));
        var tag = inp.parentElement.querySelector('[data-bm-custom-tag]');
        if (tag) tag.hidden = !custom;
        var row = inp.closest('[data-bm-row]');
        if (row) row.setAttribute('data-custom', row.querySelector('input.is-custom') ? '1' : '0');
    }

    var current = (page.querySelector('[data-bm-chips] .is-on') || {}).getAttribute ? page.querySelector('[data-bm-chips] .is-on').getAttribute('data-bm-filter') : 'all';
    function applyFilter() {
        page.querySelectorAll('[data-bm-row]').forEach(function (r) {
            var a = r.getAttribute('data-available') === '1', c = r.getAttribute('data-custom') === '1';
            r.hidden = !(current === 'all' || (current === 'available' && a) || (current === 'hidden' && !a) || (current === 'custom' && c));
        });
    }

    page.querySelectorAll('[data-bm-filter]').forEach(function (chip) {
        chip.addEventListener('click', function (e) {
            e.preventDefault();
            current = chip.getAttribute('data-bm-filter');
            page.querySelectorAll('[data-bm-filter]').forEach(function (c) { c.classList.toggle('is-on', c === chip); });
            applyFilter();
        });
    });

    if (form) {
        form.addEventListener('input', function (e) {
            if (e.target.matches('[data-bm-price]')) { refreshPrice(e.target); dirty = true; }
        });
        form.addEventListener('change', function (e) {
            if (e.target.matches('[data-bm-available]')) {
                var row = e.target.closest('[data-bm-row]');
                row.setAttribute('data-available', e.target.checked ? '1' : '0');
                row.classList.toggle('is-off', !e.target.checked);
                dirty = true;
            }
        });
        form.addEventListener('submit', function () { submitting = true; });
        document.querySelectorAll('button[form="bm-form"]').forEach(function (b) { b.addEventListener('click', function () { submitting = true; }); });
    }
    window.addEventListener('beforeunload', function (e) {
        if (dirty && !submitting) { e.preventDefault(); e.returnValue = ''; return ''; }
    });
    page.querySelectorAll('[data-bm-price]').forEach(refreshPrice);
})();
