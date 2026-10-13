// «المهام» Trello board (2026-10-12) — Views/Tasks/Index.cshtml.
//  - Drag & drop (SortableJS, served locally): only on «مهامي», only your own copies (data-can-drag="1").
//    The drop posts Tasks/Move { id, status, beforeId, afterId }; the server decides the order and runs the same
//    completion code as «تم التنفيذ». If it refuses, the card snaps back and a toast says why.
//  - Inline add (column composer → Tasks/QuickCreate), quick edit (pencil / right-click → Tasks/CardData +
//    Tasks/QuickUpdate / Move / Copy / Archive), the details window (Tasks/Card in a modal, task-card.js).
//  - After a change the card is re-rendered from the server (Tasks/Tile) — the server is the truth.
//  - Search + «تصفية» filter the loaded cards client-side; «قائمة» loads the «مهامي» inbox (Tasks/List).
//  - localStorage (per viewer, optional): raqib-tasks-view (لوحة/قائمة), raqib-tasks-fav (the starred board),
//    raqib-tasks-sort (per-column sort). Every access is wrapped — the page works without it.
//  - 2026-10-13: on «مهامي» the columns are the user's own (data-col="c{id}", data-kind = the status of its cards,
//    data-column-id). A move/compose posts columnId (the server derives the status from it). Column add / rename /
//    reorder (drag the header, or «تقديم/تأخير») / delete → Tasks/ColumnCreate|Rename|Move|Delete.
(function () {
    var C = window.TaskConfig;
    var root = document.getElementById('task-board');
    if (!C || !root || !window.TaskApi) return;
    var S = C.strings, Api = window.TaskApi, P = window.TaskPickers;

    var boardKey = root.dataset.board;
    var myBoard = root.dataset.myBoard === '1';
    var archived = root.dataset.archived === '1';
    var canAssign = root.dataset.canAssign === '1';
    var manageColumns = root.dataset.manageColumns === '1';
    var today = root.dataset.today, weekEnd = root.dataset.weekEnd;
    var boardName = root.dataset.boardName;
    var boardView = document.getElementById('tb-board-view');
    var listView = document.getElementById('tb-list-view');
    var modal = document.getElementById('tb-modal');
    var modalBody = document.getElementById('tb-modal-body');

    function store(key, value) {
        try { if (value === undefined) return localStorage.getItem(key); localStorage.setItem(key, value); } catch (e) { return null; }
        return null;
    }
    function fail(e) { showToast(e && e.message ? e.message : S.error, 'error'); }
    function columns() { return Array.prototype.slice.call(root.querySelectorAll('[data-col]')); }
    // A column is addressed by its key: "c{id}" on «مهامي», the status name on the other boards.
    function colEl(key) { return root.querySelector('[data-col="' + key + '"]'); }
    function listOf(key) { return colEl(key).querySelector('[data-cards]'); }
    function cardsIn(key, except) {
        return Array.prototype.filter.call(listOf(key).querySelectorAll('.tb-card'), function (c) { return c !== except; });
    }
    function columnsOfKind(kind) { return columns().filter(function (c) { return c.dataset.kind === kind; }); }
    function firstKey(kind) { var c = columnsOfKind(kind)[0]; return c ? c.dataset.col : null; }
    function keyOf(card) { var c = card.closest('[data-col]'); return c ? c.dataset.col : null; }
    // What Tasks/Move and Tasks/QuickCreate need to land in this column.
    function target(key) {
        var col = colEl(key);
        return { status: col.dataset.kind, columnId: col.dataset.columnId ? parseInt(col.dataset.columnId, 10) : null };
    }
    function boardColumns() {
        return columns().map(function (c) { return { key: c.dataset.col, name: c.querySelector('[data-col-name]').textContent.trim() }; });
    }
    function cardById(id) { return root.querySelector('.tb-card[data-card-id="' + id + '"]'); }

    // ---------------- counts ----------------

    function recount() {
        var open = 0, overdue = 0;
        columns().forEach(function (col) {
            var cards = col.querySelectorAll('.tb-card');
            col.querySelector('[data-col-count]').textContent = String(cards.length);
            if (col.dataset.kind !== 'Done') {
                open += cards.length;
                overdue += col.querySelectorAll('.tb-card[data-due="overdue"]').length;
            }
        });
        var o = root.querySelector('[data-open-count]'), d = root.querySelector('[data-overdue-count]');
        if (o) o.textContent = Api.fmt(S.openCount, open);
        if (d) d.textContent = Api.fmt(S.overdueCount, overdue);
    }

    // ---------------- view: board / list ----------------

    var listLoaded = false;
    function setView(view, save) {
        boardView.hidden = view !== 'board';
        listView.hidden = view !== 'list';
        root.querySelectorAll('.tb-seg [data-view]').forEach(function (b) { b.setAttribute('aria-pressed', b.dataset.view === view ? 'true' : 'false'); });
        if (save) store('raqib-tasks-view', view);
        if (view === 'list' && !listLoaded) {
            listLoaded = true;
            Api.html(C.urls.list).then(function (html) {
                document.getElementById('tb-list').innerHTML = html;   // server-rendered partial (HTML-encoded)
                Api.icons();
                applyListFilter(currentListFilter);
            }, function (e) { listLoaded = false; fail(e); });
        }
    }
    root.addEventListener('click', function (e) {
        var v = e.target.closest('[data-view]');
        if (v) setView(v.dataset.view, true);
    });

    var currentListFilter = 'all';
    function applyListFilter(f) {
        currentListFilter = f;
        root.querySelectorAll('[data-list-filter]').forEach(function (b) { b.classList.toggle('is-on', b.dataset.listFilter === f); });
        root.querySelectorAll('[data-list-row]').forEach(function (r) {
            var show = f === 'all' || (f === 'overdue' && r.dataset.overdue === '1') || (f === 'audit' && r.dataset.audit === '1') || (f === 'files' && r.dataset.files === '1');
            r.hidden = !show;
        });
        root.querySelectorAll('[data-list-group]').forEach(function (g) {
            g.hidden = !g.querySelector('[data-list-row]:not([hidden])');
        });
    }
    listView.addEventListener('click', function (e) {
        var f = e.target.closest('[data-list-filter]');
        if (f) { applyListFilter(f.dataset.listFilter); return; }
        var row = e.target.closest('[data-task-id]');
        if (row && !e.ctrlKey && !e.metaKey && !e.shiftKey && e.button === 0) { e.preventDefault(); openCard(parseInt(row.dataset.taskId, 10)); }
    });

    // ---------------- favourite board (star) ----------------

    var star = document.getElementById('tb-star');
    function syncStar() {
        var fav = store('raqib-tasks-fav');
        if (star) {
            star.classList.toggle('is-on', fav === boardKey);
            star.setAttribute('aria-pressed', fav === boardKey ? 'true' : 'false');
        }
        root.querySelectorAll('[data-fav-mark]').forEach(function (m) { m.hidden = m.dataset.favMark !== fav; });
    }
    if (star) star.addEventListener('click', function () {
        store('raqib-tasks-fav', store('raqib-tasks-fav') === boardKey ? 'mine' : boardKey);
        syncStar();
    });
    // Opening «المهام» without a board → the starred one.
    (function () {
        var fav = store('raqib-tasks-fav');
        var params = new URLSearchParams(location.search);
        if (fav && fav !== 'mine' && fav !== boardKey && !params.has('board') && !archived) {
            var link = root.querySelector('[data-fav-mark="' + fav + '"]');
            if (link && link.closest('a')) location.replace(link.closest('a').href);
        }
    })();

    // ---------------- search + filters ----------------

    var filters = { q: '', assignee: '', label: '', due: '', files: false, audit: false };
    function matches(card) {
        var f = filters;
        if (f.q && card.dataset.search.toLowerCase().indexOf(f.q) < 0) return false;
        if (f.assignee && (',' + card.dataset.assignees + ',').indexOf(',' + f.assignee + ',') < 0) return false;
        if (f.label && (',' + card.dataset.labels + ',').indexOf(',' + f.label + ',') < 0) return false;
        if (f.files && card.dataset.files === '0') return false;
        if (f.audit && card.dataset.audit !== '1') return false;
        var due = card.dataset.dueDate;
        if (f.due === 'overdue' && card.dataset.due !== 'overdue') return false;
        if (f.due === 'today' && due !== today) return false;
        if (f.due === 'week' && !(due && due >= today && due <= weekEnd)) return false;
        return true;
    }
    function applyFilters() {
        root.querySelectorAll('.tb-card').forEach(function (c) { c.classList.toggle('is-hidden', !matches(c)); });
        var n = (filters.assignee ? 1 : 0) + (filters.label ? 1 : 0) + (filters.due ? 1 : 0) + (filters.files ? 1 : 0) + (filters.audit ? 1 : 0);
        var badge = document.getElementById('tb-filter-count');
        if (badge) { badge.hidden = n === 0; badge.textContent = String(n); }
    }
    var search = document.getElementById('tb-search');
    if (search) search.addEventListener('input', function () { filters.q = search.value.trim().toLowerCase(); applyFilters(); });
    var fa = document.getElementById('tb-f-assignee'), fl = document.getElementById('tb-f-label');
    var ff = document.getElementById('tb-f-files'), fx = document.getElementById('tb-f-audit');
    if (fa) fa.addEventListener('change', function () { filters.assignee = fa.value; applyFilters(); });
    if (fl) fl.addEventListener('change', function () { filters.label = fl.value; applyFilters(); });
    if (ff) ff.addEventListener('change', function () { filters.files = ff.checked; applyFilters(); });
    if (fx) fx.addEventListener('change', function () { filters.audit = fx.checked; applyFilters(); });
    root.querySelectorAll('[data-f-due]').forEach(function (b) {
        b.addEventListener('click', function () {
            filters.due = filters.due === b.dataset.fDue ? '' : b.dataset.fDue;
            root.querySelectorAll('[data-f-due]').forEach(function (x) {
                x.classList.toggle('is-on', x.dataset.fDue === filters.due);
                x.setAttribute('aria-pressed', x.dataset.fDue === filters.due ? 'true' : 'false');
            });
            applyFilters();
        });
    });
    var clear = document.getElementById('tb-f-clear');
    if (clear) clear.addEventListener('click', function () {
        filters = { q: filters.q, assignee: '', label: '', due: '', files: false, audit: false };
        if (fa) fa.value = ''; if (fl) fl.value = ''; if (ff) ff.checked = false; if (fx) fx.checked = false;
        root.querySelectorAll('[data-f-due]').forEach(function (x) { x.classList.remove('is-on'); x.setAttribute('aria-pressed', 'false'); });
        applyFilters();
    });

    // ---------------- column sort (client-side; «يدوي» = the server's order) ----------------

    function sortColumn(status, mode, save) {
        var list = listOf(status);
        var cards = cardsIn(status);
        var key = {
            due: function (c) { return c.dataset.dueDate || '9999-99-99'; },
            created: function (c) { return c.dataset.created; },
            manual: function (c) { return parseFloat(c.dataset.position); }
        }[mode];
        cards.sort(function (a, b) {
            var x = key(a), y = key(b);
            if (mode === 'created') return x < y ? 1 : x > y ? -1 : 0;       // newest first
            return x < y ? -1 : x > y ? 1 : (parseInt(a.dataset.cardId, 10) - parseInt(b.dataset.cardId, 10));
        });
        cards.forEach(function (c) { list.appendChild(c); });
        markManual(status, mode, save);
    }
    function markManual(status, mode, save) {
        mode = mode || 'manual';
        root.querySelectorAll('[data-col="' + status + '"] [data-sort]').forEach(function (b) { b.setAttribute('aria-pressed', b.dataset.sort === mode ? 'true' : 'false'); });
        if (save !== false) {
            var all = {};
            try { all = JSON.parse(store('raqib-tasks-sort') || '{}'); } catch (e) { all = {}; }
            all[status] = mode;
            store('raqib-tasks-sort', JSON.stringify(all));
        }
    }
    root.addEventListener('click', function (e) {
        var b = e.target.closest('[data-sort]');
        if (!b) return;
        sortColumn(b.closest('[data-col]').dataset.col, b.dataset.sort, true);
    });

    // ---------------- tiles ----------------

    function refreshTile(card, id) {
        return Api.html(Api.url('tile', id || card.dataset.cardId) + '?board=' + encodeURIComponent(boardKey)).then(function (html) {
            var tmp = document.createElement('div');
            tmp.innerHTML = html.trim();
            var fresh = tmp.firstElementChild;
            if (card) card.replaceWith(fresh);
            Api.icons();
            applyFilters();
            recount();
            return fresh;
        });
    }

    // Places a card at (column key, 1-based index) on the server, then in the DOM.
    function moveTo(card, key, index) {
        var others = cardsIn(key, card);
        var before = others[index - 2] || null, after = others[index - 1] || null;
        var t = target(key);
        return Api.post(C.urls.move, {
            id: parseInt(card.dataset.cardId, 10),
            status: t.status,
            columnId: t.columnId,
            beforeId: before ? parseInt(before.dataset.cardId, 10) : null,
            afterId: after ? parseInt(after.dataset.cardId, 10) : null
        }).then(function (r) {
            card.dataset.position = String(r.position);
            var list = listOf(key);
            if (after) list.insertBefore(card, after); else list.appendChild(card);
            return refreshTile(card);
        });
    }

    // ---------------- drag & drop ----------------

    if (myBoard && !archived && window.Sortable) {
        columns().forEach(function (col) {
            var origin = null;
            Sortable.create(col.querySelector('[data-cards]'), {
                group: 'tasks',
                draggable: '.tb-card[data-can-drag="1"]',
                filter: '.tb-pencil',
                preventOnFilter: false,
                animation: 150,
                delay: 200,
                delayOnTouchOnly: true,
                ghostClass: 'tb-ghost',
                forceFallback: true,
                fallbackClass: 'tb-drag',
                fallbackOnBody: true,
                onStart: function (evt) { origin = { parent: evt.from, next: evt.item.nextElementSibling }; P.close(); },
                onEnd: function (evt) {
                    var card = evt.item;
                    if (evt.from === evt.to && evt.oldIndex === evt.newIndex) return;
                    var key = evt.to.closest('[data-col]').dataset.col;
                    var t = target(key);
                    var prev = card.previousElementSibling, next = card.nextElementSibling;
                    while (prev && !prev.classList.contains('tb-card')) prev = prev.previousElementSibling;
                    while (next && !next.classList.contains('tb-card')) next = next.nextElementSibling;
                    var back = origin;
                    recount();
                    Api.post(C.urls.move, {
                        id: parseInt(card.dataset.cardId, 10),
                        status: t.status,
                        columnId: t.columnId,
                        beforeId: prev ? parseInt(prev.dataset.cardId, 10) : null,
                        afterId: next ? parseInt(next.dataset.cardId, 10) : null
                    }).then(function (r) {
                        // The DOM already shows the drop order; just record the server's position and mark the
                        // column «يدوي» (no re-sort — the tile is re-rendered with the same position).
                        card.dataset.position = String(r.position);
                        markManual(key);
                        return refreshTile(card);
                    }).catch(function (e) {
                        // The server said no: snap back.
                        back.parent.insertBefore(card, back.next && back.next.parentNode === back.parent ? back.next : null);
                        recount();
                        fail(e);
                    });
                }
            });
        });
    }

    // ---------------- inline add (composer) ----------------

    function closeComposers() {
        root.querySelectorAll('.tb-composer-wrap').forEach(function (c) {
            var col = c.closest('[data-col]');
            c.remove();
            var add = col.querySelector('.tb-add');
            if (add) add.hidden = false;
        });
    }

    function openComposer(key) {
        var col = key ? colEl(key) : null;
        if (!col) return;
        var existing = col.querySelector('.tb-composer textarea');
        if (existing) { existing.focus(); return; }
        closeComposers();
        var draft = { assigneeIds: [], dueDate: '', labelIds: [], files: [] };
        var box = Api.el('div', 'tb-composer');
        var ta = Api.el('textarea');
        ta.maxLength = 200;
        ta.rows = 2;
        ta.placeholder = S.titlePh;
        ta.setAttribute('aria-label', S.titlePh);
        box.appendChild(ta);

        var mini = Api.el('div', 'tb-mini');
        function chip(iconName, text, onClick) {
            var b = P.button('', null, function () { onClick(b); });
            b.appendChild(P.icon(iconName, ''));
            b.appendChild(document.createTextNode(text));
            mini.appendChild(b);
            return b;
        }
        var assignChip = null;
        if (canAssign) assignChip = chip('user', S.assignTo, function (b) {
            P.assignee(b, draft.assigneeIds, function (ids) {
                draft.assigneeIds = ids;
                var others = ids.filter(function (id) { return id !== C.userId; }).length;
                b.classList.toggle('is-set', others > 0);
                b.lastChild.textContent = others > 0 ? S.assignTo + ' (' + ids.length + ')' : S.assignTo;
                return Promise.resolve();
            });
        });
        chip('calendar', S.due, function (b) {
            P.due(b, draft.dueDate, function (v) { draft.dueDate = v; b.classList.toggle('is-set', !!v); b.title = v; return Promise.resolve(); });
        });
        chip('tag', S.label, function (b) {
            P.labels(b, draft.labelIds, function (ids) { draft.labelIds = ids; b.classList.toggle('is-set', ids.length > 0); return Promise.resolve(); });
        });
        var fileInput = Api.el('input');
        fileInput.type = 'file';
        fileInput.multiple = true;
        fileInput.accept = C.accept;
        fileInput.hidden = true;
        var attach = chip('paperclip', S.attach, function () { fileInput.click(); });
        fileInput.addEventListener('change', function () {
            var files = Array.prototype.slice.call(fileInput.files);
            fileInput.value = '';
            var problem = Api.checkFiles(draft.files.concat(files));
            if (problem) { err.textContent = problem; err.hidden = false; return; }
            err.hidden = true;
            draft.files = draft.files.concat(files);
            attach.classList.toggle('is-set', draft.files.length > 0);
            attach.lastChild.textContent = draft.files.length ? S.attach + ' (' + draft.files.length + ')' : S.attach;
        });
        box.appendChild(mini);
        box.appendChild(fileInput);

        var foot = Api.el('div', 'tb-composer-foot');
        var save = P.button(S.addTask, 'tb-btn tb-btn-primary !h-9', submit);
        foot.appendChild(save);
        var x = P.button('', 'tb-x', closeComposers);
        x.setAttribute('aria-label', S.cancel);
        x.appendChild(P.icon('x', 'w-4 h-4'));
        foot.appendChild(x);
        foot.appendChild(Api.el('span', 'tb-hint', S.enterHint));
        var err = Api.el('p', 'tb-error');
        err.hidden = true;

        var add = col.querySelector('.tb-add');
        if (add) add.hidden = true;
        box.appendChild(err);
        var wrap = Api.el('div', 'tb-composer-wrap');
        wrap.appendChild(box);
        wrap.appendChild(foot);
        col.querySelector('[data-cards]').after(wrap);
        Api.icons();

        function submit() {
            var title = ta.value.trim();
            if (!title || save.disabled) return;
            save.disabled = true;
            err.hidden = true;
            var t = target(key);
            Api.post(C.urls.quickCreate, {
                title: title, status: t.status, columnId: t.columnId, assigneeIds: draft.assigneeIds,
                dueDate: draft.dueDate || null, labelIds: draft.labelIds
            }).then(function (r) {
                var files = draft.files;
                var upload = files.length === 0 ? Promise.resolve() : (function () {
                    var data = new FormData();
                    data.append('id', String(r.firstId));          // attachments are batch-level: any copy will do
                    files.forEach(function (f) { data.append('files', f); });
                    return Api.upload(C.urls.upload, data).catch(fail);
                })();
                return upload.then(function () {
                    // Sent only to others → no card of mine on «مهامي» (it shows on «أرسلتها»).
                    if (r.id == null || !myBoard) { showToast(Api.fmt(S.sentTo, r.recipients), 'success'); return null; }
                    if (r.recipients > 1) showToast(Api.fmt(S.sentTo, r.recipients), 'success');
                    return refreshTile(null, r.id);
                }).then(function (tile) {
                    if (tile) listOf(key).appendChild(tile);
                    recount();
                    applyFilters();
                    ta.value = '';
                    draft = { assigneeIds: [], dueDate: '', labelIds: [], files: [] };
                    mini.querySelectorAll('.is-set').forEach(function (b) { b.classList.remove('is-set'); });
                    attach.lastChild.textContent = S.attach;
                    if (assignChip) assignChip.lastChild.textContent = S.assignTo;
                    ta.focus();
                });
            }).catch(function (e) {
                err.textContent = e.message;
                err.hidden = false;
            }).finally(function () { save.disabled = false; });
        }

        ta.addEventListener('keydown', function (e) {
            if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); submit(); }
            if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); closeComposers(); }
        });
        ta.focus();
        box.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
    }

    root.addEventListener('click', function (e) {
        var c = e.target.closest('[data-action="compose"]');
        if (!c) return;
        var dd = c.closest('[data-dropdown]');
        if (dd) { var p = dd.querySelector('[data-dropdown-panel]'); if (p) p.hidden = true; }
        openComposer(c.dataset.colKey && colEl(c.dataset.colKey) ? c.dataset.colKey : firstKey('Pending'));
    });

    // ---------------- «أرشفة كل المنجز» ----------------

    root.addEventListener('click', function (e) {
        var b = e.target.closest('[data-action="archive-done"]');
        if (!b) return;
        e.stopPropagation();
        P.confirm(b, S.confirmArchiveDone, function () {
            return Api.post(C.urls.archiveDone, {}).then(function () {
                columnsOfKind('Done').forEach(function (col) { cardsIn(col.dataset.col).forEach(function (c) { c.remove(); }); });
                recount();
                showToast(S.archived, 'success');
            });
        });
    });

    // ---------------- the user's own columns (2026-10-13, «مهامي» only) ----------------

    function closeMenus() {
        root.querySelectorAll('.tb-col-menu [data-dropdown-panel]').forEach(function (p) { p.hidden = true; });
        root.querySelectorAll('.tb-col-menu [data-dropdown-toggle]').forEach(function (b) { b.setAttribute('aria-expanded', 'false'); });
    }
    function columnId(col) { return parseInt(col.dataset.columnId, 10); }
    function managedColumns() { return columns().filter(function (c) { return !!c.dataset.columnId; }); }
    function reloadBoard() { location.reload(); }

    // «إضافة عمود»: name + kind, at the end of the board. The page reloads (server truth: the new column, its menu).
    function openColumnForm(tile) {
        if (tile.querySelector('form')) { tile.querySelector('input').focus(); return; }
        var addBtn = tile.querySelector('[data-action="add-column"]');
        addBtn.hidden = true;
        var form = Api.el('form', 'tb-col-form');
        form.noValidate = true;
        var nameLabel = Api.el('label', null, S.columnName);
        nameLabel.htmlFor = 'tb-new-col-name';
        var name = Api.el('input');
        name.type = 'text';
        name.id = 'tb-new-col-name';
        name.maxLength = 60;
        name.placeholder = S.columnNamePh;
        name.setAttribute('enterkeyhint', 'done');
        var kindLabel = Api.el('label', null, S.columnKind);
        kindLabel.htmlFor = 'tb-new-col-kind';
        var kind = Api.el('select');
        kind.id = 'tb-new-col-kind';
        [['InProgress', S.kindInProgress], ['Pending', S.kindPending], ['Done', S.kindDone]].forEach(function (k) {
            var o = Api.el('option', null, k[1]);
            o.value = k[0];
            kind.appendChild(o);
        });
        var hint = Api.el('p', 'tb-hint', S.columnKindHint);
        var err = Api.el('p', 'tb-error');
        err.hidden = true;
        var bar = Api.el('div', 'flex gap-2');
        var save = Api.el('button', 'tb-btn tb-btn-primary !h-9', S.addColumn);
        save.type = 'submit';
        var cancel = P.button(S.cancel, 'tb-btn !h-9', function () { form.remove(); addBtn.hidden = false; addBtn.focus(); });
        bar.appendChild(save);
        bar.appendChild(cancel);
        [nameLabel, name, kindLabel, kind, hint, err, bar].forEach(function (n) { form.appendChild(n); });
        tile.appendChild(form);
        form.addEventListener('keydown', function (e) { if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); cancel.click(); } });
        form.addEventListener('submit', function (e) {
            e.preventDefault();
            if (!name.value.trim()) { name.focus(); return; }
            if (save.disabled) return;
            save.disabled = true;
            err.hidden = true;
            Api.post(C.urls.columnCreate, { name: name.value.trim(), kind: kind.value }).then(reloadBoard, function (ex) {
                save.disabled = false;
                err.textContent = ex.message;
                err.hidden = false;
            });
        });
        name.focus();
        tile.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'smooth' });
    }

    function renameColumn(col) {
        var h = col.querySelector('[data-col-name]');
        if (!h || col.querySelector('.tb-col-rename')) return;
        var input = Api.el('input', 'tb-col-rename');
        input.type = 'text';
        input.maxLength = 60;
        input.value = h.textContent.trim();
        input.setAttribute('aria-label', S.columnName);
        h.hidden = true;
        h.after(input);
        input.focus();
        input.select();
        var done = false;
        function finish(saveIt) {
            if (done) return;
            done = true;
            var v = input.value.trim();
            if (!saveIt || !v || v === h.textContent.trim()) { input.remove(); h.hidden = false; return; }
            Api.post(C.urls.columnRename, { id: columnId(col), name: v }).then(function (r) {
                h.textContent = r.name;
                col.setAttribute('aria-label', r.name);
            }, fail).then(function () { input.remove(); h.hidden = false; });
        }
        input.addEventListener('keydown', function (e) {
            if (e.key === 'Enter' && !e.isComposing) { e.preventDefault(); finish(true); }
            if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); finish(false); }
        });
        input.addEventListener('blur', function () { finish(true); });
    }

    // Saves the column's place from the DOM (after a drag or «تقديم/تأخير»): right after the column before it.
    function saveColumnOrder(col) {
        var list = managedColumns();
        var i = list.indexOf(col);
        var prev = list[i - 1] || null, next = list[i + 1] || null;
        return Api.post(C.urls.columnMove, {
            id: columnId(col),
            beforeId: prev ? columnId(prev) : null,
            afterId: next ? columnId(next) : null
        });
    }

    function shiftColumn(col, step) {
        var list = managedColumns();
        var i = list.indexOf(col);
        var other = list[i + step];
        if (!other) return;
        if (step < 0) other.before(col); else other.after(col);
        saveColumnOrder(col).then(syncDots, function (e) { fail(e); reloadBoard(); });
    }

    // «حذف العمود»: pick the column (same kind) its cards move to.
    function deleteColumn(col, anchor) {
        var same = columnsOfKind(col.dataset.kind).filter(function (c) { return c !== col; });
        if (!same.length) return;
        var count = cardsIn(col.dataset.col).length;
        P.custom(anchor, S.deleteColumn, function (body) {
            var select = null;
            if (count > 0) {
                body.appendChild(Api.el('label', 'tb-field', Api.fmt(S.moveCardsTo, count)));
                select = Api.el('select');
                same.forEach(function (c) {
                    var o = Api.el('option', null, c.querySelector('[data-col-name]').textContent.trim());
                    o.value = c.dataset.columnId;
                    select.appendChild(o);
                });
                body.appendChild(select);
            } else {
                body.appendChild(Api.el('p', 'text-sm', S.deleteEmptyColumn));
            }
            var save = P.foot(body, function () {
                return Api.post(C.urls.columnDelete, {
                    id: columnId(col),
                    moveToId: select ? parseInt(select.value, 10) : parseInt(same[0].dataset.columnId, 10)
                }).then(reloadBoard);
            });
            save.textContent = S.deleteColumn;
            save.className = 'tb-btn tb-danger-btn';
        });
    }

    if (manageColumns) {
        root.addEventListener('click', function (e) {
            var b = e.target.closest('[data-action]');
            if (!b || !root.contains(b)) return;
            var action = b.dataset.action;
            if (action === 'add-column') { openColumnForm(b.closest('[data-add-column]')); return; }
            var col = b.closest('[data-col]');
            if (!col || !col.dataset.columnId) return;
            if (action === 'rename-column') { closeMenus(); renameColumn(col); }
            else if (action === 'column-earlier') { closeMenus(); shiftColumn(col, -1); }
            else if (action === 'column-later') { closeMenus(); shiftColumn(col, 1); }
            else if (action === 'delete-column') { e.stopPropagation(); closeMenus(); deleteColumn(col, col.querySelector('.tb-col-menu > button')); }
        });
        // Double-click the name to rename (like Trello).
        root.addEventListener('dblclick', function (e) {
            var h = e.target.closest('[data-col-name]');
            if (h && h.closest('[data-column-id]')) renameColumn(h.closest('[data-col]'));
        });
        // Drag a column by its header.
        if (window.Sortable) {
            Sortable.create(document.getElementById('tb-board'), {
                draggable: '.tb-col[data-column-id]',
                handle: '.tb-col-head',
                filter: '.tb-col-menu, input',
                preventOnFilter: false,
                animation: 150,
                delay: 250,
                delayOnTouchOnly: true,
                ghostClass: 'tb-col-ghost',
                onStart: function () { P.close(); closeMenus(); },
                onEnd: function (evt) {
                    if (evt.oldIndex === evt.newIndex) return;
                    // Keep «إضافة عمود» last.
                    var tile = root.querySelector('[data-add-column]');
                    if (tile) tile.parentNode.appendChild(tile);
                    saveColumnOrder(evt.item).then(syncDots, function (e) { fail(e); reloadBoard(); });
                }
            });
        }
    }

    // ---------------- details window ----------------

    var current = null, dirty = false;
    function lockScroll(lock) { document.documentElement.style.overflow = lock ? 'hidden' : ''; }

    function openCard(id) {
        P.close();
        closeQuickEdit();
        dirty = false;
        modal.hidden = false;
        lockScroll(true);
        modalBody.innerHTML = '';
        modalBody.appendChild(Api.el('p', 'tb-modal-loading', '…'));
        Api.html(Api.url('card', id)).then(function (html) {
            modalBody.innerHTML = html;                  // server-rendered partial (HTML-encoded)
            Api.icons();
            var cardRoot = modalBody.querySelector('[data-task-card]');
            current = window.TaskCard.mount(cardRoot, {
                boardName: boardName,
                countFor: function (key) { return colEl(key) ? cardsIn(key, cardById(id)).length : 0; },
                columns: boardColumns,
                currentColumn: function () { var c = cardById(id); return c ? keyOf(c) : null; },
                onChange: function () { dirty = true; },
                onArchived: function () { var c = cardById(id); if (c) c.remove(); recount(); closeModal(); },
                onCopied: function () { dirty = true; },
                onMove: function (taskId, key, index) {
                    var c = cardById(taskId);
                    return c && colEl(key) ? moveTo(c, key, index) : Api.post(C.urls.move, colEl(key) ? { id: taskId, status: target(key).status, columnId: target(key).columnId } : { id: taskId, status: key });
                }
            });
            var closeBtn = modal.querySelector('.tb-modal-close');
            if (closeBtn) closeBtn.focus();
        }, function (e) { closeModal(); fail(e); });
    }

    function closeModal() {
        if (modal.hidden) return;
        if (current) { current.destroy(); current = null; }
        modal.hidden = true;
        modalBody.innerHTML = '';
        lockScroll(false);
        if (dirty) location.reload();                   // server truth after edits in the window
    }

    modal.addEventListener('click', function (e) {
        if (e.target === modal || e.target.closest('[data-action="close-modal"]')) closeModal();
    });
    document.addEventListener('keydown', function (e) {
        if (e.key !== 'Escape') return;
        if (P.isOpen()) return;                         // the popover closes first (its own handler)
        if (qe) { closeQuickEdit(); return; }
        if (!modal.hidden) closeModal();
    });

    // ---------------- quick edit ----------------

    var qe = null;
    function closeQuickEdit() {
        if (!qe) return;
        P.close();
        qe.overlay.remove();
        qe.cardBox.remove();
        qe.stack.remove();
        qe = null;
    }

    function quickEdit(card) {
        closeQuickEdit();
        var id = parseInt(card.dataset.cardId, 10);
        Api.get(Api.url('cardData', id)).then(function (d) {
            var rect = card.getBoundingClientRect();
            var overlay = Api.el('div', 'tb-qe');
            overlay.addEventListener('click', closeQuickEdit);

            var cardBox = Api.el('div', 'tb-qe-card');
            cardBox.style.top = rect.top + 'px';
            cardBox.style.left = rect.left + 'px';
            cardBox.style.width = rect.width + 'px';
            var clone = card.cloneNode(true);
            clone.classList.remove('is-hidden');
            clone.removeAttribute('tabindex');
            var pencil = clone.querySelector('.tb-pencil');
            if (pencil) pencil.remove();
            cardBox.appendChild(clone);
            var ta = null;
            if (d.canEdit) {
                ta = Api.el('textarea');
                ta.maxLength = 200;
                ta.value = d.title;
                ta.setAttribute('aria-label', S.titlePh);
                clone.querySelector('.tb-card-title').replaceWith(ta);
                var save = P.button(S.save, 'tb-btn tb-btn-primary tb-qe-save', saveTitle);
                cardBox.appendChild(save);
                ta.addEventListener('keydown', function (e) {
                    if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); saveTitle(); }
                });
            }

            var stack = Api.el('div', 'tb-qe-stack');
            function action(iconName, text, handler) {
                var b = P.button('', null, function () { handler(b); });
                b.appendChild(P.icon(iconName, ''));
                b.appendChild(document.createTextNode(text));
                stack.appendChild(b);
            }
            function update(field, value) {
                return Api.post(C.urls.quickUpdate, { id: id, field: field, value: value == null ? '' : String(value) })
                    .then(function () { closeQuickEdit(); return refreshTile(card); });
            }
            action('kanban', S.open, function () { closeQuickEdit(); openCard(id); });
            if (d.canEdit) action('tag', S.changeLabels, function (b) { P.labels(b, d.labelIds, function (ids) { return update('labels', ids.join(',')); }); });
            if (d.canChangeAssignee) action('users', S.changeAssignee, function (b) {
                P.assignee(b, d.assigneeIds, function (ids) {
                    // Adding/removing people can add or archive copies — reload so every column is right.
                    return Api.post(C.urls.quickUpdate, { id: id, field: 'assignees', value: ids.join(',') }).then(function () { location.reload(); });
                });
            });
            if (d.canEdit) action('image', S.changeCover, function (b) { P.cover(b, d.images, d.coverId, function (v) { return update('cover', v); }); });
            if (d.canEdit) action('calendar', S.changeDue, function (b) { P.due(b, d.dueDate, function (v) { return update('dueDate', v); }); });
            if (d.canMove && myBoard) action('arrow-left-right', S.move, function (b) {
                var key = keyOf(card);
                var position = cardsIn(key).indexOf(card) + 1;
                P.move(b, { status: key, columns: boardColumns(), boardName: boardName, position: position, countFor: function (k) { return cardsIn(k, card).length; } },
                    function (k, index) { return moveTo(card, k, index).then(closeQuickEdit); });
            });
            if (d.canCopy) action('copy', S.copy, function () {
                Api.post(C.urls.copy, { id: id }).then(function (r) {
                    closeQuickEdit();
                    showToast(S.copied, 'success');
                    if (myBoard) return refreshTile(null, r.id).then(function (tile) { listOf(firstKey('Pending')).appendChild(tile); recount(); });
                }).catch(fail);
            });
            if (d.canEdit) action('archive', S.archive, function (b) {
                P.confirm(b, S.confirmArchive, function () {
                    return Api.post(C.urls.archive, { id: id }).then(function () {
                        closeQuickEdit();
                        card.remove();
                        recount();
                        showToast(S.archived, 'success');
                    });
                });
            });
            if (d.canRestore) action('archive-restore', S.restore, function () {
                Api.post(C.urls.archive, { id: id, restore: true }).then(function () {
                    closeQuickEdit();
                    card.remove();
                    recount();
                    showToast(S.restored, 'success');
                }).catch(fail);
            });

            document.body.appendChild(overlay);
            document.body.appendChild(cardBox);
            document.body.appendChild(stack);
            Api.icons();
            // The stack sits beside the card — inline-end side (left in RTL), or the other side when there's no room.
            var rtl = document.documentElement.dir === 'rtl';
            var w = stack.offsetWidth;
            var left = rtl ? rect.left - w - 10 : rect.right + 10;
            if (left < 8 || left + w > window.innerWidth - 8) left = rtl ? rect.right + 10 : rect.left - w - 10;
            stack.style.left = Math.max(8, Math.min(left, window.innerWidth - w - 8)) + 'px';
            stack.style.top = Math.max(8, Math.min(rect.top, window.innerHeight - stack.offsetHeight - 8)) + 'px';
            qe = { overlay: overlay, cardBox: cardBox, stack: stack };
            if (ta) { ta.focus(); ta.select(); } else stack.querySelector('button').focus();

            function saveTitle() {
                var v = ta.value.trim();
                if (!v) return;
                if (v === d.title) { closeQuickEdit(); return; }
                update('title', v).catch(fail);
            }
        }, fail);
    }

    // ---------------- card events ----------------

    root.addEventListener('click', function (e) {
        var card = e.target.closest('.tb-card');
        if (!card || !root.contains(card)) return;
        if (e.target.closest('[data-action="quick-edit"]')) { e.stopPropagation(); quickEdit(card); return; }
        openCard(parseInt(card.dataset.cardId, 10));
    });
    root.addEventListener('contextmenu', function (e) {
        var card = e.target.closest('.tb-card');
        if (!card) return;
        e.preventDefault();
        quickEdit(card);
    });
    root.addEventListener('keydown', function (e) {
        var card = e.target.closest && e.target.closest('.tb-card');
        if (!card || e.target !== card) return;
        if (e.key === 'Enter') { e.preventDefault(); openCard(parseInt(card.dataset.cardId, 10)); }
        else if (e.key === 'e' || e.key === 'E') { e.preventDefault(); quickEdit(card); }
    });

    // ---------------- mobile column dots ----------------

    var board = document.getElementById('tb-board');
    var dots = root.querySelectorAll('.tb-dots span');
    function syncDots() {
        if (!dots.length) return;
        var cols = columns(), best = 0, bestDist = Infinity;
        var mid = board.getBoundingClientRect().left + board.clientWidth / 2;
        cols.forEach(function (c, i) {
            var r = c.getBoundingClientRect();
            var d = Math.abs(r.left + r.width / 2 - mid);
            if (d < bestDist) { bestDist = d; best = i; }
        });
        dots.forEach(function (d, i) { d.classList.toggle('is-on', i === best); });
    }
    board.addEventListener('scroll', function () { window.requestAnimationFrame(syncDots); }, { passive: true });

    // ---------------- init ----------------

    var saved = store('raqib-tasks-view');
    setView(saved === 'list' || saved === 'board' ? saved : (window.matchMedia('(max-width: 639px)').matches ? 'list' : 'board'), false);
    var sorts = {};
    try { sorts = JSON.parse(store('raqib-tasks-sort') || '{}'); } catch (e) { sorts = {}; }
    Object.keys(sorts).forEach(function (key) { if (colEl(key) && sorts[key] !== 'manual') sortColumn(key, sorts[key], false); });
    syncStar();
    recount();
    applyFilters();
    syncDots();
    // A link like Tasks?board=…#card-12 opens that card.
    var m = /^#card-(\d+)$/.exec(location.hash);
    if (m) openCard(parseInt(m[1], 10));
})();
