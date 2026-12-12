// 2026-10-21 (2026-10-24: per shift): «تسجيل الشيفت» — live feedback only; the server recomputes and re-checks everything.
//  • Commission per app = round(amount × rate / 100, 2), half away from zero — MIRRORS Application/Sales/SalesCommission
//    (done in integer cents so it never differs by a cent). «تطبيقات التوصيل» / «عبر التطبيق» = the sum of the app rows.
//  • The checks MIRROR Application/Sales/SalesEntryChecks (tolerance 0.01); «تقفيل الشيفت» is enabled only when all pass.
//  • «رفع ملف Excel» → SalesEntry/ParseExcel → fills the form (nothing is saved); invoice proof → UploadAttachments /
//    DeleteAttachment (partial swapped in). A 401 / redirect shows the session banner and keeps what was typed.
(function () {
    'use strict';
    var form = document.getElementById('sl-entry');
    if (!form) return;
    var text = {};
    try { text = JSON.parse(document.getElementById('sl-entry-text').textContent); } catch (e) { /* defaults */ }
    var locked = form.dataset.locked === 'true';
    var TOLERANCE_CENTS = 1;

    function $$(sel, root) { return Array.prototype.slice.call((root || form).querySelectorAll(sel)); }
    function token() { var t = form.querySelector('input[name="__RequestVerificationToken"]'); return t ? t.value : ''; }
    function icons(root) { if (window.lucide) window.lucide.createIcons(root ? { root: root } : undefined); }

    // ---------- numbers ----------
    function parse(v) {
        if (v == null) return null;
        var s = String(v).trim().replace(/[٠-٩]/g, function (d) { return String(d.charCodeAt(0) - 0x0660); })
            .replace(/٫/g, '.').replace(/[,٬\s]/g, '');
        if (!s) return null;
        var n = Number(s);
        return isFinite(n) ? n : null;
    }
    function cents(v) { var n = parse(v); return n == null ? 0 : Math.round(n * 100); }
    function money(c) {
        var neg = c < 0; c = Math.abs(c);
        var s = (Math.floor(c / 100)).toString().replace(/\B(?=(\d{3})+(?!\d))/g, ',') + '.' + String(c % 100).padStart(2, '0');
        return (neg ? '-' : '') + s;
    }
    function int(v) { var n = parse(v); return n == null ? 0 : Math.round(n); }
    // SalesCommission.Commission: amount × rate% → cents, half away from zero (amounts are never negative here)
    function commissionCents(amountCents, rate) {
        var basis = Math.round(rate * 100); // 18.5% → 1850
        var n = amountCents * basis;        // exact integer
        return Math.sign(n) * Math.floor((Math.abs(n) + 5000) / 10000);
    }

    function formatInput(el) {
        if (el.dataset.slNum !== 'money') return;
        var n = parse(el.value);
        if (n != null) el.value = money(Math.round(n * 100));
    }

    // ---------- live totals + checks ----------
    function sum(sel) { return $$(sel).reduce(function (a, el) { return a + cents(el.value); }, 0); }

    function recompute() {
        var gross = cents((form.querySelector('[data-sl-gross]') || {}).value);
        var appsAmount = 0, appsOrders = 0, commission = 0;
        $$('[data-sl-app]').forEach(function (row) {
            var a = cents(row.querySelector('[data-sl-app-amount]').value);
            var o = int(row.querySelector('[data-sl-app-orders]').value);
            appsAmount += a; appsOrders += o;
            var hint = row.querySelector('[data-sl-app-commission]');
            var rate = row.dataset.rate === '' || row.dataset.rate == null ? null : Number(row.dataset.rate);
            if (rate == null) { hint.textContent = text.noRate || ''; return; }
            var c = commissionCents(a, rate);
            commission += c;
            hint.textContent = (text.commission || '') + ' ' + rate + '% = ' + money(c);
        });
        $$('[data-sl-apps-amount]').forEach(function (el) { el.value = money(appsAmount); });
        $$('[data-sl-apps-orders]').forEach(function (el) { el.value = String(appsOrders); });

        var channels = sum('[data-sl-channel]') + appsAmount;
        var payments = sum('[data-sl-payment]') + appsAmount;

        var results = { ChannelsEqualGross: channels, PaymentsEqualGross: payments };
        var allOk = true;
        $$('[data-sl-check]').forEach(function (li) {
            var actual = results[li.dataset.slCheck];
            if (actual == null) return;
            var diff = actual - gross;
            var ok = Math.abs(diff) <= TOLERANCE_CENTS;
            if (!ok) allOk = false;
            li.classList.toggle('is-ok', ok);
            li.classList.toggle('is-bad', !ok);
            li.querySelector('[data-sl-check-title]').textContent = ok ? li.dataset.ok : li.dataset.bad;
            li.querySelector('[data-sl-check-detail]').textContent = ok
                ? money(actual) + ' = ' + money(gross)
                : money(actual) + ' ≠ ' + money(gross) + ' · ' + (diff < 0 ? text.missing : text.extra).replace('{0}', money(Math.abs(diff)));
        });

        set('[data-sl-total-gross]', money(gross));
        set('[data-sl-total-commission]', money(commission));
        set('[data-sl-total-net]', money(gross - commission)); // SalesCommission.Net
        var approve = form.querySelector('[data-sl-approve]');
        if (approve) approve.disabled = !allOk;
    }
    function set(sel, value) { $$(sel).forEach(function (el) { el.textContent = value; }); }

    // ---------- fetch helper ----------
    function post(url, data, as) {
        data.append('__RequestVerificationToken', token());
        return fetch(url, {
            method: 'POST', body: data, credentials: 'same-origin', redirect: 'manual',
            headers: { 'X-Requested-With': 'XMLHttpRequest', 'RequestVerificationToken': token() }
        }).then(function (res) {
            if (res.type === 'opaqueredirect' || res.status === 401) {
                document.getElementById('sl-session').classList.remove('hidden');
                throw new Error(text.session || '');
            }
            if (!res.ok) {
                return res.text().then(function (body) {
                    var msg = '';
                    try { msg = JSON.parse(body).error; } catch (e) { /* not JSON */ }
                    throw new Error(msg || text.uploadError || '');
                });
            }
            return as === 'json' ? res.json() : res.text();
        });
    }

    // ---------- Excel prefill ----------
    var excelInput = form.querySelector('[data-sl-excel]');
    var excelResult = form.querySelector('[data-sl-excel-result]');

    function byName(name) { return form.querySelector('[name="' + name + '"]'); }
    function setByName(name, value) {
        var el = byName(name);
        if (!el) return;
        el.value = value == null ? '' : String(value);
        formatInput(el);
    }
    function fillKeyed(prefix, keyField, values) {
        $$('input[name^="' + prefix + '["][name$="].' + keyField + '"]').forEach(function (keyInput) {
            var base = keyInput.name.slice(0, -keyField.length);
            var v = values[keyInput.value] || {};
            setByName(base + 'Amount', v.amount);
            setByName(base + 'Orders', v.orders);
        });
    }

    function applyExcel(res) {
        var v = res.values || {};
        ['Gross', 'Tax', 'Orders', 'Discounts', 'VoidCount', 'VoidAmount'].forEach(function (f) {
            setByName(f, v[f.charAt(0).toLowerCase() + f.slice(1)]);
        });
        fillKeyed('Channels', 'Key', v.channels || {});
        fillKeyed('Payments', 'Key', v.payments || {});
        fillKeyed('Apps', 'SalesAppId', v.apps || {});
        var source = form.querySelector('[data-sl-source]');
        if (source) source.value = 'Excel';
        recompute();

        excelResult.innerHTML = '';
        excelResult.classList.remove('hidden', 'is-ok', 'is-bad');
        var errors = res.errors || [];
        var p = document.createElement('p');
        p.textContent = errors.length ? text.excelErrors : text.excelDone;
        excelResult.appendChild(p);
        if (errors.length) {
            var ul = document.createElement('ul');
            errors.forEach(function (e) { var li = document.createElement('li'); li.textContent = e; ul.appendChild(li); });
            excelResult.appendChild(ul);
        }
        excelResult.classList.add(errors.length ? 'is-bad' : 'is-ok');
    }

    if (excelInput) excelInput.addEventListener('change', function () {
        var file = excelInput.files && excelInput.files[0];
        if (!file) return;
        var data = new FormData();
        data.append('file', file);
        post(form.dataset.parseUrl, data, 'json').then(applyExcel).catch(function (err) {
            excelResult.classList.remove('hidden', 'is-ok');
            excelResult.classList.add('is-bad');
            excelResult.textContent = (err && err.message) || '';
        }).then(function () { excelInput.value = ''; });
    });

    // ---------- invoice proof ----------
    var atts = form.querySelector('[data-sl-atts]');
    var drop = form.querySelector('[data-sl-drop]');
    var attInput = form.querySelector('[data-sl-att-input]');
    var attError = form.querySelector('[data-sl-att-error]');

    function showAttError(msg) {
        if (!attError) return;
        attError.textContent = msg || '';
        attError.classList.toggle('hidden', !msg);
    }
    function upload(files) {
        if (!files || !files.length) return;
        var data = new FormData();
        Array.prototype.forEach.call(files, function (f) { data.append('files', f); });
        drop.classList.add('is-busy');
        showAttError('');
        post(form.dataset.uploadUrl, data, 'text').then(function (html) {
            atts.innerHTML = html;
            icons(atts);
        }).catch(function (err) { showAttError(err && err.message); })
          .then(function () { drop.classList.remove('is-busy'); if (attInput) attInput.value = ''; });
    }
    if (attInput) attInput.addEventListener('change', function () { upload(attInput.files); });
    if (drop) {
        ['dragenter', 'dragover'].forEach(function (t) { drop.addEventListener(t, function (e) { e.preventDefault(); drop.classList.add('is-over'); }); });
        ['dragleave', 'drop'].forEach(function (t) { drop.addEventListener(t, function (e) { e.preventDefault(); drop.classList.remove('is-over'); }); });
        drop.addEventListener('drop', function (e) { upload(e.dataTransfer && e.dataTransfer.files); });
    }

    // ---------- events ----------
    form.addEventListener('input', function (e) { if (e.target.matches('[data-sl-num]')) recompute(); });
    form.addEventListener('focusout', function (e) { if (e.target.matches('[data-sl-num]')) formatInput(e.target); });
    form.addEventListener('click', function (e) {
        var t = e.target;
        var del = t.closest('[data-sl-att-delete]');
        if (del) {
            var data = new FormData();
            data.append('id', del.dataset.slAttDelete);
            showAttError('');
            post(form.dataset.deleteUrl, data, 'text').then(function (html) { atts.innerHTML = html; icons(atts); })
                .catch(function (err) { showAttError(err && err.message); });
        }
    });

    form.addEventListener('submit', function (e) {
        if (locked) { e.preventDefault(); return; }
        // never submit formatted numbers
        $$('[data-sl-num]').forEach(function (el) { var n = parse(el.value); el.value = n == null ? '' : String(n); });
    });

    $$('[data-sl-num]').forEach(formatInput);
    recompute();
})();
