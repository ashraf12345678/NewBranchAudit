// «المهام» card details window (2026-10-12) — Views/Tasks/_TaskCard.cshtml, in the board's modal or on Tasks/Details.
//  TaskCard.mount(root, opts) binds everything by event delegation on [data-task-card] (so swapped sections need no
//  re-binding). After every successful change it re-fetches Tasks/Card/{id} and swaps each [data-section] — the
//  #comments section is never swapped, so its live SignalR thread stays connected.
//  What the buttons may do is decided by the server; the markup only hides what the viewer can't do.
//  opts: onChange() — something changed (the board reloads when the modal closes);
//        onArchived() — the card was archived; countFor(status) / boardName — for the «نقل» popover.
(function () {
    var C = window.TaskConfig;
    if (!C || !window.TaskApi) return;
    var S = C.strings;
    var Api = window.TaskApi, P = window.TaskPickers;

    function fail(e) { showToast(e && e.message ? e.message : S.error, 'error'); }

    function mount(root, opts) {
        opts = opts || {};
        var id = parseInt(root.dataset.taskId, 10);
        var hideDone = false;
        var comments = window.initTaskComments ? window.initTaskComments(root.querySelector('#comments')) : null;

        function flag(name) { return root.dataset[name] === '1'; }

        function refresh() {
            return Api.html(Api.url('card', id)).then(function (html) {
                var tmp = document.createElement('div');
                tmp.innerHTML = html;
                var fresh = tmp.querySelector('[data-task-card]');
                if (!fresh) return;
                Array.prototype.forEach.call(fresh.attributes, function (a) { root.setAttribute(a.name, a.value); });
                root.querySelectorAll('[data-section]').forEach(function (sec) {
                    var next = fresh.querySelector('[data-section="' + sec.dataset.section + '"]');
                    if (next) sec.replaceWith(next);
                });
                var grid = root.querySelector('.tc-grid'), freshGrid = fresh.querySelector('.tc-grid');
                if (grid && freshGrid) grid.className = freshGrid.className;
                if (hideDone) {
                    var cl = root.querySelector('[data-section="checklist"]');
                    if (cl) cl.classList.add('tc-hide-done');
                }
                Api.icons();
            });
        }

        function changed() {
            if (opts.onChange) opts.onChange();
            return refresh();
        }

        function update(field, value) {
            return Api.post(C.urls.quickUpdate, { id: id, field: field, value: value == null ? '' : String(value) }).then(changed);
        }

        // 2026-10-13: "c{id}" = one of the assignee's own columns (the column picker / «نقل»); a status name = the
        // assignee's first column of that status («تم التنفيذ», «إعادة فتح»).
        function move(key) {
            var body = /^c\d+$/.test(key) ? { id: id, columnId: parseInt(key.slice(1), 10) } : { id: id, status: key };
            return Api.post(C.urls.move, body).then(changed);
        }

        // The assignee's columns as the column picker lists them (empty for everyone else).
        function ownColumns() {
            var sel = root.querySelector('select[data-action="status"]');
            if (!sel) return null;
            return Array.prototype.map.call(sel.options, function (o) { return { key: o.value, name: o.textContent.trim() }; });
        }

        // ---- inline editors ----

        function editTitle() {
            var h = root.querySelector('[data-title]');
            if (!h || !flag('canEdit') || root.querySelector('.tc-title-edit')) return;
            var ta = document.createElement('textarea');
            ta.className = 'tc-title-edit';
            ta.maxLength = 200;
            ta.value = h.textContent.trim();
            h.hidden = true;
            h.after(ta);
            ta.focus();
            ta.select();
            var done = false;
            function finish(save) {
                if (done) return;
                done = true;
                var v = ta.value.trim();
                if (!save || !v || v === h.textContent.trim()) { ta.remove(); h.hidden = false; return; }
                update('title', v).catch(function (e) { fail(e); ta.remove(); h.hidden = false; });
            }
            ta.addEventListener('keydown', function (e) {
                if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); finish(true); }
                if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); finish(false); }
            });
            ta.addEventListener('blur', function () { finish(true); });
        }

        function editDescription() {
            var box = root.querySelector('[data-desc]');
            if (!box || !flag('canEdit') || box.querySelector('textarea')) return;
            var current = box.querySelector('[data-desc-text]');
            var ta = document.createElement('textarea');
            ta.className = 'tc-desc-edit';
            ta.maxLength = 2000;
            ta.value = current ? current.textContent : '';
            var old = Array.prototype.slice.call(box.childNodes);
            old.forEach(function (n) { if (n.nodeType === 1) n.hidden = true; });
            var bar = Api.el('div', 'flex gap-2 mt-2');
            var save = P.button(S.save, 'tb-btn tb-btn-primary !h-8', function () {
                save.disabled = true;
                update('description', ta.value.trim()).catch(function (e) { save.disabled = false; fail(e); });
            });
            var cancel = P.button(S.cancel, 'tb-btn !h-8', function () {
                ta.remove(); bar.remove();
                old.forEach(function (n) { if (n.nodeType === 1) n.hidden = false; });
            });
            bar.appendChild(save);
            bar.appendChild(cancel);
            box.appendChild(ta);
            box.appendChild(bar);
            ta.addEventListener('keydown', function (e) { if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); cancel.click(); } });
            ta.focus();
        }

        function addItem() {
            var section = root.querySelector('[data-section="checklist"]');
            if (!section || !flag('participant')) return;
            var existing = section.querySelector('[data-new-item]');
            if (existing) { existing.querySelector('input').focus(); return; }
            // 2026-10-13: a real <form> with an «إضافة» button. Enter used to be the only way to save, so an item
            // typed and then left (click elsewhere, the add button again) was silently dropped, and on phones the
            // Arabic keyboard's Enter arrives as a composing keydown, which the old handler ignored. The form's
            // submit event fires for the button and for the keyboard's Enter/«تم» alike.
            var form = Api.el('form', 'mt-2');
            form.setAttribute('data-new-item', '');
            form.noValidate = true;
            var input = Api.el('input');
            input.type = 'text';
            input.maxLength = 300;
            input.placeholder = S.itemPh;
            input.className = 'w-full h-9 rounded-lg px-3 text-sm';
            input.setAttribute('enterkeyhint', 'done');
            var bar = Api.el('div', 'flex gap-2 mt-2');
            var save = Api.el('button', 'tb-btn tb-btn-primary !h-8', S.add);
            save.type = 'submit';
            var cancel = P.button(S.cancel, 'tb-btn !h-8', function () { form.remove(); });
            bar.appendChild(save);
            bar.appendChild(cancel);
            form.appendChild(input);
            form.appendChild(bar);
            var addBtn = section.querySelector('[data-action="add-item"]');
            if (addBtn) addBtn.before(form); else section.appendChild(form);
            input.focus();
            input.addEventListener('keydown', function (e) {
                if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); form.remove(); }
            });
            var busy = false;
            form.addEventListener('submit', function (e) {
                e.preventDefault();
                var text = input.value.trim();
                if (!text) { input.focus(); return; }
                if (busy) return;
                busy = true;
                input.disabled = save.disabled = true;
                Api.post(C.urls.checklistAdd, { id: id, text: text })
                    .then(changed)
                    .then(addItem)                     // keep adding, like Trello
                    .catch(function (err) {
                        busy = false;
                        input.disabled = save.disabled = false;
                        input.focus();
                        fail(err);
                    });
            });
        }

        function renameItem(row) {
            var span = row.querySelector('[data-item-text]');
            if (!span || row.querySelector('input[type="text"]')) return;
            var input = Api.el('input');
            input.type = 'text';
            input.maxLength = 300;
            input.value = span.textContent;
            input.className = 'flex-1 h-8 rounded-lg px-2 text-sm';
            span.hidden = true;
            span.after(input);
            input.focus();
            input.addEventListener('keydown', function (e) {
                if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); input.remove(); span.hidden = false; }
                if (e.key === 'Enter' && !e.isComposing) {
                    e.preventDefault();
                    Api.post(C.urls.checklistRename, { itemId: parseInt(row.dataset.itemId, 10), text: input.value.trim() }).then(changed, fail);
                }
            });
        }

        // ---- uploads ----

        function upload(files) {
            var err = root.querySelector('[data-upload-error]');
            var problem = Api.checkFiles(files);
            if (problem) { err.textContent = problem; err.hidden = false; return; }
            err.hidden = true;
            var data = new FormData();
            data.append('id', String(id));
            Array.prototype.forEach.call(files, function (f) { data.append('files', f); });
            showToast(S.uploading, 'info');
            Api.upload(C.urls.upload, data).then(changed, function (e) {
                var el2 = root.querySelector('[data-upload-error]');
                el2.textContent = e.message;
                el2.hidden = false;
            });
        }

        // ---- delegation ----

        function onClick(e) {
            var t = e.target.closest('[data-action]');
            if (!t || !root.contains(t) || t.tagName === 'SELECT' || (t.tagName === 'INPUT' && t.type === 'checkbox')) return;
            var action = t.dataset.action;
            var fileRow = t.closest('[data-file-id]');
            var itemRow = t.closest('[data-item-id]');
            switch (action) {
                case 'edit-title': editTitle(); break;
                case 'edit-desc': editDescription(); break;
                case 'labels':
                    P.labels(t, (root.dataset.labelIds || '').split(',').filter(Boolean), function (ids) { return update('labels', ids.join(',')); });
                    break;
                case 'due':
                    P.due(t, root.dataset.due, function (v) { return update('dueDate', v); });
                    break;
                case 'priority':
                    update('priority', root.dataset.priority === 'Urgent' ? 'Normal' : 'Urgent').catch(fail);
                    break;
                case 'assignee':
                    // 2026-10-12: one or several people. If the copy shown here was taken off, the answer names the copy to show.
                    P.assignee(t, (root.dataset.assigneeIds || '').split(',').filter(Boolean), function (ids) {
                        return Api.post(C.urls.quickUpdate, { id: id, field: 'assignees', value: ids.join(',') }).then(function (r) {
                            if (r && r.id && r.id !== id) { id = r.id; root.dataset.taskId = String(id); }
                            return changed();
                        });
                    });
                    break;
                case 'cover':
                    Api.get(Api.url('cardData', id)).then(function (d) {
                        P.cover(t, d.images, d.coverId, function (v) { return update('cover', v); });
                    }, fail);
                    break;
                case 'upload': root.querySelector('[data-upload-input]').click(); break;
                case 'set-cover':
                    Api.post(C.urls.setCover, { attachmentId: parseInt(fileRow.dataset.fileId, 10) }).then(changed, fail);
                    break;
                case 'remove-file':
                    P.confirm(t, S.confirmRemoveFile, function () {
                        return Api.post(C.urls.removeFile, { attachmentId: parseInt(fileRow.dataset.fileId, 10) }).then(changed);
                    });
                    break;
                case 'add-item': addItem(); break;
                case 'rename-item': renameItem(itemRow); break;
                case 'remove-item':
                    Api.post(C.urls.checklistRemove, { itemId: parseInt(itemRow.dataset.itemId, 10) }).then(changed, fail);
                    break;
                case 'hide-done':
                    hideDone = !hideDone;
                    root.querySelector('[data-section="checklist"]').classList.toggle('tc-hide-done', hideDone);
                    break;
                case 'clear-checklist':
                    P.confirm(t, S.confirmClear, function () { return Api.post(C.urls.checklistClear, { id: id }).then(changed); });
                    break;
                case 'move':
                    var sel = root.querySelector('select[data-action="status"]');
                    P.move(t, {
                        status: (opts.currentColumn && opts.currentColumn()) || (sel ? sel.value : root.dataset.status),
                        columns: (opts.columns && opts.columns()) || ownColumns(),
                        boardName: opts.boardName,
                        countFor: opts.countFor || function () { return 0; }
                    }, function (status, index) {
                        return opts.onMove ? opts.onMove(id, status, index).then(changed) : move(status);
                    });
                    break;
                case 'copy':
                    Api.post(C.urls.copy, { id: id }).then(function (r) {
                        showToast(S.copied, 'success');
                        if (opts.onCopied) opts.onCopied(r.id);
                        if (opts.onChange) opts.onChange();
                    }, fail);
                    break;
                case 'archive':
                    P.confirm(t, S.confirmArchive, function () {
                        return Api.post(C.urls.archive, { id: id }).then(function () {
                            showToast(S.archived, 'success');
                            if (opts.onChange) opts.onChange();
                            if (opts.onArchived) opts.onArchived(id); else return refresh();
                        });
                    });
                    break;
                case 'restore':
                    Api.post(C.urls.archive, { id: id, restore: true }).then(function () {
                        showToast(S.restored, 'success');
                        return changed();
                    }, fail);
                    break;
                case 'complete': move('Done').catch(fail); break;
                case 'reopen': move('InProgress').catch(fail); break;
            }
        }

        function onChange(e) {
            var t = e.target;
            if (t.matches('[data-upload-input]')) {
                var files = Array.prototype.slice.call(t.files);
                t.value = '';
                if (files.length) upload(files);
                return;
            }
            var action = t.dataset.action;
            if (action === 'status') {
                var before = t.dataset.current || root.dataset.status;
                move(t.value).catch(function (err) { t.value = before; fail(err); });
            } else if (action === 'toggle-done') {
                move(t.checked ? 'Done' : 'InProgress').catch(function (err) { t.checked = !t.checked; fail(err); });
            } else if (action === 'toggle-item') {
                var row = t.closest('[data-item-id]');
                Api.post(C.urls.checklistToggle, { itemId: parseInt(row.dataset.itemId, 10) })
                    .then(changed, function (err) { t.checked = !t.checked; fail(err); });
            }
        }

        function onKey(e) {
            if ((e.key === 'Enter' || e.key === ' ') && e.target.matches('[role="button"][data-action]')) {
                e.preventDefault();
                e.target.click();
            }
        }

        root.addEventListener('click', onClick);
        root.addEventListener('change', onChange);
        root.addEventListener('keydown', onKey);

        return {
            destroy: function () {
                root.removeEventListener('click', onClick);
                root.removeEventListener('change', onChange);
                root.removeEventListener('keydown', onKey);
                P.close();
                if (comments) comments.stop();
            }
        };
    }

    window.TaskCard = { mount: mount };
})();
