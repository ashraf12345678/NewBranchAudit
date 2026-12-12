// «المهام» Trello board (2026-10-12) — the shared pieces of the board, quick edit and the card details window:
//  - TaskApi: fetch helpers. Every POST sends the antiforgery token in the RequestVerificationToken header and
//    X-Requested-With: fetch; a non-2xx answer becomes an Error carrying the server's { error } text.
//  - TaskPickers: the small popovers (labels, due date, assignee, cover, move, inline confirm). One open at a time;
//    outside click / Esc closes. They only collect a value — the caller posts it, the server re-checks everything.
// Config (URLs, token, localized strings) = window.TaskConfig from Views/Tasks/_TaskScriptsConfig.cshtml.
// All user text is set with textContent, never innerHTML.
(function () {
    var C = window.TaskConfig;
    if (!C) return;
    var S = C.strings;

    function fmt(text) {
        var args = Array.prototype.slice.call(arguments, 1);
        return String(text).replace(/\{(\d+)\}/g, function (m, i) { return args[i] != null ? args[i] : m; });
    }

    // 2026-10-21: say WHY a call failed instead of the generic «حصل خطأ». The server's { error } wins; without one:
    // a redirect (redirect: 'manual' → opaqueredirect = the login page) or 401 = session over, an empty 400 = the
    // antiforgery check (every business 400 carries { error }), 403/404/413/5xx by status, a rejected fetch = network.
    function statusMessage(status) {
        if (status === 400) return S.antiforgery;
        if (status === 403) return S.forbidden;
        if (status === 404) return S.notFound;
        if (status === 413) return S.tooLarge;
        if (status >= 500) return fmt(S.serverError, status);
        return S.error;
    }

    function handle(r) {
        if (r.type === 'opaqueredirect' || r.status === 401) throw new Error(S.sessionExpired);
        return r.text().then(function (t) {
            var j = null;
            try { j = t ? JSON.parse(t) : {}; } catch (e) { j = null; }
            if (!r.ok) throw new Error((j && j.error) || statusMessage(r.status));
            return j !== null ? j : t;
        });
    }

    function offline() { throw new Error(S.networkError); }

    function headers(json) {
        var h = { 'RequestVerificationToken': C.token, 'X-Requested-With': 'fetch' };
        if (json) h['Content-Type'] = 'application/json';
        return h;
    }

    var TaskApi = {
        post: function (url, data) {
            return fetch(url, { method: 'POST', credentials: 'same-origin', redirect: 'manual', headers: headers(true), body: JSON.stringify(data || {}) })
                .then(handle, offline);
        },
        get: function (url) {
            return fetch(url, { credentials: 'same-origin', redirect: 'manual', headers: { 'X-Requested-With': 'fetch' } }).then(handle, offline);
        },
        html: function (url) {
            return fetch(url, { credentials: 'same-origin', redirect: 'manual', headers: { 'X-Requested-With': 'fetch' } })
                .then(function (r) {
                    if (r.type === 'opaqueredirect' || r.status === 401) throw new Error(S.sessionExpired);
                    if (!r.ok) throw new Error(statusMessage(r.status));
                    return r.text();
                }, offline);
        },
        upload: function (url, formData) {
            return fetch(url, { method: 'POST', credentials: 'same-origin', redirect: 'manual', headers: headers(false), body: formData })
                .then(handle, offline);
        },
        fmt: fmt,
        // Same rules as the server (ITaskAttachmentService) — just to answer early; the server checks again.
        checkFiles: function (files) {
            var allowed = C.accept.split(',');
            if (files.length > C.maxFiles) return S.tooMany;
            var errors = [];
            Array.prototype.forEach.call(files, function (f) {
                var dot = f.name.lastIndexOf('.');
                var ext = dot >= 0 ? f.name.slice(dot).toLowerCase() : '';
                if (allowed.indexOf(ext) < 0) errors.push(fmt(S.badType, f.name));
                else if (f.size > C.maxBytes) errors.push(fmt(S.tooBig, f.name));
            });
            return errors.length ? errors.join('\n') : null;
        },
        url: function (name, id) { return C.urls[name] + (id != null ? '/' + encodeURIComponent(id) : ''); },
        icons: function () { if (window.lucide) lucide.createIcons(); },
        el: el
    };

    function el(tag, className, text) {
        var e = document.createElement(tag);
        if (className) e.className = className;
        if (text != null) e.textContent = text;
        return e;
    }

    function initials(name) {
        var parts = String(name || '').split(' ').filter(Boolean);
        if (parts.length === 0) return '؟';
        return parts.length === 1 ? parts[0].slice(0, 2) : parts[0][0] + parts[1][0];
    }

    function icon(name, cls) {
        var i = el('i', cls || 'w-4 h-4');
        i.setAttribute('data-lucide', name);
        return i;
    }

    function button(text, cls, onClick) {
        var b = el('button', cls || 'tb-btn', text);
        b.type = 'button';
        if (onClick) b.addEventListener('click', onClick);
        return b;
    }

    // ---------------- popover shell ----------------

    var open = null;

    function close() {
        if (!open) return;
        open.pop.remove();
        document.removeEventListener('mousedown', open.outside, true);
        document.removeEventListener('keydown', open.key, true);
        if (open.anchor && open.anchor.focus) try { open.anchor.focus({ preventScroll: true }); } catch (e) { /* ignore */ }
        open = null;
    }

    function place(pop, anchor) {
        var r = anchor.getBoundingClientRect();
        var rtl = document.documentElement.dir === 'rtl';
        var w = pop.offsetWidth, h = pop.offsetHeight;
        var top = r.bottom + 6;
        if (top + h > window.innerHeight - 8) top = Math.max(8, r.top - h - 6);
        var left = rtl ? r.right - w : r.left;
        left = Math.max(8, Math.min(left, window.innerWidth - w - 8));
        pop.style.top = top + 'px';
        pop.style.left = left + 'px';
    }

    function popover(anchor, title, build) {
        close();
        var pop = el('div', 'tb-pop');
        pop.setAttribute('role', 'dialog');
        if (title) {
            pop.setAttribute('aria-label', title);
            pop.appendChild(el('div', 'tb-pop-title', title));
        }
        var body = el('div');
        pop.appendChild(body);
        document.body.appendChild(pop);
        var state = {
            pop: pop,
            anchor: anchor,
            outside: function (e) { if (!pop.contains(e.target) && !(anchor && anchor.contains(e.target))) close(); },
            key: function (e) { if (e.key === 'Escape') { e.stopPropagation(); e.preventDefault(); close(); } }
        };
        open = state;
        build(body);
        TaskApi.icons();
        place(pop, anchor);
        setTimeout(function () { if (open === state) document.addEventListener('mousedown', state.outside, true); }, 0);
        document.addEventListener('keydown', state.key, true);
        var first = pop.querySelector('input, select, button');
        if (first) try { first.focus({ preventScroll: true }); } catch (e) { first.focus(); }
        return pop;
    }

    function foot(body, onSave, extra) {
        var f = el('div', 'tb-pop-foot');
        var err = el('p', 'tb-error');
        err.hidden = true;
        var save = button(S.save, 'tb-btn tb-btn-primary', function () {
            save.disabled = true;
            Promise.resolve(onSave()).then(close, function (e) {
                err.textContent = e && e.message ? e.message : S.error;
                err.hidden = false;
                save.disabled = false;
            });
        });
        f.appendChild(save);
        if (extra) f.appendChild(extra);
        body.appendChild(f);
        body.appendChild(err);
        return save;
    }

    // ---------------- pickers ----------------

    var TaskPickers = {
        close: close,
        isOpen: function () { return !!open; },

        /** Labels: tick existing ones, or create one inline (name + colour). onSave(ids) returns a promise. */
        labels: function (anchor, selectedIds, onSave) {
            var selected = (selectedIds || []).map(String);
            popover(anchor, S.labels, function (body) {
                var list = el('div', 'tb-pop-list');
                body.appendChild(list);
                function row(l) {
                    var r = el('label', 'tb-pop-row');
                    var cb = el('input');
                    cb.type = 'checkbox';
                    cb.value = String(l.id);
                    cb.checked = selected.indexOf(String(l.id)) >= 0;
                    r.appendChild(cb);
                    r.appendChild(el('span', 'tb-pill tl-' + l.colorKey, l.name));
                    list.appendChild(r);
                    return cb;
                }
                TaskApi.get(C.urls.labels).then(function (labels) { labels.forEach(row); place(open.pop, anchor); });

                body.appendChild(el('label', 'tb-field', S.newLabel));
                var name = el('input');
                name.type = 'text';
                name.maxLength = 40;
                name.placeholder = S.labelName;
                body.appendChild(name);
                var color = C.colors[0];
                var sw = el('div', 'tb-swatches');
                C.colors.forEach(function (c) {
                    var b = button('', 'tl-' + c, function () {
                        color = c;
                        sw.querySelectorAll('button').forEach(function (x) { x.setAttribute('aria-pressed', x === b ? 'true' : 'false'); });
                    });
                    b.setAttribute('aria-label', c);
                    b.setAttribute('aria-pressed', c === color ? 'true' : 'false');
                    sw.appendChild(b);
                });
                sw.appendChild(button(S.create, 'tb-btn !h-7 ms-auto', function () {
                    if (!name.value.trim()) return;
                    TaskApi.post(C.urls.labelCreate, { name: name.value.trim(), colorKey: color }).then(function (l) {
                        var existing = list.querySelector('input[value="' + l.id + '"]');
                        (existing || row(l)).checked = true;
                        name.value = '';
                    }, function (e) { showToast(e.message, 'error'); });
                }));
                body.appendChild(sw);
                foot(body, function () {
                    var ids = Array.prototype.filter.call(list.querySelectorAll('input'), function (c) { return c.checked; })
                        .map(function (c) { return parseInt(c.value, 10); });
                    return onSave(ids);
                });
            });
        },

        /** Due date (yyyy-MM-dd or '' = none). */
        due: function (anchor, value, onSave) {
            popover(anchor, S.dueTitle, function (body) {
                var input = el('input');
                input.type = 'date';
                input.value = value || '';
                body.appendChild(input);
                foot(body, function () { return onSave(input.value); },
                    value ? button(S.removeDue, 'tb-btn', function () { onSave('').then(close, function (e) { showToast(e.message, 'error'); }); }) : null);
            });
        },

        /**
         * Assignees (2026-10-12: one or several): yourself first, then (department managers) your department.
         * selectedIds = the ids ticked now (empty = yourself). onSave(ids) — at least one is always ticked.
         */
        assignee: function (anchor, selectedIds, onSave) {
            var selected = (selectedIds || []).filter(Boolean);
            popover(anchor, S.assigneesTitle, function (body) {
                var list = el('div', 'tb-pop-list');
                body.appendChild(list);
                var hint = el('p', 'tb-menu-label !px-0', S.assigneesHint);
                body.insertBefore(hint, list);
                TaskApi.get(C.urls.assignees).then(function (people) {
                    people.forEach(function (p, i) {
                        var r = el('label', 'tb-pop-row');
                        var cb = el('input');
                        cb.type = 'checkbox';
                        cb.value = p.id;
                        cb.checked = selected.length ? selected.indexOf(p.id) >= 0 : i === 0;
                        r.appendChild(cb);
                        r.appendChild(el('span', 'tb-av', initials(p.fullName)));
                        r.appendChild(el('span', null, i === 0 ? p.fullName + ' (' + S.me + ')' : p.fullName));
                        list.appendChild(r);
                    });
                    place(open.pop, anchor);
                });
                foot(body, function () {
                    var ids = Array.prototype.filter.call(list.querySelectorAll('input'), function (c) { return c.checked; })
                        .map(function (c) { return c.value; });
                    if (ids.length === 0) return Promise.reject(new Error(S.pickOne));
                    return onSave(ids);
                });
            });
        },

        /** Cover: one of the card's images, or automatic (the first image). */
        cover: function (anchor, images, currentId, onSave) {
            popover(anchor, S.coverTitle, function (body) {
                if (!images || images.length === 0) {
                    body.appendChild(el('p', 'text-sm text-[rgb(var(--rgb-text-faint))]', S.noImages));
                    return;
                }
                var grid = el('div', 'grid grid-cols-3 gap-2');
                var chosen = currentId != null ? String(currentId) : '';
                function mark() {
                    grid.querySelectorAll('button').forEach(function (b) {
                        b.style.outline = b.dataset.value === chosen ? '3px solid rgb(var(--rgb-accent-600))' : 'none';
                    });
                }
                var auto = button(S.autoCover, 'tb-btn col-span-3 !h-8 justify-center');
                auto.dataset.value = '';
                auto.addEventListener('click', function () { chosen = ''; mark(); });
                grid.appendChild(auto);
                images.forEach(function (img) {
                    var b = button('', 'rounded-lg overflow-hidden h-16 bg-[rgb(var(--rgb-surface-3))]');
                    b.dataset.value = String(img.id);
                    var im = el('img', 'w-full h-full object-cover');
                    im.src = TaskApi.url('download', img.id);
                    im.alt = img.fileName;
                    b.appendChild(im);
                    b.addEventListener('click', function () { chosen = String(img.id); mark(); });
                    grid.appendChild(b);
                });
                body.appendChild(grid);
                mark();
                foot(body, function () { return onSave(chosen); });
            });
        },

        /**
         * «نقل المهمة»: board (phase 1: only the current one), column, position 1…n.
         * opts: { status, boardName, countFor(status) → cards in that column (this card excluded), position (1-based) }.
         * 2026-10-13: opts.columns = [{ key, name }] — the user's own columns on «مهامي» (status = the current key);
         * without it the three status columns (C.columns). onSave(key, index) returns a promise.
         */
        move: function (anchor, opts, onSave) {
            popover(anchor, S.moveTitle, function (body) {
                body.appendChild(el('label', 'tb-field', S.board));
                var board = el('select');
                board.appendChild(el('option', null, opts.boardName || ''));
                board.disabled = true;
                body.appendChild(board);
                var row = el('div', 'grid grid-cols-[1fr_96px] gap-2');
                var colWrap = el('div'), ordWrap = el('div');
                colWrap.appendChild(el('label', 'tb-field', S.column));
                ordWrap.appendChild(el('label', 'tb-field', S.order));
                var col = el('select'), ord = el('select');
                (opts.columns || C.columns).forEach(function (c) {
                    var o = el('option', null, c.name);
                    o.value = c.key;
                    o.selected = c.key === opts.status;
                    col.appendChild(o);
                });
                function fillOrder() {
                    var n = (opts.countFor ? opts.countFor(col.value) : 0) + 1;
                    ord.innerHTML = '';
                    for (var i = 1; i <= n; i++) {
                        var o = el('option', null, String(i));
                        o.value = String(i);
                        ord.appendChild(o);
                    }
                    ord.value = String(col.value === opts.status && opts.position ? Math.min(opts.position, n) : n);
                }
                col.addEventListener('change', fillOrder);
                fillOrder();
                colWrap.appendChild(col);
                ordWrap.appendChild(ord);
                row.appendChild(colWrap);
                row.appendChild(ordWrap);
                body.appendChild(row);
                var save = foot(body, function () { return onSave(col.value, parseInt(ord.value, 10)); });
                save.textContent = S.move;
            });
        },

        /** Inline confirmation (never window.confirm). onYes returns a promise. */
        confirm: function (anchor, text, onYes) {
            popover(anchor, null, function (body) {
                var box = el('div', 'tb-confirm');
                box.appendChild(el('span', 'flex-1', text));
                var yes = button(S.yes, 'tb-btn tb-danger-btn !h-8', function () {
                    yes.disabled = true;
                    Promise.resolve(onYes()).then(close, function (e) { yes.disabled = false; showToast(e.message, 'error'); });
                });
                box.appendChild(yes);
                box.appendChild(button(S.no, 'tb-btn !h-8', close));
                body.appendChild(box);
            });
        },

        /** Free-form popover (the board's quick edit uses it for nothing else). */
        custom: popover,
        foot: foot,
        icon: icon,
        button: button
    };

    window.TaskApi = TaskApi;
    window.TaskPickers = TaskPickers;
})();
