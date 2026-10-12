// Real-time task comments (2026-09-27; 2026-10-12: inside the card details window + images/files).
//  - window.initTaskComments(section) — called by task-card.js for the card's #comments section (the board's modal
//    or the Tasks/Details page). Returns { stop } so the modal can disconnect when it closes.
//  - Joins the task's conversation group on the SignalR hub (the server checks the user is a participant) and adds
//    every comment the server broadcasts ("commentAdded") at the TOP of the thread (newest first, like the card).
//  - Posts new comments with fetch (X-Requested-With: fetch → JSON), with optional images/files (multipart);
//    Enter sends, Shift+Enter adds a line. The author's own comment arrives through the same broadcast.
//  - After a reconnect it reloads the thread HTML (Tasks/CommentsThread) so nothing is missed.
// New messages use the SAME markup as Views/Tasks/_TaskComments.cshtml — keep the two in sync.
// All user text is set with textContent (never innerHTML), so comments can't inject markup.
(function () {
    var C = window.TaskConfig || { strings: {} };
    var en = document.documentElement.lang === 'en';
    var t = {
        you: en ? 'You' : 'أنت',
        live: en ? 'Live — comments appear instantly' : 'مباشر — التعليقات بتظهر فورًا',
        connecting: en ? 'Connecting…' : 'جاري الاتصال…',
        offline: en ? 'Offline — comments will appear after a refresh' : 'غير متصل — التعليقات هتظهر بعد التحديث',
        error: C.strings.error || (en ? 'Something went wrong, please try again.' : 'حصل خطأ، جرّب تاني.'),
        download: C.strings.download || (en ? 'Download' : 'تحميل')
    };

    function el(tag, className, text) {
        var e = document.createElement(tag);
        if (className) e.className = className;
        if (text != null) e.textContent = text;
        return e;
    }

    function icon(name, cls) {
        var i = el('i', cls);
        i.setAttribute('data-lucide', name);
        return i;
    }

    function initials(name) {
        var parts = String(name || '').split(' ').filter(Boolean);
        if (parts.length === 0) return '؟';
        if (parts.length === 1) return parts[0].slice(0, 2);
        return parts[0][0] + parts[1][0];
    }

    function systemIcon(body) {
        return body.indexOf('نفذ') === 0 ? 'check-circle-2' : body.indexOf('أعاد') === 0 ? 'rotate-ccw' : 'arrow-left-right';
    }

    window.initTaskComments = function (root) {
        if (!root || !window.signalR) return { stop: function () { } };

        var taskId = parseInt(root.dataset.taskId, 10);
        var me = root.dataset.userId;
        var downloadUrl = root.dataset.downloadUrl;
        var group = root.dataset.batch;
        var thread = root.querySelector('#comments-thread');
        var form = root.querySelector('#comment-form');
        var live = root.querySelector('#comments-live');
        var stopped = false;

        var seen = new Set();
        function collectSeen() {
            seen = new Set(Array.prototype.map.call(thread.querySelectorAll('[data-comment-id]'), function (e) { return e.dataset.commentId; }));
        }
        collectSeen();

        function fileUrl(id) { return downloadUrl + '/' + id; }

        function systemNode(c) {
            var row = el('div', 'flex items-center gap-2 text-xs text-[rgb(var(--rgb-text-muted))] ps-10');
            row.title = c.createdAtText;
            row.appendChild(icon(systemIcon(c.body), 'w-4 h-4 shrink-0'));
            row.appendChild(el('span', null, c.authorName + ' ' + c.body + ' · ' + c.timeAgo));
            return row;
        }

        function bubbleNode(c) {
            var mine = c.authorUserId === me;
            var row = el('div', 'flex items-start gap-2');
            row.appendChild(el('span', 'tb-av !w-8 !h-8 !text-xs mt-1', initials(c.authorName)));
            var box = el('div', 'flex-1 min-w-0 tc-box !whitespace-normal' + (mine ? ' !border-[rgb(var(--rgb-accent-800))]' : ''));
            var head = el('div', 'flex flex-wrap items-center gap-2 text-[11px]');
            head.appendChild(el('span', 'font-bold text-[rgb(var(--rgb-text-heading))] text-xs', mine ? t.you : c.authorName));
            if (c.authorTag) {
                head.appendChild(el('span', 'px-1.5 py-0.5 rounded-md bg-[rgb(var(--rgb-surface-3))] text-[rgb(var(--rgb-text-secondary))] text-[10px] font-semibold', c.authorTag));
            }
            var time = el('span', 'text-[rgb(var(--rgb-text-faint))]', c.timeAgo);
            time.title = c.createdAtText;
            head.appendChild(time);
            box.appendChild(head);
            if (c.body) box.appendChild(el('p', 'text-sm text-[rgb(var(--rgb-text-primary))] mt-1 whitespace-pre-line break-words', c.body));
            if (c.attachments && c.attachments.length) {
                var files = el('div', 'tc-comment-files');
                c.attachments.forEach(function (a) {
                    var link = el('a');
                    link.href = fileUrl(a.id);
                    if (a.isImage) {
                        link.target = '_blank';
                        link.setAttribute('data-lightbox', '');
                        link.setAttribute('data-lightbox-type', 'image');
                        link.setAttribute('data-lightbox-group', group);
                        link.setAttribute('data-lightbox-caption', a.fileName);
                        var img = el('img');
                        img.src = fileUrl(a.id);
                        img.alt = a.fileName;
                        link.appendChild(img);
                    } else {
                        link.className = 'tc-file-chip';
                        link.setAttribute('download', a.fileName);
                        link.appendChild(el('b', null, a.kind));
                        var name = el('span', null, a.fileName);
                        name.dir = 'auto';
                        link.appendChild(name);
                        link.appendChild(el('span', 'text-[rgb(var(--rgb-accent-text))]', t.download));
                    }
                    files.appendChild(link);
                });
                box.appendChild(files);
            }
            row.appendChild(box);
            return row;
        }

        function add(c) {
            var key = String(c.id);
            if (seen.has(key)) return;           // already shown (e.g. after a re-sync)
            seen.add(key);

            var list = thread.querySelector('[data-comment-list]');
            if (!list) {
                list = el('div', 'space-y-3');
                list.setAttribute('data-comment-list', '');
                var empty = thread.querySelector('[data-comments-empty]');
                if (empty) empty.replaceWith(list); else thread.appendChild(list);
            }
            var node = c.isSystem ? systemNode(c) : bubbleNode(c);
            node.setAttribute('data-comment-id', key);
            list.insertBefore(node, list.firstChild);

            if (!c.isSystem) {
                var count = thread.querySelector('[data-comment-count]');
                if (count) count.textContent = String(parseInt(count.textContent || '0', 10) + 1);
            }
            if (window.lucide) lucide.createIcons();
        }

        function setLive(state) {
            if (!live) return;
            var dot = live.querySelector('span');
            var text = live.querySelectorAll('span')[1];
            var map = {
                on: ['bg-[rgb(var(--rgb-success))]', t.live],
                connecting: ['bg-[rgb(var(--rgb-warning))]', t.connecting],
                off: ['bg-[rgb(var(--rgb-text-faint))]', t.offline]
            };
            dot.className = 'w-2 h-2 rounded-full ' + map[state][0];
            text.textContent = map[state][1];
        }

        function resync() {
            return fetch(root.dataset.threadUrl, { headers: { 'X-Requested-With': 'fetch' } })
                .then(function (r) { return r.ok ? r.text() : Promise.reject(r.status); })
                .then(function (html) {
                    thread.innerHTML = html;           // server-rendered partial (already HTML-encoded)
                    collectSeen();
                    if (window.lucide) lucide.createIcons();
                })
                .catch(function () { /* keep what we have */ });
        }

        var connection = new signalR.HubConnectionBuilder()
            .withUrl(root.dataset.hubUrl)
            .withAutomaticReconnect()
            .build();

        connection.on('commentAdded', add);

        function join() {
            return connection.invoke('JoinTask', taskId).then(function (ok) { setLive(ok ? 'on' : 'off'); });
        }

        connection.onreconnecting(function () { setLive('connecting'); });
        connection.onreconnected(function () { join().then(resync); });
        connection.onclose(function () { if (!stopped) setLive('off'); });

        function start() {
            if (stopped) return;
            setLive('connecting');
            connection.start()
                .then(join)
                .catch(function () { setLive('off'); if (!stopped) setTimeout(start, 5000); });
        }
        // Read-only viewers have no composer and aren't in the conversation group.
        if (form) start();

        if (form) {
            var textarea = form.querySelector('textarea[name="body"]');
            var submit = form.querySelector('button[type="submit"]');
            var errorEl = root.querySelector('#comment-error');
            var input = form.querySelector('[data-comment-input]');
            var previews = form.querySelector('[data-comment-previews]');
            var pending = [];

            function showError(msg) {
                errorEl.textContent = msg;
                errorEl.hidden = !msg;
            }

            function renderPreviews() {
                previews.innerHTML = '';
                pending.forEach(function (f, i) {
                    var chip = el('span', 'tc-file-chip');
                    if (f.type.indexOf('image/') === 0) {
                        var img = el('img', 'w-6 h-6 rounded object-cover');
                        img.src = URL.createObjectURL(f);
                        chip.appendChild(img);
                    } else {
                        chip.appendChild(icon('paperclip', 'w-3.5 h-3.5'));
                    }
                    var name = el('span', null, f.name);
                    name.dir = 'auto';
                    chip.appendChild(name);
                    var x = el('button', null, '×');
                    x.type = 'button';
                    x.setAttribute('aria-label', C.strings.cancel || '×');
                    x.addEventListener('click', function () { pending.splice(i, 1); renderPreviews(); });
                    chip.appendChild(x);
                    previews.appendChild(chip);
                });
                if (window.lucide) lucide.createIcons();
            }

            form.querySelectorAll('[data-comment-pick]').forEach(function (b) {
                b.addEventListener('click', function () {
                    // «صورة» opens the camera / photo picker on phones; «ملف» any allowed type.
                    input.accept = b.dataset.commentPick === 'image' ? 'image/*,.heic' : C.accept || '';
                    input.click();
                });
            });
            input.addEventListener('change', function () {
                var picked = Array.prototype.slice.call(input.files);
                input.value = '';
                var err = window.TaskApi ? TaskApi.checkFiles(pending.concat(picked)) : null;
                if (err) { showError(err); return; }
                showError('');
                pending = pending.concat(picked);
                renderPreviews();
            });

            function send() {
                var body = textarea.value.trim();
                if ((!body && pending.length === 0) || submit.disabled) return;   // nothing to send, or a send is in flight
                submit.disabled = true;
                showError('');
                var data = new FormData();
                data.append('body', body);
                data.append('__RequestVerificationToken', form.querySelector('input[name="__RequestVerificationToken"]').value);
                pending.forEach(function (f) { data.append('files', f); });
                fetch(form.action, { method: 'POST', body: data, headers: { 'X-Requested-With': 'fetch' } })
                    .then(function (r) {
                        if (r.ok) {
                            textarea.value = '';
                            pending = [];
                            renderPreviews();
                            // Not connected live? Pull the thread so the sender still sees their comment.
                            if (connection.state !== signalR.HubConnectionState.Connected) resync();
                            return;
                        }
                        return r.json().then(function (j) { throw new Error(j.error || t.error); },
                                             function () { throw new Error(t.error); });
                    })
                    .catch(function (e) { showError(e.message); })
                    .finally(function () { submit.disabled = false; textarea.focus(); });
            }

            form.addEventListener('submit', function (e) { e.preventDefault(); send(); });
            // Enter sends; Shift+Enter inserts a new line. Ignored while an IME is composing text.
            textarea.addEventListener('keydown', function (e) {
                if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); send(); }
            });
        }

        return {
            stop: function () {
                stopped = true;
                connection.stop().catch(function () { });
            }
        };
    };
})();
