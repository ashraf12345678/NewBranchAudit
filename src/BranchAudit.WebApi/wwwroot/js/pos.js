// 2026-12-01: «نقطة البيع» — the cashier screen (Views/Pos/Index). Progressive enhancement over a server that owns every rule
// (Services/Pos/PosOrderService + Application/Pos/PosOrderRules):
//   • the cart lives in the browser (localStorage per branch + shift, wrapped in try/catch) so a failed payment, a lost
//     connection or a reload never loses it; the server re-prices every line when the order is held / paid;
//   • lineAmounts / totals below MIRROR PosOrderRules.Line / Totals in integer cents for the live display only — keep in
//     sync; the server's answer wins (a different total → 409 «prices_changed» with the fresh prices);
//   • requests are JSON + the antiforgery header (RequestVerificationToken), with the Audits/Create keep-alive + the
//     expired-session banner; online only (no offline mode in this phase).
(function () {
    'use strict';
    var root = document.querySelector('[data-pos]');
    var cfgEl = document.getElementById('pos-config');
    if (!root || !cfgEl) return;
    var cfg = {};
    try { cfg = JSON.parse(cfgEl.textContent || '{}'); } catch (e) { cfg = {}; }
    var T = cfg.text || {};
    var tokenInput = document.querySelector('input[name="__RequestVerificationToken"]');
    function $(sel, el) { return (el || document).querySelector(sel); }
    function $$(sel, el) { return Array.prototype.slice.call((el || document).querySelectorAll(sel)); }
    function fmt(s) { var a = arguments; return String(s || '').replace(/\{(\d)\}/g, function (m, i) { return a[+i + 1] != null ? a[+i + 1] : ''; }); }
    function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
    function icons() { if (window.lucide) window.lucide.createIcons(); }
    function toast(msg, type) { if (typeof window.showToast === 'function') window.showToast(msg, type || 'success'); }

    // ------------------------------------------------------------------ money (mirror of PosOrderRules — integer cents)
    function toCents(v) { return Math.round(Number(v) * 100); }
    function roundHalfAway(x) { var s = x < 0 ? -1 : 1; return s * Math.round(Math.abs(x) + 1e-7); }
    function lineAmounts(priceCents, qty) {
        var rate = (Number(cfg.vat) || 0) / 100;
        var amount = priceCents * qty;
        if (cfg.inclVat) { var net = roundHalfAway(amount / (1 + rate)); return { net: net, vat: amount - net, total: amount }; }
        var vat = roundHalfAway(amount * rate);
        return { net: amount, vat: vat, total: amount + vat };
    }
    function money(c) {
        var n = Math.abs(c) / 100;
        return (c < 0 ? '−' : '') + n.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    }

    // ------------------------------------------------------------------ catalog
    var catalog = cfg.catalog || { categories: [], products: [] };
    var products = {}, sizes = {};
    function indexCatalog() {
        products = {}; sizes = {};
        (catalog.products || []).forEach(function (p) {
            products[p.id] = p;
            (p.sizes || []).forEach(function (s) { s.productId = p.id; s.cents = toCents(s.price); sizes[s.id] = s; });
        });
    }
    indexCatalog();

    // ------------------------------------------------------------------ the cart (kept in the browser)
    var storeKey = 'raqib-pos-cart-' + cfg.branchId + '-' + cfg.shiftId;
    function newCart() { return { orderId: null, number: null, channel: 'DineIn', appId: null, lines: [] }; }
    function load() { try { var s = localStorage.getItem(storeKey); return s ? JSON.parse(s) : null; } catch (e) { return null; } }
    function save() { try { localStorage.setItem(storeKey, JSON.stringify(cart)); } catch (e) { /* private mode — the cart still works in memory */ } }
    var cart = load() || newCart();
    if (!Array.isArray(cart.lines)) cart = newCart();

    function totals() {
        var t = { net: 0, vat: 0, total: 0, count: 0 };
        cart.lines.forEach(function (l) {
            var s = sizes[l.sizeId];
            var price = s ? s.cents : l.cents;
            l.cents = price;
            var a = lineAmounts(price, l.qty);
            l.totalCents = a.total;
            t.net += a.net; t.vat += a.vat; t.total += a.total; t.count += l.qty;
        });
        return t;
    }

    function addLine(size, qty, note) {
        var p = products[size.productId];
        note = (note || '').trim();
        var same = cart.lines.find(function (l) { return l.sizeId === size.id && (l.note || '') === note; });
        if (same) same.qty = Math.min(999, same.qty + qty);
        else cart.lines.push({ sizeId: size.id, productId: size.productId, name: p ? p.name : '', size: size.name, single: p && p.sizes.length === 1, cents: size.cents, qty: qty, note: note });
        save(); renderCart();
    }

    // ------------------------------------------------------------------ the grid
    var grid = $('[data-pos-grid]');
    var search = $('[data-pos-search]');
    var category = 'all';
    function minPrice(p) {
        var av = p.sizes.filter(function (s) { return s.available; });
        var list = av.length ? av : p.sizes;
        return list.reduce(function (m, s) { return Math.min(m, s.cents); }, Infinity);
    }
    function renderGrid() {
        var q = (search && search.value || '').trim().toLowerCase();
        var list = (catalog.products || []).filter(function (p) {
            return (category === 'all' || String(p.categoryId) === category) && (!q || p.name.toLowerCase().indexOf(q) >= 0);
        });
        if (!list.length) { grid.innerHTML = '<p class="pos-empty">' + esc(T.emptyCart && q ? '—' : '—') + '</p>'; return; }
        grid.innerHTML = list.map(function (p) {
            var off = !p.available || cfg.returned;
            var price = minPrice(p);
            var label = p.sizes.length > 1 ? fmt(T.from, money(price)) : money(price);
            var img = p.hasImage
                ? '<img src="' + cfg.urls.image + '/' + p.id + '" alt="" loading="lazy" />'
                : '<i data-lucide="coffee"></i>';
            return '<button type="button" class="pos-card" data-product="' + p.id + '"' + (off ? ' disabled aria-disabled="true"' : '') + '>'
                + '<span class="img pos-tone-' + (p.categoryId % 6) + '">' + img + (p.available ? '' : '<span class="badge">' + esc(T.unavailable) + '</span>') + '</span>'
                + '<span class="row"><span class="name">' + esc(p.name) + '</span><span class="price" dir="ltr">' + esc(label) + '</span></span></button>';
        }).join('');
        icons();
    }
    if (search) search.addEventListener('input', renderGrid);
    $$('[data-pos-tabs] [data-cat]').forEach(function (tab) {
        tab.addEventListener('click', function () {
            category = tab.dataset.cat;
            $$('[data-pos-tabs] [data-cat]').forEach(function (t) { var on = t === tab; t.classList.toggle('is-on', on); t.setAttribute('aria-selected', on ? 'true' : 'false'); });
            renderGrid();
        });
    });
    grid.addEventListener('click', function (e) {
        var card = e.target.closest('[data-product]');
        if (!card || card.disabled) return;
        var p = products[card.dataset.product];
        if (!p) return;
        if (p.sizes.length === 1 && p.sizes[0].available) { addLine(p.sizes[0], 1, ''); return; }
        openSize(p);
    });

    // ------------------------------------------------------------------ size picker (pos-2)
    var sizeModal = $('[data-pos-size-modal]');
    var sizeState = { product: null, size: null, qty: 1 };
    function openSize(p) {
        sizeState = { product: p, size: p.sizes.find(function (s) { return s.available; }) || null, qty: 1 };
        $('[data-pos-size-name]').textContent = p.name;
        $('[data-pos-size-note]').value = '';
        renderSize();
        open(sizeModal);
    }
    function renderSize() {
        var p = sizeState.product;
        $('[data-pos-sizes]').innerHTML = p.sizes.map(function (s) {
            var on = sizeState.size && sizeState.size.id === s.id;
            return '<button type="button" class="pos-size' + (on ? ' is-on' : '') + '" data-size="' + s.id + '" role="radio" aria-checked="' + on + '"' + (s.available ? '' : ' disabled') + '>'
                + '<div class="nm">' + esc(s.name) + '</div><div class="pr" dir="ltr">' + money(s.cents) + '</div><div class="cur">' + esc(s.available ? cfg.currency : T.unavailable) + '</div></button>';
        }).join('');
        $('[data-pos-size-qty]').textContent = sizeState.qty;
        $('[data-pos-size-total]').textContent = sizeState.size ? money(sizeState.size.cents * sizeState.qty) : '0.00';
        $('[data-pos-size-add]').disabled = !sizeState.size;
    }
    $('[data-pos-sizes]').addEventListener('click', function (e) {
        var b = e.target.closest('[data-size]');
        if (!b || b.disabled) return;
        sizeState.size = sizes[b.dataset.size];
        renderSize();
    });
    $('[data-pos-size-minus]').addEventListener('click', function () { sizeState.qty = Math.max(1, sizeState.qty - 1); renderSize(); });
    $('[data-pos-size-plus]').addEventListener('click', function () { sizeState.qty = Math.min(999, sizeState.qty + 1); renderSize(); });
    $('[data-pos-size-add]').addEventListener('click', function () {
        if (!sizeState.size) return;
        addLine(sizeState.size, sizeState.qty, $('[data-pos-size-note]').value);
        close(sizeModal);
    });

    // ------------------------------------------------------------------ the cart panel
    var linesEl = $('[data-pos-lines]');
    var cartEl = $('[data-pos-cart]');
    function channelLabel() {
        if (cart.channel === 'Takeaway') return segLabel('Takeaway');
        if (cart.channel === 'DirectDelivery') return segLabel('Delivery') + ' · ' + T.direct;
        if (cart.channel === 'DeliveryApps') { var a = (cfg.apps || []).find(function (x) { return x.id === cart.appId; }); return a ? a.name : segLabel('Delivery'); }
        return segLabel('DineIn');
    }
    function segLabel(key) { var b = $('[data-channel="' + key + '"]'); return b ? b.textContent.trim() : key; }
    function renderChannel() {
        var seg = cart.channel === 'DirectDelivery' || cart.channel === 'DeliveryApps' ? 'Delivery' : cart.channel;
        $$('[data-channel]').forEach(function (b) { var on = b.dataset.channel === seg; b.classList.toggle('is-on', on); b.setAttribute('aria-checked', on ? 'true' : 'false'); });
        var apps = $('[data-pos-apps]');
        apps.hidden = seg !== 'Delivery';
        $$('[data-app]', apps).forEach(function (b) {
            var on = cart.channel === 'DeliveryApps' ? String(cart.appId) === b.dataset.app : (cart.channel === 'DirectDelivery' && b.dataset.app === '');
            b.classList.toggle('is-on', on);
        });
        $('[data-pos-channel-pill]').textContent = channelLabel();
    }
    function renderCart() {
        var t = totals();
        $('[data-pos-order-title]').textContent = cart.number ? fmt(T.order, cart.number) : T.newOrder;
        if (!cart.lines.length) linesEl.innerHTML = '<p class="pos-cart-empty">' + esc(T.emptyCart) + '</p>';
        else linesEl.innerHTML = cart.lines.map(function (l, i) {
            var sub = (l.single ? '' : esc(l.size) + ' · ') + money(l.cents) + ' ' + esc(cfg.currency) + (l.note ? ' · ' + esc(l.note) : '');
            return '<div class="pos-line" data-i="' + i + '"><div class="info"><div class="n">' + esc(l.name) + '</div><div class="s">' + sub + '</div></div>'
                + '<div class="pos-qty" dir="ltr"><button type="button" data-minus aria-label="−">−</button><span>' + l.qty + '</span><button type="button" data-plus aria-label="+">+</button></div>'
                + '<div class="amt" dir="ltr">' + money(l.totalCents) + '</div></div>';
        }).join('');
        $('[data-pos-subtotal]').textContent = money(t.net);
        $('[data-pos-vat]').textContent = money(t.vat);
        $('[data-pos-total]').textContent = money(t.total);
        $('[data-pos-pay-total]').textContent = money(t.total);
        var empty = !cart.lines.length;
        $('[data-pos-pay]').disabled = empty || cfg.returned;
        $('[data-pos-hold]').disabled = empty || cfg.returned;
        var bar = $('[data-pos-orderbar]');
        bar.hidden = empty;
        $('[data-pos-orderbar-text]').textContent = (cart.number ? fmt(T.order, cart.number) : T.newOrder) + ' · ' + fmt(T.items, t.count);
        $('[data-pos-orderbar-total]').textContent = money(t.total);
        renderChannel();
    }
    linesEl.addEventListener('click', function (e) {
        var row = e.target.closest('[data-i]');
        if (!row) return;
        var l = cart.lines[+row.dataset.i];
        if (e.target.closest('[data-plus]')) l.qty = Math.min(999, l.qty + 1);
        else if (e.target.closest('[data-minus]')) l.qty -= 1;
        else return;
        if (l.qty <= 0) cart.lines.splice(+row.dataset.i, 1);
        save(); renderCart();
    });
    $$('[data-channel]').forEach(function (b) {
        b.addEventListener('click', function () {
            var c = b.dataset.channel;
            if (c === 'Delivery') { if (cart.channel !== 'DeliveryApps') { cart.channel = 'DirectDelivery'; cart.appId = null; } }
            else { cart.channel = c; cart.appId = null; }
            save(); renderChannel();
        });
    });
    $('[data-pos-apps]').addEventListener('click', function (e) {
        var b = e.target.closest('[data-app]');
        if (!b) return;
        if (b.dataset.app === '') { cart.channel = 'DirectDelivery'; cart.appId = null; }
        else { cart.channel = 'DeliveryApps'; cart.appId = +b.dataset.app; }
        save(); renderChannel();
    });
    // two taps instead of a browser confirm() dialog
    function twoTap(btn, ask, run) {
        if (btn.dataset.armed === '1') { btn.dataset.armed = ''; btn.textContent = btn.dataset.label; run(); return; }
        btn.dataset.armed = '1'; btn.dataset.label = btn.textContent; btn.textContent = ask;
        setTimeout(function () { if (btn.dataset.armed === '1') { btn.dataset.armed = ''; btn.textContent = btn.dataset.label; icons(); } }, 3500);
    }
    $('[data-pos-clear]').addEventListener('click', function () {
        var btn = this;
        if (!cart.lines.length && !cart.orderId) return;
        twoTap(btn, T.clearAsk, function () { cart = newCart(); save(); renderCart(); icons(); });
    });
    $('[data-pos-orderbar]').addEventListener('click', function () { cartEl.classList.add('is-open'); });
    $('[data-pos-cart-close]').addEventListener('click', function () { cartEl.classList.remove('is-open'); });

    // ------------------------------------------------------------------ server calls
    function call(url, method, body) {
        var headers = { 'X-Requested-With': 'XMLHttpRequest', 'Accept': 'application/json', 'RequestVerificationToken': tokenInput ? tokenInput.value : '' };
        if (body !== undefined) headers['Content-Type'] = 'application/json';
        return fetch(url, { method: method || 'GET', credentials: 'same-origin', cache: 'no-store', redirect: 'manual', headers: headers, body: body === undefined ? undefined : JSON.stringify(body) })
            .then(function (res) {
                if (res.status === 401 || res.type === 'opaqueredirect') { showSession('expired'); return { ok: false, status: 401, error: T.sessionExpired }; }
                if (res.status === 403) return res.json().catch(function () { return {}; }).then(function (d) { return { ok: false, status: 403, error: (d && d.error) || T.forbidden }; });
                return res.json().then(function (d) { d.status = res.status; return d; }, function () { return { ok: false, status: res.status, error: T.failed }; });
            }, function () { setConn(false); return { ok: false, status: 0, error: T.unreachable }; });
    }
    function payload(intent, payments) {
        var t = totals();
        return {
            branchId: cfg.branchId, orderId: cart.orderId, channel: cart.channel, appId: cart.appId, intent: intent,
            lines: cart.lines.map(function (l) { return { sizeId: l.sizeId, quantity: l.qty, note: l.note || null }; }),
            payments: (payments || []).map(function (p) { return { method: p.method, amount: p.amount / 100, tendered: p.tendered == null ? null : p.tendered / 100 }; }),
            expectedTotal: t.total / 100
        };
    }
    function handleProblem(r, inModal) {
        if (r.code === 'prices_changed' && r.data && r.data.prices) {
            r.data.prices.forEach(function (x) { var s = sizes[x.sizeId]; if (s) { s.price = x.price; s.cents = toCents(x.price); } });
            renderGrid(); renderCart();
            return T.pricesChanged + ' ' + money(toCents(r.data.total));
        }
        if (r.code === 'unavailable' && r.data && r.data.sizeId && sizes[r.data.sizeId]) {
            sizes[r.data.sizeId].available = false;
            var p = products[sizes[r.data.sizeId].productId];
            if (p) p.available = p.sizes.some(function (s) { return s.available; });
            renderGrid();
        }
        if (r.code === 'no_shift' || r.code === 'returned') setTimeout(function () { location.reload(); }, 1800);
        return r.error || T.failed;
    }
    function refreshStats() {
        call(cfg.urls.stats).then(function (r) {
            if (!r || !r.ok) return;
            var s = $('[data-pos-stat-sales]'); if (s) s.textContent = money(toCents(r.sales));
            var o = $('[data-pos-stat-orders]'); if (o) o.textContent = r.orders;
            $('[data-pos-held-count]').textContent = r.held;
        });
    }

    // ------------------------------------------------------------------ hold («تعليق»)
    $('[data-pos-hold]').addEventListener('click', function () {
        var btn = this;
        if (!cart.lines.length || btn.disabled) return;
        if (!navigator.onLine) { toast(T.offlinePay, 'error'); return; }
        btn.disabled = true;
        call(cfg.urls.submit, 'POST', payload('hold')).then(function (r) {
            btn.disabled = false;
            if (!r.ok) { toast(handleProblem(r), 'error'); return; }
            toast(fmt(T.held, r.number));
            cart = newCart(); save(); renderCart(); refreshStats();
        });
    });

    // ------------------------------------------------------------------ payment sheet (pos-3)
    var payModal = $('[data-pos-pay-modal]');
    var pay = { payments: [], method: null, entered: '' };
    var methods = cfg.methods || [];
    var methodIcon = { Cash: 'banknote', Card: 'credit-card', InstaPay: 'smartphone', Wallet: 'wallet' };
    function isApp() { return cart.channel === 'DeliveryApps'; }
    function due() { return totals().total; }
    function paidCents() { return pay.payments.reduce(function (s, p) { return s + p.amount; }, 0); }
    function enteredCents() { return pay.entered === '' ? null : toCents(pay.entered); }
    function openPay() {
        if (!cart.lines.length || cfg.returned) return;
        if (cart.channel === 'DeliveryApps' && !cart.appId) { toast(T.pickApp, 'error'); return; }
        if (!navigator.onLine) { toast(T.offlinePay, 'error'); return; }
        pay = { payments: [], method: methods.length ? methods[0].key : null, entered: '' };
        $('[data-pos-pay-title]').textContent = cart.number ? fmt(T.order, cart.number) : T.newOrder;
        $('[data-pos-methods]').innerHTML = methods.map(function (m) {
            return '<button type="button" class="pos-method" data-method="' + m.key + '"><i data-lucide="' + (methodIcon[m.key] || 'wallet') + '" class="w-6 h-6"></i>' + esc(m.name) + '</button>';
        }).join('');
        hideError();
        renderPay();
        open(payModal);
    }
    function renderPay() {
        var t = totals();
        var remaining = t.total - paidCents();
        $('[data-pos-due]').textContent = money(t.total);
        $('[data-pos-due-net]').textContent = money(t.net);
        $('[data-pos-due-vat]').textContent = money(t.vat);
        var app = isApp();
        $('[data-pos-methods]').hidden = app;
        $('[data-pos-amount-wrap]').hidden = app;
        $$('[data-method]').forEach(function (b) { b.classList.toggle('is-on', b.dataset.method === pay.method); });
        var ent = enteredCents();
        var shown = ent == null ? Math.max(remaining, 0) : ent;
        $('[data-pos-amount]').textContent = money(shown);
        // quick amounts: exact + rounded-up notes (cash only)
        var quick = [];
        if (pay.method === 'Cash' && remaining > 0) {
            quick.push(remaining);
            [1000, 5000, 10000, 20000].forEach(function (step) { var v = Math.ceil(remaining / step) * step; if (quick.indexOf(v) < 0 && v > remaining) quick.push(v); });
        }
        $('[data-pos-quick]').innerHTML = quick.slice(0, 4).map(function (v) {
            return '<button type="button" data-quick="' + v + '"' + (ent === v ? ' class="is-on"' : '') + ' dir="ltr">' + money(v) + '</button>';
        }).join('');
        // the side panel
        $('[data-pos-paid-list]').innerHTML = pay.payments.map(function (p, i) {
            var m = methods.find(function (x) { return x.key === p.method; });
            return '<div class="r"><span>' + esc(m ? m.name : p.method) + ' <button type="button" data-remove="' + i + '" aria-label="×">×</button></span><span dir="ltr">' + money(p.amount) + '</span></div>';
        }).join('');
        var applied = paidCents() + (app ? remaining : Math.min(shown, Math.max(remaining, 0)));
        $('[data-pos-paid]').textContent = money(app ? t.total : paidCents() + (ent == null ? 0 : Math.min(ent, remaining)));
        var change = pay.method === 'Cash' && ent != null && ent > remaining ? ent - remaining : 0;
        $('[data-pos-change-row]').hidden = change <= 0;
        $('[data-pos-change]').textContent = money(change);
        var left = app ? 0 : t.total - applied;
        $('[data-pos-remain-row]').hidden = left <= 0;
        $('[data-pos-remain]').textContent = money(left);
        $('[data-pos-pay-confirm-text]').textContent = app ? T.payApp : (left > 0 ? T.addPart : T.confirmPay);
    }
    function showError(msg) { var e = $('[data-pos-pay-error]'); e.textContent = msg; e.hidden = false; }
    function hideError() { $('[data-pos-pay-error]').hidden = true; }
    $('[data-pos-pay]').addEventListener('click', openPay);
    $('[data-pos-methods]').addEventListener('click', function (e) {
        var b = e.target.closest('[data-method]');
        if (!b) return;
        pay.method = b.dataset.method; pay.entered = ''; hideError(); renderPay();
    });
    $('[data-pos-quick]').addEventListener('click', function (e) {
        var b = e.target.closest('[data-quick]');
        if (!b) return;
        pay.entered = (Number(b.dataset.quick) / 100).toFixed(2); renderPay();
    });
    $('[data-pos-keypad]').addEventListener('click', function (e) {
        var b = e.target.closest('[data-key]');
        if (!b) return;
        var k = b.dataset.key, v = pay.entered;
        if (k === 'back') v = v.slice(0, -1);
        else if (k === '.') { if (v.indexOf('.') < 0) v = (v || '0') + '.'; }
        else if (/\.\d{2}$/.test(v) || v.replace('.', '').length >= 9) return;
        else v = v === '0' ? k : v + k;
        pay.entered = v; hideError(); renderPay();
    });
    $('[data-pos-paid-list]').addEventListener('click', function (e) {
        var b = e.target.closest('[data-remove]');
        if (!b) return;
        pay.payments.splice(+b.dataset.remove, 1); renderPay();
    });
    $('[data-pos-pay-confirm]').addEventListener('click', function () {
        var btn = this;
        if (btn.disabled) return;
        hideError();
        if (isApp()) { submitPay(btn, []); return; }
        var remaining = due() - paidCents();
        if (remaining <= 0) { submitPay(btn, pay.payments); return; }
        if (!pay.method) { showError(T.failed); return; }
        var ent = enteredCents();
        if (ent == null) ent = remaining;
        if (!(ent > 0)) { showError(T.failed); return; }
        var amount = Math.min(ent, remaining);
        pay.payments.push({ method: pay.method, amount: amount, tendered: pay.method === 'Cash' && ent > amount ? ent : null });
        pay.entered = '';
        if (paidCents() >= due()) submitPay(btn, pay.payments);
        else renderPay();
    });
    var lastChange = 0, lastOrderId = null;
    function submitPay(btn, payments) {
        if (!navigator.onLine) { showError(T.offlinePay); return; }
        btn.disabled = true;
        var label = $('[data-pos-pay-confirm-text]').textContent;
        $('[data-pos-pay-confirm-text]').textContent = T.saving;
        call(cfg.urls.submit, 'POST', payload('pay', payments)).then(function (r) {
            btn.disabled = false;
            $('[data-pos-pay-confirm-text]').textContent = label;
            if (!r.ok) {
                // the cart and the sheet stay; a split started over (the server never kept a part payment)
                pay.payments = []; pay.entered = '';
                renderPay();
                showError(handleProblem(r, true));
                return;
            }
            lastChange = toCents(r.change || 0);
            lastOrderId = r.orderId;
            close(payModal);
            showSuccess(r);
            cart = newCart(); save(); renderCart(); refreshStats();
        });
    }

    // ------------------------------------------------------------------ success + receipt (pos-4)
    var success = $('[data-pos-success]');
    var receipt = $('[data-pos-receipt]');
    function showSuccess(r) {
        $('[data-pos-success-line]').textContent = fmt(T.orderNo, r.number, money(toCents(r.total)) + ' ' + cfg.currency);
        $('[data-pos-success-change]').textContent = money(lastChange);
        $('[data-pos-success-changebox]').hidden = lastChange <= 0;
        receipt.src = cfg.urls.receipt + '?id=' + r.orderId + '&print=true';
        success.hidden = false;
        icons();
        $('[data-pos-new]').focus();
    }
    $('[data-pos-new]').addEventListener('click', function () { success.hidden = true; receipt.src = 'about:blank'; cartEl.classList.remove('is-open'); });
    $('[data-pos-reprint]').addEventListener('click', function () {
        if (!lastOrderId) return;
        call(cfg.urls.reprint + '?id=' + lastOrderId, 'POST', {}).then(function (r) { if (r && r.url) receipt.src = r.url; else toast(r.error || T.failed, 'error'); });
    });

    // ------------------------------------------------------------------ held orders
    var heldModal = $('[data-pos-held-modal]');
    var heldList = $('[data-pos-held-list]');
    $('[data-pos-held-open]').addEventListener('click', function () {
        heldList.innerHTML = '<p class="pos-cart-empty">…</p>';
        open(heldModal);
        call(cfg.urls.held).then(function (r) {
            if (!r.ok) { heldList.innerHTML = '<p class="pos-error">' + esc(r.error || T.failed) + '</p>'; return; }
            if (!r.orders.length) { heldList.innerHTML = '<p class="pos-cart-empty">' + esc(T.heldNone) + '</p>'; return; }
            heldList.innerHTML = r.orders.map(function (o) {
                return '<div class="pos-line"><div class="info"><div class="n">' + esc(fmt(T.order, o.number)) + '</div><div class="s">' + esc(o.time) + ' · ' + esc(o.channel) + '</div></div>'
                    + '<div class="amt" dir="ltr">' + money(toCents(o.total)) + '</div>'
                    + '<button type="button" class="pos-btn" data-resume="' + o.id + '">' + esc(T.resume) + '</button>'
                    + '<button type="button" class="pos-btn is-danger" data-cancel="' + o.id + '" data-number="' + o.number + '">' + esc(T.cancel) + '</button></div>';
            }).join('');
        });
    });
    heldList.addEventListener('click', function (e) {
        var resume = e.target.closest('[data-resume]');
        var cancel = e.target.closest('[data-cancel]');
        if (resume) {
            if (cart.lines.length) { toast(T.clearAsk, 'error'); return; }
            call(cfg.urls.resume + '?id=' + resume.dataset.resume).then(function (r) {
                if (!r.ok) { toast(handleProblem(r), 'error'); return; }
                var d = r.data || {};
                cart = { orderId: r.orderId, number: r.number, channel: d.channel || 'DineIn', appId: d.appId || null, lines: [] };
                (d.lines || []).forEach(function (l) {
                    var s = sizes[l.sizeId], p = products[l.productId];
                    if (!s) return;
                    cart.lines.push({ sizeId: s.id, productId: s.productId, name: p ? p.name : '', size: s.name, single: p && p.sizes.length === 1, cents: s.cents, qty: l.quantity, note: l.note || '' });
                });
                save(); renderCart(); close(heldModal);
            });
        } else if (cancel) {
            twoTap(cancel, fmt(T.cancelAsk, cancel.dataset.number), function () {
                call(cfg.urls.cancelHeld + '?id=' + cancel.dataset.cancel, 'POST', {}).then(function (r) {
                    if (!r.ok) { toast(r.error || T.failed, 'error'); return; }
                    cancel.closest('.pos-line').remove();
                    if (cart.orderId === r.orderId) { cart = newCart(); save(); renderCart(); }
                    refreshStats();
                });
            });
        }
    });

    // ------------------------------------------------------------------ modals
    function open(m) { m.hidden = false; icons(); var f = m.querySelector('button, input'); if (f) f.focus(); }
    function close(m) { m.hidden = true; }
    $$('[data-pos-close]').forEach(function (b) { b.addEventListener('click', function () { close(b.closest('.pos-modal')); }); });
    $$('.pos-modal').forEach(function (m) { m.addEventListener('click', function (e) { if (e.target === m) close(m); }); });
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape') $$('.pos-modal').forEach(close); });

    // ------------------------------------------------------------------ connection + session keep-alive (Audits/Create pattern)
    var conn = $('[data-pos-conn]');
    function setConn(ok) {
        if (!conn) return;
        conn.classList.toggle('is-off', !ok);
        $('[data-pos-conn-text]').textContent = ok ? T.online : T.offline;
    }
    var banner = document.getElementById('pos-session-banner');
    function showSession(s) {
        if (!banner) return;
        if (s === 'ok') { banner.classList.add('hidden'); return; }
        banner.querySelector('[data-session-text]').textContent = s === 'unreachable' ? T.unreachable : s === 'forbidden' ? T.forbidden : T.sessionExpired;
        banner.querySelector('[data-session-login]').classList.toggle('hidden', s === 'unreachable');
        banner.classList.remove('hidden');
    }
    function ping() {
        return fetch(cfg.urls.keepAlive, { credentials: 'same-origin', cache: 'no-store', redirect: 'manual', headers: { 'X-Requested-With': 'XMLHttpRequest', 'Accept': 'application/json' } })
            .then(function (res) {
                if (res.status === 401 || res.type === 'opaqueredirect') return 'expired';
                if (res.status === 403) return 'forbidden';
                if (!res.ok) return 'unreachable';
                return res.json().then(function (d) {
                    if (d && d.token) $$('input[name="__RequestVerificationToken"]').forEach(function (t) { t.value = d.token; });
                    return 'ok';
                }, function () { return 'unreachable'; });
            }, function () { return 'unreachable'; })
            .then(function (s) { setConn(s !== 'unreachable'); showSession(s); return s; });
    }
    setInterval(ping, 4 * 60 * 1000);
    setInterval(refreshStats, 60 * 1000);
    document.addEventListener('visibilitychange', function () { if (!document.hidden) { ping(); refreshStats(); } });
    window.addEventListener('online', function () { setConn(true); ping(); });
    window.addEventListener('offline', function () { setConn(false); });
    setConn(navigator.onLine);

    // ------------------------------------------------------------------ start
    // a line whose size left the menu stays visible; the server refuses it at pay time with the product's name
    renderGrid();
    renderCart();
    icons();
})();
