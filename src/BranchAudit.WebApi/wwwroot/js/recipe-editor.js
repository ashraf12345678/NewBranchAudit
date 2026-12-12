// 2026-11-28: the recipe editor («وصفة المنتج», Products/Edit) — item picker, add/remove ingredients and sizes, per-size
// override inputs, the LIVE cost preview, field renumbering on submit, and the unsaved-changes guard.
//
// The cost preview MIRRORS Application/Menu/RecipeCosting.cs — keep the two in sync:
//   cost per recipe unit = item.cost (already CostPerStockUnit ÷ RecipeUnitsPerStockUnit, computed on the server);
//   effective qty = per-size override if any (REPLACES), else qty × factor when «يتأثر بالحجم», else qty;
//   size cost = Σ qty × unit cost — «غير مكتمل» (no number) when ANY ingredient has no cost;
//   net price = price ÷ (1 + VAT%) when prices include VAT, else price;
//   cost % = cost ÷ net; margin % = (net − cost) ÷ net; base size = first with factor 1, else the first.
// The server re-computes everything on save; this is only the preview.
(function () {
    'use strict';
    var form = document.querySelector('[data-mn-editor]');
    var dataEl = document.getElementById('mn-data');
    if (!form || !dataEl) return;
    var data = JSON.parse(dataEl.textContent);
    var T = data.text;
    var itemsById = {};
    data.items.forEach(function (it) { itemsById[it.id] = it; });

    var linesBody = form.querySelector('[data-mn-lines]');
    var sizesBody = form.querySelector('[data-mn-sizes]');
    var lineTpl = document.getElementById('mn-line-template');
    var sizeTpl = document.getElementById('mn-size-template');
    var dirty = false, submitting = false;

    function num(v) { var n = parseFloat(String(v || '').replace(',', '.')); return isFinite(n) ? n : null; }
    function amount(v) { return v == null ? '—' : (Math.round(v * 100) / 100).toFixed(2); }
    function pct(v) { return v == null ? '—' : (Math.round(v * 10) / 10).toFixed(1) + '%'; }
    function tone(p) { return p == null ? 'muted' : p <= data.target ? 'success' : p > data.high ? 'danger' : 'warning'; }
    function fmt(s, a) { return String(s).replace('{0}', a); }
    function unitCost(v) { return v == null ? '—' : (Math.round(v * 10000) / 10000).toFixed(3).replace(/(\.\d{3}\d*?)0+$/, '$1'); }

    function sizeRows() { return Array.prototype.slice.call(sizesBody.querySelectorAll('[data-mn-size]')); }
    function lineRows() { return Array.prototype.slice.call(linesBody.querySelectorAll('[data-mn-line]')); }

    function sizesData() {
        return sizeRows().map(function (r) {
            return {
                row: r,
                name: (r.querySelector('[data-mn-size-name]').value || '').trim() || '—',
                factor: num(r.querySelector('[data-mn-factor]').value),
                price: num(r.querySelector('[data-mn-price]').value)
            };
        });
    }

    function baseIndex(sizes) {
        for (var i = 0; i < sizes.length; i++) if (sizes[i].factor === 1) return i;
        return 0;
    }

    function linesData() {
        return lineRows().map(function (r) {
            var id = num(r.querySelector('[data-mn-item-id]').value);
            var overrides = Array.prototype.slice.call(r.querySelectorAll('[data-mn-override]')).map(function (inp) { return num(inp.value); });
            return {
                row: r, itemId: id, item: id != null ? itemsById[id] : null,
                qty: num(r.querySelector('[data-mn-qty]').value),
                scales: r.querySelector('[data-mn-scales]').checked,
                overrides: overrides
            };
        });
    }

    // ── the mirror of RecipeCosting.CostForSize
    function costForSize(lines, factor, sizeIdx) {
        var total = 0, missing = [], perLine = [];
        lines.forEach(function (l) {
            if (l.itemId == null) { perLine.push(null); return; }
            var ov = l.overrides[sizeIdx];
            var q = ov != null ? ov : (l.scales ? (l.qty || 0) * (factor || 0) : (l.qty || 0));
            var uc = l.item ? l.item.cost : null;
            if (uc == null) { missing.push(l.item ? l.item.name : '#' + l.itemId); perLine.push(null); return; }
            var c = q * uc;
            total += c;
            perLine.push(c);
        });
        return { total: missing.length ? null : total, missing: missing, perLine: perLine };
    }

    function netPrice(p) { return p == null ? null : (data.includeVat && data.vat > 0 ? p / (1 + data.vat / 100) : p); }

    function recalc() {
        var sizes = sizesData(), lines = linesData();
        var b = baseIndex(sizes);
        sizes.forEach(function (s, i) {
            s.row.classList.toggle('is-base', i === b);
            var tag = s.row.querySelector('[data-mn-base-tag]');
            if (tag) tag.hidden = i !== b;
        });
        var baseName = sizes[b] ? sizes[b].name : '—';
        var basis = document.querySelector('[data-mn-basis]');
        if (basis) basis.textContent = fmt(T.basis, baseName);
        form.querySelector('[data-mn-no-lines]').classList.toggle('hidden', lines.length > 0);
        refreshOverrideLabels(sizes);
        if (!data.costs) return;

        var server = document.querySelector('[data-mn-missing-server]');
        if (server) server.hidden = true;
        sizes.forEach(function (s, i) {
            var r = costForSize(lines, s.factor, i);
            var net = netPrice(s.price);
            var cp = r.total != null && net ? r.total / net * 100 : null;
            var cell = s.row.querySelector('[data-mn-size-cost]');
            if (cell) cell.textContent = lines.length === 0 ? '—' : r.total == null ? T.incomplete : amount(r.total);
            var pc = s.row.querySelector('[data-mn-size-pct]');
            if (pc) pc.innerHTML = '<span class="inv-pill inv-tone-' + tone(cp) + '">' + pct(cp) + '</span>';
            if (i !== b) return;
            lines.forEach(function (l, k) {
                var uc = l.row.querySelector('[data-mn-unit-cost]');
                if (uc) uc.textContent = unitCost(l.item ? l.item.cost : null);
                var lc = l.row.querySelector('[data-mn-line-cost]');
                if (lc) lc.textContent = l.itemId == null ? '—' : r.perLine[k] == null ? T.incomplete : amount(r.perLine[k]);
            });
            var tot = form.querySelector('[data-mn-total]');
            if (tot) tot.textContent = lines.length === 0 ? '—' : r.total == null ? T.incomplete : amount(r.total);
            var tl = form.querySelector('[data-mn-total-label]');
            if (tl) tl.textContent = fmt(T.totalFor, baseName);
            var heroLabel = document.querySelector('[data-mn-hero-label]');
            if (heroLabel) heroLabel.textContent = fmt(T.costOf, baseName);
            var heroCost = document.querySelector('[data-mn-hero-cost]');
            if (heroCost) heroCost.textContent = lines.length === 0 ? '—' : r.total == null ? T.incomplete : amount(r.total);
            var heroPrice = document.querySelector('[data-mn-hero-price]');
            if (heroPrice) heroPrice.textContent = amount(s.price);
            var heroMargin = document.querySelector('[data-mn-hero-margin]');
            if (heroMargin) {
                var mp = r.total != null && net ? (net - r.total) / net * 100 : null;
                heroMargin.textContent = pct(mp);
                heroMargin.classList.toggle('is-good', mp == null || mp >= 100 - data.high);
                heroMargin.classList.toggle('is-bad', mp != null && mp < 100 - data.high);
            }
            var wrap = form.querySelector('[data-mn-missing-wrap]');
            var miss = form.querySelector('[data-mn-missing]');
            if (wrap && miss) {
                wrap.hidden = r.missing.length === 0;
                miss.textContent = r.missing.join('، ');
            }
        });
    }

    // ── per-size override inputs in every line (one per size, in size order)
    function refreshOverrideLabels(sizes) {
        lineRows().forEach(function (r) {
            var box = r.querySelector('[data-mn-overrides]');
            var labels = box.querySelectorAll('label');
            labels.forEach(function (lab, i) {
                if (sizes[i]) lab.firstChild.nodeValue = sizes[i].name + ' ';
            });
        });
    }

    function overrideLabel(name, idx, value) {
        var lab = document.createElement('label');
        lab.appendChild(document.createTextNode(name + ' '));
        var inp = document.createElement('input');
        inp.type = 'number'; inp.min = '0'; inp.step = 'any';
        inp.className = 'inv-input mn-num-input';
        inp.setAttribute('data-mn-override', String(idx));
        if (value != null) inp.value = value;
        lab.appendChild(inp);
        return lab;
    }

    function buildOverrides(row) {
        var box = row.querySelector('[data-mn-overrides]');
        box.innerHTML = '';
        sizesData().forEach(function (s, i) { box.appendChild(overrideLabel(s.name, i, null)); });
    }

    // ── item picker
    function usedIds(except) {
        var ids = {};
        lineRows().forEach(function (r) {
            if (r === except) return;
            var v = r.querySelector('[data-mn-item-id]').value;
            if (v) ids[v] = true;
        });
        return ids;
    }

    function closePickers() { document.querySelectorAll('.mn-picker-list').forEach(function (l) { l.remove(); }); }

    function choose(row, it) {
        var hidden = row.querySelector('[data-mn-item-id]');
        var search = row.querySelector('[data-mn-item-search]');
        var old = row.querySelector('[data-mn-unbridged]');
        if (old) old.remove();
        search.value = it.name;
        if (!it.bridged) {
            hidden.value = '';
            var warn = document.createElement('span');
            warn.className = 'mn-unbridged';
            warn.setAttribute('data-mn-unbridged', '');
            warn.appendChild(document.createTextNode(T.completeUnit + ' — '));
            var a = document.createElement('a');
            a.href = it.url; a.target = '_blank'; a.rel = 'noopener'; a.textContent = it.name;
            warn.appendChild(a);
            row.querySelector('.mn-picker').after(warn);
            row.querySelector('[data-mn-unit]').textContent = '—';
        } else {
            hidden.value = it.id;
            row.querySelector('[data-mn-unit]').textContent = it.unit;
            var q = row.querySelector('[data-mn-qty]');
            if (!q.value) q.focus();
        }
        closePickers();
        dirty = true;
        recalc();
    }

    function openPicker(row) {
        closePickers();
        var search = row.querySelector('[data-mn-item-search]');
        var term = (search.value || '').trim().toLowerCase();
        var used = usedIds(row);
        var list = document.createElement('div');
        list.className = 'mn-picker-list';
        list.setAttribute('role', 'listbox');
        var shown = 0;
        data.items.forEach(function (it) {
            if (shown >= 40 || used[it.id]) return;
            var hay = (it.name + ' ' + (it.erp || '')).toLowerCase();
            if (term && hay.indexOf(term) < 0) return;
            var b = document.createElement('button');
            b.type = 'button';
            if (!it.bridged) b.className = 'is-unbridged';
            var n = document.createElement('span'); n.textContent = it.name + (it.erp ? ' · ' + it.erp : '');
            var m = document.createElement('span'); m.className = 'meta';
            m.textContent = it.bridged ? it.unit + (data.costs && it.cost != null ? ' · ' + unitCost(it.cost) : '') : T.completeUnit;
            b.appendChild(n); b.appendChild(m);
            b.addEventListener('mousedown', function (e) { e.preventDefault(); choose(row, it); });
            list.appendChild(b);
            shown++;
        });
        if (!shown) {
            var empty = document.createElement('div');
            empty.className = 'inv-empty';
            empty.textContent = T.noMatch;
            list.appendChild(empty);
        }
        row.querySelector('.mn-picker').appendChild(list);
    }

    linesBody.addEventListener('focusin', function (e) {
        if (e.target.matches('[data-mn-item-search]')) openPicker(e.target.closest('[data-mn-line]'));
    });
    linesBody.addEventListener('input', function (e) {
        if (e.target.matches('[data-mn-item-search]')) {
            var row = e.target.closest('[data-mn-line]');
            row.querySelector('[data-mn-item-id]').value = '';
            openPicker(row);
        }
    });
    linesBody.addEventListener('keydown', function (e) {
        if (!e.target.matches('[data-mn-item-search]')) return;
        var list = e.target.closest('.mn-picker').querySelector('.mn-picker-list');
        if (!list) return;
        var btns = Array.prototype.slice.call(list.querySelectorAll('button'));
        var at = btns.findIndex(function (b) { return b.classList.contains('is-active'); });
        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
            e.preventDefault();
            if (at >= 0) btns[at].classList.remove('is-active');
            at = e.key === 'ArrowDown' ? Math.min(btns.length - 1, at + 1) : Math.max(0, at - 1);
            if (btns[at]) { btns[at].classList.add('is-active'); btns[at].scrollIntoView({ block: 'nearest' }); }
        } else if (e.key === 'Enter') {
            e.preventDefault();
            var pick = btns[at >= 0 ? at : 0];
            if (pick) pick.dispatchEvent(new MouseEvent('mousedown'));
        } else if (e.key === 'Escape') {
            closePickers();
        }
    });
    document.addEventListener('click', function (e) { if (!e.target.closest('.mn-picker')) closePickers(); });

    // ── add / remove
    form.querySelector('[data-mn-add-line]').addEventListener('click', function () {
        if (lineRows().length >= data.maxLines) { alertInline(T.maxLines); return; }
        var row = lineTpl.content.firstElementChild.cloneNode(true);
        linesBody.appendChild(row);
        buildOverrides(row);
        if (window.lucide) window.lucide.createIcons();
        row.querySelector('[data-mn-item-search]').focus();
        dirty = true;
        recalc();
    });
    form.querySelector('[data-mn-add-size]').addEventListener('click', function () {
        if (sizeRows().length >= data.maxSizes) { alertInline(T.maxSizes); return; }
        var row = sizeTpl.content.firstElementChild.cloneNode(true);
        sizesBody.appendChild(row);
        var idx = sizeRows().length - 1;
        lineRows().forEach(function (r) { r.querySelector('[data-mn-overrides]').appendChild(overrideLabel('—', idx, null)); });
        if (window.lucide) window.lucide.createIcons();
        row.querySelector('[data-mn-size-name]').focus();
        dirty = true;
        recalc();
    });
    form.addEventListener('click', function (e) {
        var rl = e.target.closest('[data-mn-remove-line]');
        if (rl) { rl.closest('[data-mn-line]').remove(); dirty = true; recalc(); return; }
        var rs = e.target.closest('[data-mn-remove-size]');
        if (rs) {
            var row = rs.closest('[data-mn-size]');
            var idx = sizeRows().indexOf(row);
            row.remove();
            lineRows().forEach(function (r) {
                var labs = r.querySelectorAll('[data-mn-overrides] label');
                if (labs[idx]) labs[idx].remove();
                r.querySelectorAll('[data-mn-override]').forEach(function (inp, i) { inp.setAttribute('data-mn-override', String(i)); });
            });
            dirty = true;
            recalc();
        }
    });

    function alertInline(msg) {
        var n = document.createElement('div');
        n.className = 'inv-note is-warning';
        n.setAttribute('role', 'status');
        n.textContent = msg;
        form.prepend(n);
        setTimeout(function () { n.remove(); }, 4000);
    }

    form.addEventListener('input', function (e) {
        if (e.target.matches('[data-mn-item-search]')) return;
        dirty = true;
        if (e.target.matches('[data-mn-name]')) {
            var t = document.querySelector('[data-mn-title]');
            if (t) t.textContent = e.target.value;
        }
        recalc();
    });
    form.addEventListener('change', function () { dirty = true; recalc(); });

    // ── submit: renumber Lines[n] / Sizes[n] and write the overrides as hidden fields
    function setName(el, prefix, n) {
        var prop = el.getAttribute('data-name');
        if (!prop) {
            var m = /^\w+\[\d+\]\.(\w+)$/.exec(el.name || '');
            if (!m) return;
            prop = m[1];
            el.setAttribute('data-name', prop);
        }
        el.name = prefix + '[' + n + '].' + prop;
    }

    form.addEventListener('submit', function () {
        submitting = true;
        lineRows().forEach(function (r, n) { r.querySelectorAll('input[name], input[data-name]').forEach(function (el) { setName(el, 'Lines', n); }); });
        sizeRows().forEach(function (r, n) { r.querySelectorAll('input[name], input[data-name]').forEach(function (el) { setName(el, 'Sizes', n); }); });
        form.querySelectorAll('.mn-ov-hidden').forEach(function (el) { el.remove(); });
        var k = 0;
        lineRows().forEach(function (r) {
            var id = r.querySelector('[data-mn-item-id]').value;
            if (!id) return;
            r.querySelectorAll('[data-mn-override]').forEach(function (inp) {
                if (inp.value === '') return;
                [['SizeIndex', inp.getAttribute('data-mn-override')], ['ItemId', id], ['Quantity', inp.value]].forEach(function (pair) {
                    var h = document.createElement('input');
                    h.type = 'hidden'; h.className = 'mn-ov-hidden';
                    h.name = 'Overrides[' + k + '].' + pair[0]; h.value = pair[1];
                    form.appendChild(h);
                });
                k++;
            });
        });
    });

    window.addEventListener('beforeunload', function (e) {
        if (dirty && !submitting) { e.preventDefault(); e.returnValue = T.unsaved; return T.unsaved; }
    });
    document.querySelectorAll('[data-mn-leave]').forEach(function (el) {
        el.addEventListener('click', function () { if (el.type === 'submit') submitting = true; });
    });

    recalc();
})();
